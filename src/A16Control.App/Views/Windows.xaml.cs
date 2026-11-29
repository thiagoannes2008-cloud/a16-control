using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace A16Control.App.Views;

public partial class HomePage : Page { public HomePage() { InitializeComponent(); DataContext = App.VM; } }
public partial class PerformancePage : Page
{
    public PerformancePage()
    {
        InitializeComponent();
        DataContext = App.VM;
        CurveEditor.Changed += (_, _) => App.VM.CurveEdited();
    }
}
public partial class GpuPage : Page
{
    public GpuPage()
    {
        InitializeComponent();
        DataContext = App.VM;
        Loaded += (_, _) => { if (App.VM.GpuOn && App.VM.WmiOk) App.VM.RefreshGpuProcessesCommand.Execute(null); };
    }
}
public partial class BatteryPage : Page { public BatteryPage() { InitializeComponent(); DataContext = App.VM; } }
public partial class DisplayPage : Page { public DisplayPage() { InitializeComponent(); DataContext = App.VM; } }
public partial class SystemPage : Page { public SystemPage() { InitializeComponent(); DataContext = App.VM; } }
public partial class SettingsPage : Page { public SettingsPage() { InitializeComponent(); DataContext = App.VM; } }

public partial class KeyboardPage : Page
{
    public KeyboardPage() { InitializeComponent(); DataContext = App.VM; }

    void OpenDynamicLighting(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:personalization-lighting") { UseShellExecute = true }); } catch { }
    }
}

/// <summary>Panel rápido que aparece al hacer clic en el icono de la bandeja.</summary>
public partial class TrayFlyout : FluentWindow
{
    public DateTime HiddenAt { get; private set; }
    public event Action? OpenMainRequested;

    public TrayFlyout()
    {
        InitializeComponent();
        DataContext = App.VM;
        Deactivated += (_, _) => { Hide(); HiddenAt = DateTime.Now; };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Hide(); };
    }

    public void ShowNearTray()
    {
        Show();
        UpdateLayout();
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth - 12;
        Top = wa.Bottom - ActualHeight - 12;
        Activate();
    }

    void OpenMain(object sender, RoutedEventArgs e)
    {
        Hide();
        OpenMainRequested?.Invoke();
    }
}

/// <summary>Aviso discreto en pantalla (abajo en el centro), como el del volumen.</summary>
public sealed class OsdWindow : Window
{
    static OsdWindow? current;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2.2) };
    readonly System.Windows.Controls.TextBlock title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    readonly System.Windows.Controls.TextBlock body = new() { FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };

    OsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        IsHitTestVisible = false;
        Content = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(235, 28, 30, 36)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 12, 20, 12),
            Child = new StackPanel { Children = { title, body } },
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
            fade.Completed += (_, _) => Hide();
            BeginAnimation(OpacityProperty, fade);
        };
    }

    public static void Show(string head, string text)
    {
        current ??= new OsdWindow();
        current.title.Text = head;
        current.body.Text = text;
        current.body.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        current.BeginAnimation(OpacityProperty, null);
        current.Opacity = 1;
        current.Show();
        current.UpdateLayout();
        var wa = SystemParameters.WorkArea;
        current.Left = wa.Left + (wa.Width - current.ActualWidth) / 2;
        current.Top = wa.Bottom - current.ActualHeight - 48;
        current.timer.Stop();
        current.timer.Start();
    }
}

/// <summary>Informe de diagnóstico con botón para copiarlo.</summary>
public sealed class DiagnosticsWindow : FluentWindow
{
    public DiagnosticsWindow(string text, int mux)
    {
        Title = "A16 Control · diagnóstico";
        Width = 820;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = WindowBackdropType.Mica;

        var box = new System.Windows.Controls.TextBox
        {
            Text = text, IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap, AcceptsReturn = true,
        };
        var copy = new Wpf.Ui.Controls.Button { Content = "Copiar", Icon = new SymbolIcon(SymbolRegular.Copy24), Appearance = ControlAppearance.Primary };
        copy.Click += (_, _) => { try { Clipboard.SetText(text); copy.Content = "Copiado"; } catch { } };
        var folder = new Wpf.Ui.Controls.Button { Content = "Abrir carpeta", Icon = new SymbolIcon(SymbolRegular.OpenFolder24), Margin = new Thickness(8, 0, 0, 0) };
        folder.Click += (_, _) => Process.Start("explorer.exe", $"\"{A16Control.Core.Log.Dir}\"");

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var bar = new TitleBar { Title = Title };
        Grid.SetRow(bar, 0);
        var border = new Border { Margin = new Thickness(16, 8, 16, 8), Child = box };
        Grid.SetRow(border, 1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 16, 16), Children = { copy, folder } };
        Grid.SetRow(buttons, 2);
        grid.Children.Add(bar);
        grid.Children.Add(border);
        grid.Children.Add(buttons);
        Content = grid;
    }
}
