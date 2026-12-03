using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace A16Control.Core;

/// <summary>Estado del efecto leído del teclado (comando 0x88).</summary>
public sealed record KbState(byte Save, byte Type, byte Speed, byte Brightness, byte Color, byte Direction);

public interface IKeyboardDevice
{
    bool IsOpen { get; }
    string? Firmware { get; }
    bool SetEffect(byte type, byte speed, byte brightness, byte color, byte direction, bool save);
    bool SetPalette(byte index, byte r, byte g, byte b);
    bool SetAutoOff(bool on);
    KbState? ReadEffect();
}

/// <summary>
/// Controlador ITE 8291 del teclado (USB VID 0414, PID 8105 en el A16 3WH), interfaz MI_03.
/// Feature report de 9 bytes: [0]=0, [1]=comando, [2..7]=parámetros, [8]=0xFF - suma(1..7).
/// Ver docs/teclado.md.
/// </summary>
public sealed class IteKeyboard : IKeyboardDevice, IDisposable
{
    public const ushort Vid = 0x0414;
    /// <summary>PID verificados. Otros teclados ITE de Gigabyte (8100/8102/8104) usan el mismo protocolo pero no están probados.</summary>
    public static readonly ushort[] Pids = [0x8105];

    SafeFileHandle? handle;
    public string? DevicePath { get; private set; }
    public bool IsOpen => handle is { IsInvalid: false, IsClosed: false };
    public string? Firmware { get; private set; }

    public static byte[] Packet(byte cmd, params byte[] args)
    {
        var b = new byte[9];
        b[1] = cmd;
        for (int i = 0; i < args.Length && i < 6; i++) b[2 + i] = args[i];
        int sum = 0;
        for (int i = 1; i <= 7; i++) sum += b[i];
        b[8] = (byte)(0xFF - (sum & 0xFF));
        return b;
    }

    public bool Open()
    {
        Close();
        foreach (var (path, caps) in Hid.Enumerate())
        {
            if (!Hid.Matches(path, Vid, Pids)) continue;
            if (caps.FeatureReportByteLength != 9 || caps.UsagePage != 0xFF01) continue;
            var h = Hid.Open(path, write: true);
            if (h.IsInvalid) { h.Dispose(); continue; }
            handle = h;
            DevicePath = path;
            var fw = Query(0x80);
            Firmware = fw != null ? $"{fw[2]:X2}{fw[3]:X2}" : null;
            Log.W($"Teclado ITE abierto: {path} (firmware {Firmware})");
            return true;
        }
        Log.W("No se encontró el controlador de iluminación del teclado");
        return false;
    }

    public void Close()
    {
        handle?.Dispose();
        handle = null;
    }

    public void Dispose() => Close();

    bool Send(byte[] packet)
    {
        if (!IsOpen && !Open()) return false;
        if (Hid.HidD_SetFeature(handle!, packet, packet.Length)) return true;
        // El dispositivo puede haberse reiniciado (suspensión): reabrir una vez.
        if (Open() && Hid.HidD_SetFeature(handle!, packet, packet.Length)) return true;
        Log.W($"HID SetFeature falló ({Marshal.GetLastWin32Error()}): {BitConverter.ToString(packet)}");
        return false;
    }

    byte[]? Query(byte cmd, byte arg = 0)
    {
        if (!IsOpen) return null;
        if (!Hid.HidD_SetFeature(handle!, Packet(cmd, arg), 9)) return null;
        Thread.Sleep(10);
        var r = new byte[9];
        return Hid.HidD_GetFeature(handle!, r, 9) ? r : null;
    }

    public bool SetEffect(byte type, byte speed, byte brightness, byte color, byte direction, bool save) =>
        Send(Packet(0x08, (byte)(save ? 2 : 0), type, speed, brightness, color, direction));

    public bool SetPalette(byte index, byte r, byte g, byte b) => Send(Packet(0x14, 0, index, r, g, b));

    public bool SetAutoOff(bool on) => Send(Packet(0x0A, (byte)(on ? 1 : 0)));

