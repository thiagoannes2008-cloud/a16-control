using System.Text;

namespace A16Control.Core;

/// <summary>Instantánea del estado para la interfaz.</summary>
public sealed record AppState
{
    public bool Ready { get; init; }
    public bool WmiOk { get; init; }
    public bool OnAC { get; init; } = true;
    public bool GpuOn { get; init; }
    public bool GpuBusy { get; init; }
    public int Mux { get; init; } = -1;
    public string GpuMessage { get; init; } = "";
    public bool KeyboardOk { get; init; }
    public string? KeyboardFirmware { get; init; }
    public IReadOnlyList<string> GccProcesses { get; init; } = [];
    public Perf ActiveMode { get; init; }
    public ModelInfo Model { get; init; } = new("", "", "");
    /// <summary>Límites de vatios de la RTX según el driver (null si está apagada o no se pueden leer).</summary>
    public GpuPowerInfo? GpuPower { get; init; }
    /// <summary>null = sin probar; false = el driver no deja cambiar el límite en este portátil.</summary>
    public bool? GpuLimitSupported { get; init; }
    /// <summary>Escribiendo la curva de ventiladores (tarda unos segundos).</summary>
    public bool ApplyingProfile { get; init; }
}

/// <summary>Cerebro de la app: aplica perfiles al enchufar/desenchufar, gráfica automática, teclado, carga y refresco.</summary>
public sealed class AppController : IDisposable
{
    readonly HwQueue hw = new();
    readonly IGbWmi wmi;
    readonly ISystemOps sys;
    readonly GpuService gpu;
    readonly IteKeyboard? ite;
    readonly KeyboardService? kb;
    // se escribe en el hilo del hardware y se lee desde la interfaz
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool?> toggles = new();

    AppState state = new();
    bool pendingAutoOff, autoOffNotified;
    int? lastCpuTemp;
    string? curveWritten;       // última curva enviada a la BIOS (no repetir 14 s de escritura)
    bool gpuLimitTouched;       // hemos cambiado el límite del driver y hay que devolverlo al salir del perfil

    public AppSettings Settings { get; }
    public AppState State => state;
    public Sensors? LastSensors { get; private set; }
    public BatteryInfo? Battery { get; private set; }
    public DisplayService.Info? Display { get; private set; }
    public IReadOnlyDictionary<string, bool?> Toggles => toggles;

    public event Action<AppState>? StateChanged;
    public event Action<Sensors>? SensorsUpdated;
    /// <summary>Aviso para el usuario (título, texto).</summary>
    public event Action<string, string>? Notification;
    /// <summary>La UI debe preguntar si cierra estos programas para apagar la gráfica.</summary>
    public Func<IReadOnlyList<GpuProc>, bool>? AskKillGpuApps { get; set; }

    public AppController(AppSettings settings, IGbWmi? wmi = null, ISystemOps? sys = null, bool keyboard = true)
    {
        Settings = settings;
        this.wmi = wmi ?? new GbWmi();
        this.sys = sys ?? new WindowsSystemOps();
        gpu = new GpuService(this.wmi, this.sys);
        if (keyboard)
        {
            ite = new IteKeyboard();
            kb = new KeyboardService(ite);
        }
    }

    void Update(Func<AppState, AppState> f)
    {
        state = f(state);
        StateChanged?.Invoke(state);
    }

    void Notify(string title, string text)
    {
        if (Settings.Notify) Notification?.Invoke(title, text);
    }

    Perf ModeFor(bool ac) => PerformanceService.Effective(ac ? Settings.ModeAC : Settings.ModeDC, ac);

    // ------------------------------------------------------------------ arranque
    public Task InitializeAsync() => hw.Run(() =>
    {
        try { InitializeCore(); }
        catch (Exception e)
        {
            // Que la interfaz no se quede para siempre en «Comprobando…»
            Log.W("Error al arrancar: " + e);
            Update(s => s with { Ready = true, GpuMessage = s.WmiOk ? s.GpuMessage : "Error al arrancar: " + e.Message });
        }
    });

