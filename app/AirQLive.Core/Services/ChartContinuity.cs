namespace AirQLive.Core.Services;

/// <summary>Prevents live charts from drawing or interpolating across lost measurements.</summary>
public static class ChartContinuity
{
    // The device normally provides several readings per minute. A longer gap
    // is shown openly instead of suggesting measurements in between.
    public static readonly TimeSpan MaximumGap = TimeSpan.FromSeconds(30);

    public static bool ShouldJoin(DateTimeOffset earlier, DateTimeOffset later) =>
        later > earlier && later - earlier <= MaximumGap;

    public static bool NearSample(DateTimeOffset sample, DateTimeOffset target) =>
        Math.Abs((sample - target).TotalMilliseconds) <= MaximumGap.TotalMilliseconds / 2;
}
