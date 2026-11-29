using System.Management;

namespace A16Control.Core;

/// <summary>Modos de rendimiento: misma secuencia que GCC 26.x (FanControl.SetFan* + CPU.Gen2Oc + Boost.SetGpu2p0).</summary>
public static class PerformanceService
{
    /// <summary>Potencias de la APU en mW (CPUOC.Resource.GA63VH.xml): sin dGPU (fPPT, sPPT, SPL) y con dGPU (fPPT, sPPT, SPL).</summary>
    public static readonly IReadOnlyDictionary<string, int[]> Ppt = new Dictionary<string, int[]>
    {
        ["eco0"] = [65000, 65000, 20000, 65000, 45000, 20000],
        ["eco1"] = [30000, 30000, 15000, 30000, 30000, 15000],
        ["normal0"] = [80000, 65000, 25000, 80000, 65000, 25000],
        ["normal1"] = [54000, 54000, 20000, 54000, 54000, 20000],
        ["power"] = [80000, 80000, 25000, 80000, 65000, 25000],
        ["turbo"] = [80000, 80000, 25000, 80000, 65000, 25000],
    };

    /// <summary>GCC no permite Gaming ni Turbo con batería; el perfil personalizado tampoco.</summary>
    public static Perf Effective(Perf m, bool ac) => !ac && m is Perf.Gaming or Perf.Turbo or Perf.Personalizado ? Perf.Equilibrado : m;

    public static string PptKey(Perf m, bool ac) => m switch
    {
        Perf.Silencioso => ac ? "eco0" : "eco1",
        Perf.Equilibrado => ac ? "normal0" : "normal1",
        Perf.Gaming => "power",
        _ => "turbo",
    };

    /// <summary>Vatios de la APU para mostrar en la interfaz (fPPT, sPPT, SPL en W).</summary>
    public static (int Fast, int Slow, int Sustained) Watts(Perf mode, bool ac, bool gpuOn, CustomProfile? custom = null)
    {
        var m = Effective(mode, ac);
        if (m == Perf.Personalizado && custom != null)
        {
            var c = SafeLimits.Sanitize(custom.Clone(), gpuOn);
            return (c.CpuFast, c.CpuSlow, c.CpuSustained);
        }
        var v = Ppt[PptKey(m, ac)];
        int o = gpuOn ? 3 : 0;
        return (v[o] / 1000, v[o + 1] / 1000, v[o + 2] / 1000);
    }

    static void FanSequence(IGbWmi wmi, Perf m)
    {
        switch (m)
        {
            case Perf.Silencioso:
                wmi.Set("SetFixedFanStatus", 0); wmi.Set("SetStepFanStatus", 0); wmi.Set("SetAutoFanStatus", 0);
                wmi.Set("SetNvThermalTarget", 1); wmi.Set("SetFanModeNotify", 0);
                break;
            case Perf.Equilibrado:
                wmi.Set("SetFixedFanStatus", 0); wmi.Set("SetStepFanStatus", 0); wmi.Set("SetAutoFanStatus", 0);
                wmi.Set("SetNvThermalTarget", 0); wmi.Set("SetFanModeNotify", 1);
                break;
            case Perf.Gaming:
                wmi.Set("SetFixedFanStatus", 0); wmi.Set("SetStepFanStatus", 0); wmi.Set("SetAutoFanStatus", 1);
                wmi.Set("SetNvThermalTarget", 0); wmi.Set("SetFanModeNotify", 2);
                break;
            case Perf.Turbo:
                wmi.Set("SetAutoFanStatus", 0); wmi.Set("SetNvThermalTarget", 0);
                wmi.Set("SetFixedFanSpeed", 229); wmi.Set("SetGPUFanDuty", 229);
                wmi.Set("SetStepFanStatus", 1); wmi.Set("SetFixedFanStatus", 1);
                wmi.Set("SetFanModeNotify", 3);
                break;
        }
    }

