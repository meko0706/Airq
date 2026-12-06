using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AirQLive.Core.Models;
using AirQLive.Core.Services;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brush = System.Windows.Media.Brush;
using Pen = System.Windows.Media.Pen;
using WpfFlowDirection = System.Windows.FlowDirection;

namespace AirQLive.Controls;

public sealed class MultiTimelineChart : FrameworkElement
{
    private static readonly TimeZoneInfo SwissTimeZone = DailyChartHistory.SwissTimeZone;
    private Point? _mouse;
    private Rect _plotRect;
    private string? _hoveredSeriesName;

    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(IReadOnlyList<ChartSeries>), typeof(MultiTimelineChart),
        new FrameworkPropertyMetadata(Array.Empty<ChartSeries>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RangeStartProperty = DependencyProperty.Register(
        nameof(RangeStart), typeof(DateTimeOffset?), typeof(MultiTimelineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RangeEndProperty = DependencyProperty.Register(
        nameof(RangeEnd), typeof(DateTimeOffset?), typeof(MultiTimelineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<ChartSeries> Series
    {
        get => (IReadOnlyList<ChartSeries>)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }
    public DateTimeOffset? RangeStart { get => (DateTimeOffset?)GetValue(RangeStartProperty); set => SetValue(RangeStartProperty, value); }
    public DateTimeOffset? RangeEnd { get => (DateTimeOffset?)GetValue(RangeEndProperty); set => SetValue(RangeEndProperty, value); }

    public MultiTimelineChart()
    {
        SnapsToDevicePixels = true;
        Cursor = System.Windows.Input.Cursors.Cross;
        MouseMove += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; _hoveredSeriesName = null; InvalidateVisual(); };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth < 100 || ActualHeight < 100) return;

        var allSeries = (Series ?? Array.Empty<ChartSeries>()).Where(series => series.Points.Count > 0).ToArray();
        _plotRect = new Rect(58, 14, Math.Max(20, ActualWidth - 76), Math.Max(20, ActualHeight - 52));
        var typeface = new Typeface("Segoe UI");
        var labelBrush = new SolidColorBrush(Color.FromRgb(174, 174, 178));
        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(65, 65, 67)), 1);

        for (var i = 0; i <= 4; i++)
        {
            var y = _plotRect.Top + _plotRect.Height * i / 4;
            var x = _plotRect.Left + _plotRect.Width * i / 4;
            dc.DrawLine(gridPen, new Point(_plotRect.Left, y), new Point(_plotRect.Right, y));
            dc.DrawLine(gridPen, new Point(x, _plotRect.Top), new Point(x, _plotRect.Bottom));
        }

        var hasRange = RangeStart.HasValue && RangeEnd.HasValue && RangeEnd.Value > RangeStart.Value;
        if (hasRange) DrawTimeAxis(dc, RangeStart!.Value, RangeEnd!.Value, true, labelBrush, typeface);
        if (allSeries.Length == 0)
        {
            DrawText(dc, "Warte auf Messwerte …", 13, labelBrush, new Point(_plotRect.Left + 16, _plotRect.Top + 18), typeface);
            return;
        }

        var points = allSeries.SelectMany(series => series.Points).ToArray();
        var minTime = hasRange ? RangeStart!.Value : points.Min(point => point.Timestamp);
        var maxTime = hasRange ? RangeEnd!.Value : points.Max(point => point.Timestamp);
        if (maxTime <= minTime) maxTime = minTime.AddSeconds(1);
        var multi = allSeries.Length > 1;

        var overallMin = points.Min(point => point.Value);
        var overallMax = points.Max(point => point.Value);
        var overallPadding = Math.Max((overallMax - overallMin) * 0.15, Math.Max(Math.Abs(overallMax) * 0.03, 0.5));
        overallMin -= overallPadding;
        overallMax += overallPadding;
        if (overallMin < 0 && points.All(point => point.Value >= 0)) overallMin = 0;

        for (var i = 0; i <= 4; i++)
        {
            var label = multi
                ? $"{100 - i * 25}%"
                : (overallMax - (overallMax - overallMin) * i / 4).ToString(overallMax >= 100 ? "0" : "0.0", CultureInfo.CurrentCulture);
            DrawText(dc, label, 10, labelBrush, new Point(4, _plotRect.Top + _plotRect.Height * i / 4 - 7), typeface);
        }

        if (!hasRange) DrawTimeAxis(dc, minTime, maxTime, false, labelBrush, typeface);

        double X(DateTimeOffset time) => _plotRect.Left + (time - minTime).TotalMilliseconds / (maxTime - minTime).TotalMilliseconds * _plotRect.Width;

        (double Min, double Max) ValueRange(ChartSeries series)
        {
            var min = multi ? series.Points.Min(point => point.Value) : overallMin;
            var max = multi ? series.Points.Max(point => point.Value) : overallMax;
            if (Math.Abs(max - min) < 0.0001)
            {
                var pad = Math.Max(Math.Abs(max) * 0.05, 0.5);
                min -= pad;
                max += pad;
            }
            return (min, max);
        }

        // A day contains thousands of samples. Find each value range once per frame,
        // rather than scanning the whole series for every plotted point.
        var valueRanges = allSeries.ToDictionary(series => series, ValueRange);

        double Y(ChartSeries series, double value)
        {
            var range = valueRanges[series];
            return _plotRect.Bottom - (value - range.Min) / (range.Max - range.Min) * _plotRect.Height;
        }

        ChartSeries? hoveredSeries = null;
        DateTimeOffset hoveredTimestamp = default;
        double hoveredValue = 0;
        double hoveredY = 0;
        if (_mouse is { } hoverMouse && _plotRect.Contains(hoverMouse))
        {
            var ratio = Math.Clamp((hoverMouse.X - _plotRect.Left) / _plotRect.Width, 0, 1);
            var target = minTime + TimeSpan.FromMilliseconds((maxTime - minTime).TotalMilliseconds * ratio);

            (double Value, DateTimeOffset Timestamp)? ValueAt(ChartSeries series)
            {
                var seriesPoints = series.Points;
                if (hasRange && (target < seriesPoints[0].Timestamp || target > seriesPoints[^1].Timestamp)) return null;
                if (target <= seriesPoints[0].Timestamp)
                    return ChartContinuity.NearSample(seriesPoints[0].Timestamp, target)
                        ? (seriesPoints[0].Value, seriesPoints[0].Timestamp) : null;
                if (target >= seriesPoints[^1].Timestamp)
                    return ChartContinuity.NearSample(seriesPoints[^1].Timestamp, target)
                        ? (seriesPoints[^1].Value, seriesPoints[^1].Timestamp) : null;

                var low = 0;
                var high = seriesPoints.Count - 1;
                while (high - low > 1)
                {
                    var middle = (low + high) / 2;
                    if (seriesPoints[middle].Timestamp <= target) low = middle;
                    else high = middle;
                }

                var left = seriesPoints[low];
                var right = seriesPoints[high];
                if (!ChartContinuity.ShouldJoin(left.Timestamp, right.Timestamp))
                {
                    if (hasRange)
                        return target == left.Timestamp ? (left.Value, left.Timestamp) :
                            target == right.Timestamp ? (right.Value, right.Timestamp) : null;
                    var nearest = target - left.Timestamp <= right.Timestamp - target ? left : right;
                    return ChartContinuity.NearSample(nearest.Timestamp, target)
                        ? (nearest.Value, nearest.Timestamp) : null;
                }
                var duration = (right.Timestamp - left.Timestamp).TotalMilliseconds;
                var segmentRatio = duration <= 0 ? 0 : Math.Clamp((target - left.Timestamp).TotalMilliseconds / duration, 0, 1);
                return (left.Value + (right.Value - left.Value) * segmentRatio, target);
            }

            var candidates = allSeries
                .Where(series => series.Points.Count > 0)
                .Select(series => (Series: series, Sample: ValueAt(series)))
                .Where(item => item.Sample.HasValue)
                .Select(item =>
                {
                    var sample = item.Sample!.Value;
                    var y = Y(item.Series, sample.Value);
                    return (item.Series, sample.Value, sample.Timestamp, Y: y, Distance: Math.Abs(y - hoverMouse.Y));
                })
                .OrderBy(item => item.Distance)
                .ToArray();
            var closest = candidates.FirstOrDefault();
            var previous = _hoveredSeriesName is null
                ? default
                : candidates.FirstOrDefault(item => item.Series.Name == _hoveredSeriesName);
            const double hitRadius = 68;
            var chosen = previous.Series is not null && previous.Distance <= Math.Min(hitRadius, closest.Distance + 14)
                ? previous
                : closest;
            if (chosen.Series is not null && chosen.Distance <= hitRadius)
            {
                hoveredSeries = chosen.Series;
                hoveredTimestamp = chosen.Timestamp;
                hoveredValue = chosen.Value;
                hoveredY = chosen.Y;
                _hoveredSeriesName = chosen.Series.Name;
            }
            else _hoveredSeriesName = null;
        }

        dc.PushClip(new RectangleGeometry(_plotRect));
        foreach (var series in allSeries)
        {
            var color = (Color)ColorConverter.ConvertFromString(series.Accent);
            if (hoveredSeries is not null && !ReferenceEquals(series, hoveredSeries)) color = Color.FromArgb(70, color.R, color.G, color.B);
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(X(series.Points[0].Timestamp), Y(series, series.Points[0].Value)), false, false);
                for (var i = 1; i < series.Points.Count; i++)
                {
                    var point = new Point(X(series.Points[i].Timestamp), Y(series, series.Points[i].Value));
                    if (ChartContinuity.ShouldJoin(series.Points[i - 1].Timestamp, series.Points[i].Timestamp))
                        context.LineTo(point, true, false);
                    else context.BeginFigure(point, false, false);
                }
            }
            geometry.Freeze();
            var thickness = ReferenceEquals(series, hoveredSeries) ? 3.5 : multi ? 1.8 : 2.3;
            if (ReferenceEquals(series, hoveredSeries))
            {
                var glowColor = Color.FromArgb(48, color.R, color.G, color.B);
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(glowColor), 12) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geometry);
            }
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(color), thickness) { LineJoin = PenLineJoin.Round }, geometry);
            for (var i = 0; i < series.Points.Count; i++)
                if ((i == 0 || !ChartContinuity.ShouldJoin(series.Points[i - 1].Timestamp, series.Points[i].Timestamp)) &&
                    (i == series.Points.Count - 1 || !ChartContinuity.ShouldJoin(series.Points[i].Timestamp, series.Points[i + 1].Timestamp)))
                    dc.DrawEllipse(new SolidColorBrush(color), null,
                        new Point(X(series.Points[i].Timestamp), Y(series, series.Points[i].Value)), 2.5, 2.5);
        }

        if (hoveredSeries is not null && _mouse is { } mouse)
        {
            var px = X(hoveredTimestamp);
            var py = hoveredY;
            var highlightColor = (Color)ColorConverter.ConvertFromString(hoveredSeries.Accent);
            var highlightBrush = new SolidColorBrush(highlightColor);
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, 174, 174, 178)), 1), new Point(px, _plotRect.Top), new Point(px, _plotRect.Bottom));
            dc.DrawEllipse(highlightBrush, new Pen(new SolidColorBrush(Color.FromRgb(245, 245, 247)), 1.5), new Point(px, py), 5, 5);
            dc.Pop();

            var tooltipTime = hasRange ? TimeZoneInfo.ConvertTime(hoveredTimestamp, SwissTimeZone) : hoveredTimestamp;
            var tooltip = $"{hoveredSeries.Name}\n{hoveredValue:0.##} {hoveredSeries.Unit}\n{tooltipTime:HH:mm:ss}";
            var formatted = FormatText(tooltip, 12, new SolidColorBrush(Color.FromRgb(245, 245, 247)), typeface);
            var tx = Math.Clamp(px + 12, _plotRect.Left, Math.Max(_plotRect.Left, _plotRect.Right - formatted.Width - 24));
            var ty = Math.Clamp(py - formatted.Height / 2, _plotRect.Top, Math.Max(_plotRect.Top, _plotRect.Bottom - formatted.Height - 18));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(38, 38, 40)), new Pen(new SolidColorBrush(Color.FromRgb(72, 72, 74)), 1), new Rect(tx, ty, formatted.Width + 20, formatted.Height + 14), 9, 9);
            dc.DrawText(formatted, new Point(tx + 10, ty + 7));
            return;
        }
        dc.Pop();
    }

    private void DrawTimeAxis(DrawingContext dc, DateTimeOffset start, DateTimeOffset end, bool bounded, Brush brush, Typeface typeface)
    {
        var divisions = bounded ? 4 : 1;
        for (var tick = 0; tick <= divisions; tick++)
        {
            var fraction = (double)tick / divisions;
            var time = start.AddTicks((long)((end - start).Ticks * fraction));
            var local = bounded ? TimeZoneInfo.ConvertTime(time, SwissTimeZone).DateTime : time.LocalDateTime;
            var label = FormatText(local.ToString("HH:mm"), 10, brush, typeface);
            var x = _plotRect.Left + _plotRect.Width * fraction;
            dc.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, _plotRect.Left,
                Math.Max(_plotRect.Left, _plotRect.Right - label.Width)), _plotRect.Bottom + 8));
        }
    }


    private FormattedText FormatText(string text, double size, Brush brush, Typeface typeface) =>
        new(text, CultureInfo.CurrentCulture, WpfFlowDirection.LeftToRight, typeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void DrawText(DrawingContext dc, string text, double size, Brush brush, Point point, Typeface typeface) =>
        dc.DrawText(FormatText(text, size, brush, typeface), point);
}
