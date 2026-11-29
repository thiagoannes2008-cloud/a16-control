using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using A16Control.App.ViewModels;
using A16Control.Core;

namespace A16Control.App.Services;

/// <summary>Icono de la bandeja (WinForms NotifyIcon) con menú contextual.</summary>
public sealed class TrayService : IDisposable
{
    readonly NotifyIcon icon = new();
    readonly ContextMenuStrip menu = new();
    readonly MainViewModel vm;
    readonly ToolStripMenuItem miGpu;
    readonly ToolStripMenuItem[] miModes = new ToolStripMenuItem[4];

    public event Action? LeftClick;
    public event Action? OpenRequested;
    public event Action? ExitRequested;

    public TrayService(MainViewModel vm)
    {
        this.vm = vm;
        menu.Items.Add("Abrir A16 Control", null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        miGpu = new ToolStripMenuItem("Apagar gráfica NVIDIA", null, (_, _) => vm.GpuOn = !vm.GpuOn);
        menu.Items.Add(miGpu);
        menu.Items.Add(new ToolStripSeparator());
        for (int i = 0; i < 4; i++)
        {
            var m = (Perf)i;
            miModes[i] = new ToolStripMenuItem(MainViewModel.ModeNames[i], null, (_, _) => vm.Controller.SetMode(vm.OnAC, m));
            menu.Items.Add(miModes[i]);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => ExitRequested?.Invoke());
        menu.Opening += (_, _) => UpdateMenu();

        icon.ContextMenuStrip = menu;
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) LeftClick?.Invoke(); };
        icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke();
        Update();
        icon.Visible = true;

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.GpuOn) or nameof(MainViewModel.ActiveMode) or nameof(MainViewModel.GpuBusy)) Update();
        };
    }

    void UpdateMenu()
    {
        miGpu.Text = vm.GpuOn ? "Apagar gráfica NVIDIA" : "Encender gráfica NVIDIA";
        miGpu.Enabled = vm.GpuSwitchEnabled;
        for (int i = 0; i < 4; i++)
        {
            miModes[i].Checked = vm.ActiveMode == (Perf)i;
            miModes[i].Enabled = vm.WmiOk && (vm.OnAC || i < 2);
        }
    }

    public void Update()
    {
        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        icon.Icon = TrayIcons.Get(vm.GpuOn, vm.ActiveMode, size);
        string t = $"A16 Control · {MainViewModel.ModeNames[(int)vm.ActiveMode]} · gráfica {(vm.GpuBusy ? "cambiando…" : vm.GpuOn ? "encendida" : "apagada")}";
        icon.Text = t.Length > 63 ? t[..63] : t;
    }

    public void Balloon(string title, string text)
    {
        try { icon.ShowBalloonTip(4000, title, text, ToolTipIcon.None); } catch { }
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
    }
}

/// <summary>Ventana oculta que recibe el mensaje "mostrar" de otra instancia y los atajos globales.</summary>
public sealed class MessageWindow : IDisposable
{
    readonly HwndSource source;
    readonly Dictionary<int, Action> hotkeys = new();
    public event Action? ShowRequested;

    public MessageWindow()
    {
        source = new HwndSource(new HwndSourceParameters("A16ControlMessages") { Width = 0, Height = 0, WindowStyle = 0 });
        source.AddHook(Hook);
        Native.ChangeWindowMessageFilterEx(source.Handle, Native.ShowMessage, 1, IntPtr.Zero);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == Native.ShowMessage) { ShowRequested?.Invoke(); handled = true; }
        else if (msg == Native.WM_HOTKEY && hotkeys.TryGetValue(w.ToInt32(), out var a)) { a(); handled = true; }
        return IntPtr.Zero;
    }

    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;

    /// <summary>Registra Ctrl+Alt+tecla. Devuelve false si otra app ya lo usa.</summary>
    public bool RegisterCtrlAlt(int id, Keys key, Action action)
    {
        if (!Native.RegisterHotKey(source.Handle, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)key)) return false;
        hotkeys[id] = action;
        return true;
    }

    public void Dispose()
    {
        foreach (int id in hotkeys.Keys) Native.UnregisterHotKey(source.Handle, id);
        source.Dispose();
    }
}