    /// <summary>
    /// Aplica un modo. Para Personalizado usa el perfil (ya corregido por SafeLimits) y, si tiene curva, la escribe
    /// (tarda unos 14 s la primera vez: GCC espera 900 ms entre puntos).
    /// </summary>
    public static void Apply(IGbWmi wmi, Perf mode, bool ac, bool gpuOn, bool applyCpuLimits, CustomProfile? custom = null,
        Action<int>? sleep = null, bool writeCurve = true)
    {
        Perf m = Effective(mode, ac);
        Log.W($"Modo {m} ({(ac ? "enchufado" : "batería")}, dGPU {(gpuOn ? "on" : "off")})");
        CustomProfile? c = m == Perf.Personalizado ? SafeLimits.Sanitize((custom ?? new CustomProfile()).Clone(), gpuOn) : null;

        // Ventiladores. SetTppStatus se omite: GCC solo lo manda a modelos con bThermalTpp (no es el caso del A16).
        if (c == null) FanSequence(wmi, m);
        else
        {
            switch (c.Fans)
            {
                case FanControlMode.Automatico: FanSequence(wmi, Perf.Equilibrado); break;
                case FanControlMode.Rapido: FanSequence(wmi, Perf.Gaming); break;
                case FanControlMode.Maximo: FanSequence(wmi, Perf.Turbo); break;
                default:
                    // Curva personalizada (GCC FanControl.SetFanDeep + puntos)
                    wmi.Set("SetFixedFanStatus", 0); wmi.Set("SetStepFanStatus", 1); wmi.Set("SetAutoFanStatus", 0);
                    wmi.Set("SetNvThermalTarget", 0); wmi.Set("SetFanModeNotify", 5);
                    if (writeCurve) FanCurve.Write(wmi, c.Curve, sleep ?? Thread.Sleep);
                    break;
            }
        }

        if (applyCpuLimits)
        {
            int fast, slow, spl;
            if (c != null) (fast, slow, spl) = (c.CpuFast * 1000, c.CpuSlow * 1000, c.CpuSustained * 1000);
            else
            {
                var v = Ppt[PptKey(m, ac)];
                int o = gpuOn ? 3 : 0;
                (fast, slow, spl) = (v[o], v[o + 1], v[o + 2]);
            }
            wmi.Set("SetApuParameter1", fast);   // fPPT
            wmi.Set("SetApuParameter2", slow);   // sPPT
            wmi.Set("SetApuParameter3", spl);    // SPL
        }

        // Potencia de la dGPU: solo si la BIOS expone el ajuste (GetNvPowerConfig devuelve 0/1).
        if (gpuOn)
        {
            int? cur = wmi.Get("GetNvPowerConfig");
            if (cur is 0 or 1)
            {
                int want = c != null ? (c.GpuBoost ? 1 : 0) : ac && m != Perf.Silencioso ? 1 : 0;
                if (cur != want) wmi.Set("SetNvPowerConfig", want);
            }
        }
    }
}

/// <summary>Encendido/apagado real de la RTX (como el modo Eco de GCC) y MUX.</summary>
public sealed class GpuService(IGbWmi wmi, ISystemOps sys)
{
    public bool Present() => sys.GpuPresent();

    /// <summary>0 = híbrido (Optimus), 1 = solo dGPU, -1 = desconocido.</summary>
    public int MuxMode() => wmi.Get("GetPEG2orSG2") ?? -1;

    public bool SetMux(bool dgpuOnly) => wmi.Set("SetPEG2orSG2", dgpuOnly ? 1 : 0);

    public List<GpuProc> Processes() => sys.GpuProcesses();

