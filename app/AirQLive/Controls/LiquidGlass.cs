using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Rectangle = System.Windows.Shapes.Rectangle;
using Size = System.Windows.Size;

namespace AirQLive.Controls;

/// <summary>
/// Samples the separate app-owned GlassBackdrop visual into each Border's background.
/// Text, charts and controls are never sent through the material shader.
/// </summary>
public static class LiquidGlass
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(LiquidGlass), new PropertyMetadata(false, OnEnabledChanged));
    public static readonly DependencyProperty StrengthProperty = DependencyProperty.RegisterAttached(
        "Strength", typeof(double), typeof(LiquidGlass), new PropertyMetadata(1.0, OnStrengthChanged, CoerceStrength));
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(MaterialState), typeof(LiquidGlass));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);
    public static double GetStrength(DependencyObject element) => (double)element.GetValue(StrengthProperty);
    public static void SetStrength(DependencyObject element, double value) => element.SetValue(StrengthProperty, value);

    private static object CoerceStrength(DependencyObject element, object value) =>
        double.IsFinite((double)value) ? Math.Clamp((double)value, 0, 1.5) : 1.0;

    private static void OnEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not Border border) return;
        if ((bool)args.NewValue)
        {
            var state = new MaterialState(border);
            border.SetValue(StateProperty, state);
            state.Attach();
        }
        else
        {
            (border.GetValue(StateProperty) as MaterialState)?.Dispose();
            border.ClearValue(StateProperty);
        }
    }

    private static void OnStrengthChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        (element.GetValue(StateProperty) as MaterialState)?.Update(force: true);

    private sealed class MaterialState(Border border) : IDisposable
    {
        private readonly Border _border = border;
        private FrameworkElement? _backdrop;
        private Rectangle? _surface;
        private VisualBrush? _sampling;
        private VisualBrush? _material;
        private Brush? _originalBackground;
        private LiquidGlassEffect? _shader;
        private BlurEffect? _blur;
        private Rect _lastBounds = Rect.Empty;
        private double _lastStrength = double.NaN;
        private double _lastRadius = double.NaN;
        private bool _active;
        private bool _updating;

        internal void Attach()
        {
            _border.Loaded += OnLoaded;
            _border.Unloaded += OnUnloaded;
            if (_border.IsLoaded) Start();
        }

        private void OnLoaded(object sender, RoutedEventArgs args) => Start();
        private void OnUnloaded(object sender, RoutedEventArgs args) => Stop();
        private void OnSizeChanged(object sender, SizeChangedEventArgs args) => Update();
        private void OnLayoutUpdated(object? sender, EventArgs args) => Update();
        private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (_border.IsVisible) Update(force: true);
        }

        private void Start()
        {
            if (_active) return;
            _active = true;
            _border.SizeChanged += OnSizeChanged;
            _border.LayoutUpdated += OnLayoutUpdated;
            _border.IsVisibleChanged += OnVisibilityChanged;
            Update(force: true);
        }

        internal void Update(bool force = false)
        {
            if (!_active || _updating || (!force && !_border.IsVisible)) return;
            var width = _border.ActualWidth;
            var height = _border.ActualHeight;
            if (width < 1 || height < 1 || !double.IsFinite(width) || !double.IsFinite(height)) return;

            _updating = true;
            try
            {
                var backdrop = Window.GetWindow(_border)?.FindName("GlassBackdrop") as FrameworkElement;
                // Sampling an ancestor would include this card and recursively redraw itself.
                if (backdrop is null || ReferenceEquals(backdrop, _border) || backdrop.IsAncestorOf(_border))
                {
                    RestoreSurface();
                    return;
                }
                if (_backdrop != backdrop || _surface is null) CreateSurface(backdrop);

                var bounds = _border.TransformToVisual(backdrop).TransformBounds(new Rect(0, 0, width, height));
                var strength = GetStrength(_border);
                var radius = Math.Max(Math.Max(_border.CornerRadius.TopLeft, _border.CornerRadius.TopRight),
                    Math.Max(_border.CornerRadius.BottomLeft, _border.CornerRadius.BottomRight));
                var backgroundChanged = !ReferenceEquals(_border.Background, _material);
                if (backgroundChanged) _originalBackground = _border.Background;
                if (!force && bounds == _lastBounds && strength == _lastStrength && radius == _lastRadius && !backgroundChanged) return;

                _sampling!.Viewbox = bounds;
                _material!.Viewbox = new Rect(0, 0, width, height);
                _surface!.Width = width;
                _surface.Height = height;
                _surface.Measure(new Size(width, height));
                _surface.Arrange(new Rect(0, 0, width, height));
                _shader?.Update(new Size(width, height), strength, GetTint(_originalBackground), radius);
                if (_blur is not null) _blur.Radius = 5 + strength * 4;
                _lastBounds = bounds;
                _lastStrength = strength;
                _lastRadius = radius;
                if (backgroundChanged) _border.SetCurrentValue(Border.BackgroundProperty, _material);
            }
            catch (InvalidOperationException)
            {
                // Disconnected/transient layout keeps the original readable dark material.
                RestoreSurface();
            }
            finally
            {
                _updating = false;
            }
        }

        private void CreateSurface(FrameworkElement backdrop)
        {
            RestoreSurface();
            _backdrop = backdrop;
            _originalBackground = _border.Background;
            _sampling = new VisualBrush(backdrop)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewport = new Rect(0, 0, 1, 1),
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                AutoLayoutContent = false
            };
            _surface = new Rectangle { Fill = _sampling, IsHitTestVisible = false };
            // Tier 0 uses WPF's conservative blur path; capable GPUs get refraction.
            if ((RenderCapability.Tier >> 16) > 0)
            {
                try
                {
                    _shader = new LiquidGlassEffect();
                    _surface.Effect = _shader;
                }
                catch (Exception error) when (error is InvalidOperationException or System.IO.IOException or TypeInitializationException)
                {
                    _shader = null;
                }
            }
            if (_shader is null)
            {
                _blur = new BlurEffect { Radius = 9, RenderingBias = RenderingBias.Performance };
                _surface.Effect = _blur;
            }
            _material = new VisualBrush(_surface)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.Fill,
                AutoLayoutContent = false,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };
        }

        private static Color GetTint(Brush? background)
        {
            var color = (background as SolidColorBrush)?.Color ?? Color.FromRgb(30, 34, 42);
            // Keep the existing dark palette while transmitting the app's colored scene.
            return Color.FromArgb(78, color.R, color.G, color.B);
        }

        private void Stop()
        {
            if (!_active) return;
            _active = false;
            _border.SizeChanged -= OnSizeChanged;
            _border.LayoutUpdated -= OnLayoutUpdated;
            _border.IsVisibleChanged -= OnVisibilityChanged;
            RestoreSurface();
        }

        private void RestoreSurface()
        {
            if (_material is not null && ReferenceEquals(_border.Background, _material))
                _border.SetCurrentValue(Border.BackgroundProperty, _originalBackground);
            if (_sampling is not null) _sampling.Visual = null;
            if (_material is not null) _material.Visual = null;
            _backdrop = null;
            _surface = null;
            _sampling = null;
            _material = null;
            _shader = null;
            _blur = null;
            _lastBounds = Rect.Empty;
            _lastStrength = double.NaN;
            _lastRadius = double.NaN;
        }

        public void Dispose()
        {
            Stop();
            _border.Loaded -= OnLoaded;
            _border.Unloaded -= OnUnloaded;
        }
    }
}
