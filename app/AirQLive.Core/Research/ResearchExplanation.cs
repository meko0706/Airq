using System.Globalization;

namespace AirQLive.Core.Research;

/// <summary>Explains an already-computed local model alert without changing its decision.</summary>
public static class ResearchExplanation
{
    public static (string Explanation, ModelInsight Insight, PossibleEvent Event) ForLearnedAlert(
        DailyResearchModel model, IsolationForest forest, double[] values, double[] trend,
        double trendRank, double stateRank)
    {
        var room = model.RoomModel ?? throw new ArgumentException("Raumgedächtnis fehlt.");
        var neighbours = room.Nearest(values);
        var reference = neighbours[0];
        var scale = room.Scale;
        // Decompose the same mean distance to five neighbours used by the model.
        // For each neighbour, squared normalised differences / L2 norm sum to
        // its L2 distance. A single exact match must not hide the other four.
        var contributions = new double[6];
        foreach (var neighbour in neighbours)
        {
            var deltas = Enumerable.Range(0, 6).Select(i =>
            {
                var difference = values[i] - neighbour.Values[i];
                return Math.Min(double.MaxValue, Math.Abs(double.IsFinite(difference)
                    ? difference / scale[i] : values[i] / scale[i] - neighbour.Values[i] / scale[i]));
            }).ToArray();
            var largest = deltas.Max();
            if (largest == 0) continue;
            var squares = deltas.Select(d => Math.Pow(d / largest, 2)).ToArray();
            var norm = Math.Sqrt(squares.Sum());
            for (var i = 0; i < 6; i++)
                contributions[i] += largest * (squares[i] / norm / Math.Sqrt(6) / neighbours.Count);
        }
        var stateFeatures = Enumerable.Range(0, 6).OrderByDescending(i => contributions[i])
            .Where(i => contributions[i] > 0 && contributions[i] >= contributions.Max() * 0.35).Take(2).ToArray();
        var stateFeature = stateFeatures.FirstOrDefault();
        var stateAlert = stateRank > model.Threshold;
        var trendAlert = trendRank > model.Threshold;
        var kind = stateAlert && trendAlert ? "Raumzustand und Verlauf" : stateAlert ? "Ungewohnter Raumzustand" : "Ungewöhnlicher Verlauf";
        string Value(double number) => number.ToString("0.##", CultureInfo.InvariantCulture);
        string Comparison(int feature) => $"Ein echtes Vergleichsbeispiel: {reference.Time:dd.MM.yyyy} um {reference.Time:HH:mm} Uhr. " +
            $"{ResearchAnalysis.Names[feature]} damals {Value(reference.Values[feature])}, jetzt {Value(values[feature])} {ResearchAnalysis.Units[feature]}.";
        var insight = new ModelInsight(kind, Comparison(stateFeature), reference.Time, trendRank, stateRank, stateFeatures);
        if (stateAlert && (!trendAlert || stateRank >= trendRank))
        {
            string DescribeState(int feature)
            {
                var low = neighbours.Min(n => n.Values[feature]);
                var high = neighbours.Max(n => n.Values[feature]);
                var direction = values[feature] > high ? "höher" : values[feature] < low ? "niedriger" : null;
                var earlier = Math.Abs(high - low) < 0.005 ? Value(low) : $"{Value(low)}–{Value(high)}";
                return direction is null
                    ? $"{ResearchAnalysis.Names[feature]} liegt bei {Value(values[feature])} {ResearchAnalysis.Units[feature]}. Die Kombination passt nur zu wenigen der {neighbours.Count} ähnlichen früheren Messungen ({earlier} {ResearchAnalysis.Units[feature]})."
                    : $"{ResearchAnalysis.Names[feature]} liegt {direction} als in den {neighbours.Count} ähnlichen früheren Messungen: jetzt {Value(values[feature])}, damals {earlier} {ResearchAnalysis.Units[feature]}.";
            }
            var evidence = stateFeatures.Length == 0
                ? "Diese Kombination der Messwerte ist für den gelernten Raumalltag ungewöhnlich."
                : string.Join(" ", stateFeatures.Select(DescribeState));
            var low = neighbours.Min(n => n.Values[stateFeature]);
            var high = neighbours.Max(n => n.Values[stateFeature]);
            var stateScenario = values[stateFeature] > high || values[stateFeature] < low
                ? EventHypotheses.FromLearnedState(stateFeature, values[stateFeature] - (values[stateFeature] > high ? high : low), evidence)
                : new PossibleEvent("eine seltene Kombination aus Luftaustausch und Nutzung des Raums", evidence);
            return (evidence, insight, stateScenario);
        }

        // Replace all windows of one sensor with its learned medians together.
        // This is model sensitivity, not a causal explanation of a room event.
        var score = forest.Score(trend);
        var median = model.TrendCenter!;
        int[] windows = [1, 5, 15];
        int StrongestWindow(int feature) => Enumerable.Range(0, 3).MaxBy(window =>
            Math.Abs(trend[feature + 6 * window] - median[feature + 6 * window]) / Math.Sqrt(windows[window]));
        var effects = Enumerable.Range(0, 6).Select(feature =>
        {
            var candidate = (double[])trend.Clone();
            for (var window = 0; window < 3; window++) candidate[feature + window * 6] = median[feature + window * 6];
            return (Feature: feature, Effect: score - forest.Score(candidate));
        }).ToArray();
        var strongest = effects.MaxBy(x => x.Effect).Feature;
        if (effects.Max(x => x.Effect) <= 0)
            strongest = Enumerable.Range(0, 6).MaxBy(i => Enumerable.Range(0, 3)
                .Max(w => Math.Abs(trend[i + 6 * w] - median[i + 6 * w]) / (ResearchAnalysis.RuleLimits[i] * Math.Sqrt(windows[w]))));
        var windowIndex = StrongestWindow(strongest);
        var index = strongest + windowIndex * 6;
        string DescribeTrend(int feature, int window)
        {
            var ix = feature + window * 6;
            var period = new[] { "einer Minute", "fünf Minuten", "15 Minuten" }[window];
            return Math.Abs(trend[ix]) < 0.005
                ? $"{ResearchAnalysis.Names[feature]} blieb in {period} praktisch gleich. In der Lernzeit war in diesem Zeitraum eine Änderung um {Value(median[ix])} {ResearchAnalysis.Units[feature]} üblich."
                : $"{ResearchAnalysis.Names[feature]} {(trend[ix] > 0 ? "stieg" : "sank")} in {period} um {Value(Math.Abs(trend[ix]))} {ResearchAnalysis.Units[feature]}. In der Lernzeit lag die mittlere Änderung bei {Value(median[ix])} {ResearchAnalysis.Units[feature]}.";
        }
        var trendFeatures = new[] { strongest }.Concat(effects.Where(e => e.Feature != strongest && e.Effect > 0.001 &&
            e.Effect >= effects.Max(e => e.Effect) * 0.35).OrderByDescending(e => e.Effect).Select(e => e.Feature)).Take(2).ToArray();
        var evidenceTrend = string.Join(" ", trendFeatures.Select(feature => DescribeTrend(feature, StrongestWindow(feature))));
        // Preserve the learned feature selection when choosing a possible scenario.
        var selectedTrend = new double[18];
        selectedTrend[index] = trend[index];
        var scenario = Math.Abs(trend[index]) < 0.005
            ? new PossibleEvent("gleichbleibende Raumluft oder das Ende einer vorherigen Veränderung", evidenceTrend)
            : EventHypotheses.FromModelInput(selectedTrend) with { Evidence = evidenceTrend };
        return (evidenceTrend, insight with { LearnedComparison = Comparison(strongest), ImportantFeatures = trendFeatures }, scenario);
    }

