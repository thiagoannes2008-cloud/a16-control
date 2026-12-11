using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows;
using A16Control.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace A16Control.App;

public static class Dialogs
{
    public static async Task Info(string title, string text)
    {
        var box = new Wpf.Ui.Controls.MessageBox { Title = title, Content = text, CloseButtonText = "Aceptar" };
        await box.ShowDialogAsync();
    }

    public static async Task<bool> Confirm(string title, string text, string yes)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = text,
            PrimaryButtonText = yes,
            PrimaryButtonAppearance = ControlAppearance.Primary,
            CloseButtonText = "Cancelar",
        };
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }
}

public static class ThemeHelper
{
    /// <summary>Colores de acento que se pueden elegir (sacados del logo). "System" = el de Windows.</summary>
    public static readonly (string Hex, string Name)[] Accents =
    [
        ("#1FB6FF", "Cian A16"), ("#3B82F6", "Azul"), ("#8B5CF6", "Violeta"), ("#EC4899", "Rosa"),
        ("#EF4444", "Rojo"), ("#F97316", "Naranja"), ("#EAB308", "Ámbar"), ("#10B981", "Verde"),
    ];

    static string accent = "System";
    static bool hooked;

    public static void Apply(string theme, string? accentHex = null)
    {
        if (accentHex != null) accent = accentHex;
        if (!hooked)
        {
            hooked = true;
            // Al cambiar el tema (también cuando lo cambia Windows) WPF-UI vuelve a poner el acento del sistema
            ApplicationThemeManager.Changed += (_, _) => { if (accent != "System") ApplyAccent(); };
        }
        bool system = accent == "System";
        switch (theme)
        {
            case "Light": ApplicationThemeManager.Apply(ApplicationTheme.Light, WindowBackdropType.Mica, system); break;
            case "Dark": ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica, system); break;
            default: ApplicationThemeManager.ApplySystemTheme(system); break;
        }
        ApplyAccent();
    }

    public static void SetAccent(string accentHex)
    {
        accent = accentHex;
        ApplyAccent();
    }

    static void ApplyAccent()
    {
        var theme = ApplicationThemeManager.GetAppTheme();
        if (accent == "System" || !AppSettings.IsHexColor(accent))
        {
            ApplicationAccentColorManager.Apply(ApplicationAccentColorManager.GetColorizationColor(), theme, false, true);
            return;
        }
        var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(accent);
        ApplicationAccentColorManager.Apply(c, theme);
    }
}

/// <summary>Paleta fija de la app: un color por modo de rendimiento y colores de estado.</summary>
public static class Palette
{
    public static readonly string[] ModeHex = ["#2ECC8F", "#3AA8FF", "#9B7BFF", "#FF7043", "#F062C0"];

    static readonly System.Windows.Media.SolidColorBrush[] modeBrushes = ModeHex.Select(Frozen).ToArray();
    public static System.Windows.Media.SolidColorBrush Mode(Perf p) => modeBrushes[(int)p];
    public static System.Windows.Media.Color ModeColor(Perf p) => modeBrushes[(int)p].Color;

    public static readonly System.Windows.Media.SolidColorBrush Ok = Frozen("#2ECC8F");
    public static readonly System.Windows.Media.SolidColorBrush Warm = Frozen("#F2A93B");
    public static readonly System.Windows.Media.SolidColorBrush Hot = Frozen("#F25C54");

    /// <summary>0 normal, 1 templado, 2 caliente.</summary>
    public static int TempLevel(int? t) => t is not { } v ? 0 : v >= 90 ? 2 : v >= 78 ? 1 : 0;
    public static System.Windows.Media.SolidColorBrush TempBrush(int? t) => TempLevel(t) switch { 2 => Hot, 1 => Warm, _ => Ok };
    public static System.Windows.Media.SolidColorBrush BatteryBrush(int pct, bool charging) =>
        charging || pct > 30 ? Ok : pct > 15 ? Warm : Hot;

    static System.Windows.Media.SolidColorBrush Frozen(string hex)
    {
        var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

/// <summary>Iconos de la bandeja: verde con la gráfica encendida, gris con ella apagada; letra = modo.</summary>
public static class TrayIcons
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    static readonly Dictionary<(bool, Perf, int), Icon> Cache = new();

    public static Icon Get(bool gpuOn, Perf mode, int size)
    {
        if (Cache.TryGetValue((gpuOn, mode, size), out var ic)) return ic;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(System.Drawing.Color.Transparent);
            float r = size * 0.26f, d = r * 2, s = size - 1.5f;
            using var path = new GraphicsPath();
            path.AddArc(0.5f, 0.5f, d, d, 180, 90);
            path.AddArc(s - d, 0.5f, d, d, 270, 90);
            path.AddArc(s - d, s - d, d, d, 0, 90);
            path.AddArc(0.5f, s - d, d, d, 90, 90);
            path.CloseFigure();
            using (var b = new SolidBrush(gpuOn ? System.Drawing.Color.FromArgb(118, 185, 0) : System.Drawing.Color.FromArgb(112, 122, 140)))
                g.FillPath(b, path);
            string letter = "SEGTP".Substring((int)mode, 1);
            using var f = new Font("Segoe UI", size * 0.6f, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(letter, f, Brushes.White, new RectangleF(0, size * 0.03f, size, size), sf);
        }
        IntPtr h = bmp.GetHicon();
        ic = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        Cache[(gpuOn, mode, size)] = ic;
        return ic;
    }
}

public static class Native
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilterEx(IntPtr h, int msg, int action, IntPtr p);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);

    public static readonly int ShowMessage = RegisterWindowMessage("A16Control.Show");
    public const int WM_HOTKEY = 0x0312;
}

public static class Extensions
{
    public static void ShowAndFocus(this Window w)
    {
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    }
}