    void InitializeCore()
    {
        var model = SystemInfo.ReadModel();
        Log.W($"Equipo: {model.Model} · SKU {model.Sku} · BIOS {model.Bios}");
        bool ok = wmi.Available();
        bool kbOk = ite?.Open() ?? false;
        if (kbOk && !Settings.Keyboard.Known && kb!.Read() is { } current)
        {
            KeyboardService.Adopt(Settings.Keyboard, current);
            Settings.Save();
            Log.W($"Luz del teclado adoptada: {Settings.Keyboard.Effect}, brillo {Settings.Keyboard.Brightness} %");
        }
        Update(s => s with { Model = model, WmiOk = ok, KeyboardOk = kbOk, KeyboardFirmware = ite?.Firmware, GpuOn = sys.GpuPresent() });
        if (!ok)
        {
            Update(s => s with { Ready = true, GpuMessage = "No encuentro la interfaz WMI de Gigabyte. ¿Se ha abierto como administrador?" });
            if (kbOk) ApplyKeyboardCore(force: true);
            return;
        }
        Update(s => s with { Mux = gpu.MuxMode(), GccProcesses = Gcc.RunningProcesses() });

        if (!Settings.ChargeKnown)
        {
            Settings.ChargeStop = BatteryService.ReadChargeLimit(wmi);
            Settings.ChargeKnown = true;
            Settings.Save();
        }
        else BatteryService.ApplyChargeLimit(wmi, Settings.ChargeStop);

        foreach (var t in BiosToggles.All) toggles[t.Key] = BiosToggles.Read(wmi, t);
        Battery = BatteryService.ReadInfo();
        Display = DisplayService.Read();
        if (kbOk) kb!.ApplyAutoOff(Settings.Keyboard.AutoOff);

        ApplyPowerSourceCore(initial: true);
        Update(s => s with { Ready = true });
    }

    // ------------------------------------------------------------------ corriente
    /// <summary>Llamar al cambiar entre enchufado y batería (o al volver de suspensión).</summary>
    public void PowerSourceChanged(bool resumed = false) => hw.Post(() =>
    {
        bool ac = Power.OnAC();
        if (!resumed && ac == state.OnAC && state.Ready) return;
        Log.W(resumed ? "Vuelta de suspensión" : ac ? "Enchufado" : "Desenchufado");
        if (resumed)
        {
            kb?.Invalidate();
            curveWritten = null;   // la BIOS puede haber vuelto a su curva
            if (state.WmiOk) BatteryService.ApplyChargeLimit(wmi, Settings.ChargeStop);
        }
        ApplyPowerSourceCore(initial: resumed);
    });

    void ApplyPowerSourceCore(bool initial)
    {
        bool ac = Power.OnAC();
        bool gpuOn = sys.GpuPresent();
        int mux = gpu.MuxMode();
        pendingAutoOff = false;
        autoOffNotified = false;
        Update(s => s with { OnAC = ac, GpuOn = gpuOn, Mux = mux, ActiveMode = ModeFor(ac) });
        string? note = null;

        if (state.WmiOk && Settings.GpuAuto && mux != 1)
        {
            if (ac && !gpuOn) note = GpuOnCore(interactive: false);
            else if (!ac && gpuOn) note = GpuOffCore(interactive: false);
        }
        if (state.WmiOk) ApplyPerfCore(ac);
        if (Settings.RefreshAuto) DisplayService.SetRate(ac ? Settings.RefreshAC : Settings.RefreshDC);
        Display = DisplayService.Read();
        ApplyKeyboardCore(force: initial);
        Update(s => s);

        if (!initial)
        {
            string mode = ModeFor(ac).ToString();
            string text = $"Modo {mode} · gráfica {(state.GpuOn ? "encendida" : ac ? "apagada" : "apagada para ahorrar batería")}";
            if (note != null) text += "\n" + note;
            Notify(ac ? "Enchufado" : "Con batería", text);
        }
    }

    void ApplyPerfCore(bool ac)
    {
        Perf m = ModeFor(ac);
        CustomProfile? custom = null;
        bool writeCurve = false;
        if (m == Perf.Personalizado)
        {
            custom = SafeLimits.Sanitize(Settings.ActiveCustom().Clone(), state.GpuOn, state.GpuPower);
            string key = custom.Fans == FanControlMode.Curva ? string.Join(";", FanCurve.ToBiosPoints(custom.Curve)) : "";
            writeCurve = custom.Fans == FanControlMode.Curva && key != curveWritten;
            if (writeCurve) Update(s => s with { ApplyingProfile = true });
            curveWritten = custom.Fans == FanControlMode.Curva ? key : null;
        }
        else curveWritten = null;   // otro modo: la BIOS vuelve a su curva, hay que reescribir la próxima vez

        PerformanceService.Apply(wmi, m, ac, state.GpuOn, state.Model.IsA16Gen3, custom, sys.Sleep, writeCurve);
        ApplyGpuLimit(custom);
        if (Settings.SyncWindowsPower) WinPower.Set(m == Perf.Personalizado ? Perf.Turbo : m);
        Update(s => s with { ActiveMode = m, ApplyingProfile = false });
    }

