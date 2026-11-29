using System.Management;

namespace A16Control.Core;

/// <summary>Interfaz WMI de la BIOS de Gigabyte (root\WMI: GB_WMIACPI_Get / GB_WMIACPI_Set).</summary>
public interface IGbWmi
{
    bool Available();
    int? Get(string method, bool quiet = true);
    bool Set(string method, long value);
    /// <summary>Llamada a un Set con varios parámetros (p. ej. SetFanIndexValue).</summary>
    bool Invoke(string method, IReadOnlyDictionary<string, long> args);
    /// <summary>Llamada a un Get con un parámetro de entrada; devuelve los de salida (p. ej. GetFanIndexValue).</summary>
    IReadOnlyDictionary<string, int>? Query(string method, string argName, long argValue);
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

    static object ToCim(CimType t, long value) => t switch
    {
        CimType.UInt8 => (byte)value,
        CimType.UInt16 => (ushort)value,
        CimType.UInt32 => (uint)value,
        CimType.SInt32 => (int)value,
        _ => value,
    };

    public bool Invoke(string method, IReadOnlyDictionary<string, long> args)
    {
        string desc = string.Join(", ", args.Select(a => $"{a.Key}={a.Value}"));
        if (DryRun) { Log.W($"[simulación] SET {method}({desc})"); return true; }
        lock (gate)
        {
            try
            {
                setObj ??= Instance("GB_WMIACPI_Set");
                var p = setObj.GetMethodParameters(method);
                foreach (var a in args) p[a.Key] = ToCim(p.Properties[a.Key].Type, a.Value);
                setObj.InvokeMethod(method, p, null);
                Log.W($"SET {method}({desc})");
                return true;
            }
            catch (Exception e)
            {
                setObj = null;
                Log.W($"SET {method}({desc}) falló: {e.Message}");
                return false;
            }
        }
    }

    public IReadOnlyDictionary<string, int>? Query(string method, string argName, long argValue)
    {
        lock (gate)
        {
            try
            {
                getObj ??= Instance("GB_WMIACPI_Get");
                var p = getObj.GetMethodParameters(method);
                p[argName] = ToCim(p.Properties[argName].Type, argValue);
                var r = getObj.InvokeMethod(method, p, null);
                var d = new Dictionary<string, int>();
                foreach (PropertyData prop in r.Properties)
                    if (prop.Value != null && prop.Name != "ReturnValue") d[prop.Name] = Convert.ToInt32(prop.Value);
                return d;
            }
            catch { getObj = null; return null; }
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
                p["Data"] = ToCim(p.Properties["Data"].Type, value);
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
