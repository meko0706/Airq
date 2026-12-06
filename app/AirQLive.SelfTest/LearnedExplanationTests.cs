using System.Text.Json;
using System.Text.RegularExpressions;
using AirQLive.Core.Research;

internal static class LearnedExplanationTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 24, 8, 0, 0, TimeSpan.FromHours(2));
        double[] current = [700, 3, 4, 100, 22, 45];
        var references = new List<RoomReference>
        {
            new(start, [699.9, 3, 4, 100, 22, 45]),
            new(start.AddMinutes(1), [700, 3, 4, 110, 22, 45]),
            new(start.AddMinutes(2), [700, 3, 4, 111, 22, 45]),
            new(start.AddMinutes(3), [700, 3, 4, 112, 22, 45]),
            new(start.AddMinutes(4), [700, 3, 4, 113, 22, 45]),
            new(start.AddMinutes(5), [700, 3, 4, 300, 22, 45])
        };
        var room = new LearnedRoomModel(current, [1, 1, 1, 1, 1, 1], references);
        var nearest = room.Nearest(current);
        var distance = room.Distance(current);
        var expectedDistance = (0.1 + 10 + 11 + 12 + 13) / (5 * Math.Sqrt(6));
        check(nearest.Count == 5 && nearest.Select(r => r.Time).SequenceEqual(references.Take(5).Select(r => r.Time)) &&
            Math.Abs(distance - expectedDistance) < 1e-10,
            "Erklärung erhält genau dieselben fünf nächsten Lernbeispiele wie die Modellbewertung");

        nearest[0].Values[0] = 9999;
        nearest[1].Values[3] = 9999;
        check(room.Distance(current) == distance && room.Nearest(current)[0].Values[0] == 699.9 &&
            room.Nearest(current)[1].Values[3] == 110,
            "Veränderte herausgegebene Nachbarn beeinflussen weder Raumgedächtnis noch Modellabstand");
        var two = new LearnedRoomModel(current, [1, 1, 1, 1, 1, 1], references.Take(2).ToList());
        check(two.Nearest(current).Count == 2,
            "Die Erklärung verwendet bei einem kleinen Raumgedächtnis nur tatsächlich vorhandene Nachbarn");

        var trendCenter = new double[18];
        trendCenter[3] = 5;
        trendCenter[9] = 15;
        trendCenter[15] = 30;
        var forest = new IsolationForest();
        forest.Fit(Enumerable.Range(0, 120).Select(i =>
        {
            var values = (double[])trendCenter.Clone();
            values[3] += 0.2 * Math.Sin(i * 0.3);
            values[9] += 0.4 * Math.Sin(i * 0.3);
            values[15] += 0.6 * Math.Sin(i * 0.3);
            return values;
        }).ToArray());
        var calibration = Enumerable.Range(0, 60).Select(i => 0.2 + 0.005 * i).ToArray();
        var threshold = ResearchAnalysis.CalibrateCombinedThreshold(calibration, calibration);
        var model = new DailyResearchModel(ResearchAnalysis.Version, DateOnly.FromDateTime(start.DateTime),
            "explanation-test", "five-neighbour-explanation", start, start.AddMinutes(194),
            120, 60, true, threshold, forest.SampleSize, forest.Trees, room,
            calibration, calibration, trendCenter, start.AddMinutes(119), start.AddMinutes(135), 15);
        var before = JsonSerializer.Serialize(model);
        var steady = new double[18];
        var scoreBefore = forest.Score(steady);
        var state = ResearchExplanation.ForLearnedAlert(model, forest, current, steady, 0, 1);
        check(state.Insight.ImportantFeatures?.Contains(3) == true && state.Explanation.Contains("VOC"),
            "Zustandserklärung folgt dem VOC-Beitrag aller fünf Nachbarn statt der winzigen CO₂-Abweichung zum ersten Nachbarn");

        // Here the current VOC value lies exactly on the lower edge of the
        // neighbours' range. It must not be described as strictly below all
        // comparable examples merely because their mean is higher.
        check(state.Explanation.Contains("Kombination", StringComparison.OrdinalIgnoreCase) &&
            !state.Explanation.Contains("niedriger als alle", StringComparison.OrdinalIgnoreCase) &&
            !state.Explanation.Contains("unter allen", StringComparison.OrdinalIgnoreCase),
            "Ein Wert innerhalb der Nachbarspanne wird nicht als ausserhalb sämtlicher Vergleichsmuster beschrieben");

        var quietTrend = ResearchExplanation.ForLearnedAlert(model, forest, current, steady, 1, 0);
        check(!string.IsNullOrWhiteSpace(quietTrend.Explanation) &&
            !Regex.IsMatch(quietTrend.Explanation, @"(?:stieg|sank)\b[^.]*\bum\s+0(?:[,.]0+)?\s", RegexOptions.IgnoreCase) &&
            quietTrend.Insight.ImportantFeatures?.Contains(0) != true &&
            !Regex.IsMatch(quietTrend.Event.Name, @"Person|Aufenthalt|CO[₂2]", RegexOptions.IgnoreCase),
            "Ein unerwartet ruhiger Verlauf wird erklärt, ohne einen Null-Anstieg oder eine unbelegte Anwesenheit zu erfinden");

        check(JsonSerializer.Serialize(model) == before && forest.Score(steady) == scoreBefore &&
            room.Distance(current) == distance && steady.All(value => value == 0) &&
            current.SequenceEqual(new double[] { 700, 3, 4, 100, 22, 45 }),
            "Neue Erklärungen verändern weder gespeichertes Tagesmodell noch Scores oder aktuelle Sensoreingaben");
    }
}
