using System.Globalization;

namespace A16Control.Core;

/// <summary>
/// Márgenes seguros para los perfiles personalizados del GAMING A16 (GA63).
/// Salen de los propios valores de GIGABYTE Control Center para este modelo (CPUOC GA63VH y FanControlNb)
/// y de los límites que publica el driver de NVIDIA. Nada se puede poner por encima ni por debajo.
/// </summary>
public static class SafeLimits
{
    // CPU (W). Máximo = el más alto que usa GCC (Turbo); mínimo = el más bajo (Silencioso con batería).
    public const int CpuFastMin = 30, CpuFastMax = 80;
    public const int CpuSlowMin = 30, CpuSlowMax = 80;
    /// <summary>Con la RTX encendida GCC baja el sostenido a 65 W (comparten refrigeración).</summary>
    public const int CpuSlowMaxWithGpu = 65;
    public const int CpuSustainedMin = 15, CpuSustainedMax = 25;

    // Ventiladores (% y °C). GCC no acepta menos de 25 %, primer punto ≤ 40 °C ni más de 100 °C.
    public const int FanDutyMin = 25, FanDutyMax = 100;
    public const int FanTempMin = 20, FanTempMax = 100, FirstPointMaxTemp = 40;
    /// <summary>Red de seguridad propia: a 85 °C los ventiladores tienen que ir al menos al 80 %.</summary>
    public const int HotTemp = 85, HotDutyMin = 80;
    public const int CurvePoints = 8;

    // Gráfica: nunca menos de 30 W aunque el driver permita 5 W (la dejaría casi parada).
    public const int GpuFloor = 30;

    public static int CpuSlowCap(bool gpuOn) => gpuOn ? CpuSlowMaxWithGpu : CpuSlowMax;

    /// <summary>Corrige el perfil para que todo quede dentro de los márgenes. Devuelve el mismo objeto.</summary>
    public static CustomProfile Sanitize(CustomProfile p, bool gpuOn, GpuPowerInfo? gpu = null)
    {
        p.Name = string.IsNullOrWhiteSpace(p.Name) ? "Mi perfil" : p.Name.Trim();
        p.CpuFast = Math.Clamp(p.CpuFast, CpuFastMin, CpuFastMax);
        p.CpuSlow = Math.Clamp(p.CpuSlow, CpuSlowMin, Math.Min(p.CpuFast, CpuSlowCap(gpuOn)));
        p.CpuSustained = Math.Clamp(p.CpuSustained, CpuSustainedMin, Math.Min(CpuSustainedMax, p.CpuSlow));
        if (!Enum.IsDefined(p.Fans)) p.Fans = FanControlMode.Automatico;
        p.Curve = FanCurve.Sanitize(p.Curve);
        if (p.GpuLimit != 0)
        {
            var (lo, hi) = GpuRange(gpu);
            p.GpuLimit = Math.Clamp(p.GpuLimit, lo, hi);
        }
        return p;
    }

    /// <summary>Rango de vatios de la gráfica: el del driver, pero nunca por debajo de 30 W.</summary>
    public static (int Min, int Max) GpuRange(GpuPowerInfo? gpu)
    {
        if (gpu == null || gpu.Max <= 0) return (GpuFloor, 85);
        int max = (int)Math.Floor(gpu.Max);
        int min = Math.Min(max, Math.Max(GpuFloor, (int)Math.Ceiling(gpu.Min)));
        return (min, max);
    }
}

public static class FanCurve
{
    /// <summary>Curva de fábrica de GCC (FanControlNb.defaultClicked).</summary>
    public static List<FanPoint> Factory() =>
    [
        new(40, 25), new(53, 35), new(59, 45), new(65, 55), new(71, 65), new(77, 75), new(83, 87), new(89, 100),
    ];

    /// <summary>Ordena y corrige la curva: 8 puntos, temperaturas y % crecientes, dentro de los márgenes.</summary>
    public static List<FanPoint> Sanitize(List<FanPoint>? input)
    {
        var pts = (input == null || input.Count == 0 ? Factory() : input.Select(p => p.Clone()).ToList())
            .OrderBy(p => p.Temp).ToList();
        while (pts.Count < SafeLimits.CurvePoints) pts.Add(new(pts[^1].Temp + 1, pts[^1].Duty));
        if (pts.Count > SafeLimits.CurvePoints) pts = pts.Take(SafeLimits.CurvePoints).ToList();

        int n = pts.Count;
        for (int i = 0; i < n; i++)
        {
            // cada punto deja sitio (1 °C) a los que vienen detrás
            int lo = i == 0 ? SafeLimits.FanTempMin : pts[i - 1].Temp + 1;
            int hi = (i == 0 ? SafeLimits.FirstPointMaxTemp : SafeLimits.FanTempMax) - (i == 0 ? 0 : n - 1 - i);
            pts[i].Temp = Math.Clamp(pts[i].Temp, lo, Math.Max(lo, hi));
            int dLo = i == 0 ? SafeLimits.FanDutyMin : pts[i - 1].Duty;
            pts[i].Duty = Math.Clamp(pts[i].Duty, dLo, SafeLimits.FanDutyMax);
        }
        // red de seguridad: el último punto llega al menos a 85 °C / 80 %, y a partir de 85 °C nada por debajo del 80 %
        var last = pts[^1];
        last.Temp = Math.Max(last.Temp, SafeLimits.HotTemp);
        last.Duty = Math.Max(last.Duty, SafeLimits.HotDutyMin);
        foreach (var p in pts.Where(p => p.Temp >= SafeLimits.HotTemp)) p.Duty = Math.Max(p.Duty, SafeLimits.HotDutyMin);
        return pts;
    }

