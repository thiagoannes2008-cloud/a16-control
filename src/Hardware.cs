// A16 Control - capa de hardware.
// Todo lo que toca la BIOS pasa por la interfaz WMI de Gigabyte (root\WMI: GB_WMIACPI_Get / GB_WMIACPI_Set),
// con las mismas llamadas y valores que usa GIGABYTE Control Center 26.x en el GAMING A16 (perfil GA63VH).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace A16Control
{
    enum Perf { Silencioso = 0, Equilibrado = 1, Gaming = 2, Turbo = 3 }

    // ------------------------------------------------------------------ registro
    static class Log
    {
        public static string Dir;
        static string file;
        static readonly object L = new object();

        public static void Init()
        {
            Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "A16Control");
            Directory.CreateDirectory(Dir);
            file = Path.Combine(Dir, "registro.txt");
            try
            {
                var fi = new FileInfo(file);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    if (File.Exists(file + ".old")) File.Delete(file + ".old");
                    File.Move(file, file + ".old");
                }
            }
            catch { }
        }

        public static void W(string s)
        {
            lock (L)
            {
                try { File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + "\r\n", Encoding.UTF8); }
                catch { }
            }
        }

        public static string Tail(int lines)
        {
            try
            {
                var all = File.ReadAllLines(file);
                return string.Join("\r\n", all.Skip(Math.Max(0, all.Length - lines)).ToArray());
            }
            catch { return ""; }
        }
    }

    // ------------------------------------------------------------------ configuración
    class Config
    {
        public Perf ModeAC = Perf.Equilibrado;
        public Perf ModeDC = Perf.Silencioso;
        public bool GpuAuto = true;
        public int ChargeStop = 100;       // 100 = sin límite
        public bool ChargeKnown = false;   // false = leer el valor actual de la BIOS la primera vez
        public bool SyncWindowsPower = true;
        public bool Notify = true;

        static string FilePath { get { return Path.Combine(Log.Dir, "config.ini"); } }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (!File.Exists(FilePath)) return c;
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    int i = raw.IndexOf('=');
                    if (i <= 0) continue;
                    string k = raw.Substring(0, i).Trim(), v = raw.Substring(i + 1).Trim();
                    Perf p;
                    switch (k)
                    {
                        case "ModeAC": if (Enum.TryParse(v, out p)) c.ModeAC = p; break;
                        case "ModeDC": if (Enum.TryParse(v, out p)) c.ModeDC = p; break;
                        case "GpuAuto": c.GpuAuto = v == "1"; break;
                        case "ChargeStop": int n; if (int.TryParse(v, out n) && n >= 50 && n <= 100) c.ChargeStop = n; break;
                        case "ChargeKnown": c.ChargeKnown = v == "1"; break;
                        case "SyncWindowsPower": c.SyncWindowsPower = v == "1"; break;
                        case "Notify": c.Notify = v == "1"; break;
                    }
                }
            }
            catch (Exception e) { Log.W("No se pudo leer config: " + e.Message); }
            if (c.ModeDC == Perf.Gaming || c.ModeDC == Perf.Turbo) c.ModeDC = Perf.Equilibrado;
            return c;
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(FilePath,
                    "ModeAC=" + ModeAC + "\r\n" +
                    "ModeDC=" + ModeDC + "\r\n" +
                    "GpuAuto=" + (GpuAuto ? 1 : 0) + "\r\n" +
                    "ChargeStop=" + ChargeStop + "\r\n" +
                    "ChargeKnown=" + (ChargeKnown ? 1 : 0) + "\r\n" +
                    "SyncWindowsPower=" + (SyncWindowsPower ? 1 : 0) + "\r\n" +
                    "Notify=" + (Notify ? 1 : 0) + "\r\n");
            }
            catch (Exception e) { Log.W("No se pudo guardar config: " + e.Message); }
        }
    }

    // ------------------------------------------------------------------ WMI de Gigabyte
    static class Gb
    {
        static readonly object L = new object();
        static ManagementObject getObj, setObj;

        static ManagementObject Inst(string cls)
        {
            var opt = new ConnectionOptions();
            opt.EnablePrivileges = true;
            opt.Impersonation = ImpersonationLevel.Impersonate;
            var scope = new ManagementScope(@"root\WMI", opt);
            using (var mc = new ManagementClass(scope, new ManagementPath(cls), null))
                foreach (ManagementObject o in mc.GetInstances()) return o;
            throw new InvalidOperationException("No existe " + cls);
        }

        public static bool Available()
        {
            lock (L)
            {
                try { if (getObj == null) getObj = Inst("GB_WMIACPI_Get"); return true; }
                catch (Exception e) { Log.W("WMI de Gigabyte no disponible: " + e.Message); return false; }
            }
        }

        public static int Get(string method)
        {
            lock (L)
            {
                try
                {
                    if (getObj == null) getObj = Inst("GB_WMIACPI_Get");
                    var r = getObj.InvokeMethod(method, null, null);
                    return Convert.ToInt32(r["Data"]);
                }
                catch { getObj = null; throw; }
            }
        }

        public static int? TryGet(string method, bool quiet = false)
        {
            try { return Get(method); }
            catch (Exception e) { if (!quiet) Log.W("GET " + method + " falló: " + e.Message); return null; }
        }

        public static bool Set(string method, long value)
        {
            lock (L)
            {
                try
                {
                    if (setObj == null) setObj = Inst("GB_WMIACPI_Set");
                    var p = setObj.GetMethodParameters(method);
                    p["Data"] = ToCim(p.Properties["Data"].Type, value);
                    setObj.InvokeMethod(method, p, null);
                    Log.W("SET " + method + " = " + value);
                    return true;
                }
                catch (Exception e)
                {
                    setObj = null;
                    Log.W("SET " + method + " = " + value + " falló: " + e.Message);
                    return false;
                }
            }
        }

        static object ToCim(CimType t, long v)
        {
            switch (t)
            {
                case CimType.UInt8: return (byte)v;
                case CimType.UInt16: return (ushort)v;
                case CimType.UInt32: return (uint)v;
                case CimType.SInt32: return (int)v;
                default: return v;
            }
        }
    }

    class GpuProc
    {
        public int Pid;
        public string Name;
        public override string ToString() { return Name + " (" + Pid + ")"; }
    }

    enum GpuRes { Ok, Busy, Cancelled, Error }

    class Sensors
    {
        public int? CpuT, GpuT, Fan1, Fan2;
        public int BattPct = -1;
        public bool Ac;
        public double Watts;        // >0 cargando, <0 descargando
    }

    // ------------------------------------------------------------------ hardware
    static class Hw
    {
        public static string Model = "", Sku = "", Bios = "";
        public static bool IsA16Gen3 { get { return Sku.StartsWith("GA63", StringComparison.OrdinalIgnoreCase); } }

        public static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static void ReadModel()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Model, SystemSKUNumber FROM Win32_ComputerSystem"))
                    foreach (ManagementObject o in s.Get())
                    {
                        Model = (o["Model"] ?? "").ToString().Trim();
                        Sku = (o["SystemSKUNumber"] ?? "").ToString().Trim();
                    }
                using (var s = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                    foreach (ManagementObject o in s.Get()) Bios = (o["SMBIOSBIOSVersion"] ?? "").ToString().Trim();
            }
            catch (Exception e) { Log.W("ReadModel: " + e.Message); }
            Log.W("Equipo: " + Model + " · SKU " + Sku + " · BIOS " + Bios);
        }

        public static bool OnAC()
        {
            return SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline;
        }

        public static int Run(string exe, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                using (var p = Process.Start(psi))
                {
                    var so = p.StandardOutput.ReadToEndAsync();
                    var se = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "timeout"; return -1; }
                    output = so.Result + se.Result;
                    return p.ExitCode;
                }
            }
            catch (Exception e) { output = e.Message; return -1; }
        }

        static string Sys(string exe) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe); }

        static void Pnp(string args)
        {
            string o;
            int rc = Run(Sys("pnputil.exe"), args, 30000, out o);
            Log.W("pnputil " + args + " -> " + rc);
        }

        // ---------------------------------------------------------- GPU
        static int CountPnp(string wql)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(wql))
                using (var r = s.Get())
                    return r.Count;
            }
            catch (Exception e) { Log.W("WQL: " + e.Message); return 0; }
        }

        // La RTX desaparece del árbol de dispositivos cuando la BIOS la apaga.
        public static bool GpuPresent()
        {
            return CountPnp(@"SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'PCI\\VEN_10DE%' AND PNPClass = 'Display'") > 0;
        }

        // 0 = híbrido (Optimus), 1 = solo dGPU, -1 = desconocido
        public static int MuxMode()
        {
            int? v = Gb.TryGet("GetPEG2orSG2", true);
            return v.HasValue ? v.Value : -1;
        }

        // "NVIDIA Platform Controllers and Framework": GCC lo desactiva antes de apagar las RTX 50.
        static string NpcfId()
        {
            try
            {
                using (var s = new ManagementObjectSearcher(@"SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'ACPI\\NVDA0820%'"))
                    foreach (ManagementObject o in s.Get()) return (o["DeviceID"] ?? "").ToString();
            }
            catch { }
            return null;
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
        static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE dd, uint flags);

        // ¿Hay alguna pantalla colgando de la NVIDIA? (p. ej. HDMI cableado a la dGPU)
        public static bool NvidiaDrivesDisplay(out string which)
        {
            which = null;
            for (uint i = 0; i < 16; i++)
            {
                var dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(dd);
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                bool attached = (dd.StateFlags & 1) != 0;
                bool nv = (dd.DeviceID ?? "").IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          (dd.DeviceString ?? "").IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
                if (attached && nv) { which = dd.DeviceName; return true; }
            }
            return false;
        }

        static readonly string[] Critical = { "dwm", "csrss", "winlogon", "system", "smss", "services", "lsass", "svchost", "explorer", "idle", "fontdrvhost", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "textinputhost" };

        public static List<GpuProc> GpuProcesses()
        {
            var list = new List<GpuProc>();
            string smi = Sys("nvidia-smi.exe");
            if (!File.Exists(smi) || !GpuPresent()) return list;
            string o;
            if (Run(smi, "", 15000, out o) != 0) return list;
            int self = Process.GetCurrentProcess().Id;
            var rx = new Regex(@"^\|\s+\d+\s+\S+\s+\S+\s+(\d+)\s+(C\+G|C|G)\s+(.+?)\s+(?:N/A|\d+\s*MiB)\s*\|\s*$");
            foreach (var line in o.Split('\n'))
            {
                var m = rx.Match(line.TrimEnd('\r'));
                if (!m.Success) continue;
                int pid = int.Parse(m.Groups[1].Value);
                if (pid <= 4 || pid == self) continue;
                string name;
                try { name = Process.GetProcessById(pid).ProcessName; }
                catch { continue; }   // ya no existe
                if (Critical.Contains(name.ToLowerInvariant())) continue;
                if (list.Any(x => x.Pid == pid)) continue;
                list.Add(new GpuProc { Pid = pid, Name = name });
            }
            return list;
        }

        // askKill: null = modo automático (nunca cierra nada, devuelve Busy)
        public static GpuRes GpuOff(Func<List<GpuProc>, bool> askKill, out string msg, out List<GpuProc> procs)
        {
            msg = null; procs = null;
            if (MuxMode() == 1)
            {
                msg = "La gráfica está en modo «solo dGPU» (MUX). Pasa a modo híbrido en Diagnóstico y reinicia para poder apagarla.";
                return GpuRes.Error;
            }
            if (!GpuPresent()) return GpuRes.Ok;

            string disp;
            if (NvidiaDrivesDisplay(out disp))
            {
                msg = "Hay una pantalla conectada a la NVIDIA (" + disp + "). Desconéctala para poder apagarla.";
                return GpuRes.Error;
            }

            procs = GpuProcesses();
            if (procs.Count > 0)
            {
                if (askKill == null) { msg = "La están usando: " + string.Join(", ", procs.Select(p => p.Name).ToArray()); return GpuRes.Busy; }
                if (!askKill(procs)) return GpuRes.Cancelled;
                foreach (var p in procs)
                {
                    try { Process.GetProcessById(p.Pid).Kill(); Log.W("Cerrado " + p); }
                    catch (Exception e) { Log.W("No se pudo cerrar " + p + ": " + e.Message); }
                }
                Thread.Sleep(1500);
            }

            Log.W("Apagando GPU");
            string npcf = NpcfId();
            if (npcf != null) Pnp("/disable-device \"" + npcf + "\"");
            if (!Gb.Set("SetNvPowerConfig", 3))
            {
                if (npcf != null) Pnp("/enable-device \"" + npcf + "\"");
                msg = "La BIOS no ha aceptado la orden de apagado.";
                return GpuRes.Error;
            }
            Thread.Sleep(1500);
            Pnp("/scan-devices");
            for (int i = 0; i < 16 && GpuPresent(); i++) Thread.Sleep(500);
            if (GpuPresent())
            {
                if (npcf != null) Pnp("/enable-device \"" + npcf + "\"");
                msg = "La orden se ha enviado pero Windows sigue viendo la gráfica. Prueba otra vez en unos segundos.";
                return GpuRes.Error;
            }
            return GpuRes.Ok;
        }

        public static GpuRes GpuOn(out string msg)
        {
            msg = null;
            if (!GpuPresent())
            {
                Log.W("Encendiendo GPU");
                bool ok = false;
                for (int i = 0; i < 5 && !ok; i++)
                {
                    ok = Gb.Set("SetNvPowerConfig", 4);
                    if (!ok) Thread.Sleep(1000);
                }
                if (!ok) { msg = "La BIOS no ha aceptado la orden de encendido."; return GpuRes.Error; }
                Thread.Sleep(1000);
                Pnp("/scan-devices");
                for (int i = 0; i < 24 && !GpuPresent(); i++)
                {
                    Thread.Sleep(500);
                    if (i == 10) Pnp("/scan-devices");
                }
            }
            string npcf = NpcfId();
            if (npcf != null) Pnp("/enable-device \"" + npcf + "\"");
            if (!GpuPresent()) { msg = "La gráfica no ha aparecido. Prueba otra vez o reinicia el portátil."; return GpuRes.Error; }
            return GpuRes.Ok;
        }

        public static bool SetMux(bool dgpuOnly)
        {
            return Gb.Set("SetPEG2orSG2", dgpuOnly ? 1 : 0);
        }

        // ---------------------------------------------------------- modos de rendimiento
        // Potencias de la APU (mW) sacadas de CPUOC.Resource.GA63VH.xml de GCC.
        // Orden: sin dGPU (fPPT, sPPT, SPL) y con dGPU (fPPT, sPPT, SPL).
        static readonly Dictionary<string, int[]> Ppt = new Dictionary<string, int[]>
        {
            { "eco0",    new[] { 65000, 65000, 20000,   65000, 45000, 20000 } },
            { "eco1",    new[] { 30000, 30000, 15000,   30000, 30000, 15000 } },
            { "normal0", new[] { 80000, 65000, 25000,   80000, 65000, 25000 } },
            { "normal1", new[] { 54000, 54000, 20000,   54000, 54000, 20000 } },
            { "power",   new[] { 80000, 80000, 25000,   80000, 65000, 25000 } },
            { "turbo",   new[] { 80000, 80000, 25000,   80000, 65000, 25000 } },
        };

        public static Perf Effective(Perf m, bool ac)
        {
            if (!ac && (m == Perf.Gaming || m == Perf.Turbo)) return Perf.Equilibrado;   // GCC tampoco los permite con batería
            return m;
        }

        public static void ApplyPerf(Perf mode, bool ac, bool gpuOn, bool syncWindows)
        {
            Perf m = Effective(mode, ac);
            Log.W("Modo " + m + (ac ? " (enchufado)" : " (batería)") + (gpuOn ? " · dGPU on" : " · dGPU off"));

            // Ventiladores: misma secuencia que FanControl.SetFanQuiet/Normal/Gaming/Max de GCC.
            // (SetTppStatus se omite: GCC solo lo manda a modelos con bThermalTpp, que no es el caso del A16.)
            switch (m)
            {
                case Perf.Silencioso:
                    Gb.Set("SetFixedFanStatus", 0); Gb.Set("SetStepFanStatus", 0); Gb.Set("SetAutoFanStatus", 0);
                    Gb.Set("SetNvThermalTarget", 1); Gb.Set("SetFanModeNotify", 0);
                    break;
                case Perf.Equilibrado:
                    Gb.Set("SetFixedFanStatus", 0); Gb.Set("SetStepFanStatus", 0); Gb.Set("SetAutoFanStatus", 0);
                    Gb.Set("SetNvThermalTarget", 0); Gb.Set("SetFanModeNotify", 1);
                    break;
                case Perf.Gaming:
                    Gb.Set("SetFixedFanStatus", 0); Gb.Set("SetStepFanStatus", 0); Gb.Set("SetAutoFanStatus", 1);
                    Gb.Set("SetNvThermalTarget", 0); Gb.Set("SetFanModeNotify", 2);
                    break;
                case Perf.Turbo:
                    Gb.Set("SetAutoFanStatus", 0); Gb.Set("SetNvThermalTarget", 0);
                    Gb.Set("SetFixedFanSpeed", 229); Gb.Set("SetGPUFanDuty", 229);
                    Gb.Set("SetStepFanStatus", 1); Gb.Set("SetFixedFanStatus", 1);
                    Gb.Set("SetFanModeNotify", 3);
                    break;
            }

            // Límites de potencia de la CPU (solo con el perfil verificado de este modelo).
            if (IsA16Gen3)
            {
                string key = m == Perf.Silencioso ? "eco" + (ac ? 0 : 1)
                           : m == Perf.Equilibrado ? "normal" + (ac ? 0 : 1)
                           : m == Perf.Gaming ? "power" : "turbo";
                int[] v = Ppt[key];
                int o = gpuOn ? 3 : 0;
                Gb.Set("SetApuParameter1", v[o]);       // fPPT
                Gb.Set("SetApuParameter2", v[o + 1]);   // sPPT
                Gb.Set("SetApuParameter3", v[o + 2]);   // SPL (STAPM)
            }

            // Potencia de la dGPU (Boost.SetGpu2p0): solo si la BIOS expone el ajuste (devuelve 0/1).
            if (gpuOn)
            {
                int? cur = Gb.TryGet("GetNvPowerConfig", true);
                if (cur.HasValue && (cur.Value == 0 || cur.Value == 1))
                {
                    int want = (ac && m != Perf.Silencioso) ? 1 : 0;
                    if (cur.Value != want) Gb.Set("SetNvPowerConfig", want);
                }
            }

            if (syncWindows) WinPower.Set(m);
        }

        // ---------------------------------------------------------- batería
        public static void ApplyCharge(int stop)
        {
            if (stop >= 100) { Gb.Set("SetChargePolicy", 0); Gb.Set("SetChargeStop", 100); }
            else { Gb.Set("SetChargePolicy", 4); Gb.Set("SetChargeStop", stop); }
        }

        public static int ReadChargeStop()
        {
            int? pol = Gb.TryGet("GetChargePolicy");
            int? stop = Gb.TryGet("GetChargeStop");
            Log.W("Carga en BIOS: policy=" + pol + " stop=" + stop);
            if (pol.HasValue && pol.Value != 0 && stop.HasValue && stop.Value >= 50 && stop.Value < 100) return stop.Value;
            return 100;
        }

        // ---------------------------------------------------------- sensores
        static int? Range(int? v, int lo, int hi) { return v.HasValue && v.Value >= lo && v.Value <= hi ? v : null; }

        static int? Rpm(int? v)
        {
            if (!v.HasValue) return null;
            int x = v.Value & 0xFFFF;
            int sw = ((x & 0xFF) << 8) | ((x >> 8) & 0xFF);   // la BIOS lo da con los bytes invertidos (GetBytesInt16 en GCC)
            return sw <= 9000 ? sw : (int?)null;
        }

        public static Sensors Read(bool gpuOn)
        {
            var s = new Sensors();
            s.CpuT = Range(Gb.TryGet("getCpuTemp", true), 1, 115);
            s.GpuT = gpuOn ? Range(Gb.TryGet("getGpuTemp1", true), 1, 115) : null;
            s.Fan1 = Rpm(Gb.TryGet("getRpm1", true));
            s.Fan2 = Rpm(Gb.TryGet("getRpm2", true));
            var ps = SystemInformation.PowerStatus;
            s.Ac = ps.PowerLineStatus != PowerLineStatus.Offline;
            s.BattPct = ps.BatteryLifePercent <= 1f ? (int)Math.Round(ps.BatteryLifePercent * 100) : -1;
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\WMI", "SELECT ChargeRate, DischargeRate FROM BatteryStatus"))
                    foreach (ManagementObject o in q.Get())
                    {
                        int cr = Convert.ToInt32(o["ChargeRate"] ?? 0), dr = Convert.ToInt32(o["DischargeRate"] ?? 0);
                        s.Watts = dr > 0 ? -dr / 1000.0 : cr / 1000.0;
                    }
            }
            catch { }
            return s;
        }

        // ---------------------------------------------------------- GCC
        public static List<string> GccProcesses()
        {
            var r = new List<string>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, ExecutablePath FROM Win32_Process"))
                    foreach (ManagementObject o in s.Get())
                    {
                        string path = (o["ExecutablePath"] ?? "").ToString();
                        string name = (o["Name"] ?? "").ToString();
                        if (path.IndexOf(@"\GIGABYTE\Control Center\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (name.Equals("GprocSrvc.exe", StringComparison.OrdinalIgnoreCase)) continue;   // servicio de teclas Fn, lo dejamos
                        r.Add(name);
                    }
            }
            catch { }
            return r;
        }

        public static string DisableGcc()
        {
            var sb = new StringBuilder();
            string o;
            int rc = Run(Sys("schtasks.exe"), "/Change /TN \"GCC\" /DISABLE", 10000, out o);
            sb.AppendLine(rc == 0 ? "Inicio automático de GCC desactivado." : "No se pudo desactivar la tarea «GCC»: " + o.Trim());
            foreach (var p in Process.GetProcesses())
            {
                string path = null;
                try { path = p.MainModule.FileName; } catch { }
                if (path == null || path.IndexOf(@"\GIGABYTE\Control Center\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (p.ProcessName.Equals("GprocSrvc", StringComparison.OrdinalIgnoreCase)) continue;
                try { p.Kill(); sb.AppendLine("Cerrado " + p.ProcessName + "."); } catch { }
            }
            Log.W(sb.ToString().Trim());
            return sb.ToString().Trim();
        }

        // ---------------------------------------------------------- diagnóstico
        static readonly string[] DiagGetters =
        {
            "GetPEG2orSG2", "GetPEGorSG", "GetNvPowerConfig", "GetNvThermalTarget", "GetDynamicBoostStatus",
            "GetAutoFanStatus", "GetFixedFanStatus", "GetFixedFanSpeed", "GetStepFanStatus", "GetFanAdjustStatus",
            "GetFanSpeed", "GetCPUFanDuty", "GetGPUFanDuty", "GetWhisperMode", "GetAIBoostStatus",
            "GetChargePolicy", "GetChargeStop", "GetMaxCharge", "GetBatteryHealth", "getBattCyc",
            "getCpuTemp", "getGpuTemp1", "getGpuTemp2", "getRpm1", "getRpm2",
            "GetKeyBoardBackLight", "getFnKeyLockStatus", "GetWinkeyBlocking", "getAiPowerCtlCapability"
        };

        public static string Diagnostics(Config cfg)
        {
            var sb = new StringBuilder();
            sb.AppendLine("A16 Control · diagnóstico · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Equipo: " + Model + " · SKU " + Sku + " · BIOS " + Bios + (IsA16Gen3 ? " · perfil GA63VH" : " · perfil de CPU NO aplicado"));
            sb.AppendLine("Administrador: " + IsAdmin() + " · WMI Gigabyte: " + Gb.Available());
            sb.AppendLine("Corriente: " + (OnAC() ? "enchufado" : "batería"));
            bool on = GpuPresent();
            sb.AppendLine("dGPU presente: " + on + " · MUX: " + MuxMode() + " (0 híbrido, 1 solo dGPU)");
            string d;
            sb.AppendLine("Pantalla en la NVIDIA: " + (NvidiaDrivesDisplay(out d) ? d : "no"));
            sb.AppendLine("NPCF: " + (NpcfId() ?? "no encontrado"));
            if (on) sb.AppendLine("Procesos en la dGPU: " + string.Join(", ", GpuProcesses().Select(p => p.ToString()).ToArray()));
            sb.AppendLine("Procesos de GCC: " + string.Join(", ", GccProcesses().ToArray()));
            sb.AppendLine("Arranque con Windows: " + Startup.IsEnabled());
            sb.AppendLine();
            sb.AppendLine("Config: AC=" + cfg.ModeAC + " DC=" + cfg.ModeDC + " auto=" + cfg.GpuAuto + " carga=" + cfg.ChargeStop + "% syncWin=" + cfg.SyncWindowsPower);
            sb.AppendLine();
            sb.AppendLine("Valores de la BIOS (GB_WMIACPI_Get):");
            foreach (var g in DiagGetters)
            {
                int? v = Gb.TryGet(g, true);
                sb.AppendLine("  " + g.PadRight(24) + (v.HasValue ? v.Value + "  (0x" + v.Value.ToString("X") + ")" : "—"));
            }
            sb.AppendLine();
            sb.AppendLine("Últimas líneas del registro:");
            sb.AppendLine(Log.Tail(40));
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ modo de energía de Windows
    static class WinPower
    {
        [DllImport("powrprof.dll")]
        static extern uint PowerSetActiveOverlayScheme(ref Guid scheme);

        static readonly Guid Efficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        static readonly Guid Balanced = Guid.Empty;
        static readonly Guid Performance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        public static void Set(Perf m)
        {
            Guid g = m == Perf.Silencioso ? Efficiency : m == Perf.Equilibrado ? Balanced : Performance;
            try
            {
                uint rc = PowerSetActiveOverlayScheme(ref g);
                if (rc != 0) Log.W("PowerSetActiveOverlayScheme -> " + rc);
            }
            catch (Exception e) { Log.W("Modo de energía de Windows: " + e.Message); }
        }
    }

    // ------------------------------------------------------------------ arranque con Windows (tarea programada elevada)
    static class Startup
    {
        const string TaskName = "A16 Control";

        static string Schtasks { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe"); } }

        public static bool IsEnabled()
        {
            string o;
            return Hw.Run(Schtasks, "/Query /TN \"" + TaskName + "\"", 8000, out o) == 0;
        }

        static string X(string s) { return System.Security.SecurityElement.Escape(s); }

        public static bool Set(bool on, out string error)
        {
            error = null;
            string o;
            if (!on)
            {
                int rc = Hw.Run(Schtasks, "/Delete /TN \"" + TaskName + "\" /F", 8000, out o);
                if (rc != 0) error = o.Trim();
                return rc == 0;
            }
            string user = WindowsIdentity.GetCurrent().Name;
            string exe = Application.ExecutablePath;
            // Sin esto, el Programador de tareas no la arrancaría con batería (justo cuando más falta hace).
            string xml =
"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>Arranca A16 Control al iniciar sesión</Description></RegistrationInfo>\r\n" +
"  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + X(user) + "</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>\r\n" +
"  <Principals><Principal id=\"Author\"><UserId>" + X(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
"  <Settings>\r\n" +
"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
"    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
"    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
"    <StartWhenAvailable>false</StartWhenAvailable>\r\n" +
"    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
"    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n" +
"    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
"    <Enabled>true</Enabled>\r\n" +
"    <Hidden>false</Hidden>\r\n" +
"    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
"    <WakeToRun>false</WakeToRun>\r\n" +
"    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
"    <Priority>5</Priority>\r\n" +
"  </Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec><Command>" + X(exe) + "</Command><Arguments>--hidden</Arguments></Exec></Actions>\r\n" +
"</Task>\r\n";
            string tmp = Path.Combine(Path.GetTempPath(), "A16Control_task.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            int r = Hw.Run(Schtasks, "/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F", 10000, out o);
            try { File.Delete(tmp); } catch { }
            Log.W("Tarea de inicio: " + r + " " + o.Trim());
            if (r != 0) error = o.Trim();
            return r == 0;
        }
    }
}
