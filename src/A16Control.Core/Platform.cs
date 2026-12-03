using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace A16Control.Core;

/// <summary>Operaciones del sistema que necesita el control de la gráfica (aisladas para poder probarlas).</summary>
public interface ISystemOps
{
    bool GpuPresent();
    string? NpcfId();
    void Pnp(string args);
    bool NvidiaDrivesDisplay(out string? which);
    List<GpuProc> GpuProcesses();
    bool Kill(int pid);
    void Sleep(int ms);
}

public sealed class WindowsSystemOps : ISystemOps
{
    static int Count(string wql)
    {
        try
        {
            using var s = new ManagementObjectSearcher(wql);
            using var r = s.Get();
            return r.Count;
        }
        catch (Exception e) { Log.W("WQL: " + e.Message); return 0; }
    }

    /// <summary>Cuando la BIOS apaga la RTX, desaparece del árbol de dispositivos.</summary>
    public bool GpuPresent() =>
        Count(@"SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'PCI\\VEN_10DE%' AND PNPClass = 'Display'") > 0;

    /// <summary>"NVIDIA Platform Controllers and Framework": GCC lo desactiva antes de apagar las RTX 50.</summary>
    public string? NpcfId()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'ACPI\\NVDA0820%'");
            foreach (ManagementObject o in s.Get()) return o["DeviceID"]?.ToString();
        }
        catch { }
        return null;
    }

    public void Pnp(string args)
    {
        int rc = Proc.Run(Proc.System32("pnputil.exe"), args, 30000, out _);
        Log.W($"pnputil {args} -> {rc}");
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE dd, uint flags);

    public bool NvidiaDrivesDisplay(out string? which)
    {
        which = null;
        for (uint i = 0; i < 16; i++)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
            bool attached = (dd.StateFlags & 1) != 0;
            bool nv = (dd.DeviceID ?? "").Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) ||
                      (dd.DeviceString ?? "").Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);
            if (attached && nv) { which = dd.DeviceName; return true; }
        }
        return false;
    }

    static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm", "csrss", "winlogon", "system", "smss", "services", "lsass", "svchost", "explorer", "idle", "fontdrvhost",
        "searchhost", "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "a16control", "a16control.app",
    };

    static readonly Regex SmiLine = new(@"^\|\s+\d+\s+\S+\s+\S+\s+(\d+)\s+(C\+G|C|G)\s+(.+?)\s+(?:N/A|\d+\s*MiB)\s*\|\s*$");

    public List<GpuProc> GpuProcesses()
    {
        var list = new List<GpuProc>();
        string smi = Proc.System32("nvidia-smi.exe");
        if (!File.Exists(smi) || !GpuPresent()) return list;
        if (Proc.Run(smi, "", 15000, out string o) != 0) return list;
        int self = Environment.ProcessId;
        foreach (var line in o.Split('\n'))
        {
            var m = SmiLine.Match(line.TrimEnd('\r'));
            if (!m.Success) continue;
            int pid = int.Parse(m.Groups[1].Value);
            if (pid <= 4 || pid == self || list.Any(x => x.Pid == pid)) continue;
            string name;
            try { using var proc = Process.GetProcessById(pid); name = proc.ProcessName; }
            catch { continue; }
            if (Critical.Contains(name)) continue;
            list.Add(new GpuProc(pid, name));
        }
        return list;
    }

    public bool Kill(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.Kill(); Log.W($"Cerrado proceso {pid}"); return true; }
        catch (Exception e) { Log.W($"No se pudo cerrar {pid}: {e.Message}"); return false; }
    }

    public void Sleep(int ms) => Thread.Sleep(ms);
}

