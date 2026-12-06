namespace AirQLive.Core.Services;

public static class ConnectionHealth
{
    public static readonly TimeSpan SensorFreshness = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan SilentReconnectAfter = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan ReconnectSpacing = TimeSpan.FromSeconds(30);

    public static bool IsFresh(DateTimeOffset? lastReading, DateTimeOffset now) =>
        lastReading is { } last && now - last <= SensorFreshness;

    public static string SensorSummary(DateTimeOffset? connectedAt, DateTimeOffset? scd40At,
        DateTimeOffset? sen55At, DateTimeOffset now)
    {
        var scd40Fresh = IsFresh(scd40At, now);
        var sen55Fresh = IsFresh(sen55At, now);
        if (scd40Fresh && sen55Fresh) return "OK";
        if (scd40Fresh || sen55Fresh) return "TEILDATEN";
        return connectedAt is { } connected && now - connected < SensorFreshness
            ? "STARTPHASE" : "DATEN FEHLEN";
    }

    public static bool ShouldReconnectSilent(DateTimeOffset? connectedAt, DateTimeOffset? lastReading,
        DateTimeOffset lastAttempt, DateTimeOffset now)
    {
        if (connectedAt is not { } connected) return false;
        var lastActivity = lastReading is { } reading && reading > connected ? reading : connected;
        return now - lastActivity >= SilentReconnectAfter && now - lastAttempt >= ReconnectSpacing;
    }
}
