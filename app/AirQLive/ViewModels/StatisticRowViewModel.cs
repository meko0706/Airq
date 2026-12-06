using AirQLive.Core.Models;
using AirQLive.Infrastructure;

namespace AirQLive.ViewModels;

public sealed class StatisticRowViewModel(string name, string unit, Metric metric) : ObservableObject
{
    private string _current = "—";
    private string _minimum = "—";
    private string _average = "—";
    private string _maximum = "—";
    private string _average30 = "—";

    public string Name { get; } = name;
    public string Unit { get; } = unit;
    public Metric Metric { get; } = metric;
    public string Current { get => _current; private set => SetProperty(ref _current, value); }
    public string Minimum { get => _minimum; private set => SetProperty(ref _minimum, value); }
    public string Average { get => _average; private set => SetProperty(ref _average, value); }
    public string Maximum { get => _maximum; private set => SetProperty(ref _maximum, value); }
    public string Average30 { get => _average30; private set => SetProperty(ref _average30, value); }

    public void Update(MetricStatistics? statistics, double? average30, double? current)
    {
        string Format(double? value) => value is { } number ? number.ToString(Metric is Metric.Co2 or Metric.Voc or Metric.Nox ? "0" : "0.0") : "—";
        Current = Format(current);
        Minimum = Format(statistics?.Minimum);
        Average = Format(statistics?.Average);
        Maximum = Format(statistics?.Maximum);
        Average30 = Format(average30);
    }
}
