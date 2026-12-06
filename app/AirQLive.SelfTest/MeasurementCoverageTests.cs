using AirQLive.Core.Research;

internal static class MeasurementCoverageTests
{
    public static void Run(Action<bool, string> check)
    {
        var morning = new DateTimeOffset(2026, 9, 25, 8, 0, 0, TimeSpan.FromHours(2));
        static EvaluatedMinute At(DateTimeOffset time, bool eligible, string exclusion = "") =>
            new(new MinuteSample(time, new double?[6], 3, eligible, exclusion), null, null, null, null, null, "");

        var coverage = MeasurementCoverage.From(new ResearchResult
        {
            Minutes =
            [
                At(morning, true),
                At(morning.AddMinutes(1), false, "Aufwärmphase (15 min)"),
                At(morning.AddMinutes(5), false, "Zu wenige vollständige Messungen (mind. 3/min)"),
                At(morning.AddMinutes(6), true)
            ]
        });
        check(coverage.ObservedMinutes == 4 && coverage.EligibleMinutes == 2 &&
              coverage.WarmupMinutes == 1 && coverage.IncompleteMinutes == 1 &&
              coverage.MissingMinutes == 3 && coverage.Gaps.Count == 1 &&
              coverage.LongestGap?.Start == morning.AddMinutes(2) &&
              coverage.LongestGap?.End == morning.AddMinutes(5) &&
              coverage.LastEligibleMinute == morning.AddMinutes(6),
            "Datenqualität trennt Messlücke, Aufwärmphase und unvollständige Minuten");

        var empty = MeasurementCoverage.From(new ResearchResult());
        check(empty.ObservedMinutes == 0 && empty.Gaps.Count == 0 && empty.LastEligibleMinute is null,
            "Datenqualität zeigt ohne Messminuten keine erfundene Lücke");

        // The Swiss spring clock change skips from 01:59 to 03:00, but only
        // one real minute elapsed. It must not look like a missing hour.
        var beforeChange = new DateTimeOffset(2026, 3, 29, 1, 59, 0, TimeSpan.FromHours(1));
        var afterChange = new DateTimeOffset(2026, 3, 29, 3, 0, 0, TimeSpan.FromHours(2));
        var dst = MeasurementCoverage.From(new ResearchResult
        {
            Minutes = [At(beforeChange, true), At(afterChange, true)]
        });
        check(dst.MissingMinutes == 0 && dst.Gaps.Count == 0,
            "Zeitumstellung wird nicht als Messlücke gezählt");
    }
}
