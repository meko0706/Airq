using AirQLive.Infrastructure;
using AirQLive.Core.Models;

namespace AirQLive.ViewModels;

public sealed class SensorCardViewModel(MetricOption option, string? title = null) : ObservableObject
{
    private double? _value;
    private string _status = "N/A";

    public Metric Metric => option.Metric;
    public string Title { get; } = title ?? option.Name;
    public string Unit => option.Unit;
    public string Accent => option.Accent;
    public int Decimals { get; init; } = option.Metric is Metric.Co2 or Metric.Voc or Metric.Nox ? 0 : 1;

    public string DisplayTitle => Title.StartsWith("TEMPERATUR", StringComparison.OrdinalIgnoreCase) ? "Temperatur"
        : Title.StartsWith("FEUCHTE", StringComparison.OrdinalIgnoreCase) ? "Feuchte" : Title;

    public string SourceLabel => Title.Contains("SCD40", StringComparison.OrdinalIgnoreCase) ? "SCD40 · intern"
        : Title.Contains("SEN55", StringComparison.OrdinalIgnoreCase) ? "SEN55 · im Gerät"
        : Title.StartsWith("PM", StringComparison.OrdinalIgnoreCase) ? "Feinstaub · SEN55"
        : Title is "VOC" or "NOx" ? "Relativer Index · SEN55" : "Kohlendioxid · SCD40";

    public string IconKind => DisplayTitle switch
    {
        "CO₂" => "co2",
        "VOC" => "voc",
        "NOx" => "nox",
        "Temperatur" => "thermometer",
        "Feuchte" => "humidity",
        _ => "particles"
    };

    public double? Value
    {
        get => _value;
        set
        {
            if (!SetProperty(ref _value, value)) return;
            OnPropertyChanged(nameof(DisplayValue));
            Status = value is null ? "N/A" : "LIVE";
        }
    }

    public string DisplayValue => Value is { } value && double.IsFinite(value)
        ? value.ToString(Decimals == 0 ? "0" : $"0.{new string('0', Decimals)}", System.Globalization.CultureInfo.CurrentCulture)
        : "—";

    public string StatusText => Status is "N/A" ? "Kein Messwert" : Status is "LIVE" ? "Live" : Status;

    public string Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusText));
        }
    }
}
