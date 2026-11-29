using System.Text.Json;
using System.Text.Json.Serialization;

namespace A16Control.Core;

public enum Perf { Silencioso = 0, Equilibrado = 1, Gaming = 2, Turbo = 3 }

public enum GpuResult { Ok, Busy, Cancelled, Error }

public sealed record GpuProc(int Pid, string Name);

public sealed record ModelInfo(string Model, string Sku, string Bios)
{
    /// <summary>Perfil verificado: GIGABYTE GAMING A16 3WH/3VH/3TH (perfil GA63VH de GCC).</summary>
    public bool IsA16Gen3 => Sku.StartsWith("GA63", StringComparison.OrdinalIgnoreCase);
}

public sealed class Sensors
{
    public int? CpuTemp, GpuTemp, Fan1, Fan2;
    public int BatteryPercent = -1;
    public bool OnAC;
    /// <summary>Vatios: positivo cargando, negativo descargando.</summary>
    public double Watts;
    public int BatterySecondsLeft = -1;
}

public sealed class BatteryInfo
{
    public int DesignCapacity, FullCapacity, CycleCount = -1;
    public double HealthPercent => DesignCapacity > 0 && FullCapacity > 0 ? Math.Min(100, FullCapacity * 100.0 / DesignCapacity) : -1;
    public string Name = "";
}

/// <summary>Efectos de hardware del controlador ITE (se guardan en el teclado).</summary>
public enum KbEffect : byte
{
    Estatico = 1, Respiracion = 2, Ola = 3, FundidoAlPulsar = 4, Marquesina = 5, Onda = 6,
    DestelloAlPulsar = 7, Neon = 8, MarquesinaArcoiris = 9, Lluvia = 10, MarquesinaCircular = 11, Hedge = 12, Rotacion = 13,
}

/// <summary>Qué decide el color del teclado.</summary>
public enum KbSource
{
    /// <summary>Efecto y color elegidos por el usuario.</summary>
    Efecto = 0,
    /// <summary>Un color por modo de rendimiento.</summary>
    ModoRendimiento = 1,
    /// <summary>De azul a rojo según la temperatura de la CPU.</summary>
    TemperaturaCpu = 2,
    /// <summary>De verde a rojo según la batería.</summary>
    Bateria = 3,
}

public sealed class KeyboardSettings
{
    public KbEffect Effect { get; set; } = KbEffect.Ola;
    public string Color { get; set; } = "#00B4FF";
    public int Brightness { get; set; } = 100;   // 0-100
    public int Speed { get; set; } = 50;         // 0-100 (más alto = más rápido)
    public byte Direction { get; set; } = 1;     // 1-4 según efecto
    public KbSource Source { get; set; } = KbSource.Efecto;
    public bool OffOnBattery { get; set; }
    public int BatteryBrightness { get; set; } = 100;
    public bool AutoOff { get; set; }            // apagado tras inactividad (firmware)
    /// <summary>false = todavía no se ha leído la luz que tenía el teclado (primer arranque).</summary>
    public bool Known { get; set; }
    public Dictionary<Perf, string> ModeColors { get; set; } = new()
    {
        [Perf.Silencioso] = "#2E7DFF",
        [Perf.Equilibrado] = "#FFFFFF",
        [Perf.Gaming] = "#FF7A00",
        [Perf.Turbo] = "#FF1E3C",
    };
    public List<KeyboardPreset> Presets { get; set; } = new();
}

public sealed class KeyboardPreset
{
    public string Name { get; set; } = "";
    public KbEffect Effect { get; set; }
    public string Color { get; set; } = "#FFFFFF";
    public int Brightness { get; set; }
    public int Speed { get; set; }
    public byte Direction { get; set; }
}

public sealed class AppSettings
{
    public Perf ModeAC { get; set; } = Perf.Equilibrado;
    public Perf ModeDC { get; set; } = Perf.Silencioso;
    public bool GpuAuto { get; set; } = true;
    public int ChargeStop { get; set; } = 100;
    public bool ChargeKnown { get; set; }
    public bool SyncWindowsPower { get; set; } = true;
    public bool Notify { get; set; } = true;
    public bool Osd { get; set; } = true;
    public bool RefreshAuto { get; set; }
    public int RefreshAC { get; set; }          // 0 = la máxima
    public int RefreshDC { get; set; } = 60;
    public string Theme { get; set; } = "System";  // System, Dark, Light
    public bool FirstRunDone { get; set; }
    public KeyboardSettings Keyboard { get; set; } = new();

    static string FilePath => Path.Combine(Log.Dir, "settings.json");

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return Sanitize(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new());
            return Sanitize(MigrateFromV1() ?? new());
        }
        catch (Exception e)
        {
            Log.W("No se pudo leer settings.json: " + e.Message);
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) { Log.W("No se pudo guardar settings.json: " + e.Message); }
    }

    public string Export() => JsonSerializer.Serialize(this, Json);

    public static AppSettings? Import(string json)
    {
        try { return Sanitize(JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new()); }
        catch { return null; }
    }

    static AppSettings Sanitize(AppSettings s)
    {
        if (s.ModeDC is Perf.Gaming or Perf.Turbo) s.ModeDC = Perf.Equilibrado;
        s.ChargeStop = Math.Clamp(s.ChargeStop, 50, 100);
        s.Keyboard ??= new();
        s.Keyboard.Brightness = Math.Clamp(s.Keyboard.Brightness, 0, 100);
        s.Keyboard.Speed = Math.Clamp(s.Keyboard.Speed, 0, 100);
        s.Keyboard.BatteryBrightness = Math.Clamp(s.Keyboard.BatteryBrightness, 0, 100);
        if (!Enum.IsDefined(s.Keyboard.Effect)) s.Keyboard.Effect = KbEffect.Estatico;
        return s;
    }

    /// <summary>Importa config.ini de la v1 (WinForms) si existe.</summary>
    internal static AppSettings? MigrateFromV1(string? path = null)
    {
        path ??= Path.Combine(Log.Dir, "config.ini");
        if (!File.Exists(path)) return null;
        var s = new AppSettings();
        foreach (var raw in File.ReadAllLines(path))
        {
            int i = raw.IndexOf('=');
            if (i <= 0) continue;
            string k = raw[..i].Trim(), v = raw[(i + 1)..].Trim();
            switch (k)
            {
                case "ModeAC": if (Enum.TryParse<Perf>(v, out var a)) s.ModeAC = a; break;
                case "ModeDC": if (Enum.TryParse<Perf>(v, out var d)) s.ModeDC = d; break;
                case "GpuAuto": s.GpuAuto = v == "1"; break;
                case "ChargeStop": if (int.TryParse(v, out var n)) s.ChargeStop = n; break;
                case "ChargeKnown": s.ChargeKnown = v == "1"; break;
                case "SyncWindowsPower": s.SyncWindowsPower = v == "1"; break;
                case "Notify": s.Notify = v == "1"; break;
            }
        }
        Log.W("Configuración importada de la v1");
        return s;
    }
}
