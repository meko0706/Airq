using System.Globalization;
using System.Text;
using AirQLive.Core.Models;

namespace AirQLive.Core.Services;

public enum CsvFileMode { Daily, Session }

public sealed class CsvLogger : IAsyncDisposable
{
    private const string Header = "received_timestamp,device_timestamp,sequence,co2,pm1,pm2_5,pm4,pm10,voc,nox,temperature_internal,humidity_internal,temperature_outside,humidity_outside,sensor_status,connection_status";
    private static readonly byte[] HeaderBytes = Encoding.UTF8.GetBytes(Header);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private StreamWriter? _writer;
    private string? _directory;
    private CsvFileMode _mode;
    private DateOnly _openDate;
    private bool _disposed;

    public CsvLogger(TimeProvider? timeProvider = null) => _timeProvider = timeProvider ?? TimeProvider.System;

    public bool IsActive => _writer is not null;
    public string? CurrentPath { get; private set; }

    public async Task StartAsync(string directory, CsvFileMode mode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var fullDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (_writer is not null && mode == CsvFileMode.Daily && _mode == mode &&
                string.Equals(_directory, fullDirectory, pathComparison)) return;

            // Prepare the replacement first so an invalid new folder does not stop
            // a recording that is already working.
            Directory.CreateDirectory(fullDirectory);
            var opened = await OpenWriterAsync(fullDirectory, mode, _timeProvider.GetLocalNow()).ConfigureAwait(false);
            try { await CloseWriterAsync().ConfigureAwait(false); }
            catch
            {
                await DisposeAfterFailureAsync(opened.Writer).ConfigureAwait(false);
                throw;
            }
            _writer = opened.Writer;
            CurrentPath = opened.Path;
            _openDate = opened.Date;
            _directory = fullDirectory;
            _mode = mode;
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { await CloseWriterAsync().ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    /// <returns>True only when the measurement has been written and flushed; false when recording is inactive.</returns>
    public async Task<bool> WriteAsync(AirQualityReading reading, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reading);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_writer is null || _directory is null) return false;
            try
            {
                var date = DateOnly.FromDateTime(reading.ReceivedTimestamp.LocalDateTime);
                if (_mode == CsvFileMode.Daily && date != _openDate)
                {
                    var opened = await OpenWriterAsync(_directory, _mode, reading.ReceivedTimestamp).ConfigureAwait(false);
                    try { await CloseWriterAsync().ConfigureAwait(false); }
                    catch
                    {
                        await DisposeAfterFailureAsync(opened.Writer).ConfigureAwait(false);
                        throw;
                    }
                    _writer = opened.Writer;
                    CurrentPath = opened.Path;
                    _openDate = opened.Date;
                }

                static string N(double? value) => value is { } number && double.IsFinite(number)
                    ? number.ToString("0.###", CultureInfo.InvariantCulture)
                    : string.Empty;
                static string Q(string value) => $"\"{value.Replace("\"", "\"\"")}\"";

