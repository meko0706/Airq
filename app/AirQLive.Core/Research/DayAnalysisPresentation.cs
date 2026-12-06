using System.Globalization;

namespace AirQLive.Core.Research;

/// <summary>One descriptive finding in the day, independent of whether a detector raised an alert.</summary>
public sealed record DayObservation(DateTimeOffset Start, DateTimeOffset End, string Title,
    string Evidence, string Uncertainty)
{
    public string TimeText => DayAnalysisClock.Range(Start, End);
    public override string ToString() => $"{TimeText} · {Title}";
}

public sealed record DayMetricSummary(int FeatureIndex, string Name, string Unit,
    double? Minimum, double? Average, double? Maximum, int ValidMinutes)
{
    public string MinimumText => Format(Minimum);
    public string AverageText => Format(Average);
    public string MaximumText => Format(Maximum);
    private string Format(double? value) => value.HasValue
        ? value.Value.ToString(FeatureIndex is 0 or 3 ? "0" : "0.0", CultureInfo.GetCultureInfo("de-CH"))
        : "—";
}

/// <summary>An inclusive start and exclusive end; every detected episode remains available.</summary>
public sealed record DayAnalysisEvent(DateTimeOffset Start, DateTimeOffset End, string Title,
    string Evidence, string Alternative, string Support, string LearningHint, string Source)
{
    public string TimeText => DayAnalysisClock.Range(Start, End);
    public override string ToString() => $"{TimeText} · {Source} · {Title}";
    public string DurationText
    {
        get
        {
            var minutes = Math.Max(0, (int)(End - Start).TotalMinutes);
            return minutes == 1 ? "1 Minute" : $"{minutes} Minuten";
        }
    }
}

/// <summary>Shared display data for the complete selected day; never retrains or changes detector decisions.</summary>
public sealed record DayAnalysisPresentation(string Headline, string Summary,
    IReadOnlyList<DayMetricSummary> Metrics, IReadOnlyList<DayAnalysisEvent> Events,
    IReadOnlyList<DayObservation> Observations)
{
    public static DayAnalysisPresentation From(ResearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var ordered = result.Minutes.OrderBy(item => item.Minute.Time).ToArray();
        var metrics = Enumerable.Range(0, ResearchAnalysis.Keys.Length).Select(feature =>
        {
            var values = ordered.Where(item => item.Minute.Eligible && item.Minute.Values.Length > feature &&
                item.Minute.Values[feature] is { } value && double.IsFinite(value))
                .Select(item => item.Minute.Values[feature]!.Value).ToArray();
            return new DayMetricSummary(feature, ResearchAnalysis.Names[feature], ResearchAnalysis.Units[feature],
                values.Length == 0 ? null : values.Min(),
                values.Length == 0 ? null : FiniteAverage(values),
                values.Length == 0 ? null : values.Max(), values.Length);
        }).ToArray();

        // Malformed public inputs cannot become an event or bridge two valid runs.
        // The usual Analyze output already enforces this validity contract.
        var safe = ordered.Select(item => IsComplete(item) ? item : item with
        {
            Minute = item.Minute with { Eligible = false }, Rule = null, Ml = null
        }).ToArray();
        var valid = safe.Where(item => item.Minute.Eligible).ToArray();
        var episodes = ResearchAnalysis.AlertEpisodes(safe, mlOnly: false);
        var events = episodes.Select(episode =>
        {
            var explanation = EpisodeInterpreter.Explain(safe, episode);
            var rule = episode.Any(item => item.Rule == true);
            var ml = episode.Any(item => item.Ml == true);
            return new DayAnalysisEvent(episode[0].Minute.Time, episode[^1].Minute.Time.AddMinutes(1),
                explanation.Scenario, explanation.Evidence, explanation.Alternative, explanation.Support,
                explanation.LearningHint, rule && ml ? "KI und feste Regel" : ml ? "KI" : "Feste Regel");
        }).OrderBy(item => item.Start).ToArray();

        // Use the same sustained-state/slow-trend rules as the existing HTML report.
        var safeResult = new ResearchResult { Minutes = safe.ToList() };
        var observations = ResearchReport.GetDailyObservations(safeResult);
        if (valid.Length == 0)
        {
            var headline = result.RawRows > 0 && result.RawRows == result.DemoRows
                ? "Bisher sind nur Demodaten vorhanden."
                : result.RawRows > result.DemoRows || ordered.Length > 0
                    ? "Die Aufzeichnung braucht noch auswertbare Messminuten."
                    : "Für diesen Tag gibt es noch keine Messdaten.";
            return new(headline,
                "Hier erscheinen die Kurven und die Tagesauswertung, sobald gültige Minutenwerte vorliegen. Aufwärmphase und fehlende Werte werden nicht als Raumereignis gedeutet.",
                metrics, events, observations);
        }

        var title = observations.Count > 0 ? observations[0].Title
            : events.Length > 0 ? events[0].Title
            : result.PairedCount > 0 ? "Die geprüften Werte passen zum bisher gelernten Alltag."
            : "Der Tagesverlauf ist sichtbar; die KI lernt noch deinen Raum kennen.";
        var summary = $"Auswertbare Messungen: {DayAnalysisClock.Range(valid[0].Minute.Time, valid[^1].Minute.Time)}. " +
            $"{valid.Length:N0} gültige Minutenwerte, {events.Length:N0} auffällige Zeiträume und {observations.Count:N0} zusätzliche Tagesbefunde. " +
            "Die Statistik verwendet Minutenmittel; die Zeiträume darunter enthalten mögliche Erklärungen und Alternativen.";
        return new(title, summary, metrics, events, observations);
    }

    private static bool IsComplete(EvaluatedMinute item) => item.Minute.Eligible &&
        item.Minute.Values.Length >= ResearchAnalysis.Keys.Length &&
        item.Minute.Values.Take(ResearchAnalysis.Keys.Length).All(value => value.HasValue && double.IsFinite(value.Value));

    private static double FiniteAverage(double[] values)
    {
        var scale = values.Max(value => Math.Abs(value));
        return scale == 0 ? 0 : Math.Clamp(values.Average(value => value / scale), -1, 1) * scale;
    }
}

internal static class DayAnalysisClock
{
    private static readonly TimeZoneInfo Zone = AirQLive.Core.Services.DailyChartHistory.SwissTimeZone;
    internal static string Range(DateTimeOffset start, DateTimeOffset end)
    {
        var first = TimeZoneInfo.ConvertTime(start, Zone).ToString("HH:mm", CultureInfo.InvariantCulture);
        return start == end ? first + " Uhr" : first + "–" +
            TimeZoneInfo.ConvertTime(end, Zone).ToString("HH:mm", CultureInfo.InvariantCulture) + " Uhr";
    }
}