    /// <summary>askKill: null = modo automático (nunca cierra nada, devuelve Busy).</summary>
    public GpuResult TurnOff(Func<IReadOnlyList<GpuProc>, bool>? askKill, out string? message, out IReadOnlyList<GpuProc> procs)
    {
        message = null;
        procs = [];
        if (MuxMode() == 1)
        {
            message = "La gráfica está en modo «solo dGPU» (MUX). Pasa a modo híbrido y reinicia para poder apagarla.";
            return GpuResult.Error;
        }
        if (!sys.GpuPresent()) return GpuResult.Ok;

        if (sys.NvidiaDrivesDisplay(out var disp))
        {
            message = $"Hay una pantalla conectada a la NVIDIA ({disp}). Desconéctala para poder apagarla.";
            return GpuResult.Error;
        }

        var list = sys.GpuProcesses().ToList();
        procs = list;
        if (list.Count > 0)
        {
            if (askKill == null)
            {
                message = "La están usando: " + string.Join(", ", list.Select(p => p.Name));
                return GpuResult.Busy;
            }
            if (!askKill(list)) return GpuResult.Cancelled;
            foreach (var p in list) sys.Kill(p.Pid);
            sys.Sleep(1500);
        }

        Log.W("Apagando la dGPU");
        string? npcf = sys.NpcfId();
        if (npcf != null) sys.Pnp($"/disable-device \"{npcf}\"");
        if (!wmi.Set("SetNvPowerConfig", 3))
        {
            if (npcf != null) sys.Pnp($"/enable-device \"{npcf}\"");
            message = "La BIOS no ha aceptado la orden de apagado.";
            return GpuResult.Error;
        }
        sys.Sleep(1500);
        sys.Pnp("/scan-devices");
        for (int i = 0; i < 16 && sys.GpuPresent(); i++) sys.Sleep(500);
        if (sys.GpuPresent())
        {
            if (npcf != null) sys.Pnp($"/enable-device \"{npcf}\"");
            message = "La orden se ha enviado pero Windows sigue viendo la gráfica. Prueba otra vez en unos segundos.";
            return GpuResult.Error;
        }
        return GpuResult.Ok;
    }

    public GpuResult TurnOn(out string? message)
    {
        message = null;
        if (!sys.GpuPresent())
        {
            Log.W("Encendiendo la dGPU");
            bool ok = false;
            for (int i = 0; i < 5 && !ok; i++)
            {
                ok = wmi.Set("SetNvPowerConfig", 4);
                if (!ok) sys.Sleep(1000);
            }
            if (!ok) { message = "La BIOS no ha aceptado la orden de encendido."; return GpuResult.Error; }
            sys.Sleep(1000);
            sys.Pnp("/scan-devices");
            for (int i = 0; i < 24 && !sys.GpuPresent(); i++)
            {
                sys.Sleep(500);
                if (i == 10) sys.Pnp("/scan-devices");
            }
        }
        string? npcf = sys.NpcfId();
        if (npcf != null) sys.Pnp($"/enable-device \"{npcf}\"");
        if (!sys.GpuPresent()) { message = "La gráfica no ha aparecido. Prueba otra vez o reinicia el portátil."; return GpuResult.Error; }
        return GpuResult.Ok;
    }
}

public static class BatteryService
{
    public static void ApplyChargeLimit(IGbWmi wmi, int stop)
    {
        if (stop >= 100) { wmi.Set("SetChargePolicy", 0); wmi.Set("SetChargeStop", 100); }
        else { wmi.Set("SetChargePolicy", 4); wmi.Set("SetChargeStop", stop); }
    }

    public static int ReadChargeLimit(IGbWmi wmi)
    {
        int? pol = wmi.Get("GetChargePolicy"), stop = wmi.Get("GetChargeStop");
        Log.W($"Carga en BIOS: policy={pol} stop={stop}");
        return pol is > 0 && stop is >= 50 and < 100 ? stop.Value : 100;
    }

    public static BatteryInfo ReadInfo()
    {
        var b = new BatteryInfo();
        T? First<T>(string wql, string prop)
        {
            try
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", wql);
                foreach (ManagementObject o in s.Get()) return (T)Convert.ChangeType(o[prop], typeof(T));
            }
            catch { }
            return default;
        }
        b.DesignCapacity = First<int>("SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity");
        b.FullCapacity = First<int>("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
        int cycles = First<int>("SELECT CycleCount FROM BatteryCycleCount", "CycleCount");
        b.CycleCount = cycles > 0 ? cycles : -1;
        b.Name = First<string>("SELECT DeviceName FROM BatteryStaticData", "DeviceName") ?? "";
        return b;
    }
}