    public KbState? ReadEffect()
    {
        if (!IsOpen && !Open()) return null;
        var r = Query(0x88);
        return r is { Length: 9 } && r[1] == 0x88 ? new KbState(r[2], r[3], r[4], r[5], r[6], r[7]) : null;
    }
}

/// <summary>Decide qué se envía al teclado según la configuración y el estado del portátil.</summary>
public sealed class KeyboardService(IKeyboardDevice dev)
{
    /// <summary>Posición de la paleta que usamos para el color libre (RGB).</summary>
    public const byte CustomSlot = 1;

    byte[]? lastSent;
    (byte r, byte g, byte b)? lastPalette;

    public bool Available => dev.IsOpen;

    public static byte SpeedByte(int pct) => (byte)Math.Clamp(11 - Math.Clamp(pct, 0, 100) / 10, 1, 11);
    public static byte BrightnessByte(int pct) => (byte)Math.Clamp(Math.Clamp(pct, 0, 100) / 2, 0, 50);

    public static (byte r, byte g, byte b) ParseColor(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int v)) return (255, 255, 255);
        return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    static (byte r, byte g, byte b) Lerp((byte r, byte g, byte b) a, (byte r, byte g, byte b) b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return ((byte)(a.r + (b.r - a.r) * t), (byte)(a.g + (b.g - a.g) * t), (byte)(a.b + (b.b - a.b) * t));
    }

    /// <summary>Gradiente por escalones (valor, color).</summary>
    public static (byte r, byte g, byte b) Gradient(double v, params (double at, string color)[] stops)
    {
        if (v <= stops[0].at) return ParseColor(stops[0].color);
        for (int i = 1; i < stops.Length; i++)
            if (v <= stops[i].at)
                return Lerp(ParseColor(stops[i - 1].color), ParseColor(stops[i].color), (v - stops[i - 1].at) / (stops[i].at - stops[i - 1].at));
        return ParseColor(stops[^1].color);
    }

    /// <summary>Paleta de fábrica del controlador (FusionLightService.SetZoneColorsGen2 de GCC).</summary>
    public static readonly string[] FactoryPalette = ["#FF0000", "#00FF00", "#FFFF00", "#0000FF", "#FFA500", "#800080", "#FFFFFF"];

    /// <summary>Efectos que usan varios colores de la paleta: no se les puede cambiar la posición 1.</summary>
    public static bool IsMultiColor(KbEffect e) => e is KbEffect.Ola or KbEffect.MarquesinaArcoiris or KbEffect.Neon;

    /// <summary>Convierte lo que tiene el teclado en configuración (primer arranque: no pisar la luz del usuario).</summary>
    public static void Adopt(KeyboardSettings s, KbState st)
    {
        if (Enum.IsDefined(typeof(KbEffect), st.Type)) s.Effect = (KbEffect)st.Type;
        s.Brightness = Math.Clamp(st.Brightness * 2, 0, 100);
        s.Speed = Math.Clamp((11 - Math.Clamp((int)st.Speed, 1, 11)) * 10, 0, 100);
        s.Direction = st.Direction;
        if (st.Color is >= 1 and <= 7) s.Color = FactoryPalette[st.Color - 1];
        s.Source = KbSource.Efecto;
        s.Known = true;
    }

    public static (byte r, byte g, byte b) CpuTempColor(int celsius) =>
        Gradient(celsius, (45, "#1E64FF"), (60, "#00D27A"), (75, "#FFC800"), (90, "#FF1E1E"));

    public static (byte r, byte g, byte b) BatteryColor(int pct) =>
        Gradient(pct, (15, "#FF1E1E"), (35, "#FF8C00"), (60, "#FFD200"), (85, "#00D27A"));

    /// <summary>Calcula el comando (efecto, color) para el contexto actual.</summary>
    public static (KbEffect effect, (byte r, byte g, byte b) color, byte bright, byte speed, byte dir, bool save) Resolve(
        KeyboardSettings s, bool ac, Perf mode, int? cpuTemp, int battery)
    {
        int brightPct = !ac && s.OffOnBattery ? 0 : (!ac ? Math.Min(s.Brightness, s.BatteryBrightness) : s.Brightness);
        byte bright = BrightnessByte(brightPct);
        byte speed = SpeedByte(s.Speed);
        return s.Source switch
        {
            KbSource.ModoRendimiento => (s.Effect is KbEffect.Estatico or KbEffect.Respiracion ? s.Effect : KbEffect.Estatico,
                ParseColor(s.ModeColors.GetValueOrDefault(mode, "#FFFFFF")), bright, speed, s.Direction, true),
            KbSource.TemperaturaCpu => (KbEffect.Estatico, CpuTempColor(cpuTemp ?? 50), bright, speed, s.Direction, false),
            KbSource.Bateria => (KbEffect.Estatico, BatteryColor(battery < 0 ? 100 : battery), bright, speed, s.Direction, false),
            _ => (s.Effect, ParseColor(s.Color), bright, speed, s.Direction, true),
        };
    }

    /// <summary>Aplica la configuración. Solo envía si algo ha cambiado (salvo force).</summary>
    public bool Apply(KeyboardSettings s, bool ac, Perf mode, int? cpuTemp, int battery, bool force = false)
    {
        var (effect, color, bright, speed, dir, save) = Resolve(s, ac, mode, cpuTemp, battery);
        if (IsMultiColor(effect)) color = ParseColor(FactoryPalette[CustomSlot - 1]);   // devolver el rojo de fábrica a la ola/arcoíris
        bool ok = true;
        if (force || lastPalette != color)
        {
            // Solo se recuerda lo que el teclado ha aceptado: si falla, se reintenta en la próxima llamada
            bool palOk = dev.SetPalette(CustomSlot, color.r, color.g, color.b);
            lastPalette = palOk ? color : null;
            ok &= palOk;
        }
        var packet = new[] { (byte)effect, speed, bright, CustomSlot, dir, (byte)(save ? 1 : 0) };
        if (!force && lastSent != null && lastSent.SequenceEqual(packet)) return ok;
        bool fxOk = dev.SetEffect((byte)effect, speed, bright, CustomSlot, dir, save);
        lastSent = fxOk ? packet : null;
        return ok & fxOk;
    }

    public void ApplyAutoOff(bool on) => dev.SetAutoOff(on);

    /// <summary>Olvida lo último enviado (p. ej. tras volver de suspensión).</summary>
    public void Invalidate() { lastSent = null; lastPalette = null; }

    public KbState? Read() => dev.ReadEffect();
}

