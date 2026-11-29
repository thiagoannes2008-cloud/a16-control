using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace A16Control.App.Controls;

public sealed class HasTextConverter : IValueConverter
{
    public bool Invert { get; set; }
    public bool ToVisibility { get; set; }
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool has = value is string s && s.Length > 0;
        if (Invert) has = !has;
        return ToVisibility ? (has ? Visibility.Visible : Visibility.Collapsed) : has;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public bool ToVisibility { get; set; }
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool v = value is not true;
        return ToVisibility ? (v ? Visibility.Visible : Visibility.Collapsed) : v;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public sealed class HzLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int hz ? (hz <= 0 ? "La máxima" : $"{hz} Hz") : "";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class PercentToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is double p && values[1] is double w ? Math.Max(0, w * Math.Clamp(p, 0, 100) / 100) : 0.0;
    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>Gráfica de línea minimalista (historial de temperatura o consumo).</summary>
public sealed class SparkChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IEnumerable), typeof(SparkChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((SparkChart)d).Hook(e.OldValue, e.NewValue)));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(nameof(Unit), typeof(string), typeof(SparkChart),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? Values { get => (IEnumerable?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    void Hook(object? oldV, object? newV)
    {
        if (oldV is INotifyCollectionChanged o) o.CollectionChanged -= Changed;
        if (newV is INotifyCollectionChanged n) n.CollectionChanged += Changed;
    }

    void Changed(object? s, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        var vals = Values?.Cast<double>().ToArray() ?? [];
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1);
        grid.Freeze();
        for (int i = 1; i < 4; i++) dc.DrawLine(grid, new Point(0, h * i / 4), new Point(w, h * i / 4));
        if (vals.Length < 2) return;

        double min = double.IsNaN(Minimum) ? vals.Min() - 2 : Minimum;
        double max = double.IsNaN(Maximum) ? vals.Max() + 2 : Math.Max(Maximum, vals.Max());
        if (max - min < 1) max = min + 1;
        const int capacity = 150;
        double step = w / (capacity - 1);
        double x0 = w - (vals.Length - 1) * step;
        Point P(int i) => new(x0 + i * step, h - (vals[i] - min) / (max - min) * (h - 4) - 2);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(P(0), false, false);
            for (int i = 1; i < vals.Length; i++) g.LineTo(P(i), true, true);
        }
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(x0, h), true, true);
            for (int i = 0; i < vals.Length; i++) g.LineTo(P(i), true, true);
            g.LineTo(new Point(w, h), true, true);
        }
        Color c = Stroke is SolidColorBrush sb ? sb.Color : Colors.DeepSkyBlue;
        var fill = new LinearGradientBrush(Color.FromArgb(90, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
        fill.Freeze();
        dc.DrawGeometry(fill, null, area);
        var pen = new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
        var last = P(vals.Length - 1);
        dc.DrawEllipse(Stroke, null, last, 3.5, 3.5);

        var tf = new Typeface("Segoe UI");
        var txtBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var hi = new FormattedText($"{vals.Max():0}{Unit}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, txtBrush, dpi);
        var lo = new FormattedText($"{vals.Min():0}{Unit}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, txtBrush, dpi);
        dc.DrawText(hi, new Point(4, 2));
        dc.DrawText(lo, new Point(4, h - lo.Height - 2));
    }
}

/// <summary>Dibujo del teclado del portátil iluminado con el color o efecto elegido.</summary>
public sealed class KeyboardPreview : FrameworkElement
{
    public static readonly DependencyProperty LightProperty = DependencyProperty.Register(nameof(Light), typeof(Brush), typeof(KeyboardPreview),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IntensityProperty = DependencyProperty.Register(nameof(Intensity), typeof(double), typeof(KeyboardPreview),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Light { get => (Brush)GetValue(LightProperty); set => SetValue(LightProperty, value); }
    public double Intensity { get => (double)GetValue(IntensityProperty); set => SetValue(IntensityProperty, value); }

    // Filas aproximadas de un teclado de 16" con teclado numérico (anchos en unidades de tecla)
    static readonly double[][] Rows =
    [
        [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
        [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1],
        [1.5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5, 1, 1, 1, 1],
        [1.8, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.2, 1, 1, 1, 1],
        [2.3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.7, 1, 1, 1, 1],
        [1.2, 1.2, 1.2, 1.2, 5.6, 1.2, 1.2, 1, 1, 1, 2, 1],
    ];

    /// <summary>Mantiene la proporción de un teclado de verdad (≈ 3:1) para que las teclas no se aplasten.</summary>
    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 600 : available.Width;
        return new Size(w, Math.Clamp(w * 0.34, 120, 300));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 50 || h < 30) return;
        var deck = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(22, 24, 30)), new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1), deck, 14, 14);

        double pad = w * 0.035, gap = Math.Max(2, w * 0.006);
        double rowH = (h - pad * 2 - gap * (Rows.Length - 1)) / Rows.Length;
        double units = Rows.Max(r => r.Sum());
        double unitW = (w - pad * 2 - gap * 17) / units;

        var glow = Light.CloneCurrentValue();
        glow.Opacity = Math.Clamp(Intensity, 0, 1) * 0.55;
        dc.DrawRoundedRectangle(glow, null, new Rect(pad * 0.6, pad * 0.6, w - pad * 1.2, h - pad * 1.2), 10, 10);

        var keyFill = new SolidColorBrush(Color.FromRgb(14, 15, 19));
        var edge = Light.CloneCurrentValue();
        edge.Opacity = 0.25 + 0.75 * Math.Clamp(Intensity, 0, 1);
        var edgePen = new Pen(edge, 1.4);
        double y = pad;
        foreach (var row in Rows)
        {
            double x = pad;
            foreach (double kw in row)
            {
                double kWidth = kw * unitW + (kw - 1) * gap;
                var r = new Rect(x, y, kWidth, rowH);
                dc.DrawRoundedRectangle(keyFill, edgePen, r, 4, 4);
                x += kWidth + gap;
            }
            y += rowH + gap;
        }
    }
}
