// A16 Control - interfaz (panel de bandeja + controles dibujados a mano).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace A16Control
{
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(17, 19, 23);
        public static readonly Color Card = Color.FromArgb(28, 31, 38);
        public static readonly Color Field = Color.FromArgb(38, 42, 51);
        public static readonly Color FieldHover = Color.FromArgb(50, 55, 66);
        public static readonly Color Line = Color.FromArgb(48, 53, 63);
        public static readonly Color Text = Color.FromArgb(236, 239, 244);
        public static readonly Color Sub = Color.FromArgb(146, 154, 168);
        public static readonly Color Dim = Color.FromArgb(92, 99, 112);
        public static readonly Color Accent = Color.FromArgb(86, 140, 255);
        public static readonly Color Nv = Color.FromArgb(118, 185, 0);
        public static readonly Color Warn = Color.FromArgb(240, 168, 64);
        public static readonly Color Off = Color.FromArgb(112, 122, 140);

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // Botón píldora (selector de modo / porcentaje)
    class Pill : Control
    {
        bool selected, hover;
        public Color AccentColor = Theme.Accent;
        public float Radius = 8;

        public Pill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            BackColor = Theme.Card;
        }

        public bool Selected { get { return selected; } set { if (selected != value) { selected = value; Invalidate(); } } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = selected ? AccentColor : (hover && Enabled ? Theme.FieldHover : Theme.Field);
            if (!Enabled && !selected) fill = Color.FromArgb(32, 35, 43);
            using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Radius))
            using (var b = new SolidBrush(fill))
                g.FillPath(b, path);
            Color tc = selected ? Color.White : (Enabled ? Theme.Text : Theme.Dim);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, tc, fill,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    // Interruptor on/off
    class Switch : Control
    {
        bool on, hover;
        public Color OnColor = Theme.Nv;
        public event EventHandler Toggled;

        public Switch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            BackColor = Theme.Card;
        }

        public bool Checked { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (!Enabled) return;
            on = !on;
            Invalidate();
            if (Toggled != null) Toggled(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color track = on ? OnColor : (hover && Enabled ? Theme.FieldHover : Theme.Field);
            if (!Enabled) track = on ? Color.FromArgb(90, OnColor) : Color.FromArgb(34, 37, 45);
            using (var path = Theme.Round(r, r.Height / 2))
            using (var b = new SolidBrush(track))
                g.FillPath(b, path);
            float pad = Height * 0.16f, d = Height - pad * 2 - 1;
            float x = on ? Width - pad - d - 1 : pad;
            using (var b = new SolidBrush(Enabled ? Color.White : Color.FromArgb(170, 175, 185)))
                g.FillEllipse(b, x, pad, d, d);
        }
    }

    // Tarjeta con fondo redondeado
    class Card : Panel
    {
        public float Radius = 12;
        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Radius))
            using (var b = new SolidBrush(Theme.Card))
                g.FillPath(b, path);
        }
    }

    // Cola de trabajo: todo el acceso al hardware ocurre en un único hilo.
    class Worker
    {
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>();
        public Worker()
        {
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.Name = "hardware";
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }
        void Loop()
        {
            foreach (var a in q.GetConsumingEnumerable())
            {
                try { a(); }
                catch (Exception e) { Log.W("Error: " + e); }
            }
        }
        public void Post(Action a) { q.Add(a); }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilterEx(IntPtr h, int msg, int action, IntPtr p);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        public static readonly int ShowMsg = RegisterWindowMessage("A16Control.Show");
    }

    // ------------------------------------------------------------------ ventana principal
    class MainForm : Form
    {
        readonly Config cfg;
        readonly Worker hw = new Worker();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        float k = 1f;

        // estado (lo escribe el hilo de hardware, lo lee la UI)
        volatile bool gpuOn, gpuBusy, ac, wmiOk = true;
        volatile int mux = -1;
        volatile bool sensorPending, pendingAutoOff, autoOffNotified;
        string gpuMsg = "";
        List<string> gcc = new List<string>();
        bool allowVisible, modalOpen, initDone;
        DateTime hiddenAt = DateTime.MinValue;
        Icon currentIcon;

        Label lblPower, lblCpu, lblGpuT, lblFans, lblGpuState, lblGpuMsg, lblRowAC, lblRowDC, lblGcc, lblStartup;
        Switch swGpu, swAuto, swStartup;
        readonly Pill[] pAC = new Pill[4], pDC = new Pill[2], pCharge = new Pill[5];
        static readonly int[] ChargeSteps = { 60, 70, 80, 90, 100 };
        Card cardGcc;
        readonly System.Windows.Forms.Timer tFast = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer tSlow = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer tPower = new System.Windows.Forms.Timer();
        ToolStripMenuItem miGpu;
        readonly ToolStripMenuItem[] miModes = new ToolStripMenuItem[4];

        // Solo para revisar el diseño: dibuja el panel con datos de ejemplo en un PNG, sin tocar el hardware.
        public static void RenderDemo(string path, bool onBattery, bool gccWarn)
        {
            using (var f = new MainForm(true, true))
            {
                f.wmiOk = true; f.ac = !onBattery; f.gpuOn = !onBattery; f.mux = 0;
                f.gpuMsg = onBattery ? "" : "";
                if (gccWarn) f.gcc = new List<string> { "GCC.exe" };
                f.UpdateUi();
                f.ShowSensors(new Sensors { CpuT = onBattery ? 48 : 61, GpuT = onBattery ? (int?)null : 52, Fan1 = onBattery ? 0 : 2900, Fan2 = onBattery ? 0 : 2750, Ac = !onBattery, BattPct = onBattery ? 78 : 93, Watts = onBattery ? -11.4 : 10.7 });
                f.allowVisible = true;
                f.Location = new Point(-5000, -5000);
                f.Show();
                Application.DoEvents();
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                f.tray.Visible = false;
            }
        }

        readonly bool demo;

        public MainForm(bool startHidden) : this(startHidden, false) { }

        MainForm(bool startHidden, bool demo)
        {
            this.demo = demo;
            cfg = demo ? new Config() : Config.Load();
            allowVisible = false;   // el panel solo aparece con ShowPanel()

            Text = "A16 Control";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) HidePanel(); };

            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            BuildUi();
            BuildTray();

            ac = Hw.OnAC();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            tPower.Interval = 1500;
            tPower.Tick += (s, e) => { tPower.Stop(); PowerSourceMaybeChanged(); };
            tFast.Interval = 2000;
            tFast.Tick += (s, e) => RequestSensors();
            tSlow.Interval = 20000;
            tSlow.Tick += (s, e) => SlowTick();
            tSlow.Start();

            var unused = Handle;   // crear la ventana ya: el hilo de hardware la usará para devolver resultados
            if (!demo) hw.Post(Initialize);

            if (!startHidden && !demo)
            {
                var t = new System.Windows.Forms.Timer();
                t.Interval = 250;
                t.Tick += (s, e) => { t.Stop(); t.Dispose(); ShowPanel(); };
                t.Start();
            }
        }

        int S(float v) { return (int)Math.Round(v * k); }

        Label Lbl(Control parent, string text, float size, Color color, bool bold, int x, int y, int w, int h, ContentAlignment align = ContentAlignment.MiddleLeft)
        {
            var l = new Label();
            l.Text = text;
            l.Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size);
            l.ForeColor = color;
            l.BackColor = parent is Card ? Theme.Card : Theme.Bg;
            l.AutoSize = false;
            l.SetBounds(x, y, w, h);
            l.TextAlign = align;
            l.UseMnemonic = false;
            parent.Controls.Add(l);
            return l;
        }

        Label Link(Control parent, string text, int x, int y, int w, int h, EventHandler click, ContentAlignment align = ContentAlignment.MiddleLeft)
        {
            var l = Lbl(parent, text, 9f, Theme.Accent, false, x, y, w, h, align);
            l.Cursor = Cursors.Hand;
            l.Click += click;
            l.MouseEnter += (s, e) => l.ForeColor = Color.FromArgb(140, 180, 255);
            l.MouseLeave += (s, e) => l.ForeColor = Theme.Accent;
            return l;
        }

        static readonly string[] ModeNames = { "Silencioso", "Equilibrado", "Gaming", "Turbo" };

        void BuildUi()
        {
            int W = S(380), pad = S(14), inner = W - pad * 2, y = S(14);

            // cabecera
            Lbl(this, "A16 Control", 14f, Theme.Text, true, pad, y - S(2), S(170), S(30));
            lblPower = Lbl(this, "", 9f, Theme.Sub, false, W - pad - S(190), y, S(190), S(26), ContentAlignment.MiddleRight);
            y += S(38);

            // sensores
            int tw = (inner - S(16)) / 3;
            lblCpu = Tile(pad, y, tw, "CPU");
            lblGpuT = Tile(pad + tw + S(8), y, tw, "GPU");
            lblFans = Tile(pad + (tw + S(8)) * 2, y, inner - (tw + S(8)) * 2, "Ventiladores");
            y += S(58) + S(10);

            // gráfica
            var cg = AddCard(pad, y, inner, S(122));
            Lbl(cg, "Gráfica NVIDIA", 10.5f, Theme.Text, true, S(14), S(12), S(220), S(22));
            lblGpuState = Lbl(cg, "Comprobando…", 9f, Theme.Sub, false, S(14), S(34), S(250), S(20));
            swGpu = new Switch();
            swGpu.SetBounds(inner - S(14) - S(50), S(18), S(50), S(28));
            swGpu.Toggled += (s, e) => GpuToggleClicked(swGpu.Checked);
            cg.Controls.Add(swGpu);
            var line = new Panel(); line.BackColor = Theme.Line; line.SetBounds(S(14), S(62), inner - S(28), Math.Max(1, S(1))); cg.Controls.Add(line);
            swAuto = new Switch();
            swAuto.OnColor = Theme.Accent;
            swAuto.SetBounds(S(14), S(74), S(36), S(20));
            swAuto.Checked = cfg.GpuAuto;
            swAuto.Toggled += (s, e) => AutoToggled();
            cg.Controls.Add(swAuto);
            var la = Lbl(cg, "Apagar con batería, encender al enchufar", 9f, Theme.Text, false, S(58), S(72), inner - S(70), S(24));
            la.Cursor = Cursors.Hand;
            la.Click += (s, e) => { swAuto.Checked = !swAuto.Checked; AutoToggled(); };
            lblGpuMsg = Lbl(cg, "", 8.5f, Theme.Warn, false, S(14), S(98), inner - S(28), S(20));
            y += S(122) + S(10);

            // rendimiento
            var cp = AddCard(pad, y, inner, S(162));
            Lbl(cp, "Modo de rendimiento", 10.5f, Theme.Text, true, S(14), S(12), S(260), S(22));
            lblRowAC = Lbl(cp, "Enchufado", 8.5f, Theme.Sub, false, S(14), S(38), S(260), S(18));
            int pw = (inner - S(28) - S(6) * 3) / 4;
            for (int i = 0; i < 4; i++)
            {
                var p = new Pill();
                p.Text = ModeNames[i];
                p.Font = new Font("Segoe UI", 9f);
                p.Radius = S(8);
                p.SetBounds(S(14) + i * (pw + S(6)), S(58), pw, S(32));
                int m = i;
                p.Click += (s, e) => ModeClicked(true, (Perf)m);
                cp.Controls.Add(p);
                pAC[i] = p;
            }
            lblRowDC = Lbl(cp, "Con batería", 8.5f, Theme.Sub, false, S(14), S(98), S(260), S(18));
            for (int i = 0; i < 2; i++)
            {
                var p = new Pill();
                p.Text = ModeNames[i];
                p.Font = new Font("Segoe UI", 9f);
                p.Radius = S(8);
                p.SetBounds(S(14) + i * (pw + S(6)), S(118), pw, S(32));
                int m = i;
                p.Click += (s, e) => ModeClicked(false, (Perf)m);
                cp.Controls.Add(p);
                pDC[i] = p;
            }
            Lbl(cp, "Gaming y Turbo solo\nfuncionan enchufado", 8f, Theme.Dim, false, S(14) + 2 * (pw + S(6)), S(116), pw * 2 + S(6), S(36));
            y += S(162) + S(10);

            // batería
            var cb = AddCard(pad, y, inner, S(96));
            Lbl(cb, "Cargar la batería hasta", 10.5f, Theme.Text, true, S(14), S(12), S(260), S(22));
            Lbl(cb, "80 % alarga la vida si lo tienes casi siempre enchufado", 8.5f, Theme.Sub, false, S(14), S(34), inner - S(28), S(18));
            int cw = (inner - S(28) - S(6) * 4) / 5;
            for (int i = 0; i < 5; i++)
            {
                var p = new Pill();
                p.Text = ChargeSteps[i] == 100 ? "100 %" : ChargeSteps[i] + " %";
                p.Font = new Font("Segoe UI", 9f);
                p.Radius = S(8);
                p.AccentColor = Theme.Nv;
                p.SetBounds(S(14) + i * (cw + S(6)), S(56), cw, S(28));
                int v = ChargeSteps[i];
                p.Click += (s, e) => ChargeClicked(v);
                cb.Controls.Add(p);
                pCharge[i] = p;
            }
            y += S(96) + S(10);

            // aviso de GCC (oculto si no está en marcha)
            gccTop = y;
            cardGcc = AddCard(pad, y, inner, S(58));
            lblGcc = Lbl(cardGcc, "GIGABYTE Control Center sigue abierto y puede deshacer estos ajustes.", 8.5f, Theme.Warn, false, S(14), S(6), inner - S(28), S(30));
            Link(cardGcc, "Cerrarlo y quitarlo del inicio", S(14), S(34), S(220), S(18), (s, e) => DisableGccClicked());
            cardGcc.Visible = false;

            // pie (su altura final la decide LayoutFooter)
            swStartup = new Switch();
            swStartup.OnColor = Theme.Accent;
            swStartup.BackColor = Theme.Bg;
            swStartup.SetBounds(pad, 0, S(36), S(20));
            swStartup.Tag = S(4);
            swStartup.Toggled += (s, e) => StartupToggled();
            Controls.Add(swStartup);
            footer.Add(swStartup);
            lblStartup = Lbl(this, "Arrancar con Windows", 9f, Theme.Text, false, pad + S(44), 0, S(150), S(28));
            lblStartup.Cursor = Cursors.Hand;
            lblStartup.Click += (s, e) => { swStartup.Checked = !swStartup.Checked; StartupToggled(); };
            footer.Add(lblStartup);
            footer.Add(Link(this, "Diagnóstico", W - pad - S(150), 0, S(90), S(28), (s, e) => ShowDiagnostics(), ContentAlignment.MiddleRight));
            footer.Add(Link(this, "Salir", W - pad - S(50), 0, S(50), S(28), (s, e) => ExitApp(), ContentAlignment.MiddleRight));
            ClientSize = new Size(W, y + S(60));
            LayoutFooter();
        }

        int gccTop;
        bool gccShown;
        readonly List<Control> footer = new List<Control>();

        Card AddCard(int x, int y, int w, int h)
        {
            var c = new Card();
            c.Radius = S(12);
            c.SetBounds(x, y, w, h);
            Controls.Add(c);
            return c;
        }

        Label Tile(int x, int y, int w, string caption)
        {
            var c = AddCard(x, y, w, S(58));
            Lbl(c, caption, 8.5f, Theme.Sub, false, S(12), S(7), w - S(16), S(18));
            return Lbl(c, "—", 12f, Theme.Text, true, S(12), S(25), w - S(16), S(26));
        }

        // Recoloca el pie según se vea o no el aviso de GCC
        void LayoutFooter()
        {
            cardGcc.Visible = gccShown;
            int fy = gccShown ? gccTop + cardGcc.Height + S(10) : gccTop;
            foreach (var c in footer) c.Top = fy + (c.Tag is int ? (int)c.Tag : 0);
            ClientSize = new Size(ClientSize.Width, fy + S(28) + S(12));
        }

        // ------------------------------------------------------------------ bandeja
        void BuildTray()
        {
            menu.Items.Add("Abrir A16 Control", null, (s, e) => ShowPanel());
            menu.Items.Add(new ToolStripSeparator());
            miGpu = new ToolStripMenuItem("Apagar gráfica NVIDIA", null, (s, e) => GpuToggleClicked(!gpuOn));
            menu.Items.Add(miGpu);
            menu.Items.Add(new ToolStripSeparator());
            for (int i = 0; i < 4; i++)
            {
                int m = i;
                miModes[i] = new ToolStripMenuItem(ModeNames[i], null, (s, e) => ModeClicked(ac, (Perf)m));
                menu.Items.Add(miModes[i]);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Salir", null, (s, e) => ExitApp());
            menu.Opening += (s, e) => UpdateUi();

            tray.ContextMenuStrip = menu;
            tray.Text = "A16 Control";
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TogglePanel(); };
            tray.BalloonTipClicked += (s, e) => ShowPanel();
            UpdateTrayIcon();
            tray.Visible = true;
        }

        Icon MakeIcon(bool on, Perf m)
        {
            int sz = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var bmp = new Bitmap(sz, sz))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, sz - 1.5f, sz - 1.5f), sz * 0.26f))
                    using (var b = new SolidBrush(on ? Theme.Nv : Theme.Off))
                        g.FillPath(b, path);
                    string letter = "SEGT".Substring((int)m, 1);
                    using (var f = new Font("Segoe UI Semibold", sz * 0.58f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(letter, f, Brushes.White, new RectangleF(0, sz * 0.03f, sz, sz), sf);
                }
                IntPtr h = bmp.GetHicon();
                var ic = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return ic;
            }
        }

        Perf CurrentMode { get { return Hw.Effective(ac ? cfg.ModeAC : cfg.ModeDC, ac); } }

        void UpdateTrayIcon()
        {
            var old = currentIcon;
            currentIcon = MakeIcon(gpuOn, CurrentMode);
            tray.Icon = currentIcon;
            if (old != null) old.Dispose();
            string t = "A16 Control · " + ModeNames[(int)CurrentMode] + " · gráfica " + (gpuBusy ? "cambiando…" : gpuOn ? "encendida" : "apagada");
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        void Notify(string title, string text)
        {
            if (!cfg.Notify) return;
            try { tray.ShowBalloonTip(4000, title, text, ToolTipIcon.None); } catch { }
        }

        // ------------------------------------------------------------------ panel
        protected override void SetVisibleCore(bool value)
        {
            if (!allowVisible) { value = false; if (!IsHandleCreated) CreateHandle(); }
            base.SetVisibleCore(value);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;      // CS_DROPSHADOW
                cp.ExStyle |= 0x80;            // WS_EX_TOOLWINDOW (fuera de Alt+Tab)
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }   // esquinas redondeadas de Windows 11
            try { int dark = 1; Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
            try { Native.ChangeWindowMessageFilterEx(Handle, Native.ShowMsg, 1, IntPtr.Zero); } catch { }   // permitir "mostrar" desde una instancia sin elevar
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.ShowMsg) { ShowPanel(); return; }
            base.WndProc(ref m);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!modalOpen) HidePanel();
        }

        void TogglePanel()
        {
            if (Visible) { HidePanel(); return; }
            if ((DateTime.Now - hiddenAt).TotalMilliseconds < 350) return;   // el clic en el icono ya lo ha cerrado
            ShowPanel();
        }

        void ShowPanel()
        {
            allowVisible = true;
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Right - Width - S(12), wa.Bottom - Height - S(12));
            UpdateUi();
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            RequestSensors();
            tFast.Start();
            hw.Post(RefreshStartupState);
        }

        void HidePanel()
        {
            if (!Visible) return;
            Hide();
            hiddenAt = DateTime.Now;
            tFast.Stop();
        }

        void ExitApp()
        {
            tray.Visible = false;
            tray.Dispose();
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            Application.Exit();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(); return; }
            tray.Visible = false;
            base.OnFormClosing(e);
        }

        void Ui(Action a)
        {
            if (IsDisposed) return;
            try { if (InvokeRequired) BeginInvoke(a); else a(); } catch { }
        }

        // ------------------------------------------------------------------ lógica (hilo de hardware)
        void Initialize()
        {
            Hw.ReadModel();
            wmiOk = Gb.Available();
            if (!wmiOk)
            {
                gpuMsg = "No encuentro la interfaz WMI de Gigabyte. ¿Se ha abierto como administrador?";
                gpuOn = Hw.GpuPresent();
                Ui(UpdateUi);
                return;
            }
            gpuOn = Hw.GpuPresent();
            mux = Hw.MuxMode();
            gcc = Hw.GccProcesses();

            if (!cfg.ChargeKnown)
            {
                cfg.ChargeStop = Hw.ReadChargeStop();
                cfg.ChargeKnown = true;
                cfg.Save();
            }
            else Hw.ApplyCharge(cfg.ChargeStop);

            ApplyForPowerSource(true);
            initDone = true;
            Ui(UpdateUi);
            RefreshStartupState();
        }

        void RefreshStartupState()
        {
            bool on = Startup.IsEnabled();
            Ui(() => swStartup.Checked = on);
        }

        // Se llama al arrancar, al enchufar/desenchufar y al volver de suspensión.
        void ApplyForPowerSource(bool initial)
        {
            ac = Hw.OnAC();
            gpuOn = Hw.GpuPresent();
            mux = Hw.MuxMode();
            pendingAutoOff = false;
            autoOffNotified = false;
            string gpuNote = null;

            if (cfg.GpuAuto && mux != 1)
            {
                if (ac && !gpuOn) gpuNote = DoGpuOn(false);
                else if (!ac && gpuOn) gpuNote = DoGpuOff(false);
            }
            Hw.ApplyPerf(ac ? cfg.ModeAC : cfg.ModeDC, ac, gpuOn, cfg.SyncWindowsPower);
            Ui(UpdateUi);

            if (!initial)
            {
                string mode = ModeNames[(int)CurrentMode];
                string text = ac
                    ? "Modo " + mode + " · gráfica " + (gpuOn ? "encendida" : "apagada")
                    : "Modo " + mode + " · gráfica " + (gpuOn ? "encendida" : "apagada para ahorrar batería");
                if (gpuNote != null) text += "\n" + gpuNote;
                Ui(() => Notify(ac ? "Enchufado" : "Con batería", text));
            }
        }

        // Devuelve un texto si algo no ha ido bien (para la notificación).
        string DoGpuOff(bool interactive)
        {
            gpuBusy = true;
            gpuMsg = "Apagando la gráfica…";
            Ui(UpdateUi);
            string msg;
            List<GpuProc> procs;
            Func<List<GpuProc>, bool> ask = null;
            if (interactive) ask = AskKill;
            GpuRes r = Hw.GpuOff(ask, out msg, out procs);
            gpuOn = Hw.GpuPresent();
            gpuBusy = false;
            string note = null;
            switch (r)
            {
                case GpuRes.Ok:
                    gpuMsg = "";
                    pendingAutoOff = false;
                    break;
                case GpuRes.Busy:
                    pendingAutoOff = true;
                    gpuMsg = msg + ". La apago en cuanto la suelten.";
                    if (!autoOffNotified) { autoOffNotified = true; note = "No apago la gráfica todavía. " + msg + "."; }
                    break;
                case GpuRes.Cancelled:
                    gpuMsg = "";
                    break;
                default:
                    gpuMsg = msg;
                    note = msg;
                    if (interactive) { string m2 = msg; Ui(() => Alert(m2)); }
                    break;
            }
            Ui(UpdateUi);
            return note;
        }

        string DoGpuOn(bool interactive)
        {
            gpuBusy = true;
            gpuMsg = "Encendiendo la gráfica…";
            pendingAutoOff = false;
            Ui(UpdateUi);
            string msg;
            GpuRes r = Hw.GpuOn(out msg);
            gpuOn = Hw.GpuPresent();
            gpuBusy = false;
            gpuMsg = r == GpuRes.Ok ? "" : msg;
            if (r != GpuRes.Ok && interactive) { string m2 = msg; Ui(() => Alert(m2)); }
            Ui(UpdateUi);
            return r == GpuRes.Ok ? null : msg;
        }

        bool AskKill(List<GpuProc> procs)
        {
            bool result = false;
            Invoke((Action)(() =>
            {
                string list = string.Join("\n", procs.Select(p => "  • " + p.Name).ToArray());
                result = Box("Estos programas están usando la gráfica NVIDIA:\n\n" + list +
                    "\n\nPara apagarla hay que cerrarlos (perderás lo que no hayas guardado en ellos). ¿Los cierro y apago la gráfica?",
                    "Apagar gráfica NVIDIA", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            }));
            return result;
        }

        // Diálogo que sale delante aunque el panel esté cerrado
        DialogResult Box(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            modalOpen = true;
            DialogResult r;
            if (Visible)
                r = MessageBox.Show(this, text, title, buttons, icon, buttons == MessageBoxButtons.YesNo ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1);
            else
                r = MessageBox.Show(text, title, buttons, icon, buttons == MessageBoxButtons.YesNo ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);
            modalOpen = false;
            if (Visible) Activate();
            return r;
        }

        void Alert(string text)
        {
            Box(text, "A16 Control", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void RequestSensors()
        {
            if (sensorPending || !wmiOk) return;
            sensorPending = true;
            bool on = gpuOn;
            hw.Post(() =>
            {
                Sensors s;
                try { s = Hw.Read(on); }
                finally { sensorPending = false; }
                Ui(() => ShowSensors(s));
            });
        }

        void SlowTick()
        {
            if (!initDone) return;
            hw.Post(() =>
            {
                if (gpuBusy) return;
                bool now = Hw.GpuPresent();
                bool changed = now != gpuOn;
                gpuOn = now;
                mux = Hw.MuxMode();
                gcc = Hw.GccProcesses();
                if (changed) Hw.ApplyPerf(ac ? cfg.ModeAC : cfg.ModeDC, ac, gpuOn, false);   // la CPU usa otros límites con/sin dGPU
                // Reintento del apagado automático si alguien la estaba usando
                if (pendingAutoOff && cfg.GpuAuto && !Hw.OnAC() && gpuOn)
                {
                    DoGpuOff(false);
                    if (!gpuOn) { Hw.ApplyPerf(cfg.ModeDC, false, false, false); Ui(() => Notify("Gráfica apagada", "Ya nadie la usaba: apagada para ahorrar batería.")); }
                }
                Ui(UpdateUi);
            });
        }

        // ------------------------------------------------------------------ eventos de energía
        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
                Ui(() => { tPower.Stop(); tPower.Start(); });
            else if (e.Mode == PowerModes.Resume)
                Ui(() =>
                {
                    // al volver de suspensión la BIOS puede restaurar sus valores: reaplicamos
                    var t = new System.Windows.Forms.Timer();
                    t.Interval = 4000;
                    t.Tick += (s, a) => { t.Stop(); t.Dispose(); hw.Post(() => { Hw.ApplyCharge(cfg.ChargeStop); ApplyForPowerSource(true); }); };
                    t.Start();
                });
        }

        void PowerSourceMaybeChanged()
        {
            bool now = Hw.OnAC();
            if (now == ac && initDone) return;
            Log.W(now ? "Enchufado" : "Desenchufado");
            hw.Post(() => ApplyForPowerSource(false));
        }

        // ------------------------------------------------------------------ acciones de la UI
        void GpuToggleClicked(bool wantOn)
        {
            if (gpuBusy || !wmiOk) { UpdateUi(); return; }
            if (mux == 1) { UpdateUi(); Alert("La gráfica está en modo «solo dGPU» (MUX). Para poder apagarla, pasa a modo híbrido desde Diagnóstico y reinicia."); return; }
            gpuBusy = true;
            UpdateUi();
            hw.Post(() =>
            {
                gpuBusy = false;
                if (wantOn) DoGpuOn(true); else DoGpuOff(true);
                Hw.ApplyPerf(ac ? cfg.ModeAC : cfg.ModeDC, ac, gpuOn, false);
                Ui(UpdateUi);
            });
        }

        void AutoToggled()
        {
            cfg.GpuAuto = swAuto.Checked;
            cfg.Save();
            if (cfg.GpuAuto) hw.Post(() => ApplyForPowerSource(true));
        }

        void ModeClicked(bool forAC, Perf m)
        {
            if (!forAC && (m == Perf.Gaming || m == Perf.Turbo)) return;
            if (forAC) cfg.ModeAC = m; else cfg.ModeDC = m;
            cfg.Save();
            UpdateUi();
            if (forAC == ac && wmiOk) hw.Post(() => { Hw.ApplyPerf(m, ac, gpuOn, cfg.SyncWindowsPower); Ui(UpdateUi); });
        }

        void ChargeClicked(int v)
        {
            cfg.ChargeStop = v;
            cfg.ChargeKnown = true;
            cfg.Save();
            UpdateUi();
            if (wmiOk) hw.Post(() => Hw.ApplyCharge(v));
        }

        void StartupToggled()
        {
            bool want = swStartup.Checked;
            hw.Post(() =>
            {
                string err;
                bool ok = Startup.Set(want, out err);
                bool now = Startup.IsEnabled();
                Ui(() =>
                {
                    swStartup.Checked = now;
                    if (!ok) Alert("No he podido " + (want ? "crear" : "quitar") + " la tarea de inicio:\n" + err);
                });
            });
        }

        void DisableGccClicked()
        {
            var r = Box("Voy a cerrar GIGABYTE Control Center y quitarlo del inicio de Windows (la tarea programada «GCC» queda desactivada, no se borra nada).\n\n" +
                "El servicio GprocSrvc se queda, por si lo usan las teclas Fn. Si algún día quieres volver a GCC, basta con abrirlo.\n\n¿Seguimos?",
                "Desactivar GCC", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            hw.Post(() =>
            {
                string res = Hw.DisableGcc();
                Thread.Sleep(1000);
                gcc = Hw.GccProcesses();
                ApplyForPowerSource(true);   // GCC pudo dejar sus valores: reaplicamos los nuestros
                Hw.ApplyCharge(cfg.ChargeStop);
                Ui(() => { UpdateUi(); Alert(res); });
            });
        }

        void ShowDiagnostics()
        {
            hw.Post(() =>
            {
                string text = Hw.Diagnostics(cfg);
                Ui(() =>
                {
                    modalOpen = true;
                    using (var f = new DiagForm(text, mux, hw))
                        f.ShowDialog(this);
                    modalOpen = false;
                    if (Visible) Activate();
                });
            });
        }

        // ------------------------------------------------------------------ pintar el estado
        void ShowSensors(Sensors s)
        {
            lblCpu.Text = s.CpuT.HasValue ? s.CpuT + " °C" : "—";
            lblGpuT.Text = !gpuOn ? "Apagada" : s.GpuT.HasValue ? s.GpuT + " °C" : "—";
            lblGpuT.ForeColor = gpuOn ? Theme.Text : Theme.Sub;
            if (s.Fan1 == 0 && s.Fan2 == 0)
                lblFans.Text = "Parados";
            else if (s.Fan1.HasValue || s.Fan2.HasValue)
                lblFans.Text = (s.Fan1.HasValue ? s.Fan1.Value.ToString() : "—") + " · " + (s.Fan2.HasValue ? s.Fan2.Value.ToString() : "—");
            else lblFans.Text = "—";
            string bat = s.BattPct >= 0 ? s.BattPct + " %" : "";
            string w = Math.Abs(s.Watts) >= 0.5 ? " · " + (s.Watts > 0 ? "+" : "−") + Math.Abs(s.Watts).ToString("0.0") + " W" : "";
            lblPower.Text = (s.Ac ? "Enchufado · " : "Batería · ") + bat + w;
        }

        void UpdateUi()
        {
            if (IsDisposed) return;
            bool busy = gpuBusy;
            swGpu.Checked = gpuOn;
            swGpu.Enabled = wmiOk && !busy && mux != 1;
            swAuto.Enabled = wmiOk && mux != 1;
            swAuto.Checked = cfg.GpuAuto;

            string state;
            if (!wmiOk) state = gpuOn ? "Encendida" : "Apagada";
            else if (busy) state = "Cambiando…";
            else if (mux == 1) state = "Encendida · modo solo dGPU (MUX)";
            else state = gpuOn ? "Encendida · modo híbrido" : "Apagada · ahorrando batería";
            lblGpuState.Text = state;
            lblGpuState.ForeColor = gpuOn && !busy ? Theme.Nv : Theme.Sub;
            lblGpuMsg.Text = gpuMsg ?? "";

            for (int i = 0; i < 4; i++) { pAC[i].Selected = cfg.ModeAC == (Perf)i; pAC[i].Enabled = wmiOk; }
            for (int i = 0; i < 2; i++) { pDC[i].Selected = cfg.ModeDC == (Perf)i; pDC[i].Enabled = wmiOk; }
            lblRowAC.Text = ac ? "Enchufado  ·  en uso ahora" : "Enchufado";
            lblRowDC.Text = !ac ? "Con batería  ·  en uso ahora" : "Con batería";
            lblRowAC.ForeColor = ac ? Theme.Text : Theme.Sub;
            lblRowDC.ForeColor = !ac ? Theme.Text : Theme.Sub;
            for (int i = 0; i < 5; i++) { pCharge[i].Selected = cfg.ChargeStop == ChargeSteps[i]; pCharge[i].Enabled = wmiOk; }

            bool showGcc = gcc.Count > 0;
            if (gccShown != showGcc) { gccShown = showGcc; LayoutFooter(); if (Visible) ShowPanelPosition(); }

            miGpu.Text = gpuOn ? "Apagar gráfica NVIDIA" : "Encender gráfica NVIDIA";
            miGpu.Enabled = wmiOk && !busy && mux != 1;
            for (int i = 0; i < 4; i++)
            {
                miModes[i].Checked = CurrentMode == (Perf)i;
                miModes[i].Enabled = wmiOk && (ac || i < 2);
            }
            UpdateTrayIcon();
        }

        void ShowPanelPosition()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            Location = new Point(wa.Right - Width - S(12), wa.Bottom - Height - S(12));
        }
    }

    // ------------------------------------------------------------------ ventana de diagnóstico
    class DiagForm : Form
    {
        public DiagForm(string text, int mux, Worker hw)
        {
            Text = "A16 Control · diagnóstico";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterScreen;
            float k; using (var g = CreateGraphics()) k = g.DpiX / 96f;
            Func<float, int> S = v => (int)Math.Round(v * k);
            ClientSize = new Size(S(720), S(560));
            MinimumSize = new Size(S(520), S(360));
            TopMost = true;

            var tb = new TextBox();
            tb.Multiline = true; tb.ReadOnly = true; tb.ScrollBars = ScrollBars.Both; tb.WordWrap = false;
            tb.Font = new Font("Consolas", 9f);
            tb.BackColor = Theme.Card; tb.ForeColor = Theme.Text; tb.BorderStyle = BorderStyle.None;
            tb.Text = text;
            tb.SetBounds(S(12), S(12), ClientSize.Width - S(24), ClientSize.Height - S(64));
            tb.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(tb);

            int bx = S(12), by = ClientSize.Height - S(42);
            Func<string, int, EventHandler, Button> Btn = (t, w, h) =>
            {
                var b = new Button();
                b.Text = t; b.FlatStyle = FlatStyle.Flat; b.BackColor = Theme.Field; b.ForeColor = Theme.Text;
                b.FlatAppearance.BorderColor = Theme.Line;
                b.SetBounds(bx, by, w, S(30));
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                b.Click += h;
                Controls.Add(b);
                bx += w + S(8);
                return b;
            };
            Btn("Copiar", S(90), (s, e) => { try { Clipboard.SetText(tb.Text); } catch { } });
            Btn("Abrir carpeta", S(110), (s, e) => { try { Process.Start("explorer.exe", "\"" + Log.Dir + "\""); } catch { } });
            if (mux == 0 || mux == 1)
            {
                bool toDgpu = mux == 0;
                Btn(toDgpu ? "Pasar a solo dGPU (reinicio)…" : "Volver a modo híbrido (reinicio)…", S(230), (s, e) =>
                {
                    string info = toDgpu
                        ? "En modo «solo dGPU» la pantalla va conectada directamente a la RTX: algo más de FPS y G-Sync en la pantalla del portátil, pero gasta bastante más batería y la gráfica ya no se puede apagar.\n\nHace falta reiniciar para que se aplique. ¿Cambiar?"
                        : "Vuelve al modo híbrido (Optimus): la pantalla va por la gráfica AMD y la RTX se puede apagar para ahorrar batería.\n\nHace falta reiniciar para que se aplique. ¿Cambiar?";
                    if (MessageBox.Show(this, info, "Modo MUX", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    bool done = false;
                    using (var ev = new ManualResetEvent(false))
                    {
                        hw.Post(() => { done = Hw.SetMux(toDgpu); ev.Set(); });
                        ev.WaitOne(10000);
                    }
                    if (!done) { MessageBox.Show(this, "La BIOS no ha aceptado el cambio.", "Modo MUX"); return; }
                    if (MessageBox.Show(this, "Hecho. ¿Reinicio ahora? Guarda antes lo que tengas abierto.", "Modo MUX", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), "/r /t 5");
                });
            }
        }
    }

    // ------------------------------------------------------------------ arranque
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Log.Init();
            bool hidden = args.Contains("--hidden");
            bool noElevate = args.Contains("--noelevate");
            bool diag = args.Contains("--diag");

            int ri = Array.IndexOf(args, "--render");
            if (ri >= 0 && ri + 1 < args.Length)
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm.RenderDemo(args[ri + 1], args.Contains("--battery"), args.Contains("--gcc"));
                return 0;
            }

            if (!Hw.IsAdmin() && !noElevate)
            {
                try
                {
                    var psi = new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args));
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    MessageBox.Show("A16 Control necesita permisos de administrador para hablar con la BIOS del portátil.", "A16 Control", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return 0;
            }

            if (diag)
            {
                Hw.ReadModel();
                string path = Path.Combine(Log.Dir, "diagnostico.txt");
                File.WriteAllText(path, Hw.Diagnostics(Config.Load()), System.Text.Encoding.UTF8);
                Process.Start("notepad.exe", "\"" + path + "\"");
                return 0;
            }

            bool created = false;
            Mutex mutex = null;
            try { mutex = new Mutex(true, "A16Control.Instance", out created); }
            catch (UnauthorizedAccessException) { created = false; }
            if (!created)
            {
                Native.PostMessage((IntPtr)0xFFFF, Native.ShowMsg, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Log.W("Excepción UI: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.W("Excepción: " + e.ExceptionObject);
            Log.W("Inicio" + (hidden ? " (oculto)" : "") + " · admin=" + Hw.IsAdmin());
            Application.Run(new MainForm(hidden));
            GC.KeepAlive(mutex);
            return 0;
        }
    }
}