public static class SystemInfo
{
    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static ModelInfo ReadModel()
    {
        string model = "", sku = "", bios = "";
        try
        {
            using (var s = new ManagementObjectSearcher("SELECT Model, SystemSKUNumber FROM Win32_ComputerSystem"))
                foreach (ManagementObject o in s.Get())
                {
                    model = o["Model"]?.ToString()?.Trim() ?? "";
                    sku = o["SystemSKUNumber"]?.ToString()?.Trim() ?? "";
                }
            using (var s = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                foreach (ManagementObject o in s.Get()) bios = o["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? "";
        }
        catch (Exception e) { Log.W("ReadModel: " + e.Message); }
        return new ModelInfo(model, sku, bios);
    }
}

/// <summary>Modo de energía de Windows (Mejor eficiencia / Equilibrado / Mejor rendimiento).</summary>
public static class WinPower
{
    [DllImport("powrprof.dll")]
    static extern uint PowerSetActiveOverlayScheme(ref Guid scheme);

    static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public static void Set(Perf m)
    {
        Guid g = m switch { Perf.Silencioso => Efficiency, Perf.Equilibrado => Guid.Empty, _ => Performance };
        try
        {
            uint rc = PowerSetActiveOverlayScheme(ref g);
            if (rc != 0) Log.W("PowerSetActiveOverlayScheme -> " + rc);
        }
        catch (Exception e) { Log.W("Modo de energía de Windows: " + e.Message); }
    }
}

/// <summary>Arranque con Windows mediante una tarea programada elevada que también funciona con batería.</summary>
public static class StartupTask
{
    const string TaskName = "A16 Control";

    /// <summary>true solo si la tarea existe y arranca este mismo .exe (la v1 usaba el mismo nombre de tarea).</summary>
    public static bool IsEnabled(string? exePath = null)
    {
        exePath ??= Environment.ProcessPath ?? "";
        if (Proc.Run(Proc.System32("schtasks.exe"), $"/Query /TN \"{TaskName}\" /XML", 8000, out string xml) != 0) return false;
        var m = System.Text.RegularExpressions.Regex.Match(xml, "<Command>(.*?)</Command>");
        string cmd = m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim('"') : "";
        if (cmd.Length == 0 || exePath.Length == 0) return false;
        try
        {
            // Path.GetFullPath lanza con rutas vacías o con caracteres no válidos (p. ej. una tarea editada a mano)
            return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(cmd)), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool Set(bool on, string exePath, out string? error)
    {
        error = null;
        string schtasks = Proc.System32("schtasks.exe");
        string o;
        if (!on)
        {
            int rc = Proc.Run(schtasks, $"/Delete /TN \"{TaskName}\" /F", 8000, out o);
            if (rc != 0) error = o.Trim();
            return rc == 0;
        }
        string user = WindowsIdentity.GetCurrent().Name;
        string X(string s) => SecurityElement.Escape(s)!;
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Arranca A16 Control al iniciar sesión</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{X(user)}</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{X(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{X(exePath)}</Command><Arguments>--hidden</Arguments></Exec></Actions>
            </Task>
            """;
        string tmp = Path.Combine(Path.GetTempPath(), "A16Control_task.xml");
        File.WriteAllText(tmp, xml, Encoding.Unicode);
        int r = Proc.Run(schtasks, $"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F", 10000, out o);
        try { File.Delete(tmp); } catch { }
        Log.W($"Tarea de inicio: {r} {o.Trim()}");
        if (r != 0) error = o.Trim();
        return r == 0;
    }
}

/// <summary>Detecta y desactiva GIGABYTE Control Center (deja el servicio GprocSrvc de las teclas Fn).</summary>
public static class Gcc
{
    const string Folder = @"\GIGABYTE\Control Center\";

    public static List<string> RunningProcesses()
    {
        var r = new List<string>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, ExecutablePath FROM Win32_Process");
            foreach (ManagementObject o in s.Get())
            {
                string path = o["ExecutablePath"]?.ToString() ?? "", name = o["Name"]?.ToString() ?? "";
                if (!path.Contains(Folder, StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("GprocSrvc.exe", StringComparison.OrdinalIgnoreCase)) continue;
                r.Add(name);
            }
        }
        catch { }
        return r;
    }

    public static bool IsInstalled() => Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GIGABYTE", "Control Center"));

    public static string Disable()
    {
        var sb = new StringBuilder();
        int rc = Proc.Run(Proc.System32("schtasks.exe"), "/Change /TN \"GCC\" /DISABLE", 10000, out string o);
        sb.AppendLine(rc == 0 ? "Inicio automático de GCC desactivado." : "No se pudo desactivar la tarea «GCC»: " + o.Trim());
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { }
                if (path == null || !path.Contains(Folder, StringComparison.OrdinalIgnoreCase)) continue;
                if (p.ProcessName.Equals("GprocSrvc", StringComparison.OrdinalIgnoreCase)) continue;
                try { p.Kill(); sb.AppendLine($"Cerrado {p.ProcessName}."); } catch { }
            }
        }
        Log.W(sb.ToString().Trim());
        return sb.ToString().Trim();
    }
}