public static class SensorService
{
    static int? Range(int? v, int lo, int hi) => v is { } x && x >= lo && x <= hi ? x : null;

    /// <summary>
    /// RPM del ventilador. En el A16 3WH la BIOS las da tal cual (p. ej. 2439); otros modelos las dan con los
    /// bytes invertidos (GccWmiTool.GetBytesInt16), así que solo se invierten si el valor directo no es posible.
    /// </summary>
    public static int? Rpm(int? raw)
    {
        if (raw is not { } v) return null;
        int x = v & 0xFFFF;
        if (x <= 9000) return x;
        int sw = ((x & 0xFF) << 8) | ((x >> 8) & 0xFF);
        return sw <= 9000 ? sw : null;
    }

    public static Sensors Read(IGbWmi wmi, bool gpuOn)
    {
        var s = new Sensors
        {
            CpuTemp = Range(wmi.Get("getCpuTemp"), 1, 115),
            GpuTemp = gpuOn ? Range(wmi.Get("getGpuTemp1"), 1, 115) : null,
            Fan1 = Rpm(wmi.Get("getRpm1")),
            Fan2 = Rpm(wmi.Get("getRpm2")),
            OnAC = Power.OnAC(),
            BatteryPercent = Power.BatteryPercent(),
            BatterySecondsLeft = Power.BatterySecondsLeft(),
        };
        try
        {
            using var q = new ManagementObjectSearcher(@"root\WMI", "SELECT ChargeRate, DischargeRate FROM BatteryStatus");
            foreach (ManagementObject o in q.Get())
            {
                int cr = Convert.ToInt32(o["ChargeRate"] ?? 0), dr = Convert.ToInt32(o["DischargeRate"] ?? 0);
                s.Watts = dr > 0 ? -dr / 1000.0 : cr / 1000.0;
            }
        }
        catch { }
        return s;
    }
}

/// <summary>Interruptores de la BIOS con lectura de comprobación (Fn Lock, LEDs, animación de arranque...).</summary>
public sealed record BiosToggle(string Key, string Title, string Description, string Getter, string Setter);

public static class BiosToggles
{
    public static readonly BiosToggle[] All =
    [
        new("fnlock", "Fn Lock", "Las teclas F1–F12 hacen su función especial sin pulsar Fn", "getFnKeyLockStatus", "SetFnKeyLockStatus"),
        new("winkey", "Bloquear tecla Windows", "Evita abrir el menú Inicio sin querer mientras juegas", "GetWinkeyBlocking", "BlockWinkey"),
        new("powerled", "LED de encendido", "Luz del botón de encendido", "getPwrLightDisplay", "SetPwrLightDisplay"),
        new("batteryled", "LED de batería", "Luz de estado de carga", "getBatteryLightDisplay", "SetBatteryLightDisplay"),
        new("hddled", "LED de disco", "Luz de actividad del SSD", "getHddLightDisplay", "SetHddLightDisplay"),
        new("postanim", "Animación de arranque", "Logo animado al encender el portátil", "getPostAnimate", "SetPostAnimate"),
        new("usbsleep", "Cargar por USB en suspensión", "Los USB siguen dando corriente con el portátil suspendido", "GetSleepUSBCharge", "SetSleepUSBCharge"),
        new("usbhibernate", "Cargar por USB en hibernación", "Los USB dan corriente con el portátil hibernado o apagado", "GetHibernationUSBCharge", "SetHibernationUSBCharge"),
    ];

    /// <summary>Lee un interruptor. Devuelve null si la BIOS no lo expone (no se muestra).</summary>
    public static bool? Read(IGbWmi wmi, BiosToggle t) => wmi.Get(t.Getter) switch { 0 => false, 1 => true, _ => null };

    /// <summary>Cambia el valor y comprueba que la BIOS lo ha aceptado.</summary>
    public static bool? Write(IGbWmi wmi, BiosToggle t, bool on)
    {
        wmi.Set(t.Setter, on ? 1 : 0);
        var now = Read(wmi, t);
        if (now != on) Log.W($"{t.Key}: pedido {on}, la BIOS dice {now}");
        return now;
    }
}
