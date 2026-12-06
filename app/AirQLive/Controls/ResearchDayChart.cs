using AirQLive.Core.Services;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AirQLive.Core.Research;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace AirQLive.Controls;

/// <summary>A day of real minute samples, with explicit breaks for excluded or missing data.</summary>
public sealed class ResearchDayChart : FrameworkElement
{
    private readonly record struct Sample(DateTimeOffset Time, double Value, bool JoinPrevious);

    private static readonly CultureInfo SwissCulture = CultureInfo.GetCultureInfo("de-CH");
    private static readonly TimeZoneInfo SwissTimeZone = DailyChartHistory.SwissTimeZone;
    private static readonly Typeface ChartTypeface = new("Segoe UI");
    private static readonly Brush LabelBrush = FrozenBrush(174, 174, 178);
    private static readonly Brush TextBrush = FrozenBrush(245, 245, 247);
    private static readonly Brush DefaultAccent = FrozenBrush(48, 209, 88);
    private static readonly Brush TooltipBrush = FrozenBrush(38, 38, 40);
    private static readonly Pen GridPen = FrozenPen(FrozenBrush(65, 65, 67), 1);
    private static readonly Pen HoverPen = FrozenPen(FrozenBrush(133, 156, 185), 1);
    private static readonly Pen TooltipPen = FrozenPen(FrozenBrush(72, 72, 74), 1);

