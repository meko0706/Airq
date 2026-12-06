using System.Globalization;
using System.Text;
using AirQLive.Core.Models;
using AirQLive.Core.Services;

internal static class CsvLoggerTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AirQLive-CsvTests-" + Guid.NewGuid().ToString("N"));
        var timestamp = new DateTimeOffset(2026, 9, 25, 12, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(timestamp);
        AirQualityReading Reading(long sequence = 1, DateTimeOffset? time = null) => new()
        {
            ReceivedTimestamp = time ?? timestamp, Sequence = sequence, Co2 = 724,
            Temperature = 21.125, ConnectionStatus = AirQConnectionState.Connected
        };
        try
        {
            var sessions = Path.Combine(directory, "sessions");
            await using (var logger = new CsvLogger(clock))
            {
                check(!await logger.WriteAsync(Reading()), "CSV: inaktive Aufzeichnung bestätigt keinen gespeicherten Messwert");
                await logger.StartAsync(sessions, CsvFileMode.Session);
                var first = logger.CurrentPath!;
                await logger.WriteAsync(Reading());
                await logger.StartAsync(sessions, CsvFileMode.Session);
                var second = logger.CurrentPath!;
                await logger.WriteAsync(Reading(2));
                await logger.StopAsync();
                check(first != second && File.ReadAllLines(first).Length == 2 && File.ReadAllLines(second).Length == 2,
                    "CSV: zwei Sessions in derselben Sekunde bleiben getrennt");
            }

            string header;
            string dailyName;
            var interrupted = Path.Combine(directory, "interrupted");
            await using (var logger = new CsvLogger(clock))
            {
                await logger.StartAsync(interrupted, CsvFileMode.Daily);
                var original = logger.CurrentPath!;
                dailyName = Path.GetFileName(original);
                await logger.WriteAsync(Reading());
                await logger.StopAsync();
                header = File.ReadLines(original).First();
                await File.AppendAllTextAsync(original, "\"unterbrochener Messwert");
                var before = await File.ReadAllBytesAsync(original);
                await logger.StartAsync(interrupted, CsvFileMode.Daily);
                var recovery = logger.CurrentPath!;
                await logger.WriteAsync(Reading(2));
                await logger.StopAsync();
                check(original != recovery && before.SequenceEqual(await File.ReadAllBytesAsync(original)) &&
                    File.ReadAllLines(recovery).Length == 2,
                    "CSV: abgebrochene letzte Zeile bleibt unverändert und neue Werte erhalten eine eigene Datei");
                await logger.StartAsync(interrupted, CsvFileMode.Daily);
                check(logger.CurrentPath == recovery, "CSV: kompatible Fortsetzungsdatei wird beim Neustart wiederverwendet");
                await logger.WriteAsync(Reading(3));
                await logger.StopAsync();
                check(File.ReadAllLines(recovery).Length == 3, "CSV: Fortsetzung dupliziert den Dateikopf nicht");
            }

            var incompatible = Path.Combine(directory, "incompatible");
            Directory.CreateDirectory(incompatible);
            var oldSchema = Path.Combine(incompatible, dailyName);
            var oldFallback = Path.Combine(incompatible, Path.GetFileNameWithoutExtension(dailyName) + "_dual-temperature.csv");
            await File.WriteAllTextAsync(oldSchema, "old,header\n1,2\n");
            await File.WriteAllTextAsync(oldFallback, "also,wrong\n3,4\n");
            await using (var logger = new CsvLogger(clock))
            {
                await logger.StartAsync(incompatible, CsvFileMode.Daily);
                var chosen = logger.CurrentPath!;
                await logger.WriteAsync(Reading());
                await logger.StopAsync();
                check(chosen != oldSchema && chosen != oldFallback && File.ReadAllLines(chosen).Length == 2 &&
                    await File.ReadAllTextAsync(oldSchema) == "old,header\n1,2\n" &&
                    await File.ReadAllTextAsync(oldFallback) == "also,wrong\n3,4\n",
                    "CSV: auch ein falscher Kopf in der bisherigen Ausweichdatei wird sicher übersprungen");
            }

            var unicode = Path.Combine(directory, "unicode");
            Directory.CreateDirectory(unicode);
            var utf16 = Path.Combine(unicode, dailyName);
            await File.WriteAllTextAsync(utf16, header + "\r\n", Encoding.Unicode);
            var utf16Bytes = await File.ReadAllBytesAsync(utf16);
            await using (var logger = new CsvLogger(clock))
            {
                await logger.StartAsync(unicode, CsvFileMode.Daily);
                check(logger.CurrentPath != utf16 && utf16Bytes.SequenceEqual(await File.ReadAllBytesAsync(utf16)),
                    "CSV: UTF-16-Dateien werden nicht mit UTF-8-Daten vermischt");
            }

            var noBom = Path.Combine(directory, "no-bom");
            Directory.CreateDirectory(noBom);
            var plainCsv = Path.Combine(noBom, dailyName);
            await File.WriteAllTextAsync(plainCsv, header + "\n", new UTF8Encoding(false));
            await using (var logger = new CsvLogger(clock))
            {
                await logger.StartAsync(noBom, CsvFileMode.Daily);
                await logger.WriteAsync(Reading());
                await logger.StopAsync();
                check(logger.CurrentPath == plainCsv && File.ReadAllLines(plainCsv).Length == 2 &&
                    (await File.ReadAllBytesAsync(plainCsv))[0] == (byte)'r',
                    "CSV: kompatible UTF-8-Dateien ohne BOM werden korrekt angehängt");
            }

            var reliable = Path.Combine(directory, "reliable");
            await using (var logger = new CsvLogger(clock))
            {
                await logger.StartAsync(reliable, CsvFileMode.Daily);
                var workingPath = logger.CurrentPath!;
                var invalidFolder = Path.Combine(directory, "file-instead-of-folder");
                await File.WriteAllTextAsync(invalidFolder, "not a directory");
                var failed = false;
                try { await logger.StartAsync(invalidFolder, CsvFileMode.Session); }
                catch (IOException) { failed = true; }
                check(failed && logger.IsActive && logger.CurrentPath == workingPath && await logger.WriteAsync(Reading()),
                    "CSV: ein ungültiger neuer Ordner unterbricht die bisherige Aufzeichnung nicht");

                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();
                var wasCancelled = false;
                try { await logger.WriteAsync(Reading(2), cancelled.Token); }
                catch (OperationCanceledException) { wasCancelled = true; }
                check(wasCancelled && logger.IsActive && CountSharedLines(workingPath) == 2,
                    "CSV: ein vorab abgebrochener Schreibauftrag hinterlässt keine halbe Zeile");

                var nextDay = timestamp.AddDays(1);
                var nextPath = Path.Combine(reliable, "airq_" + nextDay.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");
                using (var locked = new FileStream(nextPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    failed = false;
                    try { await logger.WriteAsync(Reading(3, nextDay)); }
                    catch (IOException) { failed = true; }
                    check(failed && !logger.IsActive && !await logger.WriteAsync(Reading(4)),
                        "CSV: ein Schreibfehler beim Tageswechsel deaktiviert die Aufzeichnung ohne falsche Speicherbestätigung");
                }
                using (new FileStream(workingPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    check(true, "CSV: nach einem Schreibfehler wird die bisherige Datei freigegeben");
                await logger.StartAsync(reliable, CsvFileMode.Daily);
                check(await logger.WriteAsync(Reading(5, nextDay)) && logger.CurrentPath == nextPath,
                    "CSV: nach Beheben des Fehlers kann die Aufzeichnung wieder starten und den Tag wechseln");
            }

            var offsetDirectory = Path.Combine(directory, "offset");
            await using (var logger = new CsvLogger(clock))
            {
                await logger.StartAsync(offsetDirectory, CsvFileMode.Daily);
                var offsetTimestamp = timestamp.ToOffset(TimeSpan.FromHours(14));
                await logger.WriteAsync(Reading(time: offsetTimestamp));
                check(Path.GetFileName(logger.CurrentPath) == dailyName,
                    "CSV: Dateiname und Tageswechsel verwenden denselben lokalen Kalendertag");
                var writes = Enumerable.Range(1, 20).Select(i => logger.WriteAsync(Reading(i))).ToArray();
                await logger.DisposeAsync();
                await Task.WhenAll(writes);
                await logger.DisposeAsync();
                check(!logger.IsActive && !await logger.WriteAsync(Reading()),
                    "CSV: ausstehende Schreibaufträge und wiederholtes Beenden schließen sicher ab");
            }
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static int CountSharedLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var count = 0;
        while (reader.ReadLine() is not null) count++;
        return count;
    }

    private sealed class FixedTimeProvider(DateTimeOffset timestamp) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => timestamp.ToUniversalTime();
    }
}
