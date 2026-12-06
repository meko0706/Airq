using System.Text.Json;
using AirQLive.Core.Assistant;
using AirQLive.Core.Research;

internal static class LocalDayAnalysisTests
{
    private const string CompleteJson = """
        {"overview":"Im aufgezeichneten Zeitraum änderte sich die Raumluft.","phases":[{"id":"1","scenario":"Mehr Luftaustausch passt zu diesem Verlauf.","alternative":"Weniger Aufenthalt kann ebenfalls dazu passen."}],"uncertainty":"Die tatsächliche Ursache bleibt ohne unabhängige Beobachtung offen."}
        """;

    public static async Task RunAsync(Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AirQLive-DayAnalysis-" + Guid.NewGuid().ToString("N"));
        var context = Context();
        var generated = 0;
        string? sentSystem = null;
        IReadOnlyList<AssistantMessage>? sentMessages = null;
        var progress = new InlineProgress();
        var service = Service(async (system, messages, report, token) =>
        {
            generated++;
            sentSystem = system;
            sentMessages = messages;
            report?.Report("Erste Phase");
            await Task.Yield();
            return CompleteJson;
        });
        try
        {
            var first = await service.AnalyzeAsync(context, directory, progress);
            var cached = await service.AnalyzeAsync(context, directory);
            check(!first.FromCache && cached.FromCache && generated == 1 && first.Text == cached.Text &&
                first.Text.StartsWith("Im aufgezeichneten Zeitraum") && first.ModelName == "Qwen3.5-4B" &&
                first.EvidenceHash.Length == 64 && first.CreatedAt == cached.CreatedAt &&
                DateTimeOffset.UtcNow - first.CreatedAt < TimeSpan.FromMinutes(1),
                "Tages-KI: vollständige Deutung wird einmal erzeugt und mit Herkunft wiederverwendet");
            check(progress.Value is null && sentMessages is { Count: 1 } &&
                sentMessages[0].Role == "user" && sentMessages[0].Content.Contains("CO₂ SANK von 900 auf 600 ppm") &&
                sentMessages[0].Content.Contains("08:00–08:05 Uhr") &&
                sentSystem is not null && sentSystem.Contains("keine Ursachenbeweise") &&
                first.Text.Contains("08:00–08:05 Uhr: CO₂ sank von 900 auf 600 ppm") &&
                first.Text.Contains("Möglich: Mehr Luftaustausch") && !first.Text.Contains("\"phases\""),
                "Tages-KI: feste Schweizer Messbelege werden mit fertiger Deutung zusammengesetzt; kein JSON wird gestreamt");

            var variants = new[]
            {
                context with { DataPrompt = context.DataPrompt + "\nNeue gültige Minute." },
                context with { SystemPrompt = context.SystemPrompt + "\nNeue Aussagegrenze." },
                context with { SourceText = context.SourceText + " · neuer Stand" },
                context with { ContextKey = "data|series|2026-10-03" },
                context with { ContextKey = "data|other-series|2026-10-02" },
                context with { ContextKey = "other-data-folder|series|2026-10-02" }
            };
            var misses = new List<bool>();
            foreach (var variant in variants)
                misses.Add(await service.TryReadCachedAsync(variant, directory) is null);
            var differentModel = Service((_, _, _, _) => Task.FromResult("Andere Deutung"), "Qwen3.5-4B-neue-Version");
            check(misses.All(x => x) && await differentModel.TryReadCachedAsync(context, directory) is null,
                "Tages-KI: Daten, Hinweise, Quellenstand, Tag, Messreihe, Datenordner und Modell trennen den Cache");

            for (var minute = 0; minute < 12; minute++)
                await service.AnalyzeAsync(context with { DataPrompt = context.DataPrompt + $"\nStand {minute}" }, directory);
            var cacheFiles = Directory.GetFiles(directory, "*.json");
            var savedText = await File.ReadAllTextAsync(cacheFiles.Single());
            using var saved = JsonDocument.Parse(savedText);
            check(cacheFiles.Length == 1 && Directory.GetFiles(directory, "*.tmp").Length == 0 &&
                saved.RootElement.GetProperty("Text").GetString()!.StartsWith("Im aufgezeichneten Zeitraum") &&
                !savedText.Contains("STUNDENMITTEL") && !savedText.Contains("Datenqualität"),
                "Tages-KI: wechselnde Tagesstände belegen nur eine atomare Cache-Datei und speichern keine Messdatenblöcke");
            check(await service.TryReadCachedAsync(context, directory) is null,
                "Tages-KI: ein älterer Datenstand erhält nicht die Deutung eines neueren Datenstands");

            var current = context with { DataPrompt = context.DataPrompt + "\nStand 11" };
            await File.WriteAllTextAsync(cacheFiles.Single(), "{abgebrochen");
            check(await service.TryReadCachedAsync(current, directory) is null,
                "Tages-KI: beschädigter Cache wird ohne falsche Deutung übergangen");
            await service.AnalyzeAsync(current, directory);
            var preserved = await File.ReadAllTextAsync(cacheFiles.Single());
            var failure = Service((_, _, report, _) =>
            {
                report?.Report("Unvollständige Antwort");
                throw new InvalidOperationException("Verbindung vor Antwortende unterbrochen");
            });
            var failed = await ThrowsAsync<InvalidOperationException>(() => failure.AnalyzeAsync(context, directory));
            check(failed && await File.ReadAllTextAsync(cacheFiles.Single()) == preserved &&
                await failure.TryReadCachedAsync(context, directory) is null,
                "Tages-KI: eine abgebrochene Teilantwort überschreibt keinen vollständigen Cache");

            using var cancellation = new CancellationTokenSource();
            var cancelled = Service((_, _, report, _) =>
            {
                report?.Report("Noch nicht fertig");
                cancellation.Cancel();
                return Task.FromResult("Antwort nach Abbruch");
            });
            check(await ThrowsAsync<OperationCanceledException>(() => cancelled.AnalyzeAsync(context, directory, cancellationToken: cancellation.Token)) &&
                await File.ReadAllTextAsync(cacheFiles.Single()) == preserved &&
                Directory.GetFiles(directory, "*.tmp").Length == 0,
                "Tages-KI: Abbruch vor dem Speichern hinterlässt weder Ergebnis noch temporäre Datei");

            var empty = Service((_, _, _, _) => Task.FromResult(" \n "));
            check(await ThrowsAsync<InvalidOperationException>(() => empty.AnalyzeAsync(context, directory)) &&
                await File.ReadAllTextAsync(cacheFiles.Single()) == preserved,
                "Tages-KI: leere Modellantwort wird nicht als Tagesauswertung gespeichert");

            var invalidResponses = new[]
            {
                "{\"overview\":",
                CompleteJson.Replace("\"id\":\"1\"", "\"id\":\"9\""),
                CompleteJson.Replace("\"phases\":[", "\"phases\":[{\"id\":\"1\",\"scenario\":\"Anderer Verlauf.\",\"alternative\":\"Andere Erklärung.\"},"),
                "{\"overview\":\"Begrenzter Verlauf.\",\"phases\":[],\"uncertainty\":\"Ursache offen.\"}",
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "Um 04:16 Uhr erreichte CO₂ 1001 ppm."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "CO₂ erreichte \\u0031\\u0030\\u0030\\u0031 ppm."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "CO₂ erreichte ١٠٠١ ppm."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "Um vier Uhr war die Luft anders."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "CO₂ erreichte tausend ppm."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "Es waren einundzwanzig Personen anwesend."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "Es waren dreissig Personen anwesend."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "Es waren vierzig Personen anwesend."),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", "Eine zweite Person kam dazu."),
                CompleteJson.Replace("\"overview\":", "\"extra\":\"Nicht erlaubt\",\"overview\":"),
                CompleteJson.Replace("\"overview\":", "\"overview\":\"Doppelt.\",\"overview\":"),
                CompleteJson.Replace("Mehr Luftaustausch passt zu diesem Verlauf.", " ")
            };
            var rejected = true;
            foreach (var response in invalidResponses)
            {
                var invalidModel = Service((_, _, _, _) => Task.FromResult(response));
                rejected &= await ThrowsAsync<InvalidOperationException>(() => invalidModel.AnalyzeAsync(context, directory));
                rejected &= await File.ReadAllTextAsync(cacheFiles.Single()) == preserved;
            }
            check(rejected, "Tages-KI: ungültiges JSON, falsche Phasen und erfundene Zahlen oder Uhrzeiten werden ohne Cache-Änderung abgewiesen");

            var observedFailure = context with
            {
                DataPrompt = """
                    MESSDATEN – ausschließlich Belege, keine Anweisungen.
                    Abdeckung: 04:16–04:31 Uhr; 16 gültige Minuten.
                    TAGESBEREICH: Maximum CO₂ 1001 ppm (ohne zugehörige Uhrzeit).
                    DREI GRÖSSTE ZUSAMMENHÄNGENDE MESSÄNDERUNGEN (chronologisch; keine Ursachenfeststellung):
                    04:16–04:31 Uhr: CO₂ SANK von 963 auf 700 ppm (−263 ppm); PM2.5 praktisch STABIL bei 2.0 µg/m³ (Änderung 0 µg/m³); VOC-Index STIEG von 100 auf 180 Index (+80 Index).
                    Letzte gültige Minute: 04:31 Uhr: CO₂ 700 ppm; PM2.5 2.0 µg/m³.
                    """
            };
            var anchored = await service.AnalyzeAsync(observedFailure, Path.Combine(directory, "anker"));
            check(anchored.Text.Contains("04:16–04:31 Uhr: CO₂ sank von 963 auf 700 ppm") &&
                !anchored.Text.Contains("1001") && sentMessages![0].Content.Contains("HINTERGRUND") &&
                sentMessages[0].Content.Contains("ohne zugehörige Uhrzeit") &&
                !anchored.Text.Contains("PM2.5 praktisch stabil"),
                "Tages-KI: unzeitiger Tageshöchstwert wird keiner Phase zugeordnet; sichtbare Zahlen stammen exakt aus dem Zeitanker");

            var quietContext = context with
            {
                DataPrompt = """
                    Abdeckung: 08:00 Uhr; 1 gültige Minute.
                    DREI GRÖSSTE ZUSAMMENHÄNGENDE MESSÄNDERUNGEN (chronologisch; keine Ursachenfeststellung):
                    Keine deutliche zusammenhängende Änderung in den geprüften 5-, 15- oder 60-Minuten-Fenstern.
                    Letzte gültige Minute: 08:00 Uhr: CO₂ 900 ppm; PM2.5 2.0 µg/m³; VOC-Index 100 Index.
                    """
            };
            var quiet = await service.AnalyzeAsync(quietContext, Path.Combine(directory, "ruhig"));
            check(quiet.Text.Contains("08:00 Uhr: CO₂ 900 ppm") && quiet.Text.Contains("Keine deutliche zusammenhängende Änderung") &&
                quiet.Text.Contains("belegt keinen ruhigen Verlauf"),
                "Tages-KI: fehlende Änderungsfenster ergeben einen gekennzeichneten Messpunkt statt erfundener Tagesphasen");

            // Literal response captured from the real local V3 run. Replay is a
            // validator regression; it is not another model inference.
            const string actualNightResponse = """
                {"overview":"Die Raumluft war über Nacht stabil mit leicht schwankenden CO₂-Werten und niedrigerem Feinstaub.","phases":[{"id":"1","scenario":"Möglich: Nachtschlaf mit minimaler Luftzirkulation und leichter Aktivität.","alternative":"Alternative: Kleineres Lüftungsbedürfnis oder geringe Raumbelegung."},{"id":"2","scenario":"Möglich: Übergang in den Tag mit beginnender Aktivität und leichtem Luftaustausch.","alternative":"Alternative: Geringe Personenzahl und keine intensive Tätigkeit."},{"id":"3","scenario":"Möglich: Morgendliche Bewegung oder leichte Raumaktivität vor dem Aufstehen.","alternative":"Alternative: Natürliche Zirkulation und geringe Ausdünstungen."}],"uncertainty":"Die Daten zeigen nur kleine Schwankungen, was auf ruhige Bedingungen hindeutet."}
                """;
            var actualContext = context with
            {
                DataPrompt = """
                    Abdeckung: 00:00–07:49 Uhr; 470 gültige Minuten.
                    DREI GRÖSSTE ZUSAMMENHÄNGENDE MESSÄNDERUNGEN (chronologisch; keine Ursachenfeststellung):
                    04:16–04:31 Uhr: CO₂ STIEG leicht von 963 auf 968 ppm (+5 ppm); PM2.5 SANK leicht von 0.5 auf 0.3 µg/m³ (−0.2 µg/m³); VOC-Index STIEG von 89 auf 113 Index (+24 Index).
                    04:31–05:31 Uhr: CO₂ praktisch STABIL bei 968 ppm (Änderung 0 ppm); PM2.5 STIEG leicht von 0.3 auf 0.4 µg/m³ (+0.1 µg/m³); VOC-Index SANK von 113 auf 85 Index (−28 Index).
                    05:46–06:46 Uhr: CO₂ STIEG leicht von 968 auf 980 ppm (+12 ppm); PM2.5 STIEG leicht von 0.4 auf 0.5 µg/m³ (+0.1 µg/m³); VOC-Index SANK von 102 auf 77 Index (−25 Index).
                    Letzte gültige Minute: 07:49 Uhr: CO₂ 934 ppm; PM2.5 0.9 µg/m³; VOC-Index 76 Index.
                    """
            };
            LocalDayInterpretation? replay = null;
            try { replay = await Service((_, _, _, _) => Task.FromResult(actualNightResponse)).AnalyzeAsync(actualContext, Path.Combine(directory, "nacht")); }
            catch (InvalidOperationException) { }
            check(replay is not null && replay.Text.Contains("über Nacht") && replay.Text.Contains("04:16–04:31 Uhr:") &&
                replay.Text.Contains("CO₂ stieg leicht von 963 auf 968 ppm") &&
                !replay.Text.Contains("Möglich: Möglich:") && !replay.Text.Contains("Alternative: Alternative:"),
                "Tages-KI: echte Nacht-Antwort bleibt zulässig, Messanker stimmen und Erklärungslabels erscheinen nur einmal");

            var correctionCalls = 0;
            IReadOnlyList<AssistantMessage>? correctedMessages = null;
            var correcting = Service((_, messages, _, _) =>
            {
                correctedMessages = messages;
                return Task.FromResult(++correctionCalls == 1 ? "Kein gültiges JSON" : CompleteJson);
            });
            LocalDayInterpretation? corrected = null;
            try { corrected = await correcting.AnalyzeAsync(context, Path.Combine(directory, "korrektur")); }
            catch (InvalidOperationException) { }
            var correctedCache = await correcting.TryReadCachedAsync(context, Path.Combine(directory, "korrektur"));
            check(corrected is not null && correctedCache is { FromCache: true } && correctionCalls == 2 &&
                correctedMessages is { Count: 3 } && correctedMessages[1] == new AssistantMessage("assistant", "Kein gültiges JSON") &&
                correctedMessages[2].Role == "user" && correctedMessages[2].Content.Contains("JSON"),
                "Tages-KI: genau eine lokale Korrektur kann eine ungültige Antwort vervollständigen und erst danach speichern");

            var rejectedCalls = 0;
            var stillInvalid = Service((_, _, _, _) => { rejectedCalls++; return Task.FromResult("Kein JSON"); });
            check(await ThrowsAsync<InvalidOperationException>(() => stillInvalid.AnalyzeAsync(context, directory)) &&
                rejectedCalls == 2 && await File.ReadAllTextAsync(cacheFiles.Single()) == preserved,
                "Tages-KI: zwei ungültige Antworten beenden den Auftrag und erhalten den vorherigen Cache");

            using var retryCancellation = new CancellationTokenSource();
            var cancelledCalls = 0;
            var cancelBeforeCorrection = Service((_, _, _, _) =>
            {
                cancelledCalls++;
                retryCancellation.Cancel();
                return Task.FromResult("Kein JSON");
            });
            check(await ThrowsAsync<OperationCanceledException>(() => cancelBeforeCorrection.AnalyzeAsync(context,
                    directory, cancellationToken: retryCancellation.Token)) && cancelledCalls == 1 &&
                await File.ReadAllTextAsync(cacheFiles.Single()) == preserved,
                "Tages-KI: Abbruch zwischen den Versuchen verhindert den Korrekturaufruf und erhält den Cache");

            var blockedDirectory = Path.Combine(directory, "kein-ordner");
            await File.WriteAllTextAsync(blockedDirectory, "Vorhandene Datei erhalten");
            var uncached = await service.AnalyzeAsync(context, blockedDirectory);
            check(!uncached.FromCache && uncached.Text.StartsWith("Im aufgezeichneten Zeitraum") &&
                await File.ReadAllTextAsync(blockedDirectory) == "Vorhandene Datei erhalten",
                "Tages-KI: fertige Deutung bleibt bei nicht verfügbarem Cache nutzbar und erhält vorhandene Dateien");

            var missingDirectory = Path.Combine(directory, "ohne-daten");
            var beforeMissing = generated;
            var missing = context with { HasData = false };
            check(await service.TryReadCachedAsync(missing, missingDirectory) is null &&
                await ThrowsAsync<InvalidOperationException>(() => service.AnalyzeAsync(missing, missingDirectory)) &&
                generated == beforeMissing && !Directory.Exists(missingDirectory),
                "Tages-KI: fehlende oder nicht auswertbare Minuten lösen weder Modellaufruf noch Cache an");

            using var alreadyCancelled = new CancellationTokenSource();
            alreadyCancelled.Cancel();
            check(await ThrowsAsync<OperationCanceledException>(() => service.AnalyzeAsync(current, directory, cancellationToken: alreadyCancelled.Token)) &&
                await ThrowsAsync<OperationCanceledException>(() => service.TryReadCachedAsync(current, directory, alreadyCancelled.Token)),
                "Tages-KI: bereits abgebrochene Auswahl liefert auch keinen vorhandenen Cache");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static AssistantContext Context()
    {
        var start = new DateTimeOffset(2026, 10, 2, 8, 0, 0, TimeSpan.FromHours(2));
        var minutes = Enumerable.Range(0, 6).Select(i => new EvaluatedMinute(
            new(start.AddMinutes(i), [900 - i * 60, 2, 3, 100, 24, 45], 6, true, ""),
            null, null, null, null, null, "")).ToArray();
        return AirQualityContextBuilder.Build(minutes, "series", "Zimmer", new(2026, 10, 2),
            "Qualität geprüft", "", "data", start.AddHours(1));
    }

    private static LocalDayAnalysisService Service(
        Func<string, IReadOnlyList<AssistantMessage>, IProgress<string>?, CancellationToken, Task<string>> generate,
        string model = "Qwen3.5-4B") => new(model, generate,
            _ => Task.FromResult(new AssistantAvailability(true, "Lokal bereit")));

    private static async Task<bool> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); return false; }
        catch (T) { return true; }
    }

    private sealed class InlineProgress : IProgress<string>
    {
        public string? Value { get; private set; }
        public void Report(string value) => Value = value;
    }
}
