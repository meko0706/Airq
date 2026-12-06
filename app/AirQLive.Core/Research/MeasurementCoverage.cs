namespace AirQLive.Core.Research;

/// <summary>
/// Describes the available real measurement minutes for the selected day.
/// Missing minutes are counted only between the first and last recorded minute;
/// time before recording began or after it stopped is not called a gap.
/// </summary>
public sealed record MeasurementGap(DateTimeOffset Start, DateTimeOffset End, int MissingMinutes);

public sealed record MeasurementCoverage(
    int ObservedMinutes,
    int EligibleMinutes,
    int WarmupMinutes,
    int IncompleteMinutes,
    int MissingMinutes,
    IReadOnlyList<MeasurementGap> Gaps,
    DateTimeOffset? FirstMinute,
    DateTimeOffset? LastMinute,
    DateTimeOffset? LastEligibleMinute)
{
    public MeasurementGap? LongestGap => Gaps.OrderByDescending(g => g.MissingMinutes).FirstOrDefault();

    public static MeasurementCoverage From(ResearchResult result)
    {
        var minutes = result.Minutes.Select(m => m.Minute).OrderBy(m => m.Time).ToArray();
        if (minutes.Length == 0)
            return new(0, 0, 0, 0, 0, [], null, null, null);

        var gaps = new List<MeasurementGap>();
        for (var i = 1; i < minutes.Length; i++)
        {
            // DateTimeOffset subtraction uses elapsed time, so a daylight-saving
            // clock change is not accidentally reported as a missing hour.
            var missing = (int)(minutes[i].Time - minutes[i - 1].Time).TotalMinutes - 1;
            if (missing > 0)
                gaps.Add(new(minutes[i - 1].Time.AddMinutes(1), minutes[i].Time, missing));
        }

        return new(
            minutes.Length,
            minutes.Count(m => m.Eligible),
            minutes.Count(m => m.Exclusion.StartsWith("Aufwärmphase", StringComparison.Ordinal)),
            minutes.Count(m => !m.Eligible && !m.Exclusion.StartsWith("Aufwärmphase", StringComparison.Ordinal)),
            gaps.Sum(g => g.MissingMinutes),
            gaps,
            minutes[0].Time,
            minutes[^1].Time,
            minutes.LastOrDefault(m => m.Eligible)?.Time);
    }
}
