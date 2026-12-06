using System.Text.Json;
using AirQLive.Core.Research;

internal static class DayAnalysisPresentationTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 29, 8, 0, 0, TimeSpan.Zero);
        EvaluatedMinute Row(int minute, double?[] values, bool eligible = true, bool? rule = false, bool? ml = false) =>
            new(new(start.AddMinutes(minute), values, 6, eligible, eligible ? "" : "Aufwärmphase (15 min)"),
                [1, 0, 0, 0, 0, 0], rule, ml.HasValue ? 0.9 : null, ml, null, "", ModelInput: [1, 0, 0, 0, 0, 0]);
        ResearchResult Result(IEnumerable<EvaluatedMinute> minutes, int raw = 0, int demo = 0) => new()
        {
            Day = new(2026, 9, 29), GeneratedAt = start.AddDays(1), Minutes = minutes.ToList(),
            RawRows = raw, DemoRows = demo
        };

        var empty = DayAnalysisPresentation.From(Result([]));
        check(empty.Metrics.Count == 6 && empty.Metrics.All(metric => metric.Minimum is null &&
            metric.Average is null && metric.Maximum is null && metric.ValidMinutes == 0 && metric.AverageText == "—") &&
            empty.Events.Count == 0 && empty.Observations.Count == 0 && empty.Headline.Contains("keine Messdaten"),
            "Die native Tagesauswertung zeigt bei fehlenden Daten sechs leere Messgrössen und keine erfundenen Ereignisse");
        var demo = DayAnalysisPresentation.From(Result([], raw: 100, demo: 100));
        var warm = DayAnalysisPresentation.From(Result([Row(0, [3000, 300, 400, 500, 45, 80], false, true, true)], raw: 6));
        check(demo.Headline.Contains("Demodaten") && warm.Metrics.All(metric => metric.ValidMinutes == 0) &&
            warm.Events.Count == 0 && warm.Observations.Count == 0 && warm.Summary.Contains("Aufwärmphase"),
            "Demo und Aufwärmphase werden verständlich erklärt und erzeugen keine Tagesereignisse oder Statistikwerte");

        var mixed = Result([
            Row(0, [600, 3, 4, 90, 21, 40]),
            Row(1, [800, 5, 8, 110, 23, 50]),
            Row(2, [9999, 999, 999, 500, 50, 99], false),
            Row(3, [double.NaN, 4, 6, 100, 22, 45]),
            Row(4, [double.PositiveInfinity, 4, 6, 100, 22, 45])
        ], raw: 30);
        var metrics = DayAnalysisPresentation.From(mixed).Metrics;
        check(metrics[0].Minimum == 600 && Math.Abs(metrics[0].Average!.Value - 700) < 1e-9 && metrics[0].Maximum == 800 &&
            metrics[0].ValidMinutes == 2 && metrics[0].Unit == "ppm" && metrics[0].AverageText == "700" &&
            Math.Abs(metrics[4].Average!.Value - 22) < 1e-9 && metrics[4].Unit == "°C" &&
            metrics.Select(metric => metric.FeatureIndex).SequenceEqual(Enumerable.Range(0, 6)),
            "Tagesstatistik verwendet nur auswertbare endliche Minutenwerte und erhält die richtigen Einheiten");

        var eventRows = Enumerable.Range(0, 32).Select(i => Row(i, [700, 3, 4, 100, 22, 45],
            rule: i % 8 == 0, ml: i == 0 ? null : i % 8 == 4 || i == 8)).ToArray();
        var result = Result(eventRows.Reverse(), raw: 192);
        var before = JsonSerializer.Serialize(result);
        var day = DayAnalysisPresentation.From(result);
        check(day.Events.Count == 8 && day.Events.Select(item => item.Start).SequenceEqual(day.Events.Select(item => item.Start).Order()) &&
            day.Events[0].Source == "Feste Regel" && day.Events.Any(item => item.Source == "KI") &&
            day.Events.Any(item => item.Source == "KI und feste Regel") && day.Events.All(item =>
                item.End - item.Start == TimeSpan.FromMinutes(1) && item.DurationText == "1 Minute"),
            "Alle KI- und Regelzeiträume bleiben chronologisch sichtbar, einschliesslich Regelmeldungen vor der ML-Bereitschaft");
        check(day.Events[0].TimeText == "10:00–10:01 Uhr" && day.Events.All(item =>
            !string.IsNullOrWhiteSpace(item.Title) && !string.IsNullOrWhiteSpace(item.Evidence) &&
            !string.IsNullOrWhiteSpace(item.Alternative) && !string.IsNullOrWhiteSpace(item.Support) &&
            !string.IsNullOrWhiteSpace(item.LearningHint)) && JsonSerializer.Serialize(result) == before,
            "Native Ereignisse enthalten alle Erklärungsteile, Schweizer Uhrzeiten und verändern keine Analysewerte");

        var joined = DayAnalysisPresentation.From(Result([
            Row(0, [700, 3, 4, 100, 22, 45], rule: true),
            Row(1, [701, 3, 4, 100, 22, 45]),
            Row(2, [702, 3, 4, 100, 22, 45], rule: true)
        ]));
        var interrupted = DayAnalysisPresentation.From(Result([
            Row(0, [700, 3, 4, 100, 22, 45], rule: true),
            Row(1, [701, 3, 4, 100, 22, 45], eligible: false),
            Row(2, [702, 3, 4, 100, 22, 45], rule: true)
        ]));
        check(joined.Events.Count == 1 && joined.Events[0].DurationText == "3 Minuten" &&
            interrupted.Events.Count == 2,
            "Zeitraumdauern enthalten eine ruhige Zwischenminute, überbrücken aber keine ungültige Messminute");

        var sustainedRows = Enumerable.Range(0, 40).Select(i => Row(i, [1200, 3, 4, 100, 22, 45], rule: null, ml: null)).ToArray();
        var sustainedResult = Result(sustainedRows, raw: 240);
        var sustained = DayAnalysisPresentation.From(sustainedResult);
        check(sustained.Events.Count == 0 && sustained.Observations.Any(item => item.Title.Contains("CO₂ längere Zeit erhöht")) &&
            sustained.Observations.SequenceEqual(ResearchReport.GetDailyObservations(sustainedResult)) &&
            sustained.Observations.All(item => item.TimeText.EndsWith(" Uhr") && !item.TimeText.Contains("+02")),
            "Ein anhaltend hoher CO₂-Zustand erscheint vor dem ersten KI-Modell als identischer Tagesbefund in App und Bericht");
        var split = DayAnalysisPresentation.From(Result(sustainedRows.Where((_, index) => index != 20)));
        check(!split.Observations.Any(item => item.Title.Contains("CO₂ längere Zeit erhöht")),
            "Eine Messlücke zerlegt auch die zusätzlich angezeigten anhaltenden Tagesbefunde");

        var summer = new DayAnalysisEvent(start, start.AddMinutes(15), "", "", "", "", "", "");
        var winter = new DayAnalysisEvent(new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
            new(2026, 12, 1, 8, 15, 0, TimeSpan.Zero), "", "", "", "", "", "");
        check(summer.TimeText == "10:00–10:15 Uhr" && winter.TimeText == "09:00–09:15 Uhr" &&
            summer.DurationText == winter.DurationText,
            "Uhrzeiten werden für Sommer und Winter nach Zürich umgerechnet, ohne Zeitzonenanhänge");
    }
}
