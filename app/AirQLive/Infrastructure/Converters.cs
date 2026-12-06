using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace AirQLive.Infrastructure;

public sealed class PageVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}

public sealed class PageSelectionBrushConverter : IValueConverter
{
    private static readonly System.Windows.Media.Brush Selected = new SolidColorBrush(Color.FromRgb(26, 48, 77));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Selected : System.Windows.Media.Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}

public sealed class StatusBrushConverter : IValueConverter
{
    private static readonly System.Windows.Media.Brush Green = new SolidColorBrush(Color.FromRgb(48, 209, 88));
    private static readonly System.Windows.Media.Brush Amber = new SolidColorBrush(Color.FromRgb(255, 159, 10));
    private static readonly System.Windows.Media.Brush Red = new SolidColorBrush(Color.FromRgb(255, 69, 58));
    private static readonly System.Windows.Media.Brush Muted = new SolidColorBrush(Color.FromRgb(174, 174, 178));
    private static readonly System.Windows.Media.Brush Cyan = new SolidColorBrush(Color.FromRgb(100, 210, 255));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.ToUpperInvariant() ?? string.Empty;
        if (text.Contains("VERBUNDEN") || text is "OK" or "AKTIV" or "LIVE" or "NORMAL") return Green;
        if (text.Contains("FEHLER") || text.Contains("HOCH")) return Red;
        if (text.Contains("VERLOREN") || text.Contains("STALE") || text.Contains("WARM") || text.Contains("SUCH") ||
            text.Contains("TEILDATEN") || text.Contains("DATEN FEHLEN") || text.Contains("STARTPHASE")) return Amber;
        if (text.Contains("DEMO")) return Cyan;
        return Muted;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}

public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

public sealed class ResponsiveCardWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double available || !double.IsFinite(available) || available <= 0) return 235d;
        var paired = string.Equals(parameter?.ToString(), "Pairs", StringComparison.OrdinalIgnoreCase);
        var columns = available >= 920 ? 4 : !paired && available >= 690 ? 3 : 2;
        return Math.Max(210, Math.Floor(available / columns) - 1);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}

public sealed class InsetWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double width || !double.IsFinite(width) || width <= 0) return 600d;
        var inset = double.TryParse(parameter?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : 0d;
        return Math.Max(420d, width - inset);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}
