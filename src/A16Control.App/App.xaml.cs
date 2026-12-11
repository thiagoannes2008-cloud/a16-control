using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using A16Control.App.Services;
using A16Control.App.ViewModels;
using A16Control.App.Views;
using A16Control.Core;
using Keys = System.Windows.Forms.Keys;

namespace A16Control.App;

public partial class App : Application
{
    public static MainViewModel VM { get; private set; } = null!;

    AppController? controller;
    TrayService? tray;
    MessageWindow? messages;
    TrayFlyout? flyout;
    Mutex? mutex;
    readonly DispatcherTimer fast = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer slow = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer powerDebounce = new() { Interval = TimeSpan.FromMilliseconds(1500) };

    MainWindow? mainWin;

    /// <summary>
    /// Ventana principal. No usar Application.MainWindow: WPF asigna ahí la PRIMERA ventana creada, que al arrancar
    /// oculto con Windows puede ser el aviso en pantalla o el panel de la bandeja (y la conversión fallaba en silencio).
    /// </summary>
    MainWindow MainWin
    {
        get
        {
            if (mainWin == null)
            {
                mainWin = new MainWindow();
                MainWindow = mainWin;
            }
            return mainWin;
        }
    }

    public static Window? MainShell => (Current as App)?.mainWin;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string[] args = e.Args;
        Log.Init();
        DispatcherUnhandledException += (_, ex) => { Log.W("Excepción UI: " + ex.Exception); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log.W("Excepción: " + ex.ExceptionObject);

        // Autoprueba: reproduce el arranque oculto en el que la primera ventana creada es el aviso en pantalla
        int si = Array.IndexOf(args, "--selftest-show");
        if (si >= 0 && si + 1 < args.Length)
        {
            string result;
            try
            {
                OsdWindow.Show("Prueba", "");
                string before = MainWindow?.GetType().Name ?? "ninguna";
                File.WriteAllText(args[si + 1] + ".antes", $"Tras el aviso, WPF tomaba como principal: {before}");
                MainWin.Left = -20000;
                MainWin.ShowAndFocus();
                await Task.Delay(500);
                result = $"OK: ventana principal visible={MainWin.IsVisible}; Application.MainWindow es {MainWindow?.GetType().Name}";
            }
            catch (Exception ex) { result = "FALLO: " + ex.GetType().Name + ": " + ex.Message; }
            File.WriteAllText(args[si + 1], result);
            if (mainWin != null) mainWin.AllowClose = true;
            Shutdown();
            return;
        }

        int ri = Array.IndexOf(args, "--render");
        if (ri >= 0 && ri + 1 < args.Length)
        {
            await RenderScreenshots(args[ri + 1]);
            Shutdown();
            return;
        }

        bool hidden = args.Contains("--hidden");

        // Recién actualizada: esperar a que se cierre la versión anterior (que es quien ha lanzado esta)
        int ui = Array.IndexOf(args, "--after-update");
        if (ui >= 0 && ui + 1 < args.Length && int.TryParse(args[ui + 1], out int oldPid))
        {
            try { using var old = Process.GetProcessById(oldPid); old.WaitForExit(15000); } catch { }
        }

        // ¿Ya hay una copia abierta? Se comprueba ANTES de pedir administrador: así el doble clic
        // simplemente la muestra, sin aviso de UAC.
        if (AnotherInstanceRunning())
        {
            if (!hidden) SignalShow();
            Shutdown();
            return;
        }

        if (!SystemInfo.IsAdmin() && !args.Contains("--noelevate"))
        {
            try
            {
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, string.Join(" ", args)) { Verb = "runas", UseShellExecute = true });
            }
            catch (Win32Exception)
            {
                System.Windows.MessageBox.Show("A16 Control necesita permisos de administrador para hablar con la BIOS del portátil.", "A16 Control");
            }
            Shutdown();
            return;
        }

        mutex = new Mutex(true, MutexName, out bool created);
        if (!created)
        {
            SignalShow();
            Shutdown();
            return;
        }
        CloseV1();
        if (Environment.ProcessPath is { } exePath) Updater.CleanUp(exePath);

        var settings = AppSettings.Load();
        ThemeHelper.Apply(settings.Theme, settings.Accent);
        controller = new AppController(settings, args.Contains("--dry-run") ? new GbWmi { DryRun = true } : null);
        VM = new MainViewModel(controller);
        Log.W($"Inicio v{VM.Version}{(hidden ? " (oculto)" : "")} · admin={SystemInfo.IsAdmin()}");

        controller.AskKillGpuApps = procs => Dispatcher.InvokeAsync(() => Dialogs.Confirm("Apagar gráfica NVIDIA",
                "Estos programas están usando la gráfica NVIDIA:\n\n" + string.Join("\n", procs.Select(p => "  • " + p.Name)) +
                "\n\nPara apagarla hay que cerrarlos (perderás lo que no hayas guardado en ellos). ¿Los cierro y apago la gráfica?",
                "Cerrar y apagar")).Task.Unwrap().GetAwaiter().GetResult();
        controller.Notification += (title, text) => Dispatcher.BeginInvoke(() =>
        {
            if (settings.Osd) OsdWindow.Show(title, text, VM.ActiveModeIcon, Palette.ModeColor(VM.ActiveMode));
            else tray?.Balloon(title, text);
        });

        tray = new TrayService(VM);
        tray.LeftClick += ToggleFlyout;
        tray.OpenRequested += ShowMain;
        tray.ExitRequested += ExitApp;

        messages = new MessageWindow();
        messages.ShowRequested += ShowMain;
        RegisterHotkeys();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        powerDebounce.Tick += (_, _) => { powerDebounce.Stop(); controller.PowerSourceChanged(); };
        fast.Tick += (_, _) => controller.RequestSensors();
        VM.RestartForUpdate += () => Dispatcher.BeginInvoke(ExitApp);
        slow.Tick += (_, _) =>
        {
            controller.SlowTick();
            _ = VM.AutoCheckUpdatesAsync();
            if (!fast.IsEnabled && settings.Keyboard.Source == KbSource.TemperaturaCpu) controller.RequestSensors();
        };
        slow.Start();

        if (!hidden || !settings.FirstRunDone) ShowMain();
        await controller.InitializeAsync();
        VM.RefreshStartup();
        controller.RequestSensors();
        if (!settings.FirstRunDone)
        {
            settings.FirstRunDone = true;
            settings.Save();
        }
        if (ui >= 0) OsdWindow.Show($"A16 Control {VM.Version}", "Actualizada y lista", Wpf.Ui.Controls.SymbolRegular.ArrowSync24);
        await Task.Delay(15000);
        await VM.AutoCheckUpdatesAsync();
    }

    const string MutexName = "A16Control.v2";

    /// <summary>La copia abierta suele estar elevada: si no se puede abrir su mutex por permisos, también existe.</summary>
    static bool AnotherInstanceRunning()
    {
        try
        {
            if (Mutex.TryOpenExisting(MutexName, out var m)) { m.Dispose(); return true; }
            return false;
        }
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>Pide a la copia abierta que muestre su ventana (directo a su ventana de mensajes y, por si acaso, a todas).</summary>
    static void SignalShow()
    {
        Native.AllowSetForegroundWindow(-1);   // ASFW_ANY: dejar que la otra copia se ponga delante
        IntPtr target = Native.FindWindow(null, "A16ControlMessages");
        if (target != IntPtr.Zero) Native.PostMessage(target, Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
        else Native.PostMessage((IntPtr)0xFFFF, Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Cierra la v1 (WinForms) si sigue abierta: usaban el mismo hardware.</summary>
    static void CloseV1()
    {
        if (!Mutex.TryOpenExisting("A16Control.Instance", out var m)) return;
        m.Dispose();
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("A16Control"))
        {
            using (p)
            {
                if (p.Id == self) continue;
                try { p.Kill(); Log.W("Cerrada la versión 1 (pid " + p.Id + ")"); } catch { }
            }
        }
    }

    void RegisterHotkeys()
    {
        if (messages == null || controller == null) return;
        messages.RegisterCtrlAlt(1, Keys.M, () =>
        {
            var m = controller.CycleMode();
            OsdWindow.Show("Modo " + MainViewModel.ModeNames[(int)m], VM.OnAC ? "Enchufado" : "Con batería", MainViewModel.ModeIcons[(int)m], Palette.ModeColor(m));
        });
        messages.RegisterCtrlAlt(2, Keys.G, () =>
        {
            if (!VM.GpuSwitchEnabled) return;
            OsdWindow.Show(VM.GpuOn ? "Apagando la gráfica…" : "Encendiendo la gráfica…", "NVIDIA RTX", Wpf.Ui.Controls.SymbolRegular.DeveloperBoard24, System.Windows.Media.Color.FromRgb(118, 185, 0));
            VM.GpuOn = !VM.GpuOn;
        });
        messages.RegisterCtrlAlt(3, Keys.K, () =>
        {
            if (VM.KbBrightness > 0) { lastKbBrightness = VM.KbBrightness; VM.KbBrightness = 0; }
            else VM.KbBrightness = lastKbBrightness > 0 ? lastKbBrightness : 100;
            OsdWindow.Show(VM.KbBrightness > 0 ? "Luz del teclado encendida" : "Luz del teclado apagada", "", Wpf.Ui.Controls.SymbolRegular.Keyboard24);
        });
    }

    int lastKbBrightness = 100;

    void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange)
            Dispatcher.BeginInvoke(() => { powerDebounce.Stop(); powerDebounce.Start(); });
        else if (e.Mode == PowerModes.Resume)
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(4000);   // la BIOS y el teclado tardan en volver
                controller?.PowerSourceChanged(resumed: true);
            });
    }

    // ------------------------------------------------------------------ ventanas
    void ShowMain()
    {
        flyout?.Hide();
        MainWin.ShowAndFocus();
        fast.Start();
        controller?.RequestSensors();
        MainWin.IsVisibleChanged -= MainVisibilityChanged;
        MainWin.IsVisibleChanged += MainVisibilityChanged;
    }

    void MainVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateFastTimer();

    void UpdateFastTimer()
    {
        bool any = (mainWin?.IsVisible ?? false) || (flyout?.IsVisible ?? false);
        if (any) { if (!fast.IsEnabled) { fast.Start(); controller?.RequestSensors(); } }
        else fast.Stop();
    }

    void ToggleFlyout()
    {
        flyout ??= CreateFlyout();
        if (flyout.IsVisible) { flyout.Hide(); return; }
        if ((DateTime.Now - flyout.HiddenAt).TotalMilliseconds < 300) return;   // el clic en el icono ya lo ha cerrado
        flyout.ShowNearTray();
        UpdateFastTimer();
    }

    TrayFlyout CreateFlyout()
    {
        var f = new TrayFlyout();
        f.OpenMainRequested += ShowMain;
        f.IsVisibleChanged += (_, _) => UpdateFastTimer();
        return f;
    }

    void ExitApp()
    {
        Cleanup();
        if (mainWin != null) mainWin.AllowClose = true;
        Shutdown();
    }

    bool cleaned;

    /// <summary>Libera la bandeja, los atajos y el hilo del hardware. También al cerrar sesión o apagar Windows,
    /// que cierran la app sin pasar por «Salir» (y dejaban el icono fantasma y los temporizadores vivos).</summary>
    void Cleanup()
    {
        if (cleaned) return;
        cleaned = true;
        fast.Stop();
        slow.Stop();
        powerDebounce.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        try { tray?.Dispose(); } catch (Exception ex) { Log.W("Cerrar bandeja: " + ex.Message); }
        try { messages?.Dispose(); } catch (Exception ex) { Log.W("Cerrar atajos: " + ex.Message); }
        controller?.Dispose();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    // ------------------------------------------------------------------ capturas para el README
    async Task RenderScreenshots(string dir)
    {
        Directory.CreateDirectory(dir);
        var argv0 = Environment.GetCommandLineArgs();
        int ti = Array.IndexOf(argv0, "--theme");
        string theme = ti >= 0 ? argv0[ti + 1] : "Dark";
        var settings = new AppSettings { Theme = theme };
        settings.Keyboard.Effect = KbEffect.Respiracion;
        settings.Keyboard.Color = "#00C8FF";
        settings.Keyboard.Presets.Add(new KeyboardPreset { Name = "Clase", Effect = KbEffect.Estatico, Color = "#FFFFFF", Brightness = 40, Speed = 50 });
        settings.Keyboard.Presets.Add(new KeyboardPreset { Name = "Gaming", Effect = KbEffect.Ola, Color = "#FF1E3C", Brightness = 100, Speed = 70 });
        settings.CustomProfiles.Add(new CustomProfile { Name = "Juegos silencioso", CpuFast = 70, CpuSlow = 55, CpuSustained = 22, GpuBoost = true, Fans = FanControlMode.Curva,
            Curve = [new(40, 25), new(55, 30), new(62, 38), new(68, 48), new(74, 60), new(80, 72), new(85, 85), new(92, 100)] });
        settings.ActiveCustomId = settings.CustomProfiles[0].Id;
        ThemeHelper.Apply(theme, settings.Accent);
        settings.Keyboard.RecentColors.AddRange(["#FF8FB8", "#7AE0FF", "#B8FF6A"]);
        controller = new AppController(settings, new NullWmi(), new NullSys(), keyboard: false);
        VM = new MainViewModel(controller);
        bool battery = Environment.GetCommandLineArgs().Contains("--battery");
        VM.LoadDemo(battery);

        var argv = Environment.GetCommandLineArgs();
        int wi = Array.IndexOf(argv, "--width");
        double width = wi >= 0 ? double.Parse(argv[wi + 1]) : 1180, height = wi >= 0 ? double.Parse(argv[wi + 2]) : 800;
        var w = new MainWindow { WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.None, Left = -20000, Top = 0, Width = width, Height = height, ShowActivated = false };
        w.Background = (Brush)FindResource("ApplicationBackgroundBrush");
        w.Show();
        var pages = new (Type, string)[]
        {
            (typeof(HomePage), "inicio"), (typeof(PerformancePage), "rendimiento"), (typeof(GpuPage), "grafica"), (typeof(KeyboardPage), "teclado"),
            (typeof(BatteryPage), "bateria"), (typeof(DisplayPage), "pantalla"), (typeof(SystemPage), "sistema"), (typeof(SettingsPage), "ajustes"),
        };
        foreach (var (type, name) in pages)
        {
            w.Navigate(type);
            await Task.Delay(700);
            Save(w, Path.Combine(dir, $"{name}{(battery ? "-bateria" : "")}.png"));
            File.AppendAllText(Path.Combine(dir, "scroll.txt"), name + ": " + DescribeScroll(w) + Environment.NewLine);
            if (name == "teclado") File.AppendAllText(Path.Combine(dir, "scroll.txt"), "rueda: " + await TestWheel(w) + Environment.NewLine);
            if (name == "teclado") { ScrollTo(w, 640); await Task.Delay(700); Save(w, Path.Combine(dir, "teclado-color.png")); ScrollTo(w, 0); }
            if (name == "rendimiento")
            {
                foreach (var (offset, suffix) in new[] { (560.0, "-perfil"), (1100.0, "-curva") })
                {
                    ScrollTo(w, offset);
                    await Task.Delay(700);
                    Save(w, Path.Combine(dir, $"{name}{suffix}{(battery ? "-bateria" : "")}.png"));
                }
                ScrollTo(w, 0);
            }
        }
        var fl = new TrayFlyout { WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.None, Left = -20000, Top = 0, ShowActivated = false };
        fl.Background = (Brush)FindResource("ApplicationBackgroundBrush");
        fl.Show();
        await Task.Delay(500);
        Save(fl, Path.Combine(dir, $"bandeja{(battery ? "-bateria" : "")}.png"));
        fl.Close();
        w.AllowClose = true;
        w.Close();
    }

    static void ScrollTo(DependencyObject root, double offset)
    {
        void Walk(DependencyObject d)
        {
            if (d is System.Windows.Controls.ScrollViewer s && s.ScrollableHeight > 0) { s.ScrollToVerticalOffset(Math.Min(offset, s.ScrollableHeight)); return; }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(root);
    }

    /// <summary>Simula la rueda del ratón sobre un texto de la página y devuelve cuánto se ha desplazado.</summary>
    static async Task<string> TestWheel(Window w)
    {
        System.Windows.Controls.ScrollViewer? sv = null;
        System.Windows.Controls.TextBlock? target = null;
        void Walk(DependencyObject d)
        {
            if (d is System.Windows.Controls.ScrollViewer s && s.ScrollableHeight > 0) sv ??= s;
            if (sv != null && target == null && d is System.Windows.Controls.TextBlock tb && tb.Text == "Efecto") target = tb;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(w);
        if (sv == null || target == null) return "no encontrado";
        double before = sv.VerticalOffset;
        target.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
        await Task.Delay(600);
        double after = sv.VerticalOffset;
        sv.ScrollToTop();
        await Task.Delay(300);
        return $"offset {before:0} → {after:0}";
    }

    /// <summary>Para depurar el scroll: qué ScrollViewer hay en la ventana y cuánto recorrido tienen.</summary>
    static string DescribeScroll(DependencyObject root)
    {
        var parts = new List<string>();
        void Walk(DependencyObject d)
        {
            if (d is System.Windows.Controls.ScrollViewer sv && sv.ExtentHeight > 0)
                parts.Add($"{sv.GetType().Name}[{sv.Name}] extent={sv.ExtentHeight:0} viewport={sv.ViewportHeight:0} scrollable={sv.ScrollableHeight:0}");
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(root);
        return string.Join(" | ", parts.Where(p => !p.Contains("viewport=0")));
    }

    static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        double scale = VisualTreeHelper.GetDpi(root).DpiScaleX;
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        // VisualBrush evita que RenderTargetBitmap desplace el contenido según su margen dentro de la ventana
        var bounds = new Rect(0, 0, root.ActualWidth + root.Margin.Left + root.Margin.Right, root.ActualHeight + root.Margin.Top + root.Margin.Bottom);
        bmp = new RenderTargetBitmap((int)(bounds.Width * scale), (int)(bounds.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, bounds);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    sealed class NullWmi : IGbWmi
    {
        public bool Available() => false;
        public int? Get(string method, bool quiet = true) => null;
        public bool Set(string method, long value) => false;
        public bool Invoke(string method, IReadOnlyDictionary<string, long> args) => false;
        public IReadOnlyDictionary<string, int>? Query(string method, string argName, long argValue) => null;
    }

    sealed class NullSys : ISystemOps
    {
        public bool GpuPresent() => true;
        public string? NpcfId() => null;
        public void Pnp(string args) { }
        public bool NvidiaDrivesDisplay(out string? which) { which = null; return false; }
        public List<GpuProc> GpuProcesses() => [];
        public bool Kill(int pid) => false;
        public void Sleep(int ms) { }
    }
}
