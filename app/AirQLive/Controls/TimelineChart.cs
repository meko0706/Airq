using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AirQLive.Core.Models;
using AirQLive.Core.Services;
using Point = System.Windows.Point;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Brushes = System.Windows.Media.Brushes;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace AirQLive.Controls;

public sealed class TimelineChart : FrameworkElement
{
    private static readonly TimeZoneInfo SwissTimeZone = DailyChartHistory.SwissTimeZone;
    private System.Windows.Point? _mouse;
    private Rect _plotRect;

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<ChartPoint>), typeof(TimelineChart), new FrameworkPropertyMetadata(Array.Empty<ChartPoint>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(string), typeof(TimelineChart), new FrameworkPropertyMetadata("#6EDBC5", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(nameof(Unit), typeof(string), typeof(TimelineChart), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RangeStartProperty = DependencyProperty.Register(nameof(RangeStart), typeof(DateTimeOffset?), typeof(TimelineChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RangeEndProperty = DependencyProperty.Register(nameof(RangeEnd), typeof(DateTimeOffset?), typeof(TimelineChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<ChartPoint> Points { get => (IReadOnlyList<ChartPoint>)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public string Accent { get => (string)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public DateTimeOffset? RangeStart { get => (DateTimeOffset?)GetValue(RangeStartProperty); set => SetValue(RangeStartProperty, value); }
    public DateTimeOffset? RangeEnd { get => (DateTimeOffset?)GetValue(RangeEndProperty); set => SetValue(RangeEndProperty, value); }

    public TimelineChart()
    {
        SnapsToDevicePixels = true;
        MouseMove += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 100 || height < 80) return;
        _plotRect = new Rect(58, 16, Math.Max(20, width - 76), Math.Max(20, height - 54));
        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(65, 65, 67)), 1);
        var labelBrush = new SolidColorBrush(Color.FromRgb(174, 174, 178));
        var typeface = new Typeface("Segoe UI");
        for (var i = 0; i <= 4; i++)
        {
            var y = _plotRect.Top + _plotRect.Height * i / 4;
            dc.DrawLine(gridPen, new Point(_plotRect.Left, y), new Point(_plotRect.Right, y));
            var x = _plotRect.Left + _plotRect.Width * i / 4;
            dc.DrawLine(gridPen, new Point(x, _plotRect.Top), new Point(x, _plotRect.Bottom));
        }

        var points = Points ?? Array.Empty<ChartPoint>();
        var hasRange = RangeStart.HasValue && RangeEnd.HasValue && RangeEnd.Value > RangeStart.Value;
        if (hasRange) DrawTimeAxis(dc, RangeStart!.Value, RangeEnd!.Value, true, labelBrush, typeface);
        if (points.Count == 0)
        {
            DrawText(dc, "Warte auf Messwerte …", 13, labelBrush, new Point(_plotRect.Left + 16, _plotRect.Top + 18), typeface);
            return;
        }

        var minTime = hasRange ? RangeStart!.Value : points[0].Timestamp;
        var maxTime = hasRange ? RangeEnd!.Value : points[^1].Timestamp;
        if (maxTime <= minTime) maxTime = minTime.AddSeconds(1);
        var minValue = points.Min(p => p.Value);
        var maxValue = points.Max(p => p.Value);
        var padding = Math.Max((maxValue - minValue) * 0.15, Math.Max(Math.Abs(maxValue) * 0.03, 0.5));
        minValue -= padding;
        maxValue += padding;
        if (minValue < 0 && points.All(x => x.Value >= 0)) minValue = 0;

        for (var i = 0; i <= 4; i++)
        {
            var value = maxValue - (maxValue - minValue) * i / 4;
            DrawText(dc, value.ToString(maxValue >= 100 ? "0" : "0.0", CultureInfo.CurrentCulture), 10, labelBrush, new Point(4, _plotRect.Top + _plotRect.Height * i / 4 - 7), typeface);
        }
        if (!hasRange) DrawTimeAxis(dc, minTime, maxTime, false, labelBrush, typeface);

        double X(DateTimeOffset time) => _plotRect.Left + (time - minTime).TotalMilliseconds / (maxTime - minTime).TotalMilliseconds * _plotRect.Width;
        double Y(double value) => _plotRect.Bottom - (value - minValue) / (maxValue - minValue) * _plotRect.Height;

        var color = (Color)ColorConverter.ConvertFromString(Accent);
        var stroke = new SolidColorBrush(color);
        var lineGeometry = new StreamGeometry();
        using (var context = lineGeometry.Open())
        {
            context.BeginFigure(new Point(X(points[0].Timestamp), Y(points[0].Value)), false, false);
            for (var i = 1; i < points.Count; i++)
            {
                var point = new Point(X(points[i].Timestamp), Y(points[i].Value));
                if (ChartContinuity.ShouldJoin(points[i - 1].Timestamp, points[i].Timestamp))
                    context.LineTo(point, true, false);
                else context.BeginFigure(point, false, false);
            }
        }
        lineGeometry.Freeze();
        dc.PushClip(new RectangleGeometry(_plotRect));
        dc.DrawGeometry(null, new Pen(stroke, 2.2) { LineJoin = PenLineJoin.Round }, lineGeometry);
        for (var i = 0; i < points.Count; i++)
            if ((i == 0 || !ChartContinuity.ShouldJoin(points[i - 1].Timestamp, points[i].Timestamp)) &&
                (i == points.Count - 1 || !ChartContinuity.ShouldJoin(points[i].Timestamp, points[i + 1].Timestamp)))
                dc.DrawEllipse(stroke, null, new Point(X(points[i].Timestamp), Y(points[i].Value)), 2.5, 2.5);

        if (_mouse is { } mouse && _plotRect.Contains(mouse))
        {
            var ratio = Math.Clamp((mouse.X - _plotRect.Left) / _plotRect.Width, 0, 1);
            var target = minTime + TimeSpan.FromMilliseconds((maxTime - minTime).TotalMilliseconds * ratio);
            if (hasRange && !HasMeasurementAt(points, target)) { dc.Pop(); return; }
            var closest = points.MinBy(p => Math.Abs((p.Timestamp - target).TotalMilliseconds));
            if (!ChartContinuity.NearSample(closest.Timestamp, target)) { dc.Pop(); return; }
            var px = X(closest.Timestamp);
            var py = Y(closest.Value);
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, 174, 174, 178)), 1), new Point(px, _plotRect.Top), new Point(px, _plotRect.Bottom));
            dc.DrawEllipse(stroke, new Pen(new SolidColorBrush(Color.FromRgb(245, 245, 247)), 1.5), new Point(px, py), 4.5, 4.5);
            dc.Pop();

            var tooltipTime = hasRange ? TimeZoneInfo.ConvertTime(closest.Timestamp, SwissTimeZone) : closest.Timestamp;
            var tooltipText = $"{tooltipTime:HH:mm:ss}\n{closest.Value:0.##} {Unit}";
            var formatted = new FormattedText(tooltipText, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 12, new SolidColorBrush(Color.FromRgb(245, 245, 247)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var tx = Math.Min(Math.Max(px - formatted.Width / 2, _plotRect.Left), _plotRect.Right - formatted.Width - 20);
            var ty = Math.Max(_plotRect.Top, py - formatted.Height - 30);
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
            var label = new FormattedText(local.ToString("HH:mm"), CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, typeface, 10, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var x = _plotRect.Left + _plotRect.Width * fraction;
            dc.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, _plotRect.Left,
                Math.Max(_plotRect.Left, _plotRect.Right - label.Width)), _plotRect.Bottom + 8));
        }
    }

    private static bool HasMeasurementAt(IReadOnlyList<ChartPoint> points, DateTimeOffset target)
    {
        if (target < points[0].Timestamp || target > points[^1].Timestamp) return false;
        var low = 0;
        var high = points.Count - 1;
        while (high - low > 1)
        {
            var middle = low + (high - low) / 2;
            if (points[middle].Timestamp <= target) low = middle;
            else high = middle;
        }
        return target == points[low].Timestamp || target == points[high].Timestamp ||
            ChartContinuity.ShouldJoin(points[low].Timestamp, points[high].Timestamp);
    }


    private void DrawText(DrawingContext dc, string text, double size, System.Windows.Media.Brush brush, System.Windows.Point point, Typeface typeface)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(formatted, point);
    }
}
