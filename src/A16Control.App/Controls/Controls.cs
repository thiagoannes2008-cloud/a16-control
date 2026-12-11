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

/// <summary>Pinceles por defecto de las gráficas (aspecto oscuro); en uso real se sustituyen por los recursos del tema.</summary>
static class ChartBrushes
{
    public static readonly Brush Label = Make(Color.FromArgb(150, 255, 255, 255));
    public static readonly Brush Grid = Make(Color.FromArgb(28, 255, 255, 255));
    public static readonly Brush PointFill = Make(Color.FromRgb(30, 32, 38));
    public static readonly Brush Tooltip = Make(Color.FromArgb(230, 20, 22, 28));
    public static readonly Brush Text = Make(Colors.White);
    public static readonly Brush Amber = Make(Color.FromRgb(0xE8, 0xA3, 0x17));
    public static readonly Brush AmberLine = Make(Color.FromArgb(170, 0xE8, 0xA3, 0x17));

    static Brush Make(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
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
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(ChartBrushes.Label, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(ChartBrushes.Grid, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PointFillBrushProperty = DependencyProperty.Register(nameof(PointFillBrush), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(ChartBrushes.PointFill, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? Values { get => (IEnumerable?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    /// <summary>Color de las etiquetas (sigue al tema: TextFillColorSecondaryBrush).</summary>
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    /// <summary>Color de las líneas de rejilla (sigue al tema: ControlStrokeColorDefaultBrush).</summary>
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    /// <summary>Color del anillo del último punto (sigue al tema: SolidBackgroundFillColorBaseBrush).</summary>
    public Brush PointFillBrush { get => (Brush)GetValue(PointFillBrushProperty); set => SetValue(PointFillBrushProperty, value); }

    public SparkChart()
    {
        SetResourceReference(LabelBrushProperty, "TextFillColorSecondaryBrush");
        SetResourceReference(GridBrushProperty, "ControlStrokeColorDefaultBrush");
        SetResourceReference(PointFillBrushProperty, "SolidBackgroundFillColorBaseBrush");
    }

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
        var grid = new Pen(GridBrush ?? ChartBrushes.Grid, 1);
        if (grid.CanFreeze) grid.Freeze();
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
        if (pen.CanFreeze) pen.Freeze();
        dc.DrawGeometry(null, pen, line);
        // Punto final con un anillo del color de fondo para que destaque sobre la línea y el relleno
        var last = P(vals.Length - 1);
        dc.DrawEllipse(Stroke, new Pen(PointFillBrush ?? ChartBrushes.PointFill, 2), last, 4.5, 4.5);

        var tf = new Typeface("Segoe UI");
        var txtBrush = LabelBrush ?? ChartBrushes.Label;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var hi = new FormattedText($"{vals.Max():0}{Unit}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, txtBrush, dpi);
        var lo = new FormattedText($"{vals.Min():0}{Unit}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, txtBrush, dpi);
        dc.DrawText(hi, new Point(4, 2));
        dc.DrawText(lo, new Point(4, h - lo.Height - 2));
    }
}

/// <summary>
/// Editor de la curva de ventiladores: se arrastran los puntos y no se pueden sacar de los márgenes seguros
/// (mínimo 25 %, temperaturas y % siempre crecientes, a partir de 85 °C al menos 80 %).
/// </summary>
public sealed class FanCurveEditor : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IList<A16Control.Core.FanPoint>), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CurrentTempProperty = DependencyProperty.Register(nameof(CurrentTemp), typeof(double), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(ChartBrushes.Label, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(ChartBrushes.Grid, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PointFillBrushProperty = DependencyProperty.Register(nameof(PointFillBrush), typeof(Brush), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(ChartBrushes.PointFill, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TooltipBrushProperty = DependencyProperty.Register(nameof(TooltipBrush), typeof(Brush), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(ChartBrushes.Tooltip, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(nameof(TextBrush), typeof(Brush), typeof(FanCurveEditor),
        new FrameworkPropertyMetadata(ChartBrushes.Text, FrameworkPropertyMetadataOptions.AffectsRender));

    public IList<A16Control.Core.FanPoint>? Points { get => (IList<A16Control.Core.FanPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public double CurrentTemp { get => (double)GetValue(CurrentTempProperty); set => SetValue(CurrentTempProperty, value); }
    /// <summary>Color de las etiquetas de los ejes (TextFillColorSecondaryBrush).</summary>
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    /// <summary>Color de la rejilla (ControlStrokeColorDefaultBrush).</summary>
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    /// <summary>Relleno de los puntos no seleccionados (SolidBackgroundFillColorBaseBrush).</summary>
    public Brush PointFillBrush { get => (Brush)GetValue(PointFillBrushProperty); set => SetValue(PointFillBrushProperty, value); }
    /// <summary>Fondo de la etiqueta del punto (SolidBackgroundFillColorTertiaryBrush).</summary>
    public Brush TooltipBrush { get => (Brush)GetValue(TooltipBrushProperty); set => SetValue(TooltipBrushProperty, value); }
    /// <summary>Texto de la etiqueta del punto (TextFillColorPrimaryBrush).</summary>
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public event EventHandler? Changed;

    const double TMin = 20, TMax = 100;
    int drag = -1, hover = -1;

    public FanCurveEditor()
    {
        Focusable = true;
        Cursor = System.Windows.Input.Cursors.Arrow;
        SetResourceReference(LabelBrushProperty, "TextFillColorSecondaryBrush");
        SetResourceReference(GridBrushProperty, "ControlStrokeColorDefaultBrush");
        SetResourceReference(PointFillBrushProperty, "SolidBackgroundFillColorBaseBrush");
        SetResourceReference(TooltipBrushProperty, "SolidBackgroundFillColorTertiaryBrush");
        SetResourceReference(TextBrushProperty, "TextFillColorPrimaryBrush");
    }

    Rect Plot => new(44, 12, Math.Max(10, ActualWidth - 58), Math.Max(10, ActualHeight - 42));

    Point ToScreen(double t, double d)
    {
        var r = Plot;
        return new Point(r.X + (t - TMin) / (TMax - TMin) * r.Width, r.Bottom - d / 100 * r.Height);
    }

    (double t, double d) FromScreen(Point p)
    {
        var r = Plot;
        return (TMin + (p.X - r.X) / r.Width * (TMax - TMin), (r.Bottom - p.Y) / r.Height * 100);
    }

    int HitTest(Point p)
    {
        if (Points == null) return -1;
        int best = -1;
        double bestD = 16;
        for (int i = 0; i < Points.Count; i++)
        {
            double d = (ToScreen(Points[i].Temp, Points[i].Duty) - p).Length;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        drag = HitTest(e.GetPosition(this));
        if (drag >= 0) { CaptureMouse(); Focus(); e.Handled = true; }
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (drag >= 0) { drag = -1; ReleaseMouseCapture(); InvalidateVisual(); }
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        if (drag < 0 || Points == null)
        {
            int h = HitTest(pos);
            if (h != hover) { hover = h; Cursor = h >= 0 ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow; InvalidateVisual(); }
            return;
        }
        var (t, d) = FromScreen(pos);
        MovePoint(drag, (int)Math.Round(t), (int)Math.Round(d / 5) * 5);
    }

    /// <summary>Mueve un punto respetando a sus vecinos y los márgenes seguros.</summary>
    void MovePoint(int i, int temp, int duty)
    {
        var pts = Points!;
        int n = pts.Count;
        int tLo = i == 0 ? A16Control.Core.SafeLimits.FanTempMin : pts[i - 1].Temp + 1;
        int tHi = i == n - 1 ? A16Control.Core.SafeLimits.FanTempMax : pts[i + 1].Temp - 1;
        if (i == 0) tHi = Math.Min(tHi, A16Control.Core.SafeLimits.FirstPointMaxTemp);
        if (i == n - 1) tLo = Math.Max(tLo, A16Control.Core.SafeLimits.HotTemp);
        temp = Math.Clamp(temp, tLo, Math.Max(tLo, tHi));

        int dLo = i == 0 ? A16Control.Core.SafeLimits.FanDutyMin : pts[i - 1].Duty;
        int dHi = i == n - 1 ? 100 : pts[i + 1].Duty;
        if (temp >= A16Control.Core.SafeLimits.HotTemp) dLo = Math.Max(dLo, A16Control.Core.SafeLimits.HotDutyMin);
        duty = Math.Clamp(duty, Math.Max(dLo, A16Control.Core.SafeLimits.FanDutyMin), Math.Max(dLo, dHi));

        if (pts[i].Temp == temp && pts[i].Duty == duty) return;
        pts[i].Temp = temp;
        pts[i].Duty = duty;
        InvalidateVisual();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Points == null || Points.Count == 0) return;
        if (hover < 0) hover = 0;
        var p = Points[hover];
        switch (e.Key)
        {
            case System.Windows.Input.Key.Tab when Points.Count > 0:
                hover = (hover + (System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift) ? Points.Count - 1 : 1)) % Points.Count;
                InvalidateVisual(); e.Handled = true; break;
            case System.Windows.Input.Key.Up: MovePoint(hover, p.Temp, p.Duty + 5); e.Handled = true; break;
            case System.Windows.Input.Key.Down: MovePoint(hover, p.Temp, p.Duty - 5); e.Handled = true; break;
            case System.Windows.Input.Key.Right: MovePoint(hover, p.Temp + 1, p.Duty); e.Handled = true; break;
            case System.Windows.Input.Key.Left: MovePoint(hover, p.Temp - 1, p.Duty); e.Handled = true; break;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var r = Plot;
        if (r.Width < 20) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));   // para recibir el ratón
        var tf = new Typeface("Segoe UI");
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var label = LabelBrush ?? ChartBrushes.Label;
        var grid = new Pen(GridBrush ?? ChartBrushes.Grid, 1);
        if (grid.CanFreeze) grid.Freeze();

        // zonas prohibidas: < 25 % y "caliente sin ventilar"
        var bad = new SolidColorBrush(Color.FromArgb(34, 255, 60, 60));
        var b0 = ToScreen(TMin, A16Control.Core.SafeLimits.FanDutyMin);
        dc.DrawRectangle(bad, null, new Rect(new Point(r.X, b0.Y), new Point(r.Right, r.Bottom)));
        var h0 = ToScreen(A16Control.Core.SafeLimits.HotTemp, A16Control.Core.SafeLimits.HotDutyMin);
        dc.DrawRectangle(bad, null, new Rect(new Point(h0.X, h0.Y), new Point(r.Right, b0.Y)));

        for (int t = 20; t <= 100; t += 10)
        {
            var a = ToScreen(t, 0);
            dc.DrawLine(grid, a, ToScreen(t, 100));
            var ft = new FormattedText($"{t}°", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, label, dpi);
            dc.DrawText(ft, new Point(a.X - ft.Width / 2, r.Bottom + 6));
        }
        for (int d = 0; d <= 100; d += 25)
        {
            var a = ToScreen(TMin, d);
            dc.DrawLine(grid, a, ToScreen(TMax, d));
            var ft = new FormattedText($"{d}%", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, label, dpi);
            dc.DrawText(ft, new Point(r.X - ft.Width - 8, a.Y - ft.Height / 2));
        }

        if (!double.IsNaN(CurrentTemp) && CurrentTemp > TMin)
        {
            var c = ToScreen(Math.Min(CurrentTemp, TMax), 0);
            // ámbar #E8A317: legible tanto en tema claro como oscuro
            var pen = new Pen(ChartBrushes.AmberLine, 1.5) { DashStyle = DashStyles.Dash };
            pen.Freeze();
            dc.DrawLine(pen, c, new Point(c.X, r.Y));
            var ft = new FormattedText($"CPU {CurrentTemp:0}°", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, ChartBrushes.Amber, dpi);
            dc.DrawText(ft, new Point(Math.Min(c.X + 4, r.Right - ft.Width), r.Y));
        }

        var pts = Points;
        if (pts == null || pts.Count == 0) return;
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(ToScreen(TMin, pts[0].Duty), false, false);
            foreach (var p in pts) g.LineTo(ToScreen(p.Temp, p.Duty), true, true);
            g.LineTo(ToScreen(TMax, pts[^1].Duty), true, true);
        }
        Color ac = Accent is SolidColorBrush sb ? sb.Color : Colors.DeepSkyBlue;
        var area = line.Clone();
        dc.DrawGeometry(null, new Pen(Accent, 2.5) { LineJoin = PenLineJoin.Round }, line);

        var pointFill = PointFillBrush ?? ChartBrushes.PointFill;
        var pointPen = new Pen(Accent, 2.5);
        for (int i = 0; i < pts.Count; i++)
        {
            var c = ToScreen(pts[i].Temp, pts[i].Duty);
            bool hot = i == drag || i == hover;
            dc.DrawEllipse(hot ? Accent : pointFill, pointPen, c, hot ? 8 : 6.5, hot ? 8 : 6.5);
            if (hot)
            {
                var ft = new FormattedText($"{pts[i].Temp} °C · {pts[i].Duty} %", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 12, TextBrush ?? ChartBrushes.Text, dpi);
                double x = Math.Clamp(c.X - ft.Width / 2, r.X, r.Right - ft.Width);
                var bg = new Rect(x - 6, c.Y - ft.Height - 18, ft.Width + 12, ft.Height + 6);
                dc.DrawRoundedRectangle(TooltipBrush ?? ChartBrushes.Tooltip, new Pen(new SolidColorBrush(ac), 1), bg, 5, 5);
                dc.DrawText(ft, new Point(x, bg.Y + 3));
            }
        }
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
