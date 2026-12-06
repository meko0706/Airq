using System.Globalization;
using AirQLive.Core.Models;
using AirQLive.Infrastructure;

namespace AirQLive.ViewModels;

public sealed class LiveMetricRowViewModel : ObservableObject
{
    private double? _value;
    private bool _isVisible = true;
    private readonly Action? _visibilityChanged;

    public LiveMetricRowViewModel(MetricOption option, Action? visibilityChanged = null)
    {
        Option = option;
        _visibilityChanged = visibilityChanged;
    }

    public MetricOption Option { get; }
    public string Name => Option.Name;
    public string Unit => Option.Unit;
    public string Accent => Option.Accent;
    public double? Value
    {
        get => _value;
        set
        {
            if (SetProperty(ref _value, value)) OnPropertyChanged(nameof(DisplayValue));
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (!SetProperty(ref _isVisible, value)) return;
            _visibilityChanged?.Invoke();
        }
    }

    public string DisplayValue => Value is { } value && double.IsFinite(value)
        ? value.ToString(Option.Metric is Metric.Co2 or Metric.Voc or Metric.Nox ? "0" : "0.0", CultureInfo.CurrentCulture)
        : "—";
}
