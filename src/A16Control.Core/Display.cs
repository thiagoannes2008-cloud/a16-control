using System.Runtime.InteropServices;

namespace A16Control.Core;

/// <summary>Frecuencia de refresco de la pantalla principal (165 Hz enchufado / 60 Hz con batería).</summary>
public static class DisplayService
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    const int ENUM_CURRENT_SETTINGS = -1, DM_DISPLAYFREQUENCY = 0x400000, CDS_UPDATEREGISTRY = 1, PRIMARY = 4;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? dev, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string? dev, uint i, ref DISPLAY_DEVICE dd, uint flags);

    static string? PrimaryDevice()
    {
        for (uint i = 0; i < 16; i++)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
            if ((dd.StateFlags & PRIMARY) != 0) return dd.DeviceName;
        }
        return null;
    }

    static DEVMODE New() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

    public sealed record Info(string Device, int Width, int Height, int Current, int[] Rates);

    public static Info? Read()
    {
        string? dev = PrimaryDevice();
        if (dev == null) return null;
        var cur = New();
        if (!EnumDisplaySettings(dev, ENUM_CURRENT_SETTINGS, ref cur)) return null;
        var rates = new SortedSet<int>();
        for (int i = 0; ; i++)
        {
            var dm = New();
            if (!EnumDisplaySettings(dev, i, ref dm)) break;
            if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmBitsPerPel == cur.dmBitsPerPel && dm.dmDisplayFrequency > 1)
                rates.Add(dm.dmDisplayFrequency);
        }
        return new Info(dev, cur.dmPelsWidth, cur.dmPelsHeight, cur.dmDisplayFrequency, rates.ToArray());
    }

    /// <summary>hz = 0 → la máxima disponible.</summary>
    public static bool SetRate(int hz)
    {
        var info = Read();
        if (info == null || info.Rates.Length == 0) return false;
        int target = hz <= 0 ? info.Rates.Max() : info.Rates.OrderBy(r => Math.Abs(r - hz)).First();
        if (target == info.Current) return true;
        var dm = New();
        if (!EnumDisplaySettings(info.Device, ENUM_CURRENT_SETTINGS, ref dm)) return false;
        dm.dmDisplayFrequency = target;
        dm.dmFields = DM_DISPLAYFREQUENCY;
        int rc = ChangeDisplaySettingsEx(info.Device, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
        Log.W($"Refresco {info.Current} → {target} Hz: {rc}");
        return rc == 0;
    }
}
