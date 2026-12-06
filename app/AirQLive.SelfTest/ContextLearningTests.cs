using System.Text.Json;
using AirQLive.Core.Research;

internal static class ContextLearningTests
{
    private static List<ResearchSample> Samples(DateTimeOffset start, int count, bool plateau = false)
    {
        var rows = new List<ResearchSample>();
        for (var minute = 0; minute < count; minute++)
        {
            // Repeat real combinations, not six independently random channels.
            // Day two can therefore reproduce familiar states exactly.
            var phase = minute % 30;
            double?[] values = [700 + 10 * Math.Sin(phase * 0.3), 3 + 0.2 * Math.Sin(phase * 0.5),
                5 + 0.3 * Math.Cos(phase * 0.4), 90 + 2 * Math.Sin(phase * 0.2),
                24 + 0.1 * Math.Sin(phase * 0.1), 45 + 0.3 * Math.Cos(phase * 0.3)];
            if (plateau && minute >= 90) values[0] += 700;
            for (var second = 0; second < 60; second += 10)
                rows.Add(new(start.AddMinutes(minute).AddSeconds(second), values, true));
        }
        return rows;
    }

    public static void Run(Action<bool, string> check)
    {
        static bool RejectsInvalidModel(DailyResearchModel candidate)
        {
            try { candidate.Restore(); return false; }
            catch (InvalidDataException) { return true; }
        }

        var start = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.FromHours(2));
        var day = DateOnly.FromDateTime(start.DateTime);
        var first = Samples(start, 300);
        var second = Samples(start.AddDays(1), 300);
        var series = new ResearchSeries("context-test", "Synthetischer Testraum", start);
        var bootstrap = ResearchAnalysis.Analyze(first, day, asOf: start.AddDays(1), series: series);
        var initial = bootstrap.DailyModel!;
        check(initial is not null && initial.Version == ResearchAnalysis.Version && initial.Bootstrap &&
            initial.TrainingMinutes == 120 && initial.CalibrationMinutes == 60 && initial.PurgeMinutes == 15,
            "Neues Kontextmodell trennt 120 Lernminuten und 60 Prüfminuten mit einem zeitlichen Abstand");
        if (initial is null) return;
        check(initial.CalibrationStart!.Value.AddMinutes(-15) > initial.TrainingEnd &&
            bootstrap.Minutes.Where(m => m.Score.HasValue).All(m => m.Minute.Time.AddMinutes(-15) > initial.BaselineEnd) &&
            bootstrap.Minutes.Any(m => m.Score.HasValue),
            "Keine Rohminute wird gleichzeitig im Lern-, Kalibrierungs- oder ersten Testfenster verwendet");
        var bootstrapPoison = first.Select(s => s.Time > initial.BaselineEnd.AddMinutes(1)
            ? s with { Values = [9000, 300, 400, 490, 38, 85] } : s);
        var initialReplay = ResearchAnalysis.Analyze(bootstrapPoison, day, asOf: start.AddDays(1), series: series);
        check(JsonSerializer.Serialize(initialReplay.DailyModel) == JsonSerializer.Serialize(initial),
            "Änderungen nach der ersten Kalibrierungsphase beeinflussen das Startmodell nicht");

        var all = first.Concat(second).ToArray();
        var quiet = ResearchAnalysis.Analyze(all, day.AddDays(1), asOf: start.AddDays(2), series: series);
        var model = quiet.DailyModel!;
        check(model is not null && !model.Bootstrap && model.TrainingMinutes > initial.TrainingMinutes &&
            model.BaselineEnd < start.AddDays(1) && model.CalibrationStart!.Value.AddMinutes(-15) > model.TrainingEnd,
            "Tägliches Weiterlernen verwendet nur vergangene Messungen und getrennte spätere Prüfminuten");
        if (model is null) return;
        check(model.RoomModel!.ReferenceCount > 0 && model.RoomModel.References.All(r =>
            r.Time >= model.BaselineStart && r.Time <= model.TrainingEnd),
            "Das Raumgedächtnis enthält ausschliesslich echte Beispiele aus dem Trainingsabschnitt");
        var poisonToday = first.Concat(second.Select(s => s with { Values = [9000, 300, 400, 490, 38, 85] }))
            .Concat(Samples(start.AddDays(2), 300, plateau: true));
        var unaffected = ResearchAnalysis.Analyze(poisonToday, day.AddDays(1), asOf: start.AddDays(3), series: series);
        check(JsonSerializer.Serialize(unaffected.DailyModel) == JsonSerializer.Serialize(model),
            "Heutige und zukünftige Testdaten ändern weder Lernbeispiele noch Maßstäbe, Kalibrierung oder Modell-ID");

        var saved = JsonSerializer.Deserialize<DailyResearchModel>(JsonSerializer.Serialize(model))!;
        var frozen = ResearchAnalysis.Analyze(all, day.AddDays(1), asOf: start.AddDays(2), series: series, frozenModel: saved);
        check(quiet.Minutes.Select(m => m.Score).SequenceEqual(frozen.Minutes.Select(m => m.Score)) &&
            quiet.Minutes.Select(m => m.Ml).SequenceEqual(frozen.Minutes.Select(m => m.Ml)) && frozen.Threshold == quiet.Threshold,
            "Gespeichertes Kontextmodell liefert nach vollständigem JSON-Neuladen exakt dieselben Entscheidungen");
        var changedPast = first.Select(s => s with { Values = [9000, 300, 400, 490, 38, 85] }).Concat(second);
        var frozenHistory = ResearchAnalysis.Analyze(changedPast, day.AddDays(1), asOf: start.AddDays(2), series: series, frozenModel: saved);
        check(quiet.Minutes.Select(m => m.Score).SequenceEqual(frozenHistory.Minutes.Select(m => m.Score)),
            "Ein eingefrorenes Tagesmodell wird durch nachträglich veränderte historische Quelldaten nicht umtrainiert");

