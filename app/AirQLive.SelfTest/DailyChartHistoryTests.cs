using System.Globalization;
using System.Text;
using AirQLive.Core.Models;
using AirQLive.Core.Services;

internal static class DailyChartHistoryTests
{
    private const string Header = "received_timestamp,device_timestamp,sequence,co2,pm1,pm2_5,pm4,pm10,voc,nox,temperature_internal,humidity_internal,temperature_outside,humidity_outside,sensor_status,connection_status";

    public static async Task RunAsync(Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AirQLive-DailyChartHistoryTests-" + Guid.NewGuid().ToString("N"));
        var now = At("2026-10-09T12:00:00+02:00");
        try
        {
            var missing = Path.Combine(directory, "missing");
            check((await DailyChartHistory.LoadAsync(missing, now)).Count == 0 && !Directory.Exists(missing),
                "Tagesverlauf: fehlender Datenordner ergibt leere Historie ohne Ordner anzulegen");
            await CheckSessionsAsync(Path.Combine(directory, "sessions"), now, check);
            await CheckFilteringAsync(Path.Combine(directory, "filtering"), now, check);
            await CheckMalformedAsync(Path.Combine(directory, "malformed"), now, check);
            await CheckTimeZonesAsync(Path.Combine(directory, "time-zones"), check);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var cancellationObserved = false;
            try { await DailyChartHistory.LoadAsync(missing, now, cancelled.Token); }
            catch (OperationCanceledException) { cancellationObserved = true; }
            check(cancellationObserved, "Tagesverlauf: vorab abgebrochenes Laden beobachtet Abbruch auch bei fehlendem Ordner");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task CheckSessionsAsync(string directory, DateTimeOffset now, Action<bool, string> check)
    {
        var first = Reading(now.AddHours(-4), 1);
        var restarted = Reading(now.AddHours(-3), 1);
        var precise = Reading(now.AddMinutes(-10).AddTicks(1234567), 2, 21.12555);
        await using (var logger = new CsvLogger(new FixedTimeProvider(now)))
        {
            await logger.StartAsync(directory, CsvFileMode.Daily);
            await logger.WriteAsync(first);
            await logger.StopAsync();
            await logger.StartAsync(directory, CsvFileMode.Session);
            await logger.WriteAsync(restarted);
            await logger.WriteAsync(first);
            await logger.WriteAsync(precise);
            var activeRows = await DailyChartHistory.LoadAsync(directory, now);
            check(activeRows.Count == 3, "Tagesverlauf: Tages- und Sitzungsdatei werden bei aktivem CSV-Schreiber gelesen und Duplikate entfernt");
            check(activeRows.Count(row => row.Sequence == 1) == 2,
                "Tagesverlauf: gleicher Sequenzzähler nach Neustart erhält beide Messungen");
            var sensorRow = activeRows.Single(row => row.Sequence == 2);
            check(sensorRow.Co2 == 723.125 && sensorRow.Pm1 == 1.1 && sensorRow.Pm2_5 == 2.2 && sensorRow.Pm4 == 3.3 &&
                sensorRow.Pm10 == 4.4 && sensorRow.Voc == 83.125 && sensorRow.Nox == 1 && sensorRow.Temperature == 21.126 &&
                sensorRow.Humidity == 43.5 && sensorRow.OutdoorTemperature == -2.25 && sensorRow.OutdoorHumidity == 67.8 &&
                sensorRow.SensorStatus == "normal, \"Messung\"" && sensorRow.DeviceTimestamp == precise.DeviceTimestamp &&
                sensorRow.ConnectionStatus == AirQConnectionState.Connected,
                "Tagesverlauf: alle elf Sensorfelder, Gerätezeit, Status und CSV-Anführungszeichen bleiben korrekt zugeordnet");
            var merged = DailyChartHistory.Merge(activeRows.Concat(new[] { precise }), now);
            check(merged.Count == 3 && ReferenceEquals(merged[^1], precise),
                "Tagesverlauf: CSV-Präzision fff/0.### und genaue Live-Messung verschmelzen ohne doppelten Punkt");
        }

        await WriteRowsAsync(directory, "airq_2026-10-09_dual-temperature.csv", Row(now.AddHours(-2), 3));
        await WriteRowsAsync(directory, "airq_2026-10-09_dual-temperature_2.csv", Row(now.AddHours(-1), 4));
        await WriteRowsAsync(directory, "airq_session_2026-10-08_23-55-00_2.csv", Row(now.AddHours(-5), 1));
        var before = Directory.GetFiles(directory).ToDictionary(path => path, File.ReadAllBytes);
        var reloaded = await DailyChartHistory.LoadAsync(directory, now);
        var secondLoad = await DailyChartHistory.LoadAsync(directory, now);
        check(reloaded.Count == 6 && secondLoad.Count == 6 &&
            reloaded.Zip(reloaded.Skip(1)).All(pair => pair.First.ReceivedTimestamp <= pair.Second.ReceivedTimestamp),
            "Tagesverlauf: Neustart lädt tägliche, nummerierte Fortsetzungs- und über Mitternacht laufende Sitzungsdateien chronologisch");
        check(before.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))),
            "Tagesverlauf: wiederholtes Laden verändert keine CSV-Rohdatei");
    }

    private static async Task CheckFilteringAsync(string directory, DateTimeOffset now, Action<bool, string> check)
    {
        var midnight = DailyChartHistory.GetDayStart(now);
        await WriteRowsAsync(directory, "airq_2026-10-09.csv",
            Row(midnight.AddTicks(-1), 1), Row(midnight, 2), Row(now, 3), Row(now.AddSeconds(1), 4),
            Row(now.AddDays(1), 5), Row(now.AddHours(-1), 6, connection: "dEmO"),
            Row(now.AddHours(-1), 7, status: "DeMo"), Row(now.AddHours(-1), 8, connection: "Lost"),
            Row(now.AddHours(-1), 9, connection: "unknown"));
        await WriteRowsAsync(directory, "airq_2026-10-09_export.csv", Row(now.AddHours(-1), 10));
        await WriteRowsAsync(directory, "airq_notes.csv", Row(now.AddHours(-1), 11));
        await WriteRowsAsync(directory, "other_2026-10-09.csv", Row(now.AddHours(-1), 12));
        var rows = await DailyChartHistory.LoadAsync(directory, now);
        check(rows.Count == 4 && rows.Select(row => row.Sequence).Order().SequenceEqual(new long[] { 2, 3, 8, 9 }),
            "Tagesverlauf: nur heutige echte Messungen von 00:00 bis jetzt und ausschließlich Logger-Dateinamen werden geladen");
        check(rows.Single(row => row.Sequence == 8).ConnectionStatus == AirQConnectionState.Lost &&
            rows.Single(row => row.Sequence == 9).ConnectionStatus == AirQConnectionState.Error,
            "Tagesverlauf: Verbindungszustände bleiben erhalten und unbekannter Status wird nicht als verbunden ausgegeben");
        var live = new[]
        {
            Reading(midnight.AddTicks(-1), 20), Reading(now.AddTicks(1), 21),
            new AirQualityReading { ReceivedTimestamp = now, ConnectionStatus = AirQConnectionState.Demo },
            new AirQualityReading { ReceivedTimestamp = now, SensorStatus = " DEMO ", Co2 = 999 },
            new AirQualityReading { ReceivedTimestamp = now, ConnectionStatus = AirQConnectionState.Connected, Co2 = double.NaN },
            Reading(now.AddMinutes(-1), 22)
        };
        var merged = DailyChartHistory.Merge(live, now);
        check(merged.Count == 1 && merged[0].Sequence == 22,
            "Tagesverlauf: Live-Merge verwendet dieselben Tages-, Zukunfts- und Demo-Grenzen");
        var sameInstant = DailyChartHistory.Merge(new[] { Reading(now, 1, 21), Reading(now, 1, 22) }, now);
        check(sameInstant.Count == 2, "Tagesverlauf: verschiedene Sensorwerte am selben Zeitpunkt werden nicht willkürlich zusammengelegt");
        var renumbered = DailyChartHistory.Merge(new[] { Reading(now, 1), Reading(now, 99) }, now);
        check(renumbered.Count == 1, "Tagesverlauf: identische Messungen in Kopien mit anderer Sequenznummer werden dedupliziert");
    }

    private static async Task CheckMalformedAsync(string directory, DateTimeOffset now, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "airq_2026-10-09.csv");
        var nullable = Fields(now.AddMinutes(-6), 1);
        nullable[3] = "";
        nullable[4] = "kaputt";
        nullable[5] = "NaN";
        nullable[6] = "Infinity";
        nullable[7] = "-Infinity";
        nullable[8] = "1e999";
        nullable[9] = "null";
        nullable[10] = "";
        nullable[11] = "n/a";
        nullable[12] = "-2.25";
        nullable[13] = "0";
        var invalidTime = Fields(now, 2);
        invalidTime[0] = "12:00";
        var invalidSequence = Fields(now, 3);
        invalidSequence[2] = "kaputt";
        var emptyMeasurement = Fields(now, 8);
        for (var i = 3; i <= 13; i++) emptyMeasurement[i] = "";
        emptyMeasurement[3] = "NaN";
        emptyMeasurement[4] = "kaputt";
        var invalidQuote = Row(now.AddMinutes(-4), 4).Replace("\"normal\"", "\"normal\"x", StringComparison.Ordinal);
        var content = Header + "\n" + Csv(nullable) + "\n" + Csv(invalidTime) + "\n" + Csv(invalidSequence) + "\n" +
            Csv(emptyMeasurement) + "\n" +
            invalidQuote + "\n\"offenes Feld\n" + Row(now.AddMinutes(-3), 5) + ",extra\n" +
            Row(now.AddMinutes(-2), 6) + "\n" + Row(now.AddMinutes(-1), 7);
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(true));
        var rows = await DailyChartHistory.LoadAsync(directory, now);
        check(rows.Count == 2 && rows.Any(row => row.Sequence == 6) && rows.All(row => row.Sequence != 7),
            "Tagesverlauf: ungültige Zeit/Sequenz, beschädigte CSV-Felder und Zeilen ohne abschließenden Umbruch werden übersprungen");
        check(rows.All(row => row.Sequence != 8), "Tagesverlauf: Zeilen ohne einen einzigen gültigen Sensorwert zählen nicht als Messpunkte");
        var sparse = rows.Single(row => row.Sequence == 1);
        check(sparse.Co2 is null && sparse.Pm1 is null && sparse.Pm2_5 is null && sparse.Pm4 is null && sparse.Pm10 is null &&
            sparse.Voc is null && sparse.Nox is null && sparse.Temperature is null && sparse.Humidity is null &&
            sparse.OutdoorTemperature == -2.25 && sparse.OutdoorHumidity == 0,
            "Tagesverlauf: leere, ungültige und nicht endliche Werte bleiben fehlend; echte Null und negative Temperatur bleiben erhalten");

        await File.WriteAllTextAsync(Path.Combine(directory, "airq_2026-10-09_dual-temperature.csv"),
            "received_timestamp,sequence,temperature,humidity,sensor_status,connection_status\r\n" +
            "2026-10-09 08:00:00,10,22.5,44.5,normal,Connected\r\n");
        await File.WriteAllTextAsync(Path.Combine(directory, "airq_2026-10-09_dual-temperature_2.csv"),
            "received_timestamp,co2,co2,connection_status\n2026-10-09 08:00:00,123,456,Connected\n");
        rows = await DailyChartHistory.LoadAsync(directory, now);
        var legacy = rows.Single(row => row.Sequence == 10);
        check(rows.Count == 3 && legacy.Temperature == 22.5 && legacy.Humidity == 44.5 && legacy.Co2 is null &&
            legacy.OutdoorTemperature is null && legacy.OutdoorHumidity is null && legacy.ReceivedTimestamp.Offset == TimeSpan.FromHours(2),
            "Tagesverlauf: alte Innenklima-Spalten und lokale Zürcher Zeit werden erkannt; fehlende Außenwerte und doppelte Kopfspalten werden nicht erfunden");
    }

    private static async Task CheckTimeZonesAsync(string directory, Action<bool, string> check)
    {
        foreach (var (label, now, start, hours) in new[]
        {
            ("Sommer", At("2026-07-15T12:00:00+00:00"), At("2026-07-14T22:00:00+00:00"), 24d),
            ("Winter", At("2026-01-15T12:00:00+00:00"), At("2026-01-14T23:00:00+00:00"), 24d),
            ("Sommerzeitbeginn", At("2026-03-29T12:00:00+00:00"), At("2026-03-28T23:00:00+00:00"), 23d),
            ("Winterzeitbeginn", At("2026-10-25T12:00:00+00:00"), At("2026-10-24T22:00:00+00:00"), 25d)
        })
        {
            var bounds = DailyChartHistory.GetDayBounds(now);
            check(bounds.Start == start && (bounds.End - bounds.Start).TotalHours == hours,
                $"Tagesverlauf: Zürcher Mitternachtsgrenzen stimmen bei {label} ({hours:0} Stunden)");
            var folder = Path.Combine(directory, label);
            await WriteRowsAsync(folder, "airq_session_2026-01-01_00-00-00.csv",
                Row(start.AddSeconds(-1), 1), Row(start.ToOffset(TimeSpan.FromHours(-7)), 2),
                Row(now, 3), Row(now.AddSeconds(1), 4));
            var rows = await DailyChartHistory.LoadAsync(folder, now);
            check(rows.Count == 2 && rows[0].Sequence == 2 && rows[1].Sequence == 3,
                $"Tagesverlauf: {label} filtert tatsächliche Zeitpunkte unabhängig von UTC, Fremdoffset und Dateiname");
        }
        var repeated = Path.Combine(directory, "repeated-hour");
        await WriteRowsAsync(repeated, "airq_2026-10-25.csv", Row(At("2026-10-25T02:30:00+02:00"), 1),
            Row(At("2026-10-25T02:30:00+01:00"), 1));
        var repeatRows = await DailyChartHistory.LoadAsync(repeated, At("2026-10-25T12:00:00+01:00"));
        check(repeatRows.Count == 2 && repeatRows[1].ReceivedTimestamp - repeatRows[0].ReceivedTimestamp == TimeSpan.FromHours(1),
            "Tagesverlauf: die doppelte Herbststunde mit gleichen Sequenznummern behält beide realen Zeitpunkte");
    }

    private static async Task WriteRowsAsync(string directory, string name, params string[] rows)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, name), Header + "\n" + string.Join('\n', rows) + "\n");
    }

    private static string Row(DateTimeOffset time, long sequence, string status = "normal", string connection = "Connected")
    {
        var fields = Fields(time, sequence);
        fields[14] = status;
        fields[15] = connection;
        return Csv(fields);
    }

    private static string[] Fields(DateTimeOffset time, long sequence) =>
    [
        time.ToString("O", CultureInfo.InvariantCulture), "", sequence.ToString(CultureInfo.InvariantCulture),
        "723.125", "1.1", "2.2", "3.3", "4.4", "83.125", "1", "21.125", "43.5", "-2.25", "67.8", "normal", "Connected"
    ];

    private static string Csv(IEnumerable<string> fields) => string.Join(',', fields.Select(value => "\"" + value.Replace("\"", "\"\"") + "\""));
    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static AirQualityReading Reading(DateTimeOffset time, long sequence, double temperature = 21.125) => new()
    {
        ReceivedTimestamp = time, DeviceTimestamp = time.AddSeconds(-1), Sequence = sequence,
        Co2 = 723.125, Pm1 = 1.1, Pm2_5 = 2.2, Pm4 = 3.3, Pm10 = 4.4, Voc = 83.125, Nox = 1,
        Temperature = temperature, Humidity = 43.5, OutdoorTemperature = -2.25, OutdoorHumidity = 67.8,
        SensorStatus = "normal, \"Messung\"", ConnectionStatus = AirQConnectionState.Connected
    };

    private sealed class FixedTimeProvider(DateTimeOffset timestamp) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => timestamp.ToUniversalTime();
    }
}
