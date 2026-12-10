using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AiLimits
{
    // Thin rounded usage bar.
    class Bar : Control
    {
        int _value = -1;
        public int Value { get => _value; set { _value = value; Invalidate(); } }
        public Color Fill = Color.FromArgb(255, 90, 31);

        public Bar() { DoubleBuffered = true; Height = 10; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Rounded(r)) using (var b = new SolidBrush(Color.FromArgb(225, 225, 230))) g.FillPath(b, p);
            if (_value > 0)
            {
                var f = new Rectangle(0, 0, Math.Max(Height, (int)((Width - 1) * _value / 100.0)), Height - 1);
                using (var p = Rounded(f)) using (var b = new SolidBrush(Fill)) g.FillPath(b, p);
            }
        }

        static GraphicsPath Rounded(Rectangle r)
        {
            int d = r.Height;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 90, 180);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            p.CloseFigure();
            return p;
        }
    }

    public class MainForm : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "AILimitsAgent";
        static readonly Color Orange = Color.FromArgb(255, 90, 31);
        static readonly Color Blue = Color.FromArgb(45, 107, 240);
        static readonly Color Muted = Color.FromArgb(110, 110, 120);
        static readonly Color ErrColor = Color.FromArgb(200, 80, 40);

        readonly Agent _agent = new Agent();
        readonly NotifyIcon _tray = new NotifyIcon();
        readonly Timer _timer = new Timer { Interval = 1000 };
        long _nextRun;
        bool _exiting, _balloonShown;

        Button _toggle, _checkNow, _install, _pair;
        Label _watchName, _watchInfo, _watchResult;
        CheckBox _wantApp, _wantFace;
        WatchDevice _watch;
        int _scanTick;
        bool _installing, _scanning;
        Label _status, _claudeErr, _agErr;
        NumericUpDown _interval;
        CheckBox _autostart;
        TextBox _code;
        ListBox _log;
        readonly Bar[] _bars = new Bar[4];
        readonly Label[] _pcts = new Label[4], _resets = new Label[4];
        ToolStripMenuItem _trayToggle;

        public MainForm(bool startHidden)
        {
            Text = "AI Limits Agent";
            Icon = AppIcon();
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(900, 560);

            BuildUi();
            _agent.Log += s => BeginInvokeSafe(() => AddLog(s));
            _agent.Load();
            var retired = _agent.RetireNodeAgent();
            if (retired != null) AddLog(DateTime.Now.ToString("HH:mm:ss") + "  " + retired);

            _interval.Value = _agent.IntervalMin;
            _code.Text = _agent.Topic;
            _autostart.Checked = AutostartEnabled();
            if (!_autostart.Checked && !System.IO.File.Exists(System.IO.Path.Combine(Agent.Dir, ".autostart-asked")))
            {
                // First run: enable autostart by default (the user can untick it).
                SetAutostart(true);
                _autostart.Checked = true;
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(Agent.Dir, ".autostart-asked"), "1"); } catch { }
            }
            _interval.ValueChanged += (s, e) => { _agent.IntervalMin = (int)_interval.Value; _agent.Save(); Schedule(0); };
            _autostart.CheckedChanged += (s, e) => SetAutostart(_autostart.Checked);
            _wantApp.CheckedChanged += (s, e) => RefreshWatch();
            _wantFace.CheckedChanged += (s, e) => RefreshWatch();
            RefreshWatch();

            SetupTray();
            RefreshView();
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
            if (_agent.Enabled) RunNow(true);

            _startHidden = startHidden;
        }

        bool _startHidden;

        // Started by Windows autostart: live in the tray without flashing a window.
        protected override void SetVisibleCore(bool value)
        {
            if (_startHidden)
            {
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        // ---------------- UI ----------------

        void BuildUi()
        {
            var cols = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(8, 6, 8, 6) };
            cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            cols.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(cols);
            var left = Column(); var right = Column();
            cols.Controls.Add(left, 0, 0); cols.Controls.Add(right, 1, 0);

            // ----- left: agent -----
            left.Controls.Add(new Label { Text = "AI Limits Agent", Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Margin = new Padding(0) });
            left.Controls.Add(new Label { Text = "Wysyła limity Claude i Antigravity na zegarek Garmin.\nNie zużywa tokenów.", ForeColor = Muted, AutoSize = true, Margin = new Padding(0, 2, 0, 12) });

            _toggle = new Button { Height = 46, Dock = DockStyle.Top, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 11f), Cursor = Cursors.Hand, Margin = new Padding(0, 0, 0, 6) };
            _toggle.FlatAppearance.BorderSize = 0;
            _toggle.Click += (s, e) => SetEnabled(!_agent.Enabled);
            left.Controls.Add(_toggle);
            _status = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 0, 0, 10) };
            left.Controls.Add(_status);

            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 2) };
            row.Controls.Add(new Label { Text = "Sprawdzaj co", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            _interval = new NumericUpDown { Minimum = 1, Maximum = 60, Width = 60 };
            row.Controls.Add(_interval);
            row.Controls.Add(new Label { Text = "min", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
            left.Controls.Add(row);
            _autostart = new CheckBox { Text = "Uruchamiaj razem z Windows", AutoSize = true, Margin = new Padding(0, 4, 0, 12) };
            left.Controls.Add(_autostart);

            left.Controls.Add(Section("Claude", Orange));
            for (int k = 0; k < 2; k++) left.Controls.Add(LimitRow(k, k == 0 ? "Okno 5h" : "Tydzień", Orange));
            _claudeErr = ErrLabel(); left.Controls.Add(_claudeErr);
            left.Controls.Add(Section("Antigravity", Blue));
            for (int k = 2; k < 4; k++) left.Controls.Add(LimitRow(k, k == 2 ? "Okno 5h" : "Tydzień", Blue));
            _agErr = ErrLabel(); left.Controls.Add(_agErr);
            _checkNow = new Button { Text = "Sprawdź teraz", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            _checkNow.Click += (s, e) => RunNow(true);
            left.Controls.Add(_checkNow);

            // ----- right: watch -----
            right.Controls.Add(new Label { Text = "Zegarek", Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Margin = new Padding(0) });
            right.Controls.Add(new Label { Text = "Podłącz zegarek do komputera kablem USB.", ForeColor = Muted, AutoSize = true, Margin = new Padding(0, 2, 0, 12) });
            var card = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, BackColor = Color.FromArgb(246, 246, 249), Padding = new Padding(12, 10, 12, 10), Margin = new Padding(0, 0, 0, 10) };
            _watchName = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(0, 0, 0, 2) };
            _watchInfo = new Label { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(380, 0), Margin = new Padding(0, 0, 0, 8) };
            _wantApp = new CheckBox { Text = "Aplikacja i glance „AI Limits”", AutoSize = true, Checked = true, BackColor = card.BackColor };
            _wantFace = new CheckBox { Text = "Tarcza zegarka „AI Limits Face”", AutoSize = true, Checked = true, BackColor = card.BackColor, Margin = new Padding(3, 0, 3, 8) };
            _install = new Button { Text = "Wgraj aplikację na zegarek", Height = 42, Dock = DockStyle.Top, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 10.5f), Cursor = Cursors.Hand, BackColor = Blue, ForeColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
            _install.FlatAppearance.BorderSize = 0;
            _install.Click += (s, e) => InstallToWatch(true);
            _pair = new Button { Text = "Podepnij kod parowania", Height = 34, Dock = DockStyle.Top, Cursor = Cursors.Hand, Margin = new Padding(0) };
            _pair.Click += (s, e) => InstallToWatch(false);
            foreach (Control c in new Control[] { _watchName, _watchInfo, _wantApp, _wantFace, _install, _pair }) card.Controls.Add(c);
            right.Controls.Add(card);
            _watchResult = new Label { AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 0, 0, 10) };
            right.Controls.Add(_watchResult);

            right.Controls.Add(new Label { Text = "Kod parowania", Font = new Font("Segoe UI Semibold", 10.5f), AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
            var codeRow = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0) };
            codeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            codeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            codeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _code = new TextBox { ReadOnly = true, Font = new Font("Consolas", 11f), Dock = DockStyle.Fill, BackColor = Color.FromArgb(245, 245, 248) };
            var copy = new Button { Text = "Kopiuj", AutoSize = true };
            copy.Click += (s, e) => { Clipboard.SetText(_agent.Topic); AddLog(DateTime.Now.ToString("HH:mm:ss") + "  skopiowano kod parowania"); };
            var renew = new Button { Text = "Nowy kod…", AutoSize = true };
            renew.Click += (s, e) => NewCode();
            codeRow.Controls.Add(_code, 0, 0); codeRow.Controls.Add(copy, 1, 0); codeRow.Controls.Add(renew, 2, 0);
            right.Controls.Add(codeRow);
            right.Controls.Add(new Label { Text = "Wgrywa się na zegarek automatycznie. Ręcznie potrzebny tylko dla wersji ze sklepu Connect IQ (Garmin Connect → aplikacja → Ustawienia).", ForeColor = Muted, Font = new Font("Segoe UI", 8.5f), AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 4, 0, 10) });

            _log = new ListBox { Height = 70, Dock = DockStyle.Top, IntegralHeight = false, Font = new Font("Consolas", 8.5f), ForeColor = Muted, BorderStyle = BorderStyle.FixedSingle };
            right.Controls.Add(_log);
        }

        static TableLayoutPanel Column() =>
            new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12, 8, 12, 8), AutoScroll = true };

        Control Section(string title, Color c) =>
            new Label { Text = title, Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = c, AutoSize = true, Margin = new Padding(0, 4, 0, 2) };

        Label ErrLabel() => new Label { AutoSize = true, ForeColor = Color.FromArgb(200, 80, 40), Font = new Font("Segoe UI", 8.5f), Margin = new Padding(0, 0, 0, 4) };

        Control LimitRow(int k, string name, Color c)
        {
            var t = new TableLayoutPanel { ColumnCount = 4, Dock = DockStyle.Top, Height = 26, Margin = new Padding(0, 1, 0, 1) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            t.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _bars[k] = new Bar { Fill = c, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 8, 8) };
            t.Controls.Add(_bars[k], 1, 0);
            _pcts[k] = new Label { AutoSize = true, Anchor = AnchorStyles.Right, Font = new Font("Segoe UI Semibold", 9.5f) };
            t.Controls.Add(_pcts[k], 2, 0);
            _resets[k] = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Muted, Font = new Font("Segoe UI", 8.5f) };
            t.Controls.Add(_resets[k], 3, 0);
            return t;
        }

        void RefreshView()
        {
            bool on = _agent.Enabled;
            _toggle.Text = on ? "●  Włączony — kliknij, aby wyłączyć" : "○  Wyłączony — kliknij, aby włączyć";
            _toggle.BackColor = on ? Color.FromArgb(34, 160, 90) : Color.FromArgb(220, 220, 226);
            _toggle.ForeColor = on ? Color.White : Color.FromArgb(60, 60, 70);
            if (_trayToggle != null) _trayToggle.Text = on ? "Wyłącz" : "Włącz";
            _tray.Text = on ? "AI Limits Agent — włączony" : "AI Limits Agent — wyłączony";

            var u = new[] { _agent.Claude, _agent.Claude, _agent.Ag, _agent.Ag };
            for (int k = 0; k < 4; k++)
            {
                int p = u[k] == null ? -1 : (k % 2 == 0 ? u[k].H5 : u[k].W);
                long r = u[k] == null ? 0 : (k % 2 == 0 ? u[k].H5r : u[k].Wr);
                if (r > 0 && Agent.Now >= r && p >= 0) p = 0; // window already reset
                _bars[k].Value = p;
                _pcts[k].Text = p < 0 ? "--" : p + "%";
                _resets[k].Text = r > Agent.Now ? "reset " + Dur(r - Agent.Now) : "";
            }
            _claudeErr.Text = Err(_agent.ClaudeErr, _agent.Claude);
            _claudeErr.ForeColor = _agent.ClaudeErr != null ? ErrColor : Muted;
            _agErr.Text = Err(_agent.AgErr, _agent.Ag);
            _agErr.ForeColor = _agent.AgErr != null ? ErrColor : Muted;

            string s;
            if (!on) s = "Agent nie wysyła danych.";
            else if (_agent.Busy) s = "Sprawdzam…";
            else s = "Następne sprawdzenie za " + Dur(Math.Max(0, _nextRun - Agent.Now));
            if (_agent.LastPub > 0) s += "   ·   wysłano na zegarek " + Dur(Agent.Now - _agent.LastPub) + " temu";
            if (_agent.PublishErr != null) s += "\nBłąd wysyłania: " + _agent.PublishErr;
            _status.Text = s;
            _checkNow.Enabled = !_agent.Busy;
        }

        static string Err(string err, Usage u)
        {
            if (err == null) return u != null && u.Ts > 0 ? "odczyt " + Dur(Agent.Now - u.Ts) + " temu" : "";
            return err + (u != null && u.Ts > 0 ? " (dane sprzed " + Dur(Agent.Now - u.Ts) + ")" : "");
        }

        static string Dur(long s)
        {
            if (s < 60) return s + " s";
            long m = s / 60;
            if (m < 60) return m + " min";
            long h = m / 60;
            if (h < 48) return h + " h " + (m % 60) + " min";
            return (h / 24) + " d " + (h % 24) + " h";
        }

        void AddLog(string s)
        {
            _log.Items.Insert(0, s);
            while (_log.Items.Count > 100) _log.Items.RemoveAt(_log.Items.Count - 1);
        }

        // ---------------- behaviour ----------------

        void Tick()
        {
            // Look for a connected watch every 3 s while the window is open.
            if (Visible && !_installing && !_scanning && ++_scanTick % 3 == 1) ScanWatch();
            if (_agent.Enabled && !_agent.Busy && Agent.Now >= _nextRun) RunNow(false);
            RefreshView();
        }

        void Schedule(long fromNowSec) => _nextRun = Agent.Now + (fromNowSec > 0 ? fromNowSec : _agent.IntervalMin * 60L);

        async void RunNow(bool force)
        {
            if (_agent.Busy) return;
            Schedule(0);
            RefreshView();
            await Task.Run(() => _agent.Cycle(force));
            RefreshView();
        }

        // ---------------- watch (USB) ----------------

        // Runs the (possibly slow, MTP) detection off the UI thread.
        async void ScanWatch()
        {
            if (_scanning) return;
            _scanning = true;
            WatchDevice w = null;
            try { await RunSta(() => { w = Watch.Find().FirstOrDefault(); }); }
            finally { _scanning = false; }
            if (_installing) return;
            if (w?.Key != _watch?.Key)
            {
                _watch = w;
                if (w != null) AddLog(DateTime.Now.ToString("HH:mm:ss") + "  podłączono: " + w.Name + (w.Model == null ? " (nieobsługiwany)" : ""));
                _watchResult.Text = "";
            }
            RefreshWatch();
        }

        void RefreshWatch()
        {
            var w = _watch;
            bool ok = w?.Model != null;
            _watchName.Text = w == null ? "Nie wykryto zegarka" : w.Name;
            _watchName.ForeColor = w == null ? Muted : Color.FromArgb(30, 30, 36);
            _watchInfo.Text = w == null
                ? "Podłącz zegarek kablem USB i odblokuj go. Wykrywanie działa samo."
                : ok ? "Gotowy do wgrania. Kod parowania wgra się razem z aplikacją."
                     : "Ten model nie obsługuje aplikacji Connect IQ albo nie jest jeszcze na liście (" + w.PartNumber + ").";
            _wantApp.Enabled = ok && Watch.Supports(w.Model, Watch.Kind.App);
            _wantFace.Enabled = ok && Watch.Supports(w.Model, Watch.Kind.Face);
            bool any = (_wantApp.Enabled && _wantApp.Checked) || (_wantFace.Enabled && _wantFace.Checked);
            _install.Enabled = _pair.Enabled = ok && any && !_installing;
            _install.BackColor = _install.Enabled ? Blue : Color.FromArgb(200, 205, 215);
        }

        async void InstallToWatch(bool programs)
        {
            var w = _watch;
            if (w?.Model == null || _installing || _scanning) return;
            var kinds = new List<Watch.Kind>();
            if (_wantApp.Enabled && _wantApp.Checked) kinds.Add(Watch.Kind.App);
            if (_wantFace.Enabled && _wantFace.Checked) kinds.Add(Watch.Kind.Face);
            _installing = true;
            RefreshWatch();
            _watchResult.ForeColor = Muted;
            _watchResult.Text = programs ? "Wgrywam na " + w.Name + "…" : "Wgrywam kod parowania…";
            Cursor = Cursors.WaitCursor;
            string err = await RunSta(() => Watch.Install(w, kinds, programs, _agent.Topic, _agent.Server));
            Cursor = Cursors.Default;
            _installing = false;
            if (err == null)
            {
                _watchResult.ForeColor = Color.FromArgb(34, 140, 80);
                _watchResult.Text = (programs ? "✔ Wgrano. " : "✔ Kod parowania wgrany. ") +
                    "Odłącz teraz zegarek od kabla: zegarek sam zainstaluje zmiany po kilku sekundach. " +
                    (kinds.Contains(Watch.Kind.App) && programs ? "Glance dodasz w liście glance'ów, " : "") +
                    (kinds.Contains(Watch.Kind.Face) && programs ? "tarczę wybierzesz w ustawieniach wyglądu zegarka. " : "") +
                    "Dane pojawią się po pierwszym pobraniu (do kilku minut, telefon z Garmin Connect musi być w pobliżu).";
                AddLog(DateTime.Now.ToString("HH:mm:ss") + (programs ? "  wgrano na zegarek: " : "  wgrano kod na: ") + w.Name);
                RunNow(true);
            }
            else
            {
                _watchResult.ForeColor = ErrColor;
                _watchResult.Text = "Nie udało się: " + err + "\nSprawdź, czy zegarek jest odblokowany i nie odłączył się, a potem spróbuj ponownie.";
                AddLog(DateTime.Now.ToString("HH:mm:ss") + "  błąd wgrywania: " + err);
                Watch.Forget(w.Key);
                _watch = null;
            }
            RefreshWatch();
        }

        // Shell/COM file operations need an STA thread; keep the window responsive meanwhile.
        static Task<string> RunSta(Action a)
        {
            var tcs = new TaskCompletionSource<string>();
            var t = new System.Threading.Thread(() =>
            {
                try { a(); tcs.SetResult(null); } catch (Exception e) { tcs.SetResult(e.Message); }
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return tcs.Task;
        }

        void SetEnabled(bool on)
        {
            _agent.Enabled = on;
            _agent.Save();
            AddLog(DateTime.Now.ToString("HH:mm:ss") + (on ? "  włączono" : "  wyłączono"));
            if (on) RunNow(true);
            RefreshView();
        }

        void NewCode()
        {
            if (MessageBox.Show(this, "Nowy kod rozłączy zegarki sparowane ze starym kodem. Potem podłącz zegarek i kliknij „Podepnij kod parowania”.\n\nWygenerować nowy kod?",
                "Nowy kod parowania", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _agent.NewCode();
            _code.Text = _agent.Topic;
            AddLog(DateTime.Now.ToString("HH:mm:ss") + "  nowy kod parowania");
            _watchResult.ForeColor = ErrColor;
            _watchResult.Text = "Nowy kod: podłącz zegarek i kliknij „Podepnij kod parowania”.";
            if (_agent.Enabled) RunNow(true);
        }

        static bool AutostartEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(RunName) != null;
        }

        void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --minimized");
                else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
            }
        }

        void SetupTray()
        {
            _tray.Icon = Icon;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Pokaż", null, (s, e) => ShowWindow());
            menu.Items.Add("Sprawdź teraz", null, (s, e) => RunNow(true));
            _trayToggle = new ToolStripMenuItem("Wyłącz", null, (s, e) => SetEnabled(!_agent.Enabled));
            menu.Items.Add(_trayToggle);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Zakończ", null, (s, e) => { _exiting = true; Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => ShowWindow();
            _tray.Visible = true;
        }

        public void ShowWindow()
        {
            _startHidden = false;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing the window keeps the agent running in the tray; "Zakończ" really exits.
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!_balloonShown)
                {
                    _tray.ShowBalloonTip(3000, "AI Limits Agent działa w tle", "Ikona jest w zasobniku obok zegara. Kliknij ją dwukrotnie, aby otworzyć okno.", ToolTipIcon.Info);
                    _balloonShown = true;
                }
                return;
            }
            _tray.Visible = false;
            base.OnFormClosing(e);
        }

        void BeginInvokeSafe(Action a)
        {
            if (IsHandleCreated) BeginInvoke(a); else a();
        }

        static Icon AppIcon()
        {
            using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) return new Icon(s);
        }
    }
}
