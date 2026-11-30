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
    public static void Apply(string theme)
    {
        switch (theme)
        {
            case "Light": ApplicationThemeManager.Apply(ApplicationTheme.Light, WindowBackdropType.Mica); break;
            case "Dark": ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica); break;
            default: ApplicationThemeManager.ApplySystemTheme(true); break;
        }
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