                var fields = new[]
                {
                    reading.ReceivedTimestamp.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture),
                    reading.DeviceTimestamp?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                    reading.Sequence.ToString(CultureInfo.InvariantCulture),
                    N(reading.Co2), N(reading.Pm1), N(reading.Pm2_5), N(reading.Pm4), N(reading.Pm10),
                    N(reading.Voc), N(reading.Nox), N(reading.Temperature), N(reading.Humidity),
                    N(reading.OutdoorTemperature), N(reading.OutdoorHumidity),
                    reading.SensorStatus, reading.ConnectionStatus.ToString()
                };
                // Cancellation is observed before starting a record. Cancelling
                // halfway through a buffered line could leave a truncated CSV row.
                await _writer.WriteLineAsync(string.Join(',', fields.Select(Q))).ConfigureAwait(false);
                await _writer.FlushAsync().ConfigureAwait(false);
                return true;
            }
            catch
            {
                var failedWriter = _writer;
                _writer = null;
                if (failedWriter is not null) await DisposeAfterFailureAsync(failedWriter).ConfigureAwait(false);
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    private static async Task<(StreamWriter Writer, string Path, DateOnly Date)> OpenWriterAsync(
        string directory, CsvFileMode mode, DateTimeOffset timestamp)
    {
        var localTime = timestamp.LocalDateTime;
        var date = DateOnly.FromDateTime(localTime);
        var stem = mode == CsvFileMode.Daily
            ? "airq_" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "airq_session_" + localTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);

        for (var part = 0; ; part++)
        {
            // Keep recognizing the historical schema-migration filename, but
            // validate it just as strictly as the primary daily file.
            var suffix = part == 0 ? string.Empty : mode == CsvFileMode.Session
                ? "_" + (part + 1).ToString(CultureInfo.InvariantCulture)
                : "_dual-temperature" + (part == 1 ? string.Empty : "_" + part.ToString(CultureInfo.InvariantCulture));
            var path = Path.Combine(directory, stem + suffix + ".csv");
            FileStream stream;
            try
            {
                stream = new FileStream(path, mode == CsvFileMode.Session ? FileMode.CreateNew : FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.Read, 4096, useAsync: true);
            }
            catch (IOException) when (mode == CsvFileMode.Session && File.Exists(path)) { continue; }

            StreamWriter? writer = null;
            try
            {
                if (stream.Length > 0 && !await CanAppendAsync(stream).ConfigureAwait(false))
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                    continue;
                }
                var empty = stream.Length == 0;
                stream.Seek(0, SeekOrigin.End);
                writer = new StreamWriter(stream, new UTF8Encoding(true));
                if (empty)
                {
                    await writer.WriteLineAsync(Header).ConfigureAwait(false);
                    await writer.FlushAsync().ConfigureAwait(false);
                }
                return (writer, path, date);
            }
            catch
            {
                if (writer is not null) await DisposeAfterFailureAsync(writer).ConfigureAwait(false);
                await stream.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    private static async Task<bool> CanAppendAsync(FileStream stream)
    {
        // Inspect the file through the same handle that excludes other writers.
        // Limit the header read even when an interrupted file has no line break.
        var prefix = new byte[(int)Math.Min(stream.Length, HeaderBytes.Length + 5L)];
        await stream.ReadExactlyAsync(prefix).ConfigureAwait(false);
        var offset = prefix.Length >= 3 && prefix[0] == 0xEF && prefix[1] == 0xBB && prefix[2] == 0xBF ? 3 : 0;
        var end = offset + HeaderBytes.Length;
        if (prefix.Length <= end || !prefix.AsSpan(offset, HeaderBytes.Length).SequenceEqual(HeaderBytes)) return false;
        if (prefix[end] != (byte)'\n' &&
            !(prefix[end] == (byte)'\r' && prefix.Length > end + 1 && prefix[end + 1] == (byte)'\n')) return false;

        // Never join a new measurement onto an incomplete last record. Preserve
        // that file unchanged and continue in the next compatible daily file.
        stream.Seek(-1, SeekOrigin.End);
        var lastByte = new byte[1];
        await stream.ReadExactlyAsync(lastByte).ConfigureAwait(false);
        return lastByte[0] == (byte)'\n';
    }

    private async Task CloseWriterAsync()
    {
        var writer = _writer;
        _writer = null;
        if (writer is not null) await writer.DisposeAsync().ConfigureAwait(false);
    }

    private static async Task DisposeAfterFailureAsync(StreamWriter writer)
    {
        // Preserve the original write/open error while still releasing the file.
        try { await writer.DisposeAsync().ConfigureAwait(false); }
        catch { }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            await CloseWriterAsync().ConfigureAwait(false);
        }
        finally { _gate.Release(); }
        // Do not dispose the semaphore: already queued writes must still be able
        // to acquire it and report that recording is inactive during shutdown.
    }
}
