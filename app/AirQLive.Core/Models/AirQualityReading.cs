namespace AirQLive.Core.Models;

public enum Metric
{
    Co2,
    Pm1,
    Pm2_5,
    Pm4,
    Pm10,
    Voc,
    Nox,
    Temperature,
    Humidity,
    OutdoorTemperature,
    OutdoorHumidity
}

public enum AirQConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Lost,
    Error,
    Demo
}

public sealed class AirQualityReading
{
    public DateTimeOffset ReceivedTimestamp { get; init; }
    public DateTimeOffset? DeviceTimestamp { get; init; }
    public long Sequence { get; init; }
    public double? Co2 { get; init; }
    public double? Pm1 { get; init; }
    public double? Pm2_5 { get; init; }
    public double? Pm4 { get; init; }
    public double? Pm10 { get; init; }
    public double? Voc { get; init; }
    public double? Nox { get; init; }
    public double? Temperature { get; init; }
    public double? Humidity { get; init; }
    public double? OutdoorTemperature { get; init; }
    public double? OutdoorHumidity { get; init; }
    public string SensorStatus { get; init; } = "normal";
    public AirQConnectionState ConnectionStatus { get; init; }

    public double? Get(Metric metric) => metric switch
    {
        Metric.Co2 => Co2,
        Metric.Pm1 => Pm1,
        Metric.Pm2_5 => Pm2_5,
        Metric.Pm4 => Pm4,
        Metric.Pm10 => Pm10,
        Metric.Voc => Voc,
        Metric.Nox => Nox,
        Metric.Temperature => Temperature,
        Metric.Humidity => Humidity,
        Metric.OutdoorTemperature => OutdoorTemperature,
        Metric.OutdoorHumidity => OutdoorHumidity,
        _ => null
    };
}

public sealed class ReadingPatch
{
    public DateTimeOffset ReceivedTimestamp { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? DeviceTimestamp { get; set; }
    public Dictionary<Metric, double?> Values { get; } = new();
    public bool ContainsScd40Data { get; set; }
    public bool ContainsSen55Data { get; set; }

    public bool HasValues => Values.Count > 0;
}

public readonly record struct ChartPoint(DateTimeOffset Timestamp, double Value);

public sealed record ChartSeries(string Name, string Unit, string Accent, IReadOnlyList<ChartPoint> Points);

public readonly record struct MetricStatistics(double Current, double Minimum, double Average, double Maximum, long Count);