        var changed = ResearchAnalysis.Analyze(first.Concat(Samples(start.AddDays(1), 300, plateau: true)),
            day.AddDays(1), asOf: start.AddDays(2), series: series, frozenModel: saved);
        var settled = changed.Minutes.Where(m => m.Minute.Time >= start.AddDays(1).AddMinutes(110)).ToArray();
        var familiar = quiet.Minutes.Where(m => m.Minute.Time >= start.AddDays(1).AddMinutes(110)).ToArray();
        check(settled.Length > 100 && settled.All(m => m.Rule == false && m.Ml == true) &&
            settled.Average(m => m.Score!.Value) > familiar.Average(m => m.Score!.Value) &&
            familiar.Count(m => m.Ml == true) < familiar.Length / 5,
            "KI erkennt ein dauerhaft neues CO₂-Niveau trotz ruhiger Minutenänderungen und unterscheidet es von vertrauten Zuständen");
        check(settled.All(m => m.Insight is not null &&
            !string.IsNullOrWhiteSpace(m.Insight.DetectionKind) && !string.IsNullOrWhiteSpace(m.Insight.LearnedComparison) &&
            m.Insight.SimilarTime <= model.TrainingEnd && m.Insight.StateUnusualness > model.Threshold &&
            !string.IsNullOrWhiteSpace(m.MlExplanation) && !string.IsNullOrWhiteSpace(m.EventHint?.Name) &&
            !string.IsNullOrWhiteSpace(m.EventHint?.Evidence)),
            "Jede neue Zustandsauffälligkeit erhält eine belegte Lernreferenz und ein vorsichtiges mögliches Szenario");

        var tied = Enumerable.Repeat(0.5, 60).ToArray();
        check(ResearchAnalysis.CalibrationRank(0.5, tied) == 0.5 &&
            ResearchAnalysis.CalibrationRank(0.6, tied) == 1 && ResearchAnalysis.CalibrationRank(0.4, tied) == 0 &&
            ResearchAnalysis.CalibrateCombinedThreshold(tied, tied) == 0.5,
            "Identische Prüfwerte erhalten den mittleren Rang und blockieren die Erkennung neuer Werte nicht");
        var increasing = Enumerable.Range(0, 60).Select(i => i / 100.0).ToArray();
        var combinedThreshold = ResearchAnalysis.CalibrateCombinedThreshold(increasing, increasing.Reverse().ToArray());
        check(combinedThreshold < 1 && combinedThreshold >= 0 &&
            Math.Abs(model.Threshold - ResearchAnalysis.CalibrateCombinedThreshold(model.TrendCalibration!, model.RoomCalibration!)) < 1e-12,
            "Gemeinsame KI-Schwelle stammt reproduzierbar aus beiden getrennt kalibrierten Verfahren und bleibt übertreffbar");

        check(RejectsInvalidModel(model with { RoomModel = null }) &&
            RejectsInvalidModel(model with { TrendCalibration = [double.NaN] }) &&
            RejectsInvalidModel(model with { Threshold = model.Threshold / 2 }) &&
            RejectsInvalidModel(model with { TrainingEnd = model.CalibrationStart!.Value.AddMinutes(-15) }),
            "Beschädigte oder zeitlich überlappende gespeicherte Kontextmodelle werden zurückgewiesen");
        var futureReferences = model.RoomModel!.References.Select((r, i) => i == 0
            ? r with { Time = model.BaselineEnd.AddDays(1) } : r).ToList();
        var corruptRoom = new LearnedRoomModel(model.RoomModel.Center, model.RoomModel.Scale, futureReferences);
        check(RejectsInvalidModel(model with { RoomModel = corruptRoom }),
            "Ein fremdes zukünftiges Lernbeispiel wird beim Wiederherstellen erkannt");

        var legacyTrend = new DailyResearchModel(ResearchAnalysis.TrendVersion, model.Day, model.SeriesId, "old-trend-test",
            model.BaselineStart, model.BaselineEnd, model.TrainingMinutes, model.CalibrationMinutes,
            false, 0.65, model.SampleSize, model.Trees);
        var oldReplay = ResearchAnalysis.Analyze(all, day.AddDays(1), asOf: start.AddDays(2), series: series, frozenModel: legacyTrend);
        var oldForest = legacyTrend.Restore();
        check(oldReplay.ModelVersion == ResearchAnalysis.TrendVersion && oldReplay.Minutes.Where(m => m.Score.HasValue)
            .All(m => m.Score == oldForest.Score(m.ModelInput!) && m.Insight is null),
            "Gespeicherte frühere Verlaufsmodelle behalten ihre ursprüngliche Bewertung ohne nachträglich hinzugefügte Zustandsränge");
    }
}
