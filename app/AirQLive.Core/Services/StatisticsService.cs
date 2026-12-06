using AirQLive.Core.Models;

namespace AirQLive.Core.Services;

public sealed class StatisticsService
{
    private readonly object _gate = new();
    private readonly Dictionary<Metric, Accumulator> _values = Enum.GetValues<Metric>()
        .ToDictionary(metric => metric, _ => new Accumulator());

    public void Add(AirQualityReading reading)
    {
        lock (_gate)
        {
            foreach (var metric in Enum.GetValues<Metric>())
            {
                var value = reading.Get(metric);
                if (value is { } number && double.IsFinite(number)) _values[metric].Add(number);
            }
        }
    }

    public MetricStatistics? Get(Metric metric)
    {
        lock (_gate) return _values[metric].Snapshot();
    }

    public void Reset()
    {
        lock (_gate)
        {
            foreach (var item in _values.Values) item.Reset();
        }
    }

    public static AirQualityReading? CalculateAverage(IEnumerable<AirQualityReading> source, DateTimeOffset from, DateTimeOffset to)
    {
        var readings = source.Where(x => x.ReceivedTimestamp >= from && x.ReceivedTimestamp < to).ToArray();
        if (readings.Length == 0) return null;

        static double? Average(AirQualityReading[] rows, Func<AirQualityReading, double?> select)
        {
            var values = rows.Select(select).Where(x => x is { } v && double.IsFinite(v)).Select(x => x!.Value).ToArray();
            return values.Length == 0 ? null : values.Average();
        }

        return new AirQualityReading
        {
            ReceivedTimestamp = to,
            Sequence = readings[^1].Sequence,
            Co2 = Average(readings, x => x.Co2),
            Pm1 = Average(readings, x => x.Pm1),
            Pm2_5 = Average(readings, x => x.Pm2_5),
            Pm4 = Average(readings, x => x.Pm4),
            Pm10 = Average(readings, x => x.Pm10),
            Voc = Average(readings, x => x.Voc),
            Nox = Average(readings, x => x.Nox),
            Temperature = Average(readings, x => x.Temperature),
            Humidity = Average(readings, x => x.Humidity),
            OutdoorTemperature = Average(readings, x => x.OutdoorTemperature),
            OutdoorHumidity = Average(readings, x => x.OutdoorHumidity),
            SensorStatus = "30_minute_average",
            ConnectionStatus = readings[^1].ConnectionStatus
        };
    }

    private sealed class Accumulator
    {
        private double _sum;
        private double _min = double.PositiveInfinity;
        private double _max = double.NegativeInfinity;
        private double _current;
        private long _count;

        public void Add(double value)
        {
            _current = value;
            _sum += value;
            _min = Math.Min(_min, value);
            _max = Math.Max(_max, value);
            _count++;
        }

        public MetricStatistics? Snapshot() => _count == 0
            ? null
            : new MetricStatistics(_current, _min, _sum / _count, _max, _count);

        public void Reset()
        {
            _sum = 0;
            _min = double.PositiveInfinity;
            _max = double.NegativeInfinity;
            _current = 0;
            _count = 0;
        }
    }
}
