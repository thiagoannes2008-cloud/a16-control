using System.Text.Json;
using System.Text.Json.Serialization;

namespace A16Control.Core;

public enum Perf { Silencioso = 0, Equilibrado = 1, Gaming = 2, Turbo = 3, Personalizado = 4 }

/// <summary>Cómo se controlan los ventiladores en un perfil personalizado.</summary>
public enum FanControlMode { Automatico = 0, Rapido = 1, Maximo = 2, Curva = 3 }

public sealed class FanPoint
{
    public int Temp { get; set; }   // °C
    public int Duty { get; set; }   // % del ventilador
    public FanPoint() { }
    public FanPoint(int temp, int duty) { Temp = temp; Duty = duty; }
    public FanPoint Clone() => new(Temp, Duty);
}

/// <summary>Perfil personalizado: vatios de la CPU, potencia de la gráfica y ventiladores.</summary>
public sealed class CustomProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Mi perfil";
    public int CpuFast { get; set; } = 80;       // fPPT, W
    public int CpuSlow { get; set; } = 65;       // sPPT, W
    public int CpuSustained { get; set; } = 25;  // SPL, W
    public bool GpuBoost { get; set; } = true;   // potencia alta de la dGPU (BIOS)
    public int GpuLimit { get; set; }            // W; 0 = no tocar el límite del driver
    public FanControlMode Fans { get; set; } = FanControlMode.Curva;
    public List<FanPoint> Curve { get; set; } = FanCurve.Factory();

    public CustomProfile Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"), Name = Name, CpuFast = CpuFast, CpuSlow = CpuSlow, CpuSustained = CpuSustained,
        GpuBoost = GpuBoost, GpuLimit = GpuLimit, Fans = Fans, Curve = Curve.Select(p => p.Clone()).ToList(),
    };
}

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
        [Perf.Personalizado] = "#C83CFF",
    };
    public List<KeyboardPreset> Presets { get; set; } = new();
    /// <summary>Últimos colores elegidos a mano (el más reciente primero).</summary>
    public List<string> RecentColors { get; set; } = new();
    public const int MaxRecent = 8;

    /// <summary>Apunta un color elegido a mano en la lista de recientes.</summary>
    public void AddRecent(string hex)
    {
        hex = hex.ToUpperInvariant();
        RecentColors.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        RecentColors.Insert(0, hex);
        if (RecentColors.Count > MaxRecent) RecentColors.RemoveRange(MaxRecent, RecentColors.Count - MaxRecent);
    }
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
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
    /// <summary>Color de acento: "System" (el de Windows) o #RRGGBB.</summary>
    public string Accent { get; set; } = DefaultAccent;
    public const string DefaultAccent = "#1FB6FF";
    /// <summary>Posición y tamaño de la ventana principal (vacío = centrada).</summary>
    public WindowPlacement? Window { get; set; }
    public bool AutoUpdateCheck { get; set; } = true;
    public DateTime LastUpdateCheck { get; set; }
    public bool FirstRunDone { get; set; }
    public KeyboardSettings Keyboard { get; set; } = new();
    public List<CustomProfile> CustomProfiles { get; set; } = new();
    public string? ActiveCustomId { get; set; }

    /// <summary>Perfil personalizado en uso (crea uno si no hay ninguno).</summary>
    public CustomProfile ActiveCustom()
    {
        if (CustomProfiles.Count == 0) CustomProfiles.Add(new CustomProfile { Name = "Mi perfil" });
        var p = CustomProfiles.FirstOrDefault(x => x.Id == ActiveCustomId) ?? CustomProfiles[0];
        ActiveCustomId = p.Id;
        return p;
    }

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
            // Guardar una copia antes de que el primer Save() lo sobrescriba con los valores por defecto
            try { if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".corrupto", overwrite: true); } catch { }
            return new();
        }
    }

    static readonly object SaveGate = new();

    /// <summary>Se llama desde la interfaz y desde el hilo del hardware: el bloqueo evita pisarse el .tmp.</summary>
    public void Save()
    {
        lock (SaveGate)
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
    }

    public string Export() => JsonSerializer.Serialize(this, Json);

    public static AppSettings? Import(string json)
    {
        try { return Sanitize(JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new()); }
        catch { return null; }
    }

    static AppSettings Sanitize(AppSettings s)
    {
        if (s.ModeDC is Perf.Gaming or Perf.Turbo or Perf.Personalizado) s.ModeDC = Perf.Equilibrado;
        if (!Enum.IsDefined(s.ModeAC)) s.ModeAC = Perf.Equilibrado;
        s.CustomProfiles ??= new();
        s.CustomProfiles.RemoveAll(p => p == null);
        foreach (var p in s.CustomProfiles)
        {
            if (string.IsNullOrEmpty(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            SafeLimits.Sanitize(p, gpuOn: false);
        }
        s.ChargeStop = Math.Clamp(s.ChargeStop, 50, 100);
        s.Theme ??= "System";
        if (s.Accent != "System" && !IsHexColor(s.Accent)) s.Accent = DefaultAccent;
        if (s.Window is { } w && (w.Width < 400 || w.Height < 300 || double.IsNaN(w.Left) || double.IsNaN(w.Top))) s.Window = null;
        s.Keyboard ??= new();
        s.Keyboard.ModeColors ??= new KeyboardSettings().ModeColors;
        s.Keyboard.Presets ??= new();
        s.Keyboard.Presets.RemoveAll(p => p == null);
        s.Keyboard.Color ??= "#FFFFFF";
        s.Keyboard.RecentColors ??= new();
        s.Keyboard.RecentColors.RemoveAll(c => !IsHexColor(c));
        if (s.Keyboard.RecentColors.Count > KeyboardSettings.MaxRecent) s.Keyboard.RecentColors.RemoveRange(KeyboardSettings.MaxRecent, s.Keyboard.RecentColors.Count - KeyboardSettings.MaxRecent);
        s.Keyboard.Brightness = Math.Clamp(s.Keyboard.Brightness, 0, 100);
        s.Keyboard.Speed = Math.Clamp(s.Keyboard.Speed, 0, 100);
        s.Keyboard.BatteryBrightness = Math.Clamp(s.Keyboard.BatteryBrightness, 0, 100);
        if (!Enum.IsDefined(s.Keyboard.Effect)) s.Keyboard.Effect = KbEffect.Estatico;
        return s;
    }

    public static bool IsHexColor(string? s) =>
        s is { Length: 7 } && s[0] == '#' && int.TryParse(s.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out _);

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
