using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Pen = System.Windows.Media.Pen;

namespace AirQLive.Controls;

/// <summary>A small, scalable icon that follows its parent's foreground colour.</summary>
public sealed class AppIcon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(AppIcon),
        new FrameworkPropertyMetadata("info", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(AppIcon), new FrameworkPropertyMetadata(Brushes.White,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly IReadOnlyDictionary<string, Geometry> Shapes = CreateShapes();

    public AppIcon()
    {
        IsHitTestVisible = false;
        Focusable = false;
        SnapsToDevicePixels = false;
    }

    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize) =>
        new(Math.Min(24, availableSize.Width), Math.Min(24, availableSize.Height));

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0 || Foreground is null) return;

        var name = Kind ?? "info";
        if (!Shapes.TryGetValue(name, out var shape)) shape = Shapes["info"];
        var pen = new Pen(Foreground, 1.8)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        drawingContext.PushTransform(new TranslateTransform((ActualWidth - size) / 2, (ActualHeight - size) / 2));
        drawingContext.PushTransform(new ScaleTransform(size / 24, size / 24));
        drawingContext.DrawGeometry(null, pen, shape);
        drawingContext.Pop();
        drawingContext.Pop();
    }

    private static IReadOnlyDictionary<string, Geometry> CreateShapes()
    {
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["home"] = "M3 10 L12 3 L21 10 M5 9 L5 20 L10 20 L10 14 L14 14 L14 20 L19 20 L19 9",
            ["chart"] = "M4 4 L4 20 L21 20 M7 15 L11 11 L15 13 L20 6",
            ["statistics"] = "M4 20 L21 20 M7 16 L7 11 M12 16 L12 4 M17 16 L17 8",
            ["sparkles"] = "M12 3 L14.5 9.5 L21 12 L14.5 14.5 L12 21 L9.5 14.5 L3 12 L9.5 9.5 Z M19 2 L19 6 M17 4 L21 4",
            ["diagnostics"] = "M3 12 L7 12 L10 5 L14 19 L17 12 L21 12",
            ["settings"] = "M9 3 L15 3 L15.5 5.7 L18 7.2 L20.6 6.4 L23 11 L20.8 12.6 L20.8 15.4 L23 17 L20.6 21.4 L18 20.6 L15.5 22.1 L15 25 L9 25 L8.5 22.1 L6 20.6 L3.4 21.4 L1 17 L3.2 15.4 L3.2 12.6 L1 11 L3.4 6.4 L6 7.2 L8.5 5.7 Z M16 14 A4 4 0 1 1 8 14 A4 4 0 1 1 16 14",
            ["plug"] = "M9 3 L9 8 M15 3 L15 8 M6 8 L18 8 M7 8 L7 11 A5 5 0 0 0 17 11 L17 8 M12 16 L12 21",
            ["disconnect"] = "M9 3 L9 6 M15 3 L15 8 M13 8 L18 8 M17 8 L17 11 A5 5 0 0 1 16.5 13 M7 10 L7 11 A5 5 0 0 0 12 16 L12 21 M3 3 L21 21",
            ["save"] = "M5 3 L17 3 L21 7 L21 20 A1 1 0 0 1 20 21 L4 21 A1 1 0 0 1 3 20 L3 4 A1 1 0 0 1 4 3 Z M8 3 L8 9 L16 9 L16 3 M7 21 L7 14 L17 14 L17 21",
            ["folder"] = "M3 7 L3 5 A1 1 0 0 1 4 4 L9 4 L12 7 L20 7 A1 1 0 0 1 21 8 L21 19 A1 1 0 0 1 20 20 L4 20 A1 1 0 0 1 3 19 Z",
            ["refresh"] = "M20 10 A8 8 0 0 0 6 6 L3 9 M3 4 L3 9 L8 9 M4 14 A8 8 0 0 0 18 18 L21 15 M16 15 L21 15 L21 20",
            ["report"] = "M14 3 L5 3 L5 21 L19 21 L19 8 Z M14 3 L14 8 L19 8 M9 12 L15 12 M9 16 L15 16",
            ["calendar"] = "M5 5 L19 5 A2 2 0 0 1 21 7 L21 19 A2 2 0 0 1 19 21 L5 21 A2 2 0 0 1 3 19 L3 7 A2 2 0 0 1 5 5 M3 10 L21 10 M8 3 L8 7 M16 3 L16 7 M8 14 L8.1 14 M12 14 L12.1 14 M16 14 L16.1 14 M8 18 L8.1 18 M12 18 L12.1 18",
            ["previous"] = "M15 5 L8 12 L15 19",
            ["next"] = "M9 5 L16 12 L9 19",
            ["pause"] = "M8 5 L8 19 M16 5 L16 19",
            ["play"] = "M7 4 L20 12 L7 20 Z",
            ["download"] = "M12 3 L12 15 M7 10 L12 15 L17 10 M4 15 L4 20 L20 20 L20 15",
            ["compact"] = "M4 8 L4 4 L8 4 M16 4 L20 4 L20 8 M20 16 L20 20 L16 20 M8 20 L4 20 L4 16 M8 8 L16 8 L16 16 L8 16 Z",
            ["maximize"] = "M5 4 L19 4 A1 1 0 0 1 20 5 L20 19 A1 1 0 0 1 19 20 L5 20 A1 1 0 0 1 4 19 L4 5 A1 1 0 0 1 5 4",
            ["minimize"] = "M5 12 L19 12",
            ["close"] = "M6 6 L18 18 M18 6 L6 18",
            ["thermometer"] = "M9 14.5 L9 5 A3 3 0 0 1 15 5 L15 14.5 A5 5 0 1 1 9 14.5 M12 8 L12 17 M12 17 L12.1 17 M18 6 L20 6 M18 10 L20 10",
            ["humidity"] = "M12 3 C10 7 5 11 5 15 A7 7 0 0 0 19 15 C19 11 14 7 12 3 Z M9 15 A3 3 0 0 0 12 18",
            ["co2"] = "M8 17 L7 17 A4 4 0 1 1 7.3 9 A5.5 5.5 0 0 1 18 8 A4.5 4.5 0 0 1 18 17 L16 17 M11 12 L11 18 M14 14 L14 20",
            ["particles"] = "M7 6 A2 2 0 1 1 3 6 A2 2 0 1 1 7 6 M20 7 A3 3 0 1 1 14 7 A3 3 0 1 1 20 7 M13 17 A3 3 0 1 1 7 17 A3 3 0 1 1 13 17 M19 18 L19.1 18 M10 10 L10.1 10 M4 14 L4.1 14 M17 13 L17.1 13",
            ["voc"] = "M3 8 L14 8 A3 3 0 1 0 11 5 M3 12 L18 12 A3 3 0 1 1 15 15 M5 17 L8 17 A2.5 2.5 0 1 1 5.5 19.5",
            ["nox"] = "M7 6 L17 6 L22 14 L17 22 L7 22 L2 14 Z M9 11 L9 17 M15 11 L15 17 M9 11 L15 17 M12 2 L12 6",
            ["clock"] = "M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M12 7 L12 12 L16 14",
            ["info"] = "M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M12 11 L12 17 M12 7 L12.1 7",
            ["logo"] = "M4 7 L13 7 C17 7 17 2 13 3 M3 12 L18 12 C22 12 22 18 18 18 M5 17 L10 17 C14 17 14 22 10 21"
        };

        // This gear is constructed at 28 units; keep it in the same inset as all other icons.
        var shapes = paths.ToDictionary(item => item.Key, item => Geometry.Parse(item.Value), StringComparer.OrdinalIgnoreCase);
        shapes["settings"] = shapes["settings"].Clone();
        shapes["settings"].Transform = new TransformGroup
        {
            Children = new TransformCollection { new ScaleTransform(0.8, 0.8), new TranslateTransform(2.4, 0.8) }
        };
        foreach (var shape in shapes.Values) shape.Freeze();

        foreach (var alias in new[] { "temperature", "temperature_outside", "temperature_internal" }) shapes[alias] = shapes["thermometer"];
        foreach (var alias in new[] { "humidity_outside", "humidity_internal" }) shapes[alias] = shapes["humidity"];
        foreach (var alias in new[] { "pm1", "pm1_0", "pm25", "pm2_5", "pm4", "pm4_0", "pm10" }) shapes[alias] = shapes["particles"];
        return shapes;
    }
}
