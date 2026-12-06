using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AirQLive.Core.Models;

namespace AirQLive.Core.Services;

/// <summary>Reads raw chart measurements without changing CSV files or applying research-model processing.</summary>
public static partial class DailyChartHistory
{
    private static readonly TimeZoneInfo Zurich = FindZurichTimeZone();
    public static TimeZoneInfo SwissTimeZone => Zurich;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Metric[] Metrics = Enum.GetValues<Metric>();
    private static readonly string[] MetricColumns =
    [
        "co2", "pm1", "pm2_5", "pm4", "pm10", "voc", "nox",
        "temperature_internal", "humidity_internal", "temperature_outside", "humidity_outside",
        "temperature", "humidity"
    ];

    /// <summary>Returns the start of the Zurich calendar day containing <paramref name="now"/>.</summary>
    public static DateTimeOffset GetDayStart(DateTimeOffset now)
    {
        var midnight = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(now, Zurich).Date, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, Zurich.GetUtcOffset(midnight));
    }

    /// <summary>Returns Zurich midnights around today; the interval can be 23, 24, or 25 hours.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) GetDayBounds(DateTimeOffset now)
    {
        var start = GetDayStart(now);
        var nextMidnight = start.DateTime.AddDays(1);
        return (start, new DateTimeOffset(nextMidnight, Zurich.GetUtcOffset(nextMidnight)));
    }

    /// <summary>Merges history and live readings using the logger's timestamp and numeric precision.</summary>
    public static IReadOnlyList<AirQualityReading> Merge(IEnumerable<AirQualityReading> readings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var start = GetDayStart(now);
        var unique = new Dictionary<ReadingIdentity, AirQualityReading>();
        foreach (var reading in readings)
        {
            if (reading.ReceivedTimestamp < start || reading.ReceivedTimestamp > now || IsDemo(reading) || !HasSensorValues(reading)) continue;
            // Callers can put live samples last to retain their full timestamp and sensor precision.
            unique[new ReadingIdentity(reading)] = reading;
        }
        return unique.Values.OrderBy(row => row.ReceivedTimestamp).ThenBy(row => row.Sequence).ToArray();
    }

    private static bool IsDemo(AirQualityReading reading) => reading.ConnectionStatus == AirQConnectionState.Demo ||
        reading.SensorStatus.Trim().Equals("demo", StringComparison.OrdinalIgnoreCase);

    private static bool HasSensorValues(AirQualityReading reading) =>
        Metrics.Any(metric => reading.Get(metric) is { } value && double.IsFinite(value));

    /// <summary>
    /// Loads today's logger files, including sessions begun on earlier dates. Timestamps, rather than
    /// filenames or the computer's current time zone, determine membership in the Zurich calendar day.
    /// Missing directories return an empty list; I/O errors other than files disappearing are propagated.
    /// </summary>
    public static async Task<IReadOnlyList<AirQualityReading>> LoadAsync(
        string directory, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(directory)) return Array.Empty<AirQualityReading>();
        var dayStart = GetDayStart(now);
        var rows = new List<AirQualityReading>();
        var seen = new HashSet<ReadingIdentity>();
        string[] files;
        try
        {
            files = Directory.EnumerateFiles(directory, "*.csv")
                .Where(path => LoggerFileName().IsMatch(Path.GetFileName(path)))
                .Order(StringComparer.Ordinal).ToArray();
        }
        catch (DirectoryNotFoundException) { return Array.Empty<AirQualityReading>(); }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await ReadFileAsync(file, dayStart, now, rows, seen, cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        cancellationToken.ThrowIfCancellationRequested();
        rows.Sort((left, right) =>
        {
            var time = left.ReceivedTimestamp.CompareTo(right.ReceivedTimestamp);
            return time != 0 ? time : left.Sequence.CompareTo(right.Sequence);
        });
        cancellationToken.ThrowIfCancellationRequested();
        return rows;
    }

    private static async Task ReadFileAsync(string path, DateTimeOffset start, DateTimeOffset now,
        List<AirQualityReading> rows, HashSet<ReadingIdentity> seen, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
        // Bound the read to the file's initial length. A writer can continue appending, but a half-written
        // final record never becomes a measurement just because its first fields already parse.
        var remaining = stream.Length;
        var buffer = new byte[16384];
        var line = new ArrayBufferWriter<byte>();
        Dictionary<string, int>? columns = null;
        var headerPending = true;
        var oversized = false;
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0) break;
            remaining -= read;
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] != (byte)'\n')
                {
                    if (!oversized && line.WrittenCount < 65536)
                    {
                        line.GetSpan(1)[0] = buffer[i];
                        line.Advance(1);
                    }
                    else oversized = true;
                    continue;
                }
                cancellationToken.ThrowIfCancellationRequested();
                string[]? fields = null;
                if (!oversized)
                {
                    try { fields = ParseCsvLine(Utf8.GetString(line.WrittenSpan).TrimEnd('\r').TrimStart('\uFEFF')); }
                    catch (DecoderFallbackException) { }
                }
                line.Clear();
                oversized = false;
                if (headerPending)
                {
                    headerPending = false;
                    columns = ParseHeader(fields);
                    if (columns is null) return;
                    continue;
                }
                if (fields is null || fields.Length != columns!.Count) continue;
                var reading = ParseReading(fields, columns, start, now);
                if (reading is not null && seen.Add(new ReadingIdentity(reading))) rows.Add(reading);
            }
        }
        // Intentionally discard any bytes after the final newline, including an otherwise valid row.
    }

    private static Dictionary<string, int>? ParseHeader(string[]? fields)
    {
        if (fields is null) return null;
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < fields.Length; i++)
            if (!columns.TryAdd(fields[i].Trim(), i)) return null;
        return columns.ContainsKey("received_timestamp") && columns.ContainsKey("connection_status") &&
            MetricColumns.Any(columns.ContainsKey) ? columns : null;
    }

    private static AirQualityReading? ParseReading(string[] fields, Dictionary<string, int> columns,
        DateTimeOffset start, DateTimeOffset now)
    {
        string Field(string name) => columns.TryGetValue(name, out var index) ? fields[index].Trim() : string.Empty;
        if (!TryTimestamp(Field("received_timestamp"), out var received) || received < start || received > now) return null;
        var status = Field("sensor_status");
        var connection = Enum.TryParse<AirQConnectionState>(Field("connection_status"), true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed : AirQConnectionState.Error;
        if (connection == AirQConnectionState.Demo || status.Equals("demo", StringComparison.OrdinalIgnoreCase)) return null;
        var sequence = 0L;
        if (columns.ContainsKey("sequence") && !long.TryParse(Field("sequence"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out sequence)) return null;
        double? Number(string name, string? legacyName = null)
        {
            var raw = Field(!columns.ContainsKey(name) && legacyName is not null ? legacyName : name);
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? value : null;
        }
        var reading = new AirQualityReading
        {
            ReceivedTimestamp = received,
            DeviceTimestamp = TryTimestamp(Field("device_timestamp"), out var device) ? device : null,
            Sequence = sequence,
            Co2 = Number("co2"), Pm1 = Number("pm1"), Pm2_5 = Number("pm2_5"), Pm4 = Number("pm4"), Pm10 = Number("pm10"),
            Voc = Number("voc"), Nox = Number("nox"),
            Temperature = Number("temperature_internal", "temperature"), Humidity = Number("humidity_internal", "humidity"),
            OutdoorTemperature = Number("temperature_outside"), OutdoorHumidity = Number("humidity_outside"),
            SensorStatus = status, ConnectionStatus = connection
        };
        return HasSensorValues(reading) ? reading : null;
    }

    private static bool TryTimestamp(string text, out DateTimeOffset timestamp)
    {
        timestamp = default;
        var match = TimestampPattern().Match(text);
        if (!match.Success) return false;
        if (match.Groups["zone"].Success)
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out timestamp);
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var local)) return false;
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // Legacy timestamps without an offset are Zurich wall time. Never invent an instant in the
        // skipped spring hour or choose arbitrarily between the two repeated autumn hours.
        if (Zurich.IsInvalidTime(local) || Zurich.IsAmbiguousTime(local)) return false;
        timestamp = new DateTimeOffset(local, Zurich.GetUtcOffset(local));
        return true;
    }

    private static string[]? ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var closedQuote = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
                else { quoted = false; closedQuote = true; }
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
                closedQuote = false;
            }
            else if (c == '"' && field.Length == 0 && !closedQuote) quoted = true;
            else if (c == '"' || closedQuote) return null;
            else field.Append(c);
        }
        if (quoted) return null;
        fields.Add(field.ToString());
        return fields.ToArray();
    }

    private static TimeZoneInfo FindZurichTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); }
    }

    // A sequence counter restarts in a new session. Compare the actual measurement identity, including
    // its instant and all eleven raw values, so copied files collapse without losing later sessions.
    private readonly record struct ReadingIdentity(long ReceivedMilliseconds, DateTimeOffset? Device,
        double? Co2, double? Pm1, double? Pm2_5, double? Pm4, double? Pm10, double? Voc, double? Nox,
        double? Temperature, double? Humidity, double? OutdoorTemperature, double? OutdoorHumidity,
        string SensorStatus, AirQConnectionState ConnectionStatus)
    {
        public ReadingIdentity(AirQualityReading row) : this(row.ReceivedTimestamp.ToUnixTimeMilliseconds(), row.DeviceTimestamp,
            CsvPrecision(row.Co2), CsvPrecision(row.Pm1), CsvPrecision(row.Pm2_5), CsvPrecision(row.Pm4), CsvPrecision(row.Pm10),
            CsvPrecision(row.Voc), CsvPrecision(row.Nox), CsvPrecision(row.Temperature), CsvPrecision(row.Humidity),
            CsvPrecision(row.OutdoorTemperature), CsvPrecision(row.OutdoorHumidity), row.SensorStatus.Trim(), row.ConnectionStatus) { }

        private static double? CsvPrecision(double? value) => value is { } number && double.IsFinite(number)
            ? double.Parse(number.ToString("0.###", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"^airq_(?:\d{4}-\d{2}-\d{2}(?:_dual-temperature(?:_[2-9]\d*|_1\d+)?)?|session_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(?:_[2-9]\d*|_1\d+)?)\.csv$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoggerFileName();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?: ?(?<zone>Z|[+-]\d{2}:\d{2}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampPattern();
}
