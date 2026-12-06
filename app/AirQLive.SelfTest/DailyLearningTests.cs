using AirQLive.Core.Research;
using System.Text.Json;

internal static class DailyLearningTests
{
    private static List<ResearchSample> Samples(DateTimeOffset start, int minutes, double scale = 1)
    {
        var result = new List<ResearchSample>();
        for (var m = 0; m < minutes; m++)
            for (var sec = 0; sec < 60; sec += 10)
                result.Add(new(start.AddMinutes(m).AddSeconds(sec),
                    [700 + scale * 10 * Math.Sin(m * 0.3), 4 + Math.Sin(m * 0.2), 6 + Math.Cos(m * 0.1),
                     100 + scale * Math.Sin(m * 0.4), 24 + 0.1 * Math.Cos(m * 0.2), 45 + Math.Sin(m * 0.1)], true));
        return result;
    }
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 20, 0, 0, 0, TimeSpan.FromHours(2));
        var d1 = DateOnly.FromDateTime(start.DateTime);
        var first = Samples(start, 300);
        var second = Samples(start.AddDays(1), 300, 2);
        var third = Samples(start.AddDays(2), 100, 3);
        var all = first.Concat(second).Concat(third).ToList();
        var series = new ResearchSeries("room", "Zimmer", start);
        var a = ResearchAnalysis.Analyze(all, d1, asOf: start.AddDays(3), series: series);
        var b = ResearchAnalysis.Analyze(all, d1.AddDays(1), asOf: start.AddDays(3), series: series);
        var c = ResearchAnalysis.Analyze(all, d1.AddDays(2), asOf: start.AddDays(3), series: series);
        check(a.DailyModel is { Bootstrap: true } && a.TrainingMinutes == 120 && a.CalibrationMinutes == 60,
            "Startmodell verwendet getrennte 120 + 60 Minuten und keine späteren Tage");
        var oldForest = new IsolationForest();
        oldForest.Fit(a.Minutes.Where(m => m.Change is not null).Take(120).Select(m => m.Change!).ToArray());
        var oldModel = new DailyResearchModel(ResearchAnalysis.LegacyVersion, d1, series.Id, "legacy-test-model",
            start.AddMinutes(16), start.AddMinutes(195), 120, 60, true, 0.65, oldForest.SampleSize, oldForest.Trees);
        var oldReplay = ResearchAnalysis.Analyze(first, d1, asOf: start.AddDays(1), series: series, frozenModel: oldModel);
        var oldScored = oldReplay.Minutes.First(m => m.Score.HasValue);
        check(oldReplay.ModelVersion == ResearchAnalysis.LegacyVersion && oldScored.ModelInput is { Length: 6 } &&
            Math.Abs(oldScored.Score!.Value - oldForest.Score(oldScored.Change!)) < 1e-12 &&
            ResearchReport.Html(oldReplay).Contains("gespeicherte Tagesmodell betrachtet Änderungen über eine Minute"),
            "Gespeichertes älteres Tagesmodell bleibt mit sechs Merkmalen unverändert lesbar");
        var previousForest = new IsolationForest();
        previousForest.Fit(a.Minutes.Where(m => m.ModelInput is { Length: 18 }).Take(120)
            .Select(m => m.ModelInput!.Take(12).ToArray()).ToArray());
        var previousModel = new DailyResearchModel(ResearchAnalysis.PreviousVersion, d1, series.Id, "previous-test-model",
            start.AddMinutes(20), start.AddMinutes(199), 120, 60, true, 0.65,
            previousForest.SampleSize, previousForest.Trees);
        var previousReplay = ResearchAnalysis.Analyze(first, d1, asOf: start.AddDays(1), series: series, frozenModel: previousModel);
        var previousScored = previousReplay.Minutes.First(m => m.Score.HasValue);
        check(previousReplay.ModelVersion == ResearchAnalysis.PreviousVersion && previousScored.ModelInput is { Length: 12 } &&
            Math.Abs(previousScored.Score!.Value - previousForest.Score(previousScored.ModelInput!)) < 1e-12,
            "Gespeichertes vorheriges Tagesmodell bleibt mit zwölf Merkmalen unverändert lesbar");
        var trendOnlyModel = new DailyResearchModel(ResearchAnalysis.TrendVersion, d1, series.Id, "trend-test-model",
            start.AddMinutes(30), start.AddMinutes(209), 120, 60, true, 0.65,
            a.Forest!.SampleSize, a.Forest.Trees);
        var trendOnlyReplay = ResearchAnalysis.Analyze(first, d1, asOf: start.AddDays(1), series: series, frozenModel: trendOnlyModel);
        var trendOnlyScored = trendOnlyReplay.Minutes.First(m => m.Score.HasValue);
        check(trendOnlyReplay.ModelVersion == ResearchAnalysis.TrendVersion && trendOnlyScored.ModelInput is { Length: 18 } &&
            Math.Abs(trendOnlyScored.Score!.Value - a.Forest.Score(trendOnlyScored.ModelInput!)) < 1e-12 &&
            trendOnlyScored.Minute.Time == start.AddMinutes(210),
            "Gespeichertes Verlaufsmodell behält seine 18 Merkmale, bisherigen Scores und Testbeginn");
        var equalityModel = trendOnlyModel with { Threshold = trendOnlyScored.Score!.Value };
        var equalityReplay = ResearchAnalysis.Analyze(first, d1, asOf: start.AddDays(1), series: series, frozenModel: equalityModel);
        check(equalityReplay.Minutes.Single(m => m.Minute.Time == trendOnlyScored.Minute.Time).Ml == false,
            "Gespeichertes Verlaufsmodell behält die frühere strikte Entscheidung an seiner Schwelle");
        var calibration = a.Minutes.Where(m => m.ModelInput is not null &&
            m.Minute.Time >= a.DailyModel!.CalibrationStart && m.Minute.Time <= a.BaselineEnd).ToArray();
        var bootstrapTrends = calibration.Select(m => a.Forest.Score(m.ModelInput!)).ToArray();
        var bootstrapStates = calibration.Select(m => a.DailyModel!.RoomModel!.Distance(m.Minute.Values.Select(value => value!.Value).ToArray())).ToArray();
        check(calibration.Length == 60 && bootstrapTrends.SequenceEqual(a.DailyModel!.TrendCalibration!) &&
            bootstrapStates.SequenceEqual(a.DailyModel.RoomCalibration!) &&
            Math.Abs(a.Threshold!.Value - ResearchAnalysis.CalibrateCombinedThreshold(bootstrapTrends, bootstrapStates)) < 1e-12,
            "Beide Modelle kalibrieren ihre gemeinsame Schwelle ausschliesslich auf getrennten Prüfminuten");
        check(a.DailyModel!.RoomModel!.References.All(reference => reference.Time <= a.DailyModel.TrainingEnd) &&
            a.DailyModel.CalibrationStart > a.DailyModel.TrainingEnd!.Value.AddMinutes(15),
            "Raumgedächtnis enthält keine Prüfminuten und überlappende Messfenster bleiben getrennt");
        var quietScores = Enumerable.Range(0, 50).Select(i => 0.40 + i * 0.002).ToArray();
        var eventScores = Enumerable.Repeat(0.95, 10).ToArray();
        check(ResearchAnalysis.CalibrateThreshold(quietScores.Concat(eventScores).ToArray()) < 0.60,
            "Ein längerer Ausreisserblock in kurzer Kalibrierung hebt die robuste Schwelle nicht auf Ereignisniveau");
        check(b.DailyModel is { Bootstrap: false } && b.TrainingMinutes > a.TrainingMinutes && c.TrainingMinutes > b.TrainingMinutes,
            "Tägliches Lernen nutzt eine wachsende Vorgeschichte");
        check(b.BaselineEnd < start.AddDays(1) && b.PairedCount > 0 && a.ModelId != b.ModelId,
            "Tagesmodell stammt ausschliesslich aus vergangenen Tagen und besitzt eigene ID");
        var poisoned = first.Concat(second.Select(x => x with { Values = [50000, 800, 900, 700, 65, 99] })).Concat(third);
        var isolated = ResearchAnalysis.Analyze(poisoned, d1.AddDays(1), asOf: start.AddDays(3), series: series);
        check(isolated.ModelId == b.ModelId && isolated.Threshold == b.Threshold,
            "Heutige Testwerte können heutiges Modell und Schwelle nicht beeinflussen");
        var late = first.Concat(second).Concat(Samples(start.AddDays(8), 240));
        var window = ResearchAnalysis.Analyze(late, d1.AddDays(8), asOf: start.AddDays(9), series: series);
        check(window.BaselineStart >= start.AddDays(1) && window.BaselineEnd < start.AddDays(8),
            "Sieben-Tage-Lernfenster schliesst ältere Messungen aus");
        var gap = ResearchAnalysis.Analyze(first.Concat(Samples(start.AddDays(10), 100)), d1.AddDays(10), asOf: start.AddDays(11), series: series);
        check(gap.Forest is null, "Nach langer Pause werden veraltete Modelle nicht als aktuelle Lernbasis ausgegeben");
        var room = new ResearchSeries("new-room", "Neuer Raum", start.AddDays(1));
        var separated = ResearchAnalysis.Analyze(all, d1.AddDays(1), asOf: start.AddDays(3), series: room);
        var roomOnly = ResearchAnalysis.Analyze(second, d1.AddDays(1), asOf: start.AddDays(3), series: room);
        check(separated.ModelId == roomOnly.ModelId && separated.BaselineStart >= room.Start,
            "Standortwechsel trennt Lernbasis vollständig von älteren Daten");
        var ended = series with { End = start.AddMinutes(120) };
        var archive = ResearchAnalysis.Analyze(all, d1, asOf: start.AddDays(3), series: ended);
        check(archive.RawRows == 720 && archive.Forest is null, "Abgeschlossene Messreihe nimmt keine späteren Messwerte auf");
        var boundary = new ResearchSeries("partial", "Beginn mitten in Minute", start.AddMinutes(100).AddSeconds(35));
        var filtered = ResearchAnalysis.Analyze(first, d1, asOf: start.AddDays(1), series: boundary);
        check(filtered.Minutes[0].Minute.Count == 2 && filtered.Minutes.Take(15).All(x => x.Rule is null),
            "Neue Reihe übernimmt weder alte Teilminute noch alte Aufwärmzeit");
        var dir = Path.Combine(Path.GetTempPath(), "AirQLive-Daily-" + Guid.NewGuid().ToString("N"));
        try
        {
            ResearchReport.Write(b, dir);
            var saved = ResearchReport.LoadModel(dir, b.Day)!;
            var frozen = ResearchAnalysis.Analyze(poisoned, b.Day, asOf: start.AddDays(3), series: series, frozenModel: saved);
            check(frozen.ModelId == b.ModelId && frozen.Threshold == b.Threshold &&
                Math.Abs(frozen.Forest!.Score([20, 2, 4, 5, 0.2, 1, 40, 4, 8, 10, 0.4, 2, 60, 6, 12, 15, 0.6, 3]) -
                    b.Forest!.Score([20, 2, 4, 5, 0.2, 1, 40, 4, 8, 10, 0.4, 2, 60, 6, 12, 15, 0.6, 3])) < 1e-12,
                "Gespeicherte Bäume und Schwelle ergeben nach Neustart dieselben Scores");
            var replacedHistory = all.Select(x => x.Time < start.AddDays(1) ? x with { Values = [8000, 20, 30, 190, 38, 60] } : x);
            var stable = ResearchAnalysis.Analyze(replacedHistory, b.Day, asOf: start.AddDays(3), series: series, frozenModel: saved);
            check(stable.ModelId == b.ModelId && stable.Minutes.Select(x => x.Score).SequenceEqual(b.Minutes.Select(x => x.Score)),
                "Spätere Änderungen alter Quelldaten trainieren gespeichertes Tagesmodell nicht um");
            var rejected = false;
            try { ResearchAnalysis.Analyze(all, b.Day, series: room, frozenModel: saved); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "Tagesmodell einer anderen Messreihe wird abgewiesen");
            rejected = false;
            try { ResearchAnalysis.Analyze(all, c.Day, series: series, frozenModel: saved); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "Tagesmodell eines anderen Datums wird abgewiesen");
            var before = File.ReadAllText(Path.Combine(dir, "modelle", ResearchAnalysis.Version, $"tagesmodell_{b.Day:yyyy-MM-dd}.json"));
            ResearchReport.Write(stable, dir);
            check(before == File.ReadAllText(Path.Combine(dir, "modelle", ResearchAnalysis.Version, $"tagesmodell_{b.Day:yyyy-MM-dd}.json")),
                "Erneutes Auswerten überschreibt eingefrorenes Tagesmodell nicht");
            using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, $"tagesbericht_{b.Day:yyyy-MM-dd}.json")));
            check(metadata.RootElement.GetProperty("TrainingMinutes").GetInt32() == b.TrainingMinutes &&
                metadata.RootElement.GetProperty("Series").GetProperty("Id").GetString() == "room",
                "Bericht protokolliert tatsächliche Lernmenge und Standortreihe");
            var root = Path.Combine(dir, "series-test");
            var initial = ResearchSeriesStore.Load(root).Single();
            var next = ResearchSeriesStore.Start(root, "Zimmer <script>", start);
            var loaded = ResearchSeriesStore.Load(root);
            check(loaded.Count == 2 && loaded.Single(x => x.Id == initial.Id).End == start && loaded.Single(x => x.End is null) == next,
                "Neue Messreihe wird dauerhaft gespeichert und alte Reihe bleibt archiviert");
            var labelled = ResearchAnalysis.Analyze(all, d1, asOf: start.AddDays(3), series: next);
            check(ResearchReport.Html(labelled).Contains("Zimmer &lt;script&gt;"), "Standortnamen werden im Bericht sicher als Text dargestellt");
            rejected = false;
            try { ResearchSeriesStore.Start(root, " ", start.AddDays(1)); }
            catch (ArgumentException) { rejected = true; }
            check(rejected && ResearchSeriesStore.Load(root).Count == 2, "Ungültiger Standort startet keine neue Messreihe");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
