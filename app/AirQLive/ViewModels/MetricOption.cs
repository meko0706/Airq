using AirQLive.Core.Models;

namespace AirQLive.ViewModels;

public sealed record MetricOption(Metric Metric, string Name, string Unit, string Accent)
{
    public override string ToString() => Name;
}