    public static string ForAlert(IsolationForest forest, double[] change, double score)
    {
        ArgumentNullException.ThrowIfNull(forest);
        if ((change.Length != ResearchAnalysis.Keys.Length &&
             change.Length != ResearchAnalysis.PreviousModelFeatures.Length &&
             change.Length != ResearchAnalysis.ModelFeatures.Length) ||
            change.Any(x => !double.IsFinite(x)) || !double.IsFinite(score))
            throw new ArgumentException("Ungültige Änderungen für die Erklärung.");

        // Counterfactual check: set one model feature to zero while keeping
        // all other features and the frozen model untouched. This is
        // a sensitivity hint, not a causal attribution or confidence score.
        var candidates = new List<(int Index, double Effect)>();
        for (var i = 0; i < change.Length; i++)
        {
            if (change[i] == 0) continue;
            var without = (double[])change.Clone();
            without[i] = 0;
            var effect = score - forest.Score(without);
            if (effect > 0.001) candidates.Add((i, effect));
        }
        if (candidates.Count == 0)
            return "Das Modell fand mehrere kleine Änderungen zusammen ungewöhnlich. Möglich sind Luftbewegung, eine kurzzeitige Quelle oder Bewegung am Gerät.";

        var strongest = candidates.MaxBy(x => x.Effect);
        var feature = strongest.Index % ResearchAnalysis.Keys.Length;
        var interval = strongest.Index < ResearchAnalysis.Keys.Length ? "einer Minute"
            : strongest.Index < ResearchAnalysis.PreviousModelFeatures.Length ? "fünf Minuten" : "fünfzehn Minuten";
        var direction = change[strongest.Index] > 0 ? "stieg" : "sank";
        var amount = Math.Abs(change[strongest.Index]).ToString("0.##", CultureInfo.InvariantCulture);
        return $"Das Modell fand diese Entwicklung ungewöhnlich: {ResearchAnalysis.Names[feature]} "
            + $"{direction} in {interval} um {amount} {ResearchAnalysis.Units[feature]}. "
            + "Dazu könnten eine Änderung der Raumluft oder Bewegung am Gerät passen.";
    }
}
