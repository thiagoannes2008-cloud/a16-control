using System.Windows;
using System.Windows.Media;

namespace A16Control.App.Controls;

/// <summary>Barra fina de nivel (temperatura, batería...) con una marca opcional (p. ej. el límite de carga).</summary>
public sealed class LevelBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MarkerProperty = DependencyProperty.Register(nameof(Marker), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(LevelBar),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(LevelBar),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MarkerBrushProperty = DependencyProperty.Register(nameof(MarkerBrush), typeof(Brush), typeof(LevelBar),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0-100.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    /// <summary>0-100 o NaN para no dibujar marca.</summary>
    public double Marker { get => (double)GetValue(MarkerProperty); set => SetValue(MarkerProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush MarkerBrush { get => (Brush)GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }

    public LevelBar()
    {
        Height = 6;
        SetResourceReference(TrackProperty, "ControlStrokeColorDefaultBrush");
        SetResourceReference(MarkerBrushProperty, "TextFillColorPrimaryBrush");
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 1) return;
        double r = h / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), r, r);
        double v = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 100);
        if (v > 0) dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, Math.Max(h, w * v / 100), h), r, r);
        if (!double.IsNaN(Marker) && Marker > 0 && Marker < 100)
        {
            double x = w * Marker / 100;
            dc.DrawRoundedRectangle(MarkerBrush, null, new Rect(x - 1, -3, 2, h + 6), 1, 1);
        }
    }
}
