using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using A16Control.Core;
using Wpf.Ui.Controls;

namespace A16Control.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public AppController Controller { get; }
    readonly Dispatcher ui = Application.Current.Dispatcher;
    readonly DispatcherTimer kbDebounce;
    bool syncing;

    public static string[] ModeNames { get; } = ["Silencioso", "Equilibrado", "Gaming", "Turbo", "Personalizado"];

    public static readonly SymbolRegular[] ModeIcons = [SymbolRegular.LeafOne24, SymbolRegular.CircleHalfFill24, SymbolRegular.Games24, SymbolRegular.Rocket24, SymbolRegular.Toolbox24];

    static readonly string[] ModeDescriptions =
    [
        "Ventiladores al mínimo y CPU contenida. Ideal para clase, series o batería.",
        "El punto medio para el día a día.",
        "Ventiladores automáticos más agresivos y más vatios para jugar.",
        "Todo al máximo: ventiladores fijos al 90 %.",
        "Tus vatios y tu curva de ventiladores (abajo).",
    ];

    public MainViewModel(AppController controller)
    {
        Controller = controller;
        var s = controller.Settings;

        for (int i = 0; i < 5; i++)
        {
            var m = (Perf)i;
            ModesAC.Add(new ModeOption(m, ModeNames[i], p => Controller.SetMode(true, p)) { Icon = ModeIcons[i], Subtitle = ModeDescriptions[i], Accent = Palette.Mode(m) });
            if (i < 2) ModesDC.Add(new ModeOption(m, ModeNames[i], p => Controller.SetMode(false, p)) { Icon = ModeIcons[i], Subtitle = ModeDescriptions[i], Accent = Palette.Mode(m) });
        }
        foreach (int v in new[] { 60, 70, 80, 90, 100 })
            ChargeOptions.Add(new IntOption(v, $"{v} %", SetCharge) { Subtitle = v == 100 ? "Sin límite" : v == 80 ? "Recomendado" : "" });

        foreach (var (e, name) in Effects)
            EffectOptions.Add(new EffectOption(e, name, SetEffect)
            {
                HasDirection = e is KbEffect.Ola or KbEffect.Marquesina or KbEffect.MarquesinaArcoiris or KbEffect.MarquesinaCircular or KbEffect.Rotacion,
                HasColor = e is not (KbEffect.Ola or KbEffect.MarquesinaArcoiris or KbEffect.Neon),
                HasSpeed = e != KbEffect.Estatico,
                Icon = EffectIcon(e),
            });

        SourceOptions.Add(new SourceOption(KbSource.Efecto, "Efecto y color", SetSource) { Icon = SymbolRegular.PaintBrush24, Subtitle = "Elige efecto y color" });
        SourceOptions.Add(new SourceOption(KbSource.ModoRendimiento, "Según el modo", SetSource) { Icon = SymbolRegular.TopSpeed24, Subtitle = "Un color por modo" });
        SourceOptions.Add(new SourceOption(KbSource.TemperaturaCpu, "Temperatura CPU", SetSource) { Icon = SymbolRegular.Temperature24, Subtitle = "De azul a rojo" });
        SourceOptions.Add(new SourceOption(KbSource.Bateria, "Batería", SetSource) { Icon = SymbolRegular.BatteryCharge24, Subtitle = "De verde a rojo" });

        foreach (var (hex, name) in KbPalette)
            Swatches.Add(new SwatchItem(hex, h => KbColor = h, name));
        AccentOptions.Add(new SwatchItem("System", SetAccent, "Como Windows"));
        foreach (var (hex, name) in ThemeHelper.Accents) AccentOptions.Add(new SwatchItem(hex, SetAccent, name));
        RefreshRecentColors();

        foreach (var m in new[] { Perf.Silencioso, Perf.Equilibrado, Perf.Gaming, Perf.Turbo, Perf.Personalizado })
            ModeColors.Add(new ModeColorItem(m, ModeNames[(int)m], s.Keyboard.ModeColors.GetValueOrDefault(m, "#FFFFFF"), (mode, hex) =>
            {
                Controller.Settings.Keyboard.ModeColors[mode] = hex;
                QueueKeyboard();
            }));

        kbDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        kbDebounce.Tick += (_, _) =>
        {
            kbDebounce.Stop();
            Controller.ApplyKeyboard();
            RememberCustomColor();
        };

        LoadFromSettings();

        controller.StateChanged += st => ui.BeginInvoke(() => ApplyState(st));
        controller.SensorsUpdated += se => ui.BeginInvoke(() => ApplySensors(se));
    }

    // ================================================================== estado general
    [ObservableProperty] private bool ready;
    [ObservableProperty] private bool wmiOk = true;
    [ObservableProperty] private bool onAC = true;
    [ObservableProperty] private string modelText = "";
    [ObservableProperty] private string powerText = "";
    [ObservableProperty] private bool gccRunning;
    [ObservableProperty] private string gccText = "";
    [ObservableProperty] private string statusMessage = "";
    [ObservableProperty] private Perf activeMode;
    [ObservableProperty] private string activeModeText = "";
    [ObservableProperty] private SymbolRegular activeModeIcon = SymbolRegular.CircleHalfFill24;
    [ObservableProperty] private Brush activeModeBrush = Palette.Mode(Perf.Equilibrado);

    // ================================================================== sensores
    [ObservableProperty] private string cpuTempText = "—";
    [ObservableProperty] private string gpuTempText = "—";
    [ObservableProperty] private string fansText = "—";
    [ObservableProperty] private string batteryText = "—";
    [ObservableProperty] private string wattsText = "";
    [ObservableProperty] private string timeLeftText = "";
    [ObservableProperty] private int batteryPercent;
    [ObservableProperty] private double cpuTempValue;
    [ObservableProperty] private double gpuTempValue;
    [ObservableProperty] private Brush cpuTempBrush = Palette.Ok;
    [ObservableProperty] private Brush gpuTempBrush = Palette.Ok;
    [ObservableProperty] private Brush batteryBrush = Palette.Ok;
    [ObservableProperty] private string chargeTargetText = "";
    [ObservableProperty] private double chargeLimitMarker = double.NaN;
    public ObservableCollection<double> CpuHistory { get; } = new();
    public ObservableCollection<double> WattsHistory { get; } = new();

    // ================================================================== gráfica
    [ObservableProperty] private bool gpuOn;
    [ObservableProperty] private bool gpuBusy;
    [ObservableProperty] private bool gpuAuto;
    [ObservableProperty] private string gpuStateText = "Comprobando…";
    [ObservableProperty] private string gpuMessage = "";
    [ObservableProperty] private int mux = -1;
    [ObservableProperty] private string muxText = "";
    [ObservableProperty] private bool gpuSwitchEnabled;
    public ObservableCollection<GpuProcItem> GpuProcesses { get; } = new();

    // ================================================================== modos
    public ObservableCollection<ModeOption> ModesAC { get; } = new();
    public ObservableCollection<ModeOption> ModesDC { get; } = new();
    [ObservableProperty] private bool syncWindowsPower;
    [ObservableProperty] private string cpuWattsText = "";

    // ================================================================== batería
    public ObservableCollection<IntOption> ChargeOptions { get; } = new();
    [ObservableProperty] private string healthText = "—";
    [ObservableProperty] private double healthPercent;
    [ObservableProperty] private string capacityText = "";
    [ObservableProperty] private string cyclesText = "—";

    // ================================================================== pantalla
    [ObservableProperty] private string displayText = "";
    public ObservableCollection<IntOption> RefreshOptions { get; } = new();
    public ObservableCollection<int> RefreshChoices { get; } = new();
    [ObservableProperty] private bool refreshAuto;
    [ObservableProperty] private int refreshAC;
    [ObservableProperty] private int refreshDC;

    // ================================================================== sistema / ajustes
    public ObservableCollection<BiosToggleItem> BiosToggles { get; } = new();
    [ObservableProperty] private bool startupEnabled;
    [ObservableProperty] private bool notify;
    [ObservableProperty] private bool osd;
    [ObservableProperty] private string theme = "System";
    public ObservableCollection<SwatchItem> AccentOptions { get; } = new();
    public string Version => typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";

    // ================================================================== teclado
    public static readonly (KbEffect, string)[] Effects =
    [
        (KbEffect.Estatico, "Estático"), (KbEffect.Respiracion, "Respiración"), (KbEffect.Ola, "Ola"),
        (KbEffect.Neon, "Neón"), (KbEffect.MarquesinaArcoiris, "Arcoíris"), (KbEffect.Onda, "Onda"),
        (KbEffect.Marquesina, "Marquesina"), (KbEffect.MarquesinaCircular, "Circular"), (KbEffect.Rotacion, "Rotación"),
        (KbEffect.Lluvia, "Lluvia"), (KbEffect.FundidoAlPulsar, "Fundido al pulsar"), (KbEffect.DestelloAlPulsar, "Destello al pulsar"),
        (KbEffect.Hedge, "Hedge"),
    ];

    public static string EffectName(KbEffect e) => Effects.FirstOrDefault(x => x.Item1 == e).Item2 ?? e.ToString();

    static SymbolRegular EffectIcon(KbEffect e) => e switch
    {
        KbEffect.Estatico => SymbolRegular.Lightbulb24,
        KbEffect.Respiracion => SymbolRegular.HeartPulse24,
        KbEffect.Ola => SymbolRegular.WeatherSqualls24,
        KbEffect.MarquesinaArcoiris => SymbolRegular.Color24,
        KbEffect.Neon => SymbolRegular.Sparkle24,
        KbEffect.Onda => SymbolRegular.Drop24,
        KbEffect.Lluvia => SymbolRegular.WeatherRain24,
        KbEffect.FundidoAlPulsar or KbEffect.DestelloAlPulsar => SymbolRegular.Keyboard24,
        KbEffect.Rotacion or KbEffect.MarquesinaCircular => SymbolRegular.ArrowClockwise24,
        _ => SymbolRegular.Flash24,
    };

    public ObservableCollection<EffectOption> EffectOptions { get; } = new();
    public ObservableCollection<SourceOption> SourceOptions { get; } = new();
    public ObservableCollection<SwatchItem> Swatches { get; } = new();
    public ObservableCollection<ModeColorItem> ModeColors { get; } = new();
    public ObservableCollection<PresetItem> Presets { get; } = new();
    public string[] Directions { get; } = ["Sin dirección", "Hacia la derecha", "Hacia la izquierda", "Hacia arriba", "Hacia abajo"];

    [ObservableProperty] private bool keyboardOk;
    [ObservableProperty] private string keyboardInfo = "";
    [ObservableProperty] private KbSource kbSource;
    [ObservableProperty] private KbEffect kbEffect;
    [ObservableProperty] private string kbColor = "#FFFFFF";
    [ObservableProperty] private double kbHue;
    [ObservableProperty] private double kbSat = 100;
    public ObservableCollection<SwatchItem> RecentColors { get; } = new();
    public bool HasRecentColors => RecentColors.Count > 0;

    /// <summary>Colores rápidos para el teclado, en orden de arcoíris.</summary>
    static readonly (string, string)[] KbPalette =
    [
        ("#FFFFFF", "Blanco"), ("#FFB4C8", "Rosa claro"), ("#FF3CA0", "Rosa"), ("#FF1E3C", "Rojo"), ("#FF7A00", "Naranja"),
        ("#FFD200", "Amarillo"), ("#76B900", "Verde lima"), ("#00D27A", "Verde"), ("#00E5C8", "Turquesa"), ("#00C8FF", "Cian"),
        ("#2E7DFF", "Azul"), ("#7A3CFF", "Violeta"), ("#C83CFF", "Morado"),
    ];
    [ObservableProperty] private int kbBrightness;
    [ObservableProperty] private int kbSpeed;
    [ObservableProperty] private int kbDirection;
    [ObservableProperty] private bool kbOffOnBattery;
    [ObservableProperty] private int kbBatteryBrightness;
    [ObservableProperty] private bool kbAutoOff;
    [ObservableProperty] private string newPresetName = "";

    public bool KbShowsEffect => KbSource == KbSource.Efecto;
    public bool KbShowsModeColors => KbSource == KbSource.ModoRendimiento;
    public bool KbShowsColor => KbShowsEffect && (EffectOptions.FirstOrDefault(o => o.Value == KbEffect)?.HasColor ?? true);
    public bool KbShowsSpeed => KbShowsEffect && (EffectOptions.FirstOrDefault(o => o.Value == KbEffect)?.HasSpeed ?? true);
    public bool KbShowsDirection => KbShowsEffect && (EffectOptions.FirstOrDefault(o => o.Value == KbEffect)?.HasDirection ?? false);
    public Brush KbBrush => new SolidColorBrush(ParseColor(KbColor));
    public Color KbHueColor => ParseColor(HexFromHue(KbHue));

    /// <summary>Lo que se ve en la vista previa del teclado.</summary>
    public Brush KbPreviewBrush
    {
        get
        {
            if (KbSource == KbSource.Efecto && KbEffect is KbEffect.Ola or KbEffect.MarquesinaArcoiris or KbEffect.Neon)
            {
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
                string[] cols = ["#FF1E3C", "#FF7A00", "#FFD200", "#00D27A", "#00C8FF", "#2E7DFF", "#C83CFF"];
                for (int i = 0; i < cols.Length; i++) g.GradientStops.Add(new GradientStop(ParseColor(cols[i]), i / (double)(cols.Length - 1)));
                return g;
            }
            Color c = KbSource switch
            {
                KbSource.ModoRendimiento => ParseColor(Controller.Settings.Keyboard.ModeColors.GetValueOrDefault(ActiveMode, "#FFFFFF")),
                KbSource.TemperaturaCpu => FromTuple(KeyboardService.CpuTempColor(Controller.LastSensors?.CpuTemp ?? 50)),
                KbSource.Bateria => FromTuple(KeyboardService.BatteryColor(BatteryPercent <= 0 ? 100 : BatteryPercent)),
                _ => ParseColor(KbColor),
            };
            return new SolidColorBrush(c);
        }
    }

    public double KbPreviewOpacity => Math.Max(0.12, (OnAC ? KbBrightness : KbOffOnBattery ? 0 : Math.Min(KbBrightness, KbBatteryBrightness)) / 100.0);

    static Color FromTuple((byte r, byte g, byte b) t) => Color.FromRgb(t.r, t.g, t.b);

    static Color ParseColor(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Colors.White; }
    }

    // ================================================================== carga inicial
    void LoadFromSettings()
    {
        var s = Controller.Settings;
        syncing = true;
        GpuAuto = s.GpuAuto;
        SyncWindowsPower = s.SyncWindowsPower;
        Notify = s.Notify;
        Osd = s.Osd;
        Theme = s.Theme;
        AutoUpdateCheck = s.AutoUpdateCheck;
        RefreshAuto = s.RefreshAuto;
        RefreshAC = s.RefreshAC;
        RefreshDC = s.RefreshDC;
        var k = s.Keyboard;
        KbSource = k.Source;
        KbEffect = k.Effect;
        KbColor = k.Color;
        KbHue = HueOf(ParseColor(k.Color));
        KbSat = SatOf(ParseColor(k.Color));
        KbBrightness = k.Brightness;
        KbSpeed = k.Speed;
        KbDirection = k.Direction;
        KbOffOnBattery = k.OffOnBattery;
        KbBatteryBrightness = k.BatteryBrightness;
        KbAutoOff = k.AutoOff;
        syncing = false;
        RefreshSelections();
        RefreshPresets();
        RefreshProfiles();
    }

    void RefreshSelections()
    {
        var s = Controller.Settings;
        foreach (var o in ModesAC) { o.IsSelected = o.Value == s.ModeAC; o.IsEnabled = WmiOk; }
        foreach (var o in ModesDC) { o.IsSelected = o.Value == s.ModeDC; o.IsEnabled = WmiOk; }
        foreach (var o in ChargeOptions) { o.IsSelected = o.Value == s.ChargeStop; o.IsEnabled = WmiOk; }
        foreach (var o in EffectOptions) o.IsSelected = o.Value == KbEffect;
        foreach (var o in SourceOptions) o.IsSelected = o.Value == KbSource;
        foreach (var o in Swatches) o.IsSelected = string.Equals(o.Hex, KbColor, StringComparison.OrdinalIgnoreCase);
        foreach (var o in RecentColors) o.IsSelected = string.Equals(o.Hex, KbColor, StringComparison.OrdinalIgnoreCase);
        foreach (var o in AccentOptions) o.IsSelected = string.Equals(o.Hex, Controller.Settings.Accent, StringComparison.OrdinalIgnoreCase);
        foreach (var o in RefreshOptions) o.IsSelected = o.Value == (Controller.Display?.Current ?? demoRefresh);

        var custom = CurrentCustom;
        foreach (var o in ModesAC.Concat(ModesDC))
        {
            bool ac = ModesAC.Contains(o);
            var w = PerformanceService.Watts(o.Value, ac, GpuOn, custom);
            o.Detail = isA16Gen3 ? (o.Value == Perf.Personalizado ? $"«{custom.Name}» · CPU {w.Slow} W" : $"CPU {w.Slow} W · pico {w.Fast} W") : "";
        }
        var cur = PerformanceService.Watts(ActiveMode, OnAC, GpuOn, custom);
        CpuWattsText = isA16Gen3
            ? $"La CPU ahora puede usar hasta {cur.Fast} W en ráfagas, {cur.Slow} W sostenidos y {cur.Sustained} W de media."
            : "Perfil de CPU no aplicado: este modelo no está verificado.";
    }

    void RefreshPresets()
    {
        Presets.Clear();
        foreach (var p in Controller.Settings.Keyboard.Presets)
        {
            var preset = p;
            Presets.Add(new PresetItem(preset,
                new RelayCommand(() => ApplyPreset(preset)),
                new RelayCommand(() => { Controller.Settings.Keyboard.Presets.Remove(preset); Controller.Settings.Save(); RefreshPresets(); })));
        }
    }

    // ================================================================== eventos del controlador
    bool isA16Gen3;

    void ApplyState(AppState st)
    {
        isA16Gen3 = st.Model.IsA16Gen3;
        syncing = true;
        Ready = st.Ready;
        WmiOk = st.WmiOk;
        OnAC = st.OnAC;
        GpuOn = st.GpuOn;
        GpuBusy = st.GpuBusy;
        Mux = st.Mux;
        GpuMessage = st.GpuMessage;
        GpuSwitchEnabled = st.WmiOk && !st.GpuBusy && st.Mux != 1;
        ActiveMode = st.ActiveMode;
        ActiveModeText = ModeNames[(int)st.ActiveMode];
        ActiveModeIcon = ModeIcons[(int)st.ActiveMode];
        ActiveModeBrush = Palette.Mode(st.ActiveMode);
        KeyboardOk = st.KeyboardOk;
        KeyboardInfo = st.KeyboardOk ? $"Controlador ITE detectado (firmware {st.KeyboardFirmware})" : "No se ha encontrado el controlador de iluminación";
        GccRunning = st.GccProcesses.Count > 0;
        GccText = GccRunning ? $"Abierto: {string.Join(", ", st.GccProcesses.Distinct())}" : Gcc.IsInstalled() ? "Instalado, pero cerrado" : "No instalado";
        ModelText = st.Model.Model.Length > 0 ? $"{st.Model.Model} · BIOS {st.Model.Bios}" : "";
        StatusMessage = st.WmiOk ? "" : st.GpuMessage;
        GpuStateText = !st.Ready ? "Comprobando…"
            : st.GpuBusy ? "Cambiando…"
            : st.Mux == 1 ? "Encendida · modo solo dGPU (MUX)"
            : st.GpuOn ? "Encendida · modo híbrido" : "Apagada · ahorrando batería";
        MuxText = st.Mux switch { 0 => "Híbrido (Optimus)", 1 => "Solo dGPU", _ => "Desconocido" };
        syncing = false;

        if (Controller.Battery is { } b)
        {
            HealthPercent = Math.Max(0, b.HealthPercent);
            HealthText = b.HealthPercent > 0 ? $"{b.HealthPercent:0} %" : "—";
            CapacityText = b.DesignCapacity > 0 ? $"{b.FullCapacity / 1000.0:0.0} de {b.DesignCapacity / 1000.0:0.0} Wh" : "";
            CyclesText = b.CycleCount >= 0 ? b.CycleCount.ToString() : "—";
        }
        UpdateDisplay();
        if (BiosToggles.Count == 0 && Controller.Toggles.Count > 0)
            foreach (var t in A16Control.Core.BiosToggles.All)
                if (Controller.Toggles.TryGetValue(t.Key, out var v) && v is { } on)
                    BiosToggles.Add(new BiosToggleItem(t, on, (key, val) => Controller.SetToggleAsync(key, val)));

        UpdateProfileState(st);
        RefreshSelections();
        OnPropertyChanged(nameof(KbPreviewBrush));
        OnPropertyChanged(nameof(KbPreviewOpacity));
        OnPropertyChanged(nameof(IsSelectedActive));
    }

    void UpdateDisplay()
    {
        var d = Controller.Display;
        if (d == null) return;
        DisplayText = $"{d.Width} × {d.Height} a {d.Current} Hz";
        if (RefreshOptions.Count != d.Rates.Length || !RefreshOptions.Select(o => o.Value).SequenceEqual(d.Rates))
        {
            RefreshOptions.Clear();
            RefreshChoices.Clear();
            RefreshChoices.Add(0);
            foreach (var r in d.Rates)
            {
                RefreshOptions.Add(new IntOption(r, $"{r} Hz", hz => _ = SetRefreshNow(hz)));
                RefreshChoices.Add(r);
            }
            // Al vaciar la lista los ComboBox pierden la selección: volver a mostrar la guardada
            OnPropertyChanged(nameof(RefreshAC));
            OnPropertyChanged(nameof(RefreshDC));
        }
    }

    void ApplySensors(Sensors s)
    {
        CpuTempText = s.CpuTemp is { } c ? $"{c} °C" : "—";
        GpuTempText = !GpuOn ? "Apagada" : s.GpuTemp is { } g ? $"{g} °C" : "—";
        CpuTempValue = s.CpuTemp ?? 0;
        GpuTempValue = GpuOn ? s.GpuTemp ?? 0 : 0;
        CpuTempBrush = Palette.TempBrush(s.CpuTemp);
        GpuTempBrush = Palette.TempBrush(GpuOn ? s.GpuTemp : null);
        BatteryBrush = Palette.BatteryBrush(s.BatteryPercent, s.OnAC);
        int limit = Controller.Settings.ChargeStop;
        ChargeLimitMarker = limit < 100 ? limit : double.NaN;
        ChargeTargetText = ChargeEstimate(s, limit);
        FansText = s.Fan1 == 0 && s.Fan2 == 0 ? "Parados" : $"{s.Fan1?.ToString() ?? "—"} · {s.Fan2?.ToString() ?? "—"}";
        BatteryPercent = s.BatteryPercent;
        BatteryText = s.BatteryPercent >= 0 ? $"{s.BatteryPercent} %" : "—";
        WattsText = Math.Abs(s.Watts) >= 0.5 ? (s.Watts > 0 ? $"+{s.Watts:0.0} W cargando" : $"{-s.Watts:0.0} W de consumo") : s.OnAC ? "Enchufado" : "";
        TimeLeftText = !s.OnAC && s.BatterySecondsLeft > 0 ? $"Quedan {Duration(s.BatterySecondsLeft)}" : "";
        PowerText = (s.OnAC ? "Enchufado" : "Con batería") + (s.BatteryPercent >= 0 ? $" · {s.BatteryPercent} %" : "");
        if (s.CpuTemp is { } t) Push(CpuHistory, t);
        CpuTempNow = s.CpuTemp ?? double.NaN;
        Push(WattsHistory, Math.Abs(s.Watts));
        if (KbSource is KbSource.TemperaturaCpu or KbSource.Bateria) OnPropertyChanged(nameof(KbPreviewBrush));
    }

    static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{Math.Max(1, t.Minutes)} min";
    }

    /// <summary>Cuánto falta para llegar al límite de carga con lo que entra ahora.</summary>
    string ChargeEstimate(Sensors s, int limit)
    {
        if (!s.OnAC || s.BatteryPercent < 0) return "";
        if (s.BatteryPercent >= limit) return limit < 100 ? $"Se mantiene en el {limit} % para cuidar la batería" : "Carga completa";
        int full = Controller.Battery?.FullCapacity ?? 0;   // mWh
        string target = limit < 100 ? $"hasta el {limit} %" : "";
        if (s.Watts < 1 || full <= 0) return limit < 100 ? $"Cargando {target}" : "Cargando";
        double hours = (limit - s.BatteryPercent) / 100.0 * full / 1000.0 / s.Watts;
        if (hours > 12) return limit < 100 ? $"Cargando {target}" : "Cargando";
        return limit < 100 ? $"Al {limit} % en unos {Duration(hours * 3600)}" : $"Llena en unos {Duration(hours * 3600)}";
    }

    static void Push(ObservableCollection<double> c, double v)
    {
        c.Add(v);
        while (c.Count > 150) c.RemoveAt(0);   // 5 minutos a 2 s
    }

    // ================================================================== acciones: gráfica
    partial void OnGpuOnChanged(bool value)
    {
        if (syncing) return;
        _ = SetGpu(value);
    }

    async Task SetGpu(bool on)
    {
        string? err = await Controller.SetGpuAsync(on);
        if (err != null) await Dialogs.Info("Gráfica NVIDIA", err);
    }

    partial void OnGpuAutoChanged(bool value)
    {
        if (!syncing) Controller.SetGpuAuto(value);
    }

    [RelayCommand]
    async Task RefreshGpuProcesses()
    {
        var list = await Controller.GpuProcessesAsync();
        GpuProcesses.Clear();
        foreach (var p in list)
        {
            var pid = p.Pid;
            GpuProcesses.Add(new GpuProcItem(p.Pid, p.Name, new AsyncRelayCommand(async () =>
            {
                if (await Dialogs.Confirm("Cerrar programa", $"¿Cerrar {p.Name}? Perderás lo que no hayas guardado en él.", "Cerrar"))
                {
                    await Controller.KillAsync(pid);
                    await RefreshGpuProcesses();
                }
            })));
        }
    }

    [RelayCommand]
    async Task SwitchMux()
    {
        bool toDgpu = Mux == 0;
        string info = toDgpu
            ? "En modo «solo dGPU» la pantalla va conectada directamente a la RTX: algo más de FPS y G-Sync en la pantalla del portátil, pero gasta bastante más batería y la gráfica ya no se puede apagar.\n\nHace falta reiniciar."
            : "Vuelve al modo híbrido (Optimus): la pantalla va por la gráfica AMD y la RTX se puede apagar para ahorrar batería.\n\nHace falta reiniciar.";
        if (!await Dialogs.Confirm("Modo MUX", info, "Cambiar")) return;
        if (!await Controller.SetMuxAsync(toDgpu)) { await Dialogs.Info("Modo MUX", "La BIOS no ha aceptado el cambio."); return; }
        if (await Dialogs.Confirm("Modo MUX", "Hecho. ¿Reinicio ahora? Guarda antes lo que tengas abierto.", "Reiniciar"))
            Process.Start(Proc.System32("shutdown.exe"), "/r /t 5");
    }

    [RelayCommand]
    static void OpenNvidiaPanel()
    {
        try { Process.Start(new ProcessStartInfo("shell:AppsFolder\\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel") { UseShellExecute = true }); }
        catch { }
    }

    // ================================================================== acciones: modos, batería, pantalla
    partial void OnSyncWindowsPowerChanged(bool value)
    {
        if (!syncing) Controller.SetSyncWindowsPower(value);
    }

    void SetCharge(int v)
    {
        Controller.SetChargeLimit(v);
        RefreshSelections();
    }

    async Task SetRefreshNow(int hz)
    {
        await Controller.SetRefreshNowAsync(hz);
        UpdateDisplay();
        RefreshSelections();
    }

    partial void OnRefreshAutoChanged(bool value) { if (!syncing) Controller.SetRefresh(value, RefreshAC, RefreshDC); }
    partial void OnRefreshACChanged(int value) { if (!syncing) Controller.SetRefresh(RefreshAuto, value, RefreshDC); }
    partial void OnRefreshDCChanged(int value) { if (!syncing) Controller.SetRefresh(RefreshAuto, RefreshAC, value); }

    // ================================================================== acciones: sistema
    [RelayCommand]
    async Task DisableGcc()
    {
        if (!await Dialogs.Confirm("Desactivar GIGABYTE Control Center",
                "Voy a cerrar GCC y quitarlo del inicio de Windows (su tarea programada queda desactivada, no se borra nada).\n\n" +
                "El servicio GprocSrvc se queda, por si lo usan las teclas Fn. Para volver a GCC basta con abrirlo.", "Desactivar")) return;
        string r = await Controller.DisableGccAsync();
        await Dialogs.Info("GIGABYTE Control Center", r);
    }

    partial void OnStartupEnabledChanged(bool value)
    {
        if (syncing) return;
        _ = Task.Run(() =>
        {
            bool ok = StartupTask.Set(value, Environment.ProcessPath ?? "", out var err);
            bool now = StartupTask.IsEnabled();
            ui.BeginInvoke(async () =>
            {
                syncing = true; StartupEnabled = now; syncing = false;
                if (!ok) await Dialogs.Info("Arrancar con Windows", "No he podido cambiar la tarea de inicio:\n" + err);
            });
        });
    }

    public void RefreshStartup() => Task.Run(() =>
    {
        bool on = StartupTask.IsEnabled();
        ui.BeginInvoke(() => { syncing = true; StartupEnabled = on; syncing = false; });
    });

    partial void OnNotifyChanged(bool value) { if (!syncing) { Controller.Settings.Notify = value; Controller.Settings.Save(); } }
    partial void OnOsdChanged(bool value) { if (!syncing) { Controller.Settings.Osd = value; Controller.Settings.Save(); } }

    partial void OnThemeChanged(string value)
    {
        if (syncing) return;
        Controller.Settings.Theme = value;
        Controller.Settings.Save();
        ThemeHelper.Apply(value);
        RefreshSelections();
    }

    void SetAccent(string hex)
    {
        Controller.Settings.Accent = hex;
        Controller.Settings.Save();
        ThemeHelper.SetAccent(hex);
        RefreshSelections();
    }

    [RelayCommand]
    static void OpenLogFolder() => Process.Start("explorer.exe", $"\"{Log.Dir}\"");

    [RelayCommand]
    static void OpenRepo()
    {
        try { Process.Start(new ProcessStartInfo(Updater.RepoUrl) { UseShellExecute = true }); } catch { }
    }

    [RelayCommand]
    async Task ShowDiagnostics()
    {
        string text = await Controller.DiagnosticsAsync();
        var diag = new Views.DiagnosticsWindow(text, Mux);
        if (App.MainShell is { IsVisible: true } owner) diag.Owner = owner;
        diag.ShowDialog();
    }

    [RelayCommand]
    async Task ExportSettings()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "A16Control-ajustes.json", Filter = "Ajustes (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try { File.WriteAllText(dlg.FileName, Controller.Settings.Export()); }
        catch (Exception e) { await Dialogs.Info("Exportar ajustes", "No he podido guardar el archivo:\n" + e.Message); }
    }

    [RelayCommand]
    async Task ImportSettings()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Ajustes (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        string json;
        try { json = File.ReadAllText(dlg.FileName); }
        catch (Exception e) { await Dialogs.Info("Importar ajustes", "No he podido leer el archivo:\n" + e.Message); return; }
        var imported = AppSettings.Import(json);
        if (imported == null) { await Dialogs.Info("Importar ajustes", "El archivo no es válido."); return; }
        var s = Controller.Settings;
        s.ModeAC = imported.ModeAC; s.ModeDC = imported.ModeDC; s.GpuAuto = imported.GpuAuto; s.ChargeStop = imported.ChargeStop;
        s.SyncWindowsPower = imported.SyncWindowsPower; s.Notify = imported.Notify; s.Osd = imported.Osd; s.Keyboard = imported.Keyboard;
        s.RefreshAuto = imported.RefreshAuto; s.RefreshAC = imported.RefreshAC; s.RefreshDC = imported.RefreshDC; s.ChargeKnown = true;
        // Los perfiles personalizados también van en el archivo exportado: antes se perdían al importar
        if (imported.CustomProfiles.Count > 0)
        {
            s.CustomProfiles = imported.CustomProfiles;
            s.ActiveCustomId = imported.ActiveCustomId;
        }
        if (s.ModeAC == Perf.Personalizado && s.CustomProfiles.Count == 0) s.ModeAC = Perf.Equilibrado;
        s.Theme = imported.Theme;
        s.Accent = imported.Accent;
        ThemeHelper.Apply(s.Theme, s.Accent);
        s.Save();
        SelectedProfile = null;
        LoadFromSettings();
        Controller.SetChargeLimit(s.ChargeStop);
        Controller.SetMode(OnAC, OnAC ? s.ModeAC : s.ModeDC);
        Controller.ApplyKeyboard();
        await Dialogs.Info("Importar ajustes", "Ajustes importados y aplicados.");
    }

    // ================================================================== acciones: teclado
    void SetEffect(KbEffect e) => KbEffect = e;
    void SetSource(KbSource s) => KbSource = s;

    partial void OnKbSourceChanged(KbSource value) { Controller.Settings.Keyboard.Source = value; KbChanged(); }
    partial void OnKbEffectChanged(KbEffect value) { Controller.Settings.Keyboard.Effect = value; KbChanged(); }
    partial void OnKbBrightnessChanged(int value) { Controller.Settings.Keyboard.Brightness = value; KbChanged(); }
    partial void OnKbSpeedChanged(int value) { Controller.Settings.Keyboard.Speed = value; KbChanged(); }
    partial void OnKbDirectionChanged(int value) { Controller.Settings.Keyboard.Direction = (byte)value; KbChanged(); }
    partial void OnKbOffOnBatteryChanged(bool value) { Controller.Settings.Keyboard.OffOnBattery = value; KbChanged(); }
    partial void OnKbBatteryBrightnessChanged(int value) { Controller.Settings.Keyboard.BatteryBrightness = value; KbChanged(); }

    partial void OnKbAutoOffChanged(bool value)
    {
        if (!syncing) Controller.SetKeyboardAutoOff(value);
    }

    partial void OnKbColorChanged(string value)
    {
        if (!IsHex(value)) return;
        Controller.Settings.Keyboard.Color = value.ToUpperInvariant();
        if (!syncingHue)
        {
            syncingHue = true;
            var c = ParseColor(value);
            if (SatOf(c) > 0.5) KbHue = HueOf(c);   // con el blanco el tono no cambia
            KbSat = SatOf(c);
            syncingHue = false;
        }
        OnPropertyChanged(nameof(KbBrush));
        KbChanged();
    }

    bool syncingHue;

    partial void OnKbHueChanged(double value)
    {
        OnPropertyChanged(nameof(KbHueColor));
        if (syncingHue || syncing) return;
        syncingHue = true;
        KbColor = HexFromHsv(value, KbSat);
        syncingHue = false;
    }

    partial void OnKbSatChanged(double value)
    {
        OnPropertyChanged(nameof(KbHueColor));
        if (syncingHue || syncing) return;
        syncingHue = true;
        KbColor = HexFromHsv(KbHue, value);
        syncingHue = false;
    }

    /// <summary>Guarda en «Recientes» un color hecho a mano (no uno de la paleta).</summary>
    void RememberCustomColor()
    {
        var k = Controller.Settings.Keyboard;
        if (k.Source != KbSource.Efecto || !IsHex(KbColor)) return;
        if (Swatches.Any(s => string.Equals(s.Hex, KbColor, StringComparison.OrdinalIgnoreCase))) return;
        if (k.RecentColors.FirstOrDefault() is { } first && string.Equals(first, KbColor, StringComparison.OrdinalIgnoreCase)) return;
        k.AddRecent(KbColor);
        Controller.Settings.Save();
        RefreshRecentColors();
    }

    void RefreshRecentColors()
    {
        RecentColors.Clear();
        foreach (var hex in Controller.Settings.Keyboard.RecentColors) RecentColors.Add(new SwatchItem(hex, h => KbColor = h));
        foreach (var o in RecentColors) o.IsSelected = string.Equals(o.Hex, KbColor, StringComparison.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(HasRecentColors));
    }

    void KbChanged()
    {
        OnPropertyChanged(nameof(KbShowsEffect));
        OnPropertyChanged(nameof(KbShowsModeColors));
        OnPropertyChanged(nameof(KbShowsColor));
        OnPropertyChanged(nameof(KbShowsSpeed));
        OnPropertyChanged(nameof(KbShowsDirection));
        OnPropertyChanged(nameof(KbPreviewBrush));
        OnPropertyChanged(nameof(KbPreviewOpacity));
        if (syncing) return;
        RefreshSelections();
        QueueKeyboard();
    }

    void QueueKeyboard()
    {
        kbDebounce.Stop();
        kbDebounce.Start();
        OnPropertyChanged(nameof(KbPreviewBrush));
    }

    [RelayCommand]
    void KeyboardOff() => KbBrightness = 0;

    [RelayCommand]
    async Task ReconnectKeyboard()
    {
        if (!await Controller.ReconnectKeyboardAsync())
            await Dialogs.Info("Teclado", "No encuentro el controlador de iluminación del teclado.");
    }

    [RelayCommand]
    void SavePreset()
    {
        string name = string.IsNullOrWhiteSpace(NewPresetName) ? $"{EffectName(KbEffect)} {Presets.Count + 1}" : NewPresetName.Trim();
        Controller.Settings.Keyboard.Presets.Add(new KeyboardPreset
        {
            Name = name, Effect = KbEffect, Color = KbColor, Brightness = KbBrightness, Speed = KbSpeed, Direction = (byte)KbDirection,
        });
        Controller.Settings.Save();
        NewPresetName = "";
        RefreshPresets();
    }

    void ApplyPreset(KeyboardPreset p)
    {
        syncing = true;
        KbSource = KbSource.Efecto;
        KbEffect = p.Effect;
        KbColor = p.Color;
        KbBrightness = p.Brightness;
        KbSpeed = p.Speed;
        KbDirection = p.Direction;
        syncing = false;
        var k = Controller.Settings.Keyboard;
        k.Source = KbSource.Efecto; k.Effect = p.Effect; k.Color = p.Color; k.Brightness = p.Brightness; k.Speed = p.Speed; k.Direction = p.Direction;
        KbChanged();
    }

    // ================================================================== utilidades de color
    static bool IsHex(string s) => s.Length == 7 && s[0] == '#' && int.TryParse(s.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _);

    static double HueOf(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d < 1e-6) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    /// <summary>Saturación 0-100 (0 = blanco).</summary>
    static double SatOf(Color c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        return max <= 0 ? 0 : Math.Round((max - min) / max * 100);
    }

    /// <summary>Color con el tono y la saturación dados y brillo máximo (el brillo lo pone el teclado).</summary>
    static string HexFromHsv(double h, double sat)
    {
        var full = ParseColor(HexFromHue(h));
        double s = Math.Clamp(sat, 0, 100) / 100;
        byte Mix(byte v) => (byte)Math.Round(255 - (255 - v) * s);
        return $"#{Mix(full.R):X2}{Mix(full.G):X2}{Mix(full.B):X2}";
    }

    static string HexFromHue(double h)
    {
        double x = 1 - Math.Abs(h / 60 % 2 - 1);
        (double r, double g, double b) = (h % 360) switch
        {
            < 60 => (1.0, x, 0.0),
            < 120 => (x, 1.0, 0.0),
            < 180 => (0.0, 1.0, x),
            < 240 => (0.0, x, 1.0),
            < 300 => (x, 0.0, 1.0),
            _ => (1.0, 0.0, x),
        };
        return $"#{(int)(r * 255):X2}{(int)(g * 255):X2}{(int)(b * 255):X2}";
    }

    // ================================================================== modo demostración (capturas)
    int demoRefresh;

    public void LoadDemo(bool onBattery)
    {
        demoRefresh = 165;
        ApplyState(new AppState
        {
            Ready = true, WmiOk = true, OnAC = !onBattery, GpuOn = !onBattery, Mux = 0, KeyboardOk = true, KeyboardFirmware = "0CDB",
            ActiveMode = onBattery ? Perf.Silencioso : Perf.Equilibrado,
            Model = new ModelInfo("GIGABYTE GAMING A16 3WH", "GA63WH", "FB07"),
            GpuPower = onBattery ? null : new GpuPowerInfo(50, 5, 85, 57.4, 12),
        });
        var rnd = new Random(4);
        for (int i = 0; i < 150; i++)
            ApplySensors(new Sensors
            {
                CpuTemp = (int)(52 + 9 * Math.Sin(i / 9.0) + rnd.Next(0, 5)), GpuTemp = onBattery ? null : 48 + rnd.Next(0, 4),
                Fan1 = onBattery ? 0 : 2900, Fan2 = onBattery ? 0 : 2750, OnAC = !onBattery, BatteryPercent = onBattery ? 78 : 93,
                Watts = onBattery ? -(11 + 4 * Math.Sin(i / 7.0)) : 10.7, BatterySecondsLeft = onBattery ? 4 * 3600 + 25 * 60 : -1,
            });
        HealthPercent = 96; HealthText = "96 %"; CapacityText = "73,2 de 76,0 Wh"; CyclesText = "41";
        DisplayText = "2560 × 1600 a 165 Hz";
        RefreshOptions.Clear();
        foreach (var r in new[] { 60, 165 }) RefreshOptions.Add(new IntOption(r, $"{r} Hz", _ => { }) { IsSelected = r == 165 });
        RefreshChoices.Clear(); RefreshChoices.Add(0); RefreshChoices.Add(60); RefreshChoices.Add(165);
        foreach (var t in A16Control.Core.BiosToggles.All.Take(6))
            BiosToggles.Add(new BiosToggleItem(t, t.Key is "powerled" or "batteryled" or "postanim", (_, v) => Task.FromResult<bool?>(v)));
        GccRunning = true; GccText = "Abierto: GCC.exe";
        RefreshSelections();
    }
}