    /// <summary>Límite de vatios de la RTX por el driver: solo en perfiles personalizados y si el driver lo admite.</summary>
    void ApplyGpuLimit(CustomProfile? custom)
    {
        if (!state.GpuOn) { gpuLimitTouched = false; return; }
        var info = GpuPowerService.Read();
        Update(s => s with { GpuPower = info });
        if (custom is { GpuLimit: > 0 } && state.GpuLimitSupported != false)
        {
            bool ok = GpuPowerService.SetLimit(custom.GpuLimit, info);
            gpuLimitTouched |= ok;
            Update(s => s with { GpuLimitSupported = ok, GpuPower = GpuPowerService.Read() ?? info });
        }
        else if (gpuLimitTouched && info != null)
        {
            GpuPowerService.SetLimit((int)Math.Round(info.Default), info);   // devolver el límite de fábrica
            gpuLimitTouched = false;
        }
    }

    // ------------------------------------------------------------------ perfiles personalizados
    /// <summary>Guarda el perfil y, si está en uso, lo aplica ya. Devuelve el perfil tal como queda tras los márgenes.</summary>
    public Task<CustomProfile> SaveCustomProfileAsync(CustomProfile edited, bool use)
    {
        // La lista de perfiles se toca en el hilo que llama (la interfaz), igual que al crear o borrar perfiles:
        // así la interfaz nunca la recorre mientras el hilo del hardware la modifica.
        var p = SafeLimits.Sanitize(edited, gpuOn: false, state.GpuPower);
        int i = Settings.CustomProfiles.FindIndex(x => x.Id == p.Id);
        if (i >= 0) Settings.CustomProfiles[i] = p; else Settings.CustomProfiles.Add(p);
        if (use) { Settings.ActiveCustomId = p.Id; Settings.ModeAC = Perf.Personalizado; }
        Settings.Save();
        return hw.Run(() =>
        {
            if (state.WmiOk && state.OnAC && Settings.ModeAC == Perf.Personalizado && Settings.ActiveCustomId == p.Id)
            {
                ApplyPerfCore(true);
                ApplyKeyboardCore(force: false);
            }
            return p;
        });
    }

    public void DeleteCustomProfile(string id)
    {
        Settings.CustomProfiles.RemoveAll(x => x.Id == id);
        if (Settings.ActiveCustomId == id) Settings.ActiveCustomId = Settings.CustomProfiles.FirstOrDefault()?.Id;
        if (Settings.CustomProfiles.Count == 0 && Settings.ModeAC == Perf.Personalizado) Settings.ModeAC = Perf.Equilibrado;
        Settings.Save();
        hw.Post(() => { if (state.WmiOk && state.OnAC) ApplyPerfCore(true); });
    }

    /// <summary>Curva que tiene ahora mismo la BIOS (null si no se puede leer).</summary>
    public Task<List<FanPoint>?> ReadBiosCurveAsync() => hw.Run(() =>
    {
        var pts = FanCurve.Read(wmi);
        return pts?.Take(SafeLimits.CurvePoints).Select(p => new FanPoint(p.Temp, FanCurve.FromBios(p.Value))).ToList();
    });

    // ------------------------------------------------------------------ gráfica
    string? GpuOffCore(bool interactive)
    {
        Update(s => s with { GpuBusy = true, GpuMessage = "Apagando la gráfica…" });
        var r = gpu.TurnOff(interactive ? AskKillGpuApps : null, out var msg, out _);
        bool on = sys.GpuPresent();
        string? note = null;
        string uiMsg = "";
        switch (r)
        {
            case GpuResult.Ok: pendingAutoOff = false; break;
            case GpuResult.Busy:
                pendingAutoOff = true;
                uiMsg = msg + ". La apago en cuanto la suelten.";
                if (!autoOffNotified) { autoOffNotified = true; note = "No apago la gráfica todavía. " + msg + "."; }
                break;
            case GpuResult.Cancelled: break;
            default: uiMsg = msg ?? ""; note = msg; break;
        }
        Update(s => s with { GpuOn = on, GpuBusy = false, GpuMessage = uiMsg });
        return note;
    }