    public static readonly DependencyProperty MinutesProperty = DependencyProperty.Register(
        nameof(Minutes), typeof(IReadOnlyList<EvaluatedMinute>), typeof(ResearchDayChart),
        new FrameworkPropertyMetadata(Array.Empty<EvaluatedMinute>(), FrameworkPropertyMetadataOptions.AffectsRender, DataChanged));
    public static readonly DependencyProperty FeatureIndexProperty = DependencyProperty.Register(
        nameof(FeatureIndex), typeof(int), typeof(ResearchDayChart),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, DataChanged,
            (_, value) => Math.Clamp((int)value, 0, ResearchAnalysis.Keys.Length - 1)));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(ResearchDayChart),
        new FrameworkPropertyMetadata(DefaultAccent, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedStartProperty = DependencyProperty.Register(
        nameof(SelectedStart), typeof(DateTimeOffset?), typeof(ResearchDayChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedEndProperty = DependencyProperty.Register(
        nameof(SelectedEnd), typeof(DateTimeOffset?), typeof(ResearchDayChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<EvaluatedMinute> Minutes { get => (IReadOnlyList<EvaluatedMinute>)GetValue(MinutesProperty); set => SetValue(MinutesProperty, value); }
    public int FeatureIndex { get => (int)GetValue(FeatureIndexProperty); set => SetValue(FeatureIndexProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public DateTimeOffset? SelectedStart { get => (DateTimeOffset?)GetValue(SelectedStartProperty); set => SetValue(SelectedStartProperty, value); }
    public DateTimeOffset? SelectedEnd { get => (DateTimeOffset?)GetValue(SelectedEndProperty); set => SetValue(SelectedEndProperty, value); }

    private Sample[] _samples = [];
    private bool _dataDirty = true;
    private DateTimeOffset _start;
    private DateTimeOffset _end;
    private bool _oneMinute;
    private double _minimum;
    private double _maximum;
    private Point? _mouse;
    private Rect _plot;

    public ResearchDayChart()
    {
        SnapsToDevicePixels = true;
        MouseMove += (_, args) => { _mouse = args.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    private static void DataChanged(DependencyObject instance, DependencyPropertyChangedEventArgs args) =>
        ((ResearchDayChart)instance)._dataDirty = true;

    private void PrepareData()
    {
        _dataDirty = false;
        var minutes = Minutes;
        if (minutes is null || minutes.Count == 0)
        {
            _samples = [];
            return;
        }

        // Copy/sort only when the supplied day or channel changes, never for mouse movement.
        var ordered = minutes.OrderBy(item => item.Minute.Time).ToArray();
        _start = ordered[0].Minute.Time;
        _end = ordered[^1].Minute.Time;
        _oneMinute = _start == _end;
        var values = new List<Sample>(ordered.Length);
        DateTimeOffset? previous = null;
        var feature = FeatureIndex;
        foreach (var entry in ordered)
        {
            var minute = entry.Minute;
            if (!minute.Eligible || minute.Values.Length <= feature ||
                minute.Values[feature] is not { } value || !double.IsFinite(value))
            {
                previous = null;
                continue;
            }
            values.Add(new Sample(minute.Time, value,
                previous.HasValue && minute.Time - previous.Value == TimeSpan.FromMinutes(1)));
            previous = minute.Time;
        }
        _samples = values.ToArray();
        if (_samples.Length == 0) return;
        _minimum = _samples.Min(sample => sample.Value);
        _maximum = _samples.Max(sample => sample.Value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width,
        double.IsInfinity(availableSize.Height) ? 180 : Math.Min(180, availableSize.Height));

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth < 130 || ActualHeight < 80) return;
        if (_dataDirty) PrepareData();
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _plot = new Rect(49, 13, Math.Max(20, ActualWidth - 63), Math.Max(20, ActualHeight - 43));

        if (_samples.Length == 0)
        {
            var message = MakeText("Keine gültigen Messwerte für diesen Tag.", 12, LabelBrush);
            message.MaxTextWidth = Math.Max(40, ActualWidth - 24);
            drawing.DrawText(message, new Point(12, Math.Max(12, (ActualHeight - message.Height) / 2)));
            return;
        }

        // Work in scaled units so even finite extreme input cannot overflow an axis range.
        var scale = Math.Max(1, Math.Max(Math.Abs(_minimum), Math.Abs(_maximum)));
        var scaledMinimum = _minimum / scale;
        var scaledMaximum = _maximum / scale;
        var padding = Math.Max((scaledMaximum - scaledMinimum) * .12, Math.Max(.02, .5 / scale));
        var low = scaledMinimum - padding;
        var high = scaledMaximum + padding;
        if (_minimum >= 0) low = Math.Max(0, low);
        var span = Math.Max((_end - _start).TotalSeconds, 60);
        double X(DateTimeOffset time) => _oneMinute ? _plot.Left + _plot.Width / 2 :
            _plot.Left + (time - _start).TotalSeconds / span * _plot.Width;
        double Y(double value) => _plot.Bottom - (value / scale - low) / (high - low) * _plot.Height;
        var accent = Accent ?? DefaultAccent;

        if (SelectedStart is { } selectedStart && SelectedEnd is { } selectedEnd &&
            selectedEnd >= selectedStart && selectedEnd >= _start && selectedStart <= _end)
        {
            var left = Math.Max(_plot.Left, X(selectedStart));
            var right = Math.Min(_plot.Right, X(selectedEnd));
            // A single selected minute stays visible without suggesting a whole long event.
            if (right - left < 3)
            {
                left = Math.Max(_plot.Left, left - 1.5);
                right = Math.Min(_plot.Right, right + 1.5);
            }
            drawing.PushOpacity(.13);
            drawing.DrawRectangle(accent, null, new Rect(left, _plot.Top, Math.Max(0, right - left), _plot.Height));
            drawing.Pop();
        }

        for (var tick = 0; tick <= 3; tick++)
        {
            var y = _plot.Top + _plot.Height * tick / 3;
            drawing.DrawLine(GridPen, new Point(_plot.Left, y), new Point(_plot.Right, y));
            var value = (high - (high - low) * tick / 3) * scale;
            var label = MakeText(FormatValue(value), 10, LabelBrush);
            drawing.DrawText(label, new Point(Math.Max(0, _plot.Left - label.Width - 8), y - label.Height / 2));
        }

        var timeTicks = _oneMinute ? 0 : (int)Math.Min(_plot.Width >= 470 ? 4 : 2, Math.Max(1, Math.Floor(span / 60)));
        for (var tick = 0; tick <= timeTicks; tick++)
        {
            var fraction = timeTicks == 0 ? .5 : (double)tick / timeTicks;
            var time = timeTicks == 0 ? _start : _start.AddSeconds(span * fraction);
            var label = MakeText(Clock(time), 10, LabelBrush);
            var x = _plot.Left + _plot.Width * fraction;
            drawing.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, _plot.Left, _plot.Right - label.Width), _plot.Bottom + 8));
        }

        var path = new StreamGeometry();
        using (var context = path.Open())
        {
            foreach (var sample in _samples)
            {
                var location = new Point(X(sample.Time), Y(sample.Value));
                if (sample.JoinPrevious) context.LineTo(location, true, false);
                else context.BeginFigure(location, false, false);
            }
        }
        path.Freeze();
        drawing.PushClip(new RectangleGeometry(_plot));
        drawing.DrawGeometry(null, new Pen(accent, 2) { LineJoin = PenLineJoin.Round }, path);
        for (var index = 0; index < _samples.Length; index++)
            if (!_samples[index].JoinPrevious && (index == _samples.Length - 1 || !_samples[index + 1].JoinPrevious))
                drawing.DrawEllipse(accent, null, new Point(X(_samples[index].Time), Y(_samples[index].Value)), 2.8, 2.8);
        drawing.Pop();

        if (_mouse is not { } mouse || !_plot.Contains(mouse)) return;
        var target = _oneMinute ? _start : _start.AddSeconds(span * (mouse.X - _plot.Left) / _plot.Width);
        var closest = FindNearest(target);
        var px = X(closest.Time);
        // Require both a nearby real minute and a small on-screen hit area: no invented value in a gap.
        if (Math.Abs(px - mouse.X) > 12 || Math.Abs((closest.Time - target).TotalSeconds) > 40) return;
        var py = Y(closest.Value);
        drawing.DrawLine(HoverPen, new Point(px, _plot.Top), new Point(px, _plot.Bottom));
        drawing.DrawEllipse(accent, new Pen(TextBrush, 1.3), new Point(px, py), 4, 4);
        var tooltip = MakeText($"{Clock(closest.Time)} Uhr · {FormatValue(closest.Value)} {ResearchAnalysis.Units[FeatureIndex]}", 12, TextBrush);
        tooltip.MaxTextWidth = Math.Max(40, ActualWidth - 32);
        var tooltipWidth = tooltip.Width + 18;
        var tooltipHeight = tooltip.Height + 12;
        var tx = Math.Clamp(px - tooltipWidth / 2, 2, Math.Max(2, ActualWidth - tooltipWidth - 2));
        var ty = Math.Max(2, py - tooltipHeight - 11);
        drawing.DrawRoundedRectangle(TooltipBrush, TooltipPen, new Rect(tx, ty, tooltipWidth, tooltipHeight), 9, 9);
        drawing.DrawText(tooltip, new Point(tx + 9, ty + 6));
    }

    private Sample FindNearest(DateTimeOffset target)
    {
        var low = 0;
        var high = _samples.Length - 1;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (_samples[middle].Time < target) low = middle + 1;
            else high = middle;
        }
        if (low > 0 && Math.Abs((_samples[low - 1].Time - target).Ticks) <= Math.Abs((_samples[low].Time - target).Ticks)) low--;
        return _samples[low];
    }

    private FormattedText MakeText(string text, double size, Brush brush) => new(text, SwissCulture,
        System.Windows.FlowDirection.LeftToRight, ChartTypeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static string FormatValue(double value) => !double.IsFinite(value) ? "–" :
        value.ToString(Math.Abs(value) >= 100000 ? "0.##E+0" : Math.Abs(value) >= 100 ? "0" : "0.#", SwissCulture);
    private static string Clock(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, SwissTimeZone).ToString("HH:mm", SwissCulture);
    private static Brush FrozenBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
    private static Pen FrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}
