using System.Management;

namespace A16Control.Core;

/// <summary>Interfaz WMI de la BIOS de Gigabyte (root\WMI: GB_WMIACPI_Get / GB_WMIACPI_Set).</summary>
public interface IGbWmi
{
    bool Available();
    int? Get(string method, bool quiet = true);
    bool Set(string method, long value);
}

public sealed class GbWmi : IGbWmi
{
    readonly object gate = new();
    ManagementObject? getObj, setObj;

    /// <summary>Si es true, registra lo que enviaría pero no toca la BIOS.</summary>
    public bool DryRun { get; init; }

    static ManagementObject Instance(string cls)
    {
        var opt = new ConnectionOptions { EnablePrivileges = true, Impersonation = ImpersonationLevel.Impersonate };
        var scope = new ManagementScope(@"root\WMI", opt);
        using var mc = new ManagementClass(scope, new ManagementPath(cls), null);
        foreach (ManagementObject o in mc.GetInstances()) return o;
        throw new InvalidOperationException("No existe " + cls);
    }

    public bool Available()
    {
        lock (gate)
        {
            try { getObj ??= Instance("GB_WMIACPI_Get"); return true; }
            catch (Exception e) { Log.W("WMI de Gigabyte no disponible: " + e.Message); return false; }
        }
    }

    public int? Get(string method, bool quiet = true)
    {
        lock (gate)
        {
            try
            {
                getObj ??= Instance("GB_WMIACPI_Get");
                var r = getObj.InvokeMethod(method, null, null);
                return Convert.ToInt32(r["Data"]);
            }
            catch (Exception e)
            {
                getObj = null;
                if (!quiet) Log.W($"GET {method} falló: {e.Message}");
                return null;
            }
        }
    }

    public bool Set(string method, long value)
    {
        if (DryRun) { Log.W($"[simulación] SET {method} = {value}"); return true; }
        lock (gate)
        {
            try
            {
                setObj ??= Instance("GB_WMIACPI_Set");
                var p = setObj.GetMethodParameters(method);
                p["Data"] = p.Properties["Data"].Type switch
                {
                    CimType.UInt8 => (object)(byte)value,
                    CimType.UInt16 => (ushort)value,
                    CimType.UInt32 => (uint)value,
                    CimType.SInt32 => (int)value,
                    _ => value,
                };
                setObj.InvokeMethod(method, p, null);
                Log.W($"SET {method} = {value}");
                return true;
            }
            catch (Exception e)
            {
                setObj = null;
                Log.W($"SET {method} = {value} falló: {e.Message}");
                return false;
            }
        }
    }
}