    string? GpuOnCore(bool interactive)
    {
        pendingAutoOff = false;
        Update(s => s with { GpuBusy = true, GpuMessage = "Encendiendo la gráfica…" });
        var r = gpu.TurnOn(out var msg);
        Update(s => s with { GpuOn = sys.GpuPresent(), GpuBusy = false, GpuMessage = r == GpuResult.Ok ? "" : msg ?? "" });
        return r == GpuResult.Ok ? null : msg;
    }

    /// <summary>Encender o apagar la gráfica a mano. Devuelve un mensaje de error o null.</summary>
    public Task<string?> SetGpuAsync(bool on) => hw.Run(() =>
    {
        // En los casos en que no se hace nada hay que reenviar el estado: el interruptor de la interfaz ya se movió
        if (!state.WmiOk || state.GpuBusy) { Update(s => s); return (string?)null; }
        if (state.Mux == 1) { Update(s => s); return "La gráfica está en modo «solo dGPU» (MUX). Para poder apagarla, pasa a modo híbrido y reinicia."; }
        string? error = on ? GpuOnCore(true) : GpuOffCore(true);
        ApplyPerfCore(state.OnAC);   // la CPU usa otros límites con y sin dGPU
        return error;
    });

    public void SetGpuAuto(bool on)
    {
        Settings.GpuAuto = on;
        Settings.Save();
        if (on) hw.Post(() => ApplyPowerSourceCore(initial: true));
    }

    public Task<bool> SetMuxAsync(bool dgpuOnly) => hw.Run(() => gpu.SetMux(dgpuOnly));

    public Task<IReadOnlyList<GpuProc>> GpuProcessesAsync() => hw.Run(() => (IReadOnlyList<GpuProc>)gpu.Processes());

    public Task KillAsync(int pid) => hw.Run(() => sys.Kill(pid));

    // ------------------------------------------------------------------ modos
    public void SetMode(bool forAC, Perf m)
    {
        if (!forAC && m is Perf.Gaming or Perf.Turbo or Perf.Personalizado) return;
        if (forAC) Settings.ModeAC = m; else Settings.ModeDC = m;
        Settings.Save();
        hw.Post(() =>
        {
            if (forAC != state.OnAC) { Update(s => s); return; }
            if (state.WmiOk) ApplyPerfCore(state.OnAC);
            ApplyKeyboardCore(force: false);
        });
    }

    /// <summary>Pasa al siguiente modo permitido (atajo de teclado).</summary>
    public Perf CycleMode()
    {
        bool ac = state.OnAC;
        Perf cur = ac ? Settings.ModeAC : Settings.ModeDC;
        int max = ac ? (Settings.CustomProfiles.Count > 0 ? 5 : 4) : 2;
        var next = (Perf)(((int)cur + 1) % max);
        SetMode(ac, next);
        return next;
    }

    public void SetSyncWindowsPower(bool on)
    {
        Settings.SyncWindowsPower = on;
        Settings.Save();
        if (on) hw.Post(() => WinPower.Set(ModeFor(state.OnAC)));
    }

    // ------------------------------------------------------------------ batería
    public void SetChargeLimit(int stop)
    {
        Settings.ChargeStop = stop;
        Settings.ChargeKnown = true;
        Settings.Save();
        hw.Post(() => { if (state.WmiOk) BatteryService.ApplyChargeLimit(wmi, stop); });
    }

    public Task RefreshBatteryInfoAsync() => hw.Run(() => { Battery = BatteryService.ReadInfo(); });

    // ------------------------------------------------------------------ teclado
    void ApplyKeyboardCore(bool force)
    {
        if (kb == null || !state.KeyboardOk) return;
        kb.Apply(Settings.Keyboard, state.OnAC, ModeFor(state.OnAC), lastCpuTemp ?? LastSensors?.CpuTemp, Power.BatteryPercent(), force);
    }

    /// <summary>Guardar y aplicar la configuración del teclado.</summary>
    public void ApplyKeyboard(bool save = true)
    {
        if (save) Settings.Save();
        hw.Post(() => ApplyKeyboardCore(force: false));
    }

