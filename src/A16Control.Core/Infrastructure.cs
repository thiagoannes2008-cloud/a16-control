using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace A16Control.Core;

/// <summary>Registro rotativo en %APPDATA%\A16Control\registro.txt.</summary>
public static class Log
{
    static readonly object Gate = new();
    static string file = "";

    public static string Dir { get; private set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "A16Control");

    public static void Init(string? dir = null)
    {
        if (dir != null) Dir = dir;
        Directory.CreateDirectory(Dir);
        file = Path.Combine(Dir, "registro.txt");
        try
        {
            var fi = new FileInfo(file);
            if (fi.Exists && fi.Length > 1024 * 1024)
            {
                File.Copy(file, file + ".old", overwrite: true);
                File.Delete(file);
            }
        }
        catch { }
    }

    public static void W(string s)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {s}";
        lock (Gate)
        {
            try { if (file.Length > 0) File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8); }
            catch { }
        }
    }

    public static string Tail(int lines)
    {
        try
        {
            var all = File.ReadAllLines(file);
            return string.Join(Environment.NewLine, all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch { return ""; }
    }
}

/// <summary>Cola de un único hilo para todo el acceso al hardware (WMI de la BIOS, HID del teclado, pnputil).</summary>
public sealed class HwQueue : IDisposable
{
    readonly BlockingCollection<Action> queue = new();
    readonly Thread thread;

    public HwQueue()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "hardware" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    void Loop()
    {
        foreach (var a in queue.GetConsumingEnumerable())
        {
            try { a(); }
            catch (Exception e) { Log.W("Error en la cola de hardware: " + e); }
        }
    }

    public int Pending => queue.Count;

    public void Post(Action a)
    {
        if (!queue.IsAddingCompleted) queue.Add(a);
    }

    public Task Run(Action a)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { a(); tcs.SetResult(); }
            catch (Exception e) { tcs.SetException(e); }
        });
        return tcs.Task;
    }

    public Task<T> Run<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { tcs.SetResult(f()); }
            catch (Exception e) { tcs.SetException(e); }
        });
        return tcs.Task;
    }

    public void Dispose() => queue.CompleteAdding();
}

public static class Power
{
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    /// <summary>true si está enchufado (o si no se puede saber).</summary>
    public static bool OnAC() => !GetSystemPowerStatus(out var s) || s.ACLineStatus != 0;

    public static int BatteryPercent() => GetSystemPowerStatus(out var s) && s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : -1;

    /// <summary>Segundos de batería restantes según Windows, o -1.</summary>
    public static int BatterySecondsLeft() => GetSystemPowerStatus(out var s) ? s.BatteryLifeTime : -1;
}

public static class Proc
{
    public static string System32(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    public static int Run(string exe, string args, int timeoutMs, out string output)
    {
        output = "";
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi)!;
            var so = p.StandardOutput.ReadToEndAsync();
            var se = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                output = "timeout";
                return -1;
            }
            output = so.Result + se.Result;
            return p.ExitCode;
        }
        catch (Exception e)
        {
            output = e.Message;
            return -1;
        }
    }
}