    /// <summary>Valor que entiende la BIOS: % × 229 / 100 (GCC worker_DoWork_WriteWmi).</summary>
    public static int ToBios(int duty) => Math.Min(229, (int)Math.Round(Math.Clamp(duty, 0, 100) * 229 / 100.0));
    public static int FromBios(int value) => Math.Min(100, (int)Math.Round(value * 100 / 229.0));

    /// <summary>Los 15 puntos que espera la BIOS: los 8 de la curva y el último repetido (como hace GCC).</summary>
    public static List<(int Temp, int Value)> ToBiosPoints(List<FanPoint> curve)
    {
        var c = Sanitize(curve);
        var r = c.Select(p => (p.Temp, ToBios(p.Duty))).ToList();
        while (r.Count < 15) r.Add(r[^1]);
        return r;
    }

    /// <summary>Lee los 15 puntos que tiene la BIOS (null si no se pueden leer).</summary>
    public static List<(int Temp, int Value)>? Read(IGbWmi wmi)
    {
        var r = new List<(int, int)>();
        for (int i = 0; i < 15; i++)
        {
            var o = wmi.Query("GetFanIndexValue", "Index", i);
            if (o == null || !o.TryGetValue("Temperture", out int t) || !o.TryGetValue("Value", out int v)) return null;
            r.Add((t, v));
        }
        return r;
    }

    /// <summary>Escribe la curva (solo si la BIOS tiene otra). GCC espera 900 ms entre puntos.</summary>
    public static bool Write(IGbWmi wmi, List<FanPoint> curve, Action<int> sleep)
    {
        var want = ToBiosPoints(curve);
        var have = Read(wmi);
        if (have != null && have.SequenceEqual(want))
        {
            Log.W("Curva de ventiladores: la BIOS ya la tiene");
            return true;
        }
        bool ok = true;
        for (int i = 0; i < want.Count; i++)
        {
            ok &= wmi.Invoke("SetFanIndexValue", new Dictionary<string, long> { ["Index"] = i, ["Temperture"] = want[i].Temp, ["Value"] = want[i].Value });
            sleep(900);
        }
        Log.W("Curva de ventiladores escrita: " + string.Join(" ", want.Take(SafeLimits.CurvePoints).Select(p => $"{p.Temp}°/{FromBios(p.Value)}%")));
        return ok;
    }
}

public sealed record GpuPowerInfo(double Default, double Min, double Max, double Enforced, double Draw);

/// <summary>Límite de vatios de la RTX a través del driver (nvidia-smi). Muchos portátiles no lo permiten.</summary>
public static class GpuPowerService
{
    static string Smi => Proc.System32("nvidia-smi.exe");

    public static GpuPowerInfo? Read()
    {
        if (!File.Exists(Smi)) return null;
        if (Proc.Run(Smi, "--query-gpu=power.default_limit,power.min_limit,power.max_limit,enforced.power.limit,power.draw --format=csv,noheader,nounits", 10000, out string o) != 0)
            return null;
        var parts = o.Trim().Split('\n')[0].Split(',').Select(s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : -1).ToArray();
        return parts.Length >= 5 && parts[2] > 0 ? new GpuPowerInfo(parts[0], parts[1], parts[2], parts[3], parts[4]) : null;
    }

    /// <summary>Intenta poner el límite. Devuelve false si el driver no lo admite en este portátil.</summary>
    public static bool SetLimit(int watts, GpuPowerInfo? info)
    {
        var (lo, hi) = SafeLimits.GpuRange(info);
        watts = Math.Clamp(watts, lo, hi);
        int rc = Proc.Run(Smi, $"-pl {watts}", 15000, out string o);
        Log.W($"nvidia-smi -pl {watts} -> {rc} {o.Trim()}");
        return rc == 0;
    }
}