    public void SetKeyboardAutoOff(bool on)
    {
        Settings.Keyboard.AutoOff = on;
        Settings.Save();
        hw.Post(() => kb?.ApplyAutoOff(on));
    }

    public Task<bool> ReconnectKeyboardAsync() => hw.Run(() =>
    {
        bool ok = ite?.Open() ?? false;
        Update(s => s with { KeyboardOk = ok, KeyboardFirmware = ite?.Firmware });
        kb?.Invalidate();
        if (ok) ApplyKeyboardCore(force: true);
        return ok;
    });

    // ------------------------------------------------------------------ pantalla
    public void SetRefresh(bool auto, int ac, int dc)
    {
        Settings.RefreshAuto = auto;
        Settings.RefreshAC = ac;
        Settings.RefreshDC = dc;
        Settings.Save();
        hw.Post(() =>
        {
            if (auto) DisplayService.SetRate(state.OnAC ? ac : dc);
            Display = DisplayService.Read();
            Update(s => s);
        });
    }

    public Task<bool> SetRefreshNowAsync(int hz) => hw.Run(() =>
    {
        bool ok = DisplayService.SetRate(hz);
        Display = DisplayService.Read();
        Update(s => s);
        return ok;
    });

    // ------------------------------------------------------------------ interruptores de la BIOS
    public Task<bool?> SetToggleAsync(string key, bool on) => hw.Run(() =>
    {
        var t = BiosToggles.All.First(x => x.Key == key);
        var now = BiosToggles.Write(wmi, t, on);
        toggles[key] = now;
        return now;
    });

    // ------------------------------------------------------------------ GCC
    public Task<string> DisableGccAsync() => hw.Run(() =>
    {
        string r = Gcc.Disable();
        Thread.Sleep(1000);
        Update(s => s with { GccProcesses = Gcc.RunningProcesses() });
        if (state.WmiOk)
        {
            BatteryService.ApplyChargeLimit(wmi, Settings.ChargeStop);
            ApplyPowerSourceCore(initial: true);   // GCC pudo dejar sus valores
        }
        return r;
    });

    // ------------------------------------------------------------------ sondeo
    volatile bool sensorPending;   // se lee en la interfaz y se borra en el hilo del hardware

    /// <summary>Lee sensores (llamar cada pocos segundos con la ventana abierta, o con el teclado según la temperatura).</summary>
    public void RequestSensors()
    {
        if (sensorPending || !state.WmiOk) return;
        sensorPending = true;
        hw.Post(() =>
        {
            try
            {
                var s = SensorService.Read(wmi, state.GpuOn);
                LastSensors = s;
                if (Settings.Keyboard.Source == KbSource.TemperaturaCpu && s.CpuTemp is { } t && (lastCpuTemp is null || Math.Abs(t - lastCpuTemp.Value) >= 2))
                {
                    lastCpuTemp = t;
                    ApplyKeyboardCore(force: false);
                }
                SensorsUpdated?.Invoke(s);
            }
            finally { sensorPending = false; }
        });
    }

    /// <summary>Comprobaciones lentas (cada ~20 s): estado de la gráfica, GCC, reintento de apagado, teclado por batería.</summary>
    public void SlowTick() => hw.Post(() =>
    {
        if (!state.Ready || state.GpuBusy) return;
        bool ac = Power.OnAC();
        if (ac != state.OnAC) { ApplyPowerSourceCore(initial: false); return; }   // por si se perdió el evento
        bool on = sys.GpuPresent();
        bool changed = on != state.GpuOn;
        Update(s => s with { GpuOn = on, Mux = state.WmiOk ? gpu.MuxMode() : -1, GccProcesses = Gcc.RunningProcesses() });
        if (changed && state.WmiOk) ApplyPerfCore(ac);
        if (pendingAutoOff && Settings.GpuAuto && !ac && on)
        {
            GpuOffCore(interactive: false);
            if (!state.GpuOn)
            {
                ApplyPerfCore(false);
                Notify("Gráfica apagada", "Ya nadie la usaba: apagada para ahorrar batería.");
            }
        }
        if (Settings.Keyboard.Source == KbSource.Bateria || Settings.Keyboard.Source == KbSource.TemperaturaCpu)
        {
            if (Settings.Keyboard.Source == KbSource.TemperaturaCpu && LastSensors == null)
                lastCpuTemp = wmi.Get("getCpuTemp");
            ApplyKeyboardCore(force: false);
        }
    });