internal static class Hid
{
    [StructLayout(LayoutKind.Sequential)]
    public struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr buf, int size, out int req, IntPtr di);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sa, uint creation, uint flags, IntPtr template);

    public static SafeFileHandle Open(string path, bool write) =>
        CreateFile(path, write ? 0xC0000000 : 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

    public static bool Matches(string path, ushort vid, ushort[] pids)
    {
        string p = path.ToLowerInvariant();
        return p.Contains($"vid_{vid:x4}") && pids.Any(pid => p.Contains($"pid_{pid:x4}"));
    }

    public static IEnumerable<(string path, HIDP_CAPS caps)> Enumerate()
    {
        HidD_GetHidGuid(out var guid);
        IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);   // PRESENT | DEVICEINTERFACE
        var result = new List<(string, HIDP_CAPS)>();
        try
        {
            for (int i = 0; ; i++)
            {
                var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref d)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                IntPtr buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out _, IntPtr.Zero)) continue;
                    string path = Marshal.PtrToStringUni(buf + 4) ?? "";
                    if (!path.Contains("vid_0414", StringComparison.OrdinalIgnoreCase)) continue;
                    using var h = Open(path, write: false);
                    if (h.IsInvalid || !HidD_GetPreparsedData(h, out IntPtr pre)) continue;
                    HidP_GetCaps(pre, out var caps);
                    HidD_FreePreparsedData(pre);
                    result.Add((path, caps));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }
}
