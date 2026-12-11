using System.ComponentModel;
using System.Windows;
using A16Control.Core;
using Wpf.Ui.Controls;

namespace A16Control.App;

public partial class MainWindow : FluentWindow
{
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = App.VM;
        RestorePlacement();
        Loaded += (_, _) => Navigate(typeof(Views.HomePage));
    }

    public void Navigate(Type page) => Nav.Navigate(page);

    /// <summary>Vuelve a abrir la ventana donde y como estaba (si ese sitio sigue existiendo en alguna pantalla).</summary>
    void RestorePlacement()
    {
        if (App.VM?.Controller.Settings.Window is not { } p) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var r = new Rect(p.Left, p.Top, Math.Max(MinWidth, p.Width), Math.Max(MinHeight, p.Height));
        // Que al menos la barra de título quede a la vista
        if (!screen.IntersectsWith(new Rect(r.Left + 40, r.Top, Math.Max(1, r.Width - 80), 40))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = r.Left;
        Top = r.Top;
        Width = Math.Min(r.Width, screen.Width);
        Height = Math.Min(r.Height, screen.Height);
        if (p.Maximized) SourceInitialized += (_, _) => WindowState = WindowState.Maximized;
    }

    public void SavePlacement()
    {
        if (App.VM == null || !IsLoaded) return;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (b.IsEmpty || b.Width < 400) return;
        var s = App.VM.Controller.Settings;
        s.Window = new WindowPlacement { Left = b.Left, Top = b.Top, Width = b.Width, Height = b.Height, Maximized = WindowState == WindowState.Maximized };
        s.Save();
    }

    /// <summary>Cerrar la ventana solo la oculta: la app sigue en la bandeja.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        SavePlacement();
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }
}