    // ------------------------------------------------------------------ diagnóstico
    static readonly string[] DiagGetters =
    [
        "GetPEG2orSG2", "GetNvPowerConfig", "GetNvThermalTarget", "GetAutoFanStatus", "GetFixedFanStatus", "GetFixedFanSpeed",
        "GetStepFanStatus", "GetFanAdjustStatus", "GetCPUFanDuty", "GetGPUFanDuty", "GetChargePolicy", "GetChargeStop",
        "GetBatteryHealth", "getBattCyc", "getCpuTemp", "getGpuTemp1", "getRpm1", "getRpm2", "getFnKeyLockStatus",
        "GetWinkeyBlocking", "getPwrLightDisplay", "getBatteryLightDisplay", "getHddLightDisplay", "getPostAnimate",
        "GetSleepUSBCharge", "GetHibernationUSBCharge", "getKBSetting", "GetKeyBoardBackLight",
    ];

    public Task<string> DiagnosticsAsync() => hw.Run(() =>
    {
        var sb = new StringBuilder();
        var m = state.Model;
        sb.AppendLine($"A16 Control {typeof(AppController).Assembly.GetName().Version} · diagnóstico · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Equipo: {m.Model} · SKU {m.Sku} · BIOS {m.Bios}{(m.IsA16Gen3 ? " · perfil GA63VH" : " · perfil de CPU NO aplicado")}");
        sb.AppendLine($"Administrador: {SystemInfo.IsAdmin()} · WMI Gigabyte: {wmi.Available()}");
        sb.AppendLine($"Corriente: {(Power.OnAC() ? "enchufado" : "batería")} · {Power.BatteryPercent()} %");
        bool on = sys.GpuPresent();
        sb.AppendLine($"dGPU presente: {on} · MUX: {gpu.MuxMode()} (0 híbrido, 1 solo dGPU)");
        sb.AppendLine($"Pantalla en la NVIDIA: {(sys.NvidiaDrivesDisplay(out var d) ? d : "no")}");
        sb.AppendLine($"NPCF: {sys.NpcfId() ?? "no encontrado"}");
        if (on) sb.AppendLine("Procesos en la dGPU: " + string.Join(", ", gpu.Processes().Select(p => $"{p.Name} ({p.Pid})")));
        sb.AppendLine("Procesos de GCC: " + string.Join(", ", Gcc.RunningProcesses()));
        sb.AppendLine($"Teclado: {(state.KeyboardOk ? $"ITE {ite?.DevicePath} firmware {ite?.Firmware}" : "no encontrado")}");
        if (kb?.Read() is { } k) sb.AppendLine($"Efecto actual: tipo {k.Type}, velocidad {k.Speed}, brillo {k.Brightness}, color {k.Color}, dirección {k.Direction}");
        var disp = DisplayService.Read();
        if (disp != null) sb.AppendLine($"Pantalla: {disp.Device} {disp.Width}x{disp.Height} @ {disp.Current} Hz (disponibles: {string.Join(", ", disp.Rates)})");
        var b = BatteryService.ReadInfo();
        sb.AppendLine($"Batería: {b.Name} diseño {b.DesignCapacity} mWh, actual {b.FullCapacity} mWh, salud {b.HealthPercent:0.#} %, ciclos {b.CycleCount}");
        sb.AppendLine($"Arranque con Windows: {StartupTask.IsEnabled()}");
        sb.AppendLine();
        sb.AppendLine($"Config: AC={Settings.ModeAC} DC={Settings.ModeDC} auto={Settings.GpuAuto} carga={Settings.ChargeStop}% teclado={Settings.Keyboard.Source}/{Settings.Keyboard.Effect}");
        sb.AppendLine();
        sb.AppendLine("Valores de la BIOS (GB_WMIACPI_Get):");
        foreach (var g in DiagGetters)
        {
            int? v = wmi.Get(g);
            sb.AppendLine($"  {g,-26}{(v is { } x ? $"{x}  (0x{x:X})" : "—")}");
        }
        sb.AppendLine();
        sb.AppendLine("Últimas líneas del registro:");
        sb.AppendLine(Log.Tail(40));
        return sb.ToString();
    });

    public void Dispose()
    {
        hw.Dispose();
        ite?.Dispose();
    }
}
