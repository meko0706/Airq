using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace AirQLive.Controls;

/// <summary>Original PS2 material applied only to an offscreen backdrop surface.</summary>
internal sealed class LiquidGlassEffect : ShaderEffect
{
    private static readonly PixelShader MaterialShader = CreateShader();

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty(
        nameof(Input), typeof(LiquidGlassEffect), 0, SamplingMode.Bilinear);
    public static readonly DependencyProperty PixelSizeProperty = RegisterPoint(nameof(PixelSize), 0, new Point(0.005, 0.01));
    public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(
        nameof(Strength), typeof(double), typeof(LiquidGlassEffect), new UIPropertyMetadata(1.0, PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(Color), typeof(LiquidGlassEffect), new UIPropertyMetadata(Color.FromArgb(74, 28, 32, 40), PixelShaderConstantCallback(2)));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(LiquidGlassEffect), new UIPropertyMetadata(16.0, PixelShaderConstantCallback(3)));
    public static readonly DependencyProperty DimensionsProperty = RegisterPoint(nameof(Dimensions), 4, new Point(200, 100));
    public static readonly DependencyProperty HalfDimensionsProperty = RegisterPoint(nameof(HalfDimensions), 5, new Point(100, 50));
    public static readonly DependencyProperty InnerDimensionsProperty = RegisterPoint(nameof(InnerDimensions), 6, new Point(84, 34));

    public LiquidGlassEffect()
    {
        PixelShader = MaterialShader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(PixelSizeProperty);
        UpdateShaderValue(StrengthProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(CornerRadiusProperty);
        UpdateShaderValue(DimensionsProperty);
        UpdateShaderValue(HalfDimensionsProperty);
        UpdateShaderValue(InnerDimensionsProperty);
    }

    public Brush? Input { get => (Brush?)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public Point PixelSize { get => (Point)GetValue(PixelSizeProperty); set => SetValue(PixelSizeProperty, value); }
    public double Strength { get => (double)GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }
    public Color Tint { get => (Color)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Point Dimensions { get => (Point)GetValue(DimensionsProperty); set => SetValue(DimensionsProperty, value); }
    public Point HalfDimensions { get => (Point)GetValue(HalfDimensionsProperty); set => SetValue(HalfDimensionsProperty, value); }
    public Point InnerDimensions { get => (Point)GetValue(InnerDimensionsProperty); set => SetValue(InnerDimensionsProperty, value); }

    internal void Update(Size size, double strength, Color tint, double cornerRadius)
    {
        var radius = Math.Clamp(cornerRadius, 0, Math.Min(size.Width, size.Height) / 2);
        PixelSize = new Point(1.0 / size.Width, 1.0 / size.Height);
        Dimensions = new Point(size.Width, size.Height);
        HalfDimensions = new Point(size.Width / 2, size.Height / 2);
        InnerDimensions = new Point(size.Width / 2 - radius, size.Height / 2 - radius);
        CornerRadius = radius;
        Strength = strength;
        Tint = tint;
    }

    private static DependencyProperty RegisterPoint(string name, int register, Point value) =>
        DependencyProperty.Register(name, typeof(Point), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(value, PixelShaderConstantCallback(register)));

    private static PixelShader CreateShader()
    {
        var shader = new PixelShader
        {
            UriSource = new Uri("pack://application:,,,/AirQLive;component/Shaders/LiquidGlass.ps", UriKind.Absolute),
            ShaderRenderMode = ShaderRenderMode.Auto
        };
        shader.Freeze();
        return shader;
    }
}
