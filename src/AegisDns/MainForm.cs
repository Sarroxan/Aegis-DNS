// Aegis DNS - main window, settings window, tray and start-up.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Aegis DNS")]
[assembly: System.Reflection.AssemblyProduct("Aegis DNS")]
[assembly: System.Reflection.AssemblyDescription("Switch this PC to Quad9 DNS servers")]
[assembly: System.Reflection.AssemblyVersion("3.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("3.2.0.0")]

namespace AegisDns
{
    class MainForm : Form
    {
        readonly PillButton toggleBtn = new PillButton();
        readonly GearButton gear = new GearButton();
        readonly Banner banner = new Banner();
        readonly TextLink checkLink = new TextLink(), reportLink = new TextLink { AlignRight = true };
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 16 };
        readonly System.Threading.Timer netDebounce;
        NotifyIcon tray;
        bool startHidden, exiting, trayTipShown, restoring;
        readonly System.Windows.Forms.Timer blockTimer = new System.Windows.Forms.Timer { Interval = 3 * 60 * 1000 };

        // state shown on screen
        bool connected, configured, busy, checking;
        Verify verify = Verify.Unknown;
        List<Net.Warning> warnings = new List<Net.Warning>();
        string title = "Checking…", sub = "", progress = "";
        Color subColor = Theme.Muted;
        bool progressBad;
        string tNetwork = "–", tDns = "–", tEnc = "–";
        Color tEncColor = Theme.Ink;
        float spin, glow, glowTarget;
        bool showTick;
        readonly bool win11 = Net.IsWindows11();
        float k = 1f;

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            Text = "Aegis DNS";
            Font = Theme.F(10f);
            AutoScaleMode = AutoScaleMode.None;
            k = Theme.K;
            ClientSize = new Size(S(520), S(736));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Theme.Place(gear, 476, 12, 32, 32);
            gear.Click += (s, e) => OpenSettings();
            Controls.Add(gear);

            Theme.Place(toggleBtn, 32, 420, 456, 56);
            toggleBtn.Font = Theme.F(12f, FontStyle.Bold);
            toggleBtn.Text = "Checking…";
            toggleBtn.Enabled = false;
            toggleBtn.Click += (s, e) => Toggle();
            Controls.Add(toggleBtn);

            Theme.Place(banner, 32, 612, 456, 44);
            banner.Font = Theme.F(9.5f);
            banner.Visible = false;
            banner.Click += (s, e) => ShowWarnings();
            Controls.Add(banner);

            Theme.Place(checkLink, 28, 686, 220, 28);
            checkLink.Font = Theme.F(10f);
            checkLink.Text = "Check it’s working";
            checkLink.Click += (s, e) => Open("https://on.quad9.net");
            Controls.Add(checkLink);

            Theme.Place(reportLink, 272, 686, 220, 28);
            reportLink.Font = Theme.F(10f);
            reportLink.Text = "Report a blocked site";
            reportLink.Click += (s, e) => Open("https://quad9.net/support/");
            Controls.Add(reportLink);

            anim.Tick += (s, e) =>
            {
                bool dirty = false;
                if (busy || checking) { spin = (spin + 6) % 360; dirty = true; }
                if (Math.Abs(glow - glowTarget) > 0.01f) { glow += (glowTarget - glow) * 0.12f; dirty = true; }
                else if (glow != glowTarget) { glow = glowTarget; dirty = true; }
                if (dirty) Invalidate(new Rectangle(0, 0, ClientSize.Width, S(420)));
                if (!busy && !checking && glow == glowTarget) anim.Stop();
            };

            blockTimer.Tick += (s, e) => PollBlocks();
            blockTimer.Start();

            netDebounce = new System.Threading.Timer(_ => Ui(OnNetworkSettled), null, Timeout.Infinite, Timeout.Infinite);
            NetworkChange.NetworkAddressChanged += (s, e) => netDebounce.Change(5000, Timeout.Infinite);
            NetworkChange.NetworkAvailabilityChanged += (s, e) => netDebounce.Change(5000, Timeout.Infinite);

            // Follow Windows when it switches between light and dark
            Theme.Changed += OnThemeChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        void OnUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category == Microsoft.Win32.UserPreferenceCategory.General) Ui(() => Theme.Refresh());
        }

        void OnThemeChanged() { if (!IsDisposed) UpdateView(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            Theme.Changed -= OnThemeChanged;
            base.OnFormClosed(e);
        }

        // ---------- window plumbing ----------

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden && !IsHandleCreated) { CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            TitleBar.Apply(Handle);
            BeginInvoke(new Action(Startup));
        }

        void Startup()
        {
            if (Settings.KeepProtected)
            {
                EnsureTray();
                // keep the sign-in task pointing at wherever the app is now
                new Thread(() => { try { Net.InstallStartupTask(Application.ExecutablePath); } catch { } }) { IsBackground = true }.Start();
            }
            RefreshStatus(true);
            if (startHidden) netDebounce.Change(3000, Timeout.Infinite);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing && Settings.KeepProtected && tray != null)
            {
                e.Cancel = true;
                Hide();
                if (!trayTipShown)
                {
                    trayTipShown = true;
                    tray.ShowBalloonTip(4000, "Aegis DNS is still running", "It keeps you protected from the tray. Right-click the icon to exit.", ToolTipIcon.Info);
                }
                return;
            }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            base.OnFormClosing(e);
        }

        public void ShowFromTray()
        {
            restoring = true;
            try
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Show();
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
            }
            finally { restoring = false; }
            // Without "Keep me protected" the tray icon is only there while minimised
            if (!Settings.KeepProtected) BeginInvoke(new Action(RemoveTray));
            RefreshStatus(true);
        }

        // Minimising sends the app to the tray instead of the taskbar
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState != FormWindowState.Minimized || exiting || restoring || !Visible) return;
            EnsureTray();
            Hide();
            if (!Settings.Bool("tray_tip_seen", false))
            {
                Settings.SetBool("tray_tip_seen", true);
                Settings.Save();
                tray.ShowBalloonTip(4000, "Aegis DNS is in the tray", "Click the shield icon to open it again.", ToolTipIcon.Info);
            }
        }

        void ExitApp() { exiting = true; Close(); }

        public void Ui(Action a)
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (InvokeRequired) BeginInvoke(a); else a();
        }

        int S(float v) { return (int)Math.Round(v * k); }

        static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

        // ---------- tray ----------

        void EnsureTray()
        {
            if (tray != null) return;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Aegis DNS", null, (s, e) => ShowFromTray());
            var toggleItem = new ToolStripMenuItem("Turn protection off", null, (s, e) => { ShowFromTray(); Toggle(); });
            menu.Items.Add(toggleItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitApp());
            menu.Opening += (s, e) => { toggleItem.Text = configured ? "Turn protection off" : "Turn protection on"; toggleItem.Enabled = !busy; };
            tray = new NotifyIcon { Icon = Icon, Text = configured ? "Aegis DNS – protected" : "Aegis DNS – not protected", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
            tray.BalloonTipClicked += (s, e) => ShowFromTray();
        }

        void RemoveTray()
        {
            if (tray == null) return;
            tray.Visible = false; tray.Dispose(); tray = null;
        }

        void OnNetworkSettled()
        {
            // Between Wi-Fi networks: pick a fresh random address if Aegis DNS manages it
            new Thread(() => { try { Privacy.OnNetworkChanged(); } catch { } }) { IsBackground = true }.Start();
            if (busy) return;
            if (Settings.WantProtected)
            {
                var real = SafeFind().Where(a => !a.IsVpn).ToList();
                if (real.Count > 0 && real.Any(a => !Net.IsQuad9(a)))
                {
                    StartWork(false, true);
                    return;
                }
            }
            if (Visible) RefreshStatus(true);
        }

        // ---------- status ----------

        static List<Adapter> SafeFind() { try { return Net.FindConnected(); } catch { return new List<Adapter>(); } }

        void RefreshStatus(bool runCheck)
        {
            if (runCheck) PollBlocks();
            var list = SafeFind();
            var real = list.Where(a => !a.IsVpn).ToList();
            var vpns = list.Where(a => a.IsVpn).ToList();
            connected = list.Count > 0;
            configured = real.Count > 0 && real.All(Net.IsQuad9);
            tNetwork = real.Count > 0 ? string.Join(", ", real.Select(a => a.Name)) : vpns.Count > 0 ? "VPN only" : "None";
            var first = real.SelectMany(a => a.Dns).FirstOrDefault();
            tDns = first ?? (connected ? "Automatic" : "–");

            var vpnWarn = vpns.Count == 0 ? null : new Net.Warning
            {
                Title = "A VPN is connected",
                Fix = "While " + vpns[0].Name + " is connected, it may send your lookups to its own DNS instead of Quad9.\n\n" +
                      "Many VPNs have their own malware or ad blocking setting. If you want Quad9 while using the VPN, check the VPN app's DNS settings."
            };
            warnings = warnings.Where(w => w.Title != "A VPN is connected").ToList();
            if (vpnWarn != null) warnings.Insert(0, vpnWarn);

            if (runCheck && configured && !busy)
            {
                checking = true;
                anim.Start();
                new Thread(() =>
                {
                    var v = Net.Check();
                    var w = Net.Warnings();
                    Ui(() =>
                    {
                        checking = false;
                        verify = v;
                        warnings = warnings.Where(x => x.Title == "A VPN is connected").Concat(w).ToList();
                        UpdateView();
                    });
                }) { IsBackground = true }.Start();
            }
            else if (!configured) { verify = Verify.Unknown; }
            UpdateView();
        }

        void UpdateView()
        {
            subColor = Theme.Muted;
            showTick = false;
            if (!connected)
            {
                title = "No internet connection";
                sub = "Connect to Wi‑Fi or a cable, then try again.";
                subColor = Theme.Warn;
                tEnc = "–"; tEncColor = Theme.Ink;
                glowTarget = 0;
            }
            else if (!configured)
            {
                title = "Not protected";
                sub = "This PC is using your internet provider’s DNS.";
                tEnc = "Off"; tEncColor = Theme.Ink;
                glowTarget = 0;
            }
            else if (checking || verify == Verify.Unknown)
            {
                title = "Protected by Quad9";
                sub = checking ? "Checking with Quad9…" : "Quad9 is set on this PC.";
                tEnc = "…"; tEncColor = Theme.Ink;
                glowTarget = 1; showTick = !checking;
            }
            else if (verify == Verify.NotQuad9)
            {
                title = "Not fully protected";
                sub = "Quad9 is set, but something is bypassing it.";
                subColor = Theme.Warn;
                tEnc = "–"; tEncColor = Theme.Ink;
                glowTarget = 0.35f;
            }
            else if (verify == Verify.Encrypted)
            {
                title = "Protected by Quad9";
                sub = "Encrypted · harmful websites are blocked.";
                tEnc = "On"; tEncColor = Theme.Accent;
                glowTarget = 1; showTick = true;
            }
            else
            {
                title = "Protected by Quad9";
                sub = "Harmful websites are blocked on this PC.";
                tEnc = win11 ? "Off" : "Win 11 only"; tEncColor = Theme.Ink;
                glowTarget = 1; showTick = true;
            }

            if (configured) { toggleBtn.Filled = false; toggleBtn.Text = busy ? "Turning off…" : "Turn off protection"; }
            else { toggleBtn.Filled = true; toggleBtn.Text = busy ? "Turning on…" : "Turn on protection"; }
            toggleBtn.Enabled = connected && !busy;
            gear.Enabled = !busy;

            var shown = warnings.Where(w => configured || w.Title == "A VPN is connected").ToList();
            banner.Visible = shown.Count > 0;
            if (shown.Count > 0) { banner.Message = shown[0].Title + (shown.Count > 1 ? " (+" + (shown.Count - 1) + " more)" : ""); banner.Invalidate(); }

            if (tray != null) tray.Text = configured ? "Aegis DNS – protected" : "Aegis DNS – not protected";
            anim.Start();
            Invalidate();
        }

        void ShowWarnings()
        {
            var shown = warnings.Where(w => configured || w.Title == "A VPN is connected").ToList();
            if (shown.Count == 0) return;
            string msg = string.Join("\n\n———\n\n", shown.Select(w => w.Fix));
            var fixes = shown.Where(w => w.Act != null).ToList();
            Action fixAll = null;
            if (fixes.Count > 0) fixAll = () => { foreach (var w in fixes) w.Act(); };
            using (var f = new InfoForm(shown.Count == 1 ? shown[0].Title : "Things to check", msg,
                                        fixes.Count == 0 ? null : fixes.Count == 1 ? fixes[0].ActionText : "Fix all", fixAll))
                f.ShowDialog(this);
            if (fixes.Count > 0) RefreshStatus(true);
        }

        // ---------- drawing ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            int W = ClientSize.Width;
            float s = k;

            Theme.DrawAspis(g, new RectangleF(22 * s, 15 * s, 26 * s, 26 * s));
            Theme.Text(g, "Aegis DNS", Theme.F(9.5f), new Rectangle(S(56), S(16), S(300), S(24)), Theme.TitleInk, TextFormatFlags.VerticalCenter);

            var c = new PointF(W / 2f, 200 * s);
            if (glow > 0.01f)
            {
                float gr = 190 * s;
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(c.X - gr, c.Y - gr, gr * 2, gr * 2);
                    using (var pb = new PathGradientBrush(path)
                    {
                        CenterColor = Color.FromArgb((int)((Theme.IsDark ? 110 : 90) * glow), Theme.Glow),
                        SurroundColors = new[] { Color.FromArgb(0, Theme.Glow) },
                        FocusScales = new PointF(0.45f, 0.45f)
                    })
                        g.FillPath(pb, path);
                }
            }

            float ro = 108 * s, ri = 86 * s;
            Color ring = Lerp(Theme.RingOff, Theme.Accent, glow);
            using (var b = new SolidBrush(Theme.Bg)) g.FillEllipse(b, c.X - ro, c.Y - ro, ro * 2, ro * 2);
            using (var p = new Pen(ring, 2 * s)) g.DrawEllipse(p, c.X - ro, c.Y - ro, ro * 2, ro * 2);
            if (busy || checking)
                using (var p = new Pen(Theme.Accent, 3 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(p, c.X - ro, c.Y - ro, ro * 2, ro * 2, spin, 70);
            using (var b = new SolidBrush(Lerp(Theme.InnerOff, Theme.InnerOn, glow))) g.FillEllipse(b, c.X - ri, c.Y - ri, ri * 2, ri * 2);

            float u = 3f * s, ox = c.X - 12 * u, oy = c.Y - 12 * u;
            using (var p = new Pen(ring, 1.6f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                using (var sh = new GraphicsPath())
                {
                    sh.AddLine(ox + 12 * u, oy + 3 * u, ox + 19 * u, oy + 6 * u);
                    sh.AddLine(ox + 19 * u, oy + 6 * u, ox + 19 * u, oy + 11 * u);
                    sh.AddBezier(ox + 19 * u, oy + 11 * u, ox + 19 * u, oy + 15.5f * u, ox + 16 * u, oy + 19.3f * u, ox + 12 * u, oy + 21 * u);
                    sh.AddBezier(ox + 12 * u, oy + 21 * u, ox + 8 * u, oy + 19.3f * u, ox + 5 * u, oy + 15.5f * u, ox + 5 * u, oy + 11 * u);
                    sh.AddLine(ox + 5 * u, oy + 11 * u, ox + 5 * u, oy + 6 * u);
                    sh.CloseFigure();
                    g.DrawPath(p, sh);
                }
                if (showTick && !busy)
                    g.DrawLines(p, new[] { new PointF(ox + 8.5f * u, oy + 12 * u), new PointF(ox + 11 * u, oy + 14.5f * u), new PointF(ox + 15.5f * u, oy + 9.5f * u) });
                else if (configured && verify == Verify.NotQuad9 && !busy)
                {
                    g.DrawLine(p, ox + 12 * u, oy + 8.5f * u, ox + 12 * u, oy + 12.5f * u);
                    g.DrawLine(p, ox + 12 * u, oy + 15.6f * u, ox + 12 * u, oy + 15.8f * u);
                }
            }

            Theme.Text(g, title, Theme.F(20f, FontStyle.Bold, "Segoe UI Semibold"), new Rectangle(S(24), S(332), W - S(48), S(40)), Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            Theme.Text(g, sub, Theme.F(10.5f), new Rectangle(S(24), S(374), W - S(48), S(26)), subColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            Theme.Text(g, progress, Theme.F(9f), new Rectangle(S(24), S(484), W - S(48), S(24)), progressBad ? Theme.Bad : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            int n = ShowBlockedTile ? 4 : 3;
            float tx = 32 * s, ty = 520 * s, tw = (456 * s - 10 * s * (n - 1)) / n, th = 76 * s;
            DrawTile(g, new RectangleF(tx, ty, tw, th), "NETWORK", tNetwork, Theme.Ink);
            DrawTile(g, new RectangleF(tx + tw + 10 * s, ty, tw, th), "DNS", tDns, Theme.Ink);
            DrawTile(g, new RectangleF(tx + (tw + 10 * s) * 2, ty, tw, th), "ENCRYPTED", tEnc, tEncColor);
            if (n == 4)
            {
                blockedTile = new RectangleF(tx + (tw + 10 * s) * 3, ty, tw, th);
                DrawTile(g, blockedTile, "BLOCKED", Blocks.Count.ToString("N0", CultureInfo.CurrentCulture), Theme.Accent);
            }

            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, 674 * s, W, 674 * s);
        }

        // The Blocked tile shows while counting is on and protection is on
        bool ShowBlockedTile { get { return Settings.CountBlocks && configured; } }
        RectangleF blockedTile;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = ShowBlockedTile && blockedTile.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (ShowBlockedTile && blockedTile.Contains(e.Location)) ShowBlocks(this);
        }

        public void ShowBlocks(IWin32Window owner)
        {
            var recent = Blocks.Recent;
            string msg = "Quad9 has blocked " + Blocks.Count.ToString("N0", CultureInfo.CurrentCulture) + (Blocks.Count == 1 ? " dangerous lookup" : " dangerous lookups") +
                         " since " + Blocks.Since.ToString("d MMMM yyyy", CultureInfo.CurrentCulture) + ".";
            if (recent.Count > 0)
                msg += "\n\nMost recent:\n" + string.Join("\n", recent.Select(x => "• " + x)) +
                       "\n\nIf you trust one of these sites, use “Report a blocked site” to ask Quad9 to check it.";
            msg += "\n\nThis counts lookups made through Windows. Browsers using their own secure DNS aren’t included, and lookups while Aegis DNS isn’t running may be missed.";
            using (var f = new InfoForm("Blocked by Quad9", msg)) f.ShowDialog(owner ?? (Visible ? this : null));
        }

        void PollBlocks()
        {
            if (!Settings.CountBlocks || !Settings.WantProtected) return;
            var svc = Settings.Svc;
            new Thread(() =>
            {
                try { if (Blocks.Poll(svc)) Ui(() => Invalidate(new Rectangle(0, S(510), ClientSize.Width, S(100)))); } catch { }
            }) { IsBackground = true }.Start();
        }

        void DrawTile(Graphics g, RectangleF r, string label, string value, Color valueColor)
        {
            using (var p = Theme.Round(r, 14 * k)) using (var b = new SolidBrush(Theme.Tile)) g.FillPath(b, p);
            int pad = S(14);
            var rr = Rectangle.Round(r);
            Theme.Text(g, label, Theme.F(7.5f, FontStyle.Bold), new Rectangle(rr.X + pad, rr.Y + S(15), rr.Width - pad * 2, S(16)), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top);
            Theme.Text(g, value, Theme.F(11f, FontStyle.Bold), new Rectangle(rr.X + pad, rr.Y + S(38), rr.Width - pad * 2, S(26)), valueColor, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        }

        static Color Lerp(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // ---------- turning protection on and off ----------

        void Toggle()
        {
            if (busy || !connected) return;
            StartWork(configured, false);
        }

        void StartWork(bool turnOff, bool silent)
        {
            busy = true;
            if (!silent) { progress = ""; }
            UpdateView();
            new Thread(() => Work(turnOff, silent)) { IsBackground = true }.Start();
        }

        void Step(string text, bool silent)
        {
            if (!silent) Ui(() => { progress = text; progressBad = false; Invalidate(); });
        }

        void Work(bool undo, bool silent)
        {
            string result; bool ok = true; Verify v = Verify.Unknown;
            var svc = Settings.Svc;
            bool encrypt = Settings.Encrypt && win11;
            try
            {
                Step("Finding your internet connection…", silent);
                Thread.Sleep(250);
                var all = Net.FindConnected();
                var list = all.Where(a => !a.IsVpn).ToList();
                if (list.Count == 0)
                    throw new Exception(all.Count > 0 ? "Only a VPN is connected. Disconnect it and try again." : "No internet connection was found.");

                if (undo)
                {
                    Step("Restoring your previous settings…", silent);
                    var restored = new List<string>();
                    foreach (var a in list)
                    {
                        Net.DisableEncryption(a);
                        restored.Add(Net.Restore(a));
                    }
                    Step("Undoing privacy settings…", silent);
                    try { Privacy.UndoAll(); } catch { }
                    Settings.WantProtected = false;
                    Settings.Save();
                    Step("Clearing the DNS cache…", silent);
                    Net.FlushCache();
                    Step("Checking websites still load…", silent);
                    Thread.Sleep(300);
                    bool works = Net.SystemLookupWorks();
                    ok = works;
                    var manual = restored.Where(r => r != "automatic").ToList();
                    result = !works ? "Settings restored, but a test lookup failed. Try restarting your PC."
                        : manual.Count > 0 ? "Done. Your previous DNS (" + manual[0] + ") is back."
                        : "Done. DNS is back to automatic.";
                }
                else
                {
                    Step("Saving your current settings…", silent);
                    foreach (var a in list) if (!Net.IsQuad9(a)) Net.RememberOriginal(a);
                    Net.WriteBackupFile(list);
                    Settings.Save();

                    Step("Setting the Quad9 addresses…", silent);
                    var failed = new List<string>();
                    var done = new List<Adapter>();
                    foreach (var a in list)
                    {
                        try { Net.SetQuad9(a, svc); done.Add(a); }
                        catch (Exception ex) { failed.Add(a.Name + ": " + FirstLine(ex.Message)); }
                    }
                    if (done.Count == 0) throw new Exception(failed[0]);

                    string encNote = "";
                    if (encrypt)
                    {
                        Step("Turning on encryption…", silent);
                        try
                        {
                            Net.EnableEncryption(done, svc);
                            foreach (var a in done) Net.SetQuad9(a, svc); // nudges Windows to pick up the change
                        }
                        catch (Exception ex) { encNote = " Encryption couldn’t be turned on (" + FirstLine(ex.Message) + ")."; }
                    }
                    else foreach (var a in done) Net.DisableEncryption(a);

                    Step("Clearing the DNS cache…", silent);
                    Net.FlushCache();
                    Thread.Sleep(600);

                    Step("Checking with Quad9…", silent);
                    v = Net.Check();
                    if (encrypt && v != Verify.Encrypted && encNote.Length == 0)
                    {
                        bool lookupsWork = Net.SystemLookupWorks();
                        if (!lookupsWork && Settings.RequireEncryption)
                        {
                            // "Require encryption": leave it on rather than fall back to unencrypted lookups
                            ok = false;
                            encNote = " This network blocks encrypted DNS, so websites won’t load here. To browse on this network, turn off “Require encryption” in Settings → Privacy.";
                        }
                        else if (!lookupsWork)
                        {
                            foreach (var a in done) { Net.DisableEncryption(a); Net.SetQuad9(a, svc); }
                            Net.FlushCache();
                            Thread.Sleep(600);
                            v = Net.Check();
                            encNote = " This network blocks encrypted DNS, so encryption is off.";
                        }
                        else if (v == Verify.Plain) encNote = " Encryption will start after you restart your PC.";
                    }

                    Step("Applying privacy settings…", silent);
                    try { encNote += Privacy.Apply(done, svc); }
                    catch (Exception ex) { encNote += " Some privacy settings couldn’t be changed (" + FirstLine(ex.Message) + ")."; }

                    Settings.WantProtected = true;
                    Settings.Save();

                    if (!ok) result = "Quad9 is set." + encNote;
                    else if (v == Verify.NotQuad9) { ok = false; result = "Quad9 is set, but lookups aren’t reaching it. A VPN or security app may be overriding it."; }
                    else if (v == Verify.Encrypted) result = "Done. Encrypted and protected. Old settings saved." + encNote;
                    else if (v == Verify.Plain) result = "Done. Your old settings were saved." + encNote;
                    else result = "Done, but Quad9 couldn’t be checked right now." + encNote;
                    if (failed.Count > 0) { ok = false; result = "Some connections failed: " + string.Join("; ", failed); }
                }
            }
            catch (Exception ex)
            {
                ok = false;
                result = "Couldn’t change DNS: " + FirstLine(ex.Message);
            }

            var warn = Net.Warnings();
            Ui(() =>
            {
                busy = false;
                verify = v;
                progress = result;
                progressBad = !ok;
                warnings = warnings.Where(x => x.Title == "A VPN is connected").Concat(warn).ToList();
                RefreshStatus(false);
                if (silent && tray != null && !undo)
                    tray.ShowBalloonTip(4000, ok ? "Protection re-applied" : "Aegis DNS needs attention",
                        ok ? "A network change switched DNS away from Quad9, so Aegis DNS switched it back." : result,
                        ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
            });
        }

        static string FirstLine(string s)
        {
            s = (s ?? "").Trim();
            int i = s.IndexOfAny(new[] { '\r', '\n' });
            return i > 0 ? s.Substring(0, i) : s;
        }

        // ---------- settings ----------

        static string PrivacyState()
        {
            return string.Join(",", Settings.RequireEncryption, Settings.StopLeaks, Settings.BrowserDoh, Settings.RandomWifi, Settings.CountBlocks,
                              Settings.LockDns, Settings.HidePublic, Settings.BlockInbound, Settings.NoWpad, Settings.NoOpenHotspots, Settings.NoMdns,
                              Settings.VpnLock, Settings.NoUpdateSharing);
        }

        void OpenSettings()
        {
            if (busy) return;
            var before = new { enc = Settings.Encrypt, svc = Settings.Svc.Key, keep = Settings.KeepProtected, privacy = PrivacyState() };
            using (var f = new SettingsForm(win11)) f.ShowDialog(this);

            if (Settings.KeepProtected != before.keep)
            {
                try
                {
                    if (Settings.KeepProtected) { Net.InstallStartupTask(Application.ExecutablePath); EnsureTray(); }
                    else { Net.RemoveStartupTask(); RemoveTray(); }
                }
                catch (Exception ex)
                {
                    Settings.KeepProtected = before.keep;
                    using (var info = new InfoForm("Couldn’t change start-up", "Windows didn’t allow Aegis DNS to set itself to start when you sign in.\n\n" + FirstLine(ex.Message)))
                        info.ShowDialog(this);
                }
            }
            Settings.Save();

            bool changed = Settings.Encrypt != before.enc || Settings.Svc.Key != before.svc || PrivacyState() != before.privacy;
            if (changed && configured) StartWork(false, false);
        }
    }

    class SettingsForm : Form
    {
        readonly List<Control> general = new List<Control>(), privacy = new List<Control>(), network = new List<Control>(), wifiTab = new List<Control>();
        List<Control> group;

        public SettingsForm(bool win11)
        {
            Text = "Aegis DNS settings";
            Font = Theme.F(10f);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.S(460), Theme.S(732));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg; ForeColor = Theme.Ink;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            group = null;
            Add(new Label { Text = "Settings", Font = Theme.F(15f, FontStyle.Bold, "Segoe UI Semibold") }, 24, 18, 300, 34);
            var tabs = new ChoiceStrip { Options = new[] { "General", "Privacy", "Network", "Wi-Fi" }, Font = Theme.F(9.5f), AccessibleName = "Settings section" };
            tabs.Selected = 0;
            Theme.Place(tabs, 24, 64, 412, 44);
            tabs.Picked += (s, e) => ShowGroup(new[] { general, privacy, network, wifiTab }[tabs.Selected]);
            Controls.Add(tabs);

            // ---------- General ----------
            group = general;

            var enc = new ToggleSwitch { Checked = Settings.Encrypt && win11, Enabled = win11 };
            enc.AccessibleName = "Encrypt my DNS";
            Row(124, "Encrypt my DNS",
                win11 ? "Stops your internet provider seeing which websites you look up." : "Needs Windows 11. Your lookups are still protected, just not encrypted.",
                enc);
            enc.CheckedChanged += (s, e) => Settings.Encrypt = enc.Checked;

            var keep = new ToggleSwitch { Checked = Settings.KeepProtected };
            keep.AccessibleName = "Keep me protected";
            Row(212, "Keep me protected",
                "Starts with Windows and sits in the tray. If a new network or VPN switches DNS away from Quad9, it switches it back. Keep the app in the same folder.",
                keep);
            keep.CheckedChanged += (s, e) => Settings.KeepProtected = keep.Checked;

            Add(new Label { Text = "QUAD9 SERVICE", Font = Theme.F(7.5f, FontStyle.Bold), Tag = "muted" }, 24, 328, 300, 18);
            var std = new OptionCard { Title = "Standard (recommended)", Description = "Blocks harmful sites. Most private.", Selected = Settings.Svc.Key == "standard" };
            var ecs = new OptionCard { Title = "Better streaming", Description = "Also blocks harmful sites. Can speed up video.", Selected = Settings.Svc.Key == "ecs" };
            Theme.Place(std, 24, 354, 412, 68); Theme.Place(ecs, 24, 432, 412, 68);
            std.Picked += (s, e) => { ecs.Selected = false; Settings.Svc = Service.Standard; };
            ecs.Picked += (s, e) => { std.Selected = false; Settings.Svc = Service.Ecs; };
            Put(std); Put(ecs);

            Add(new Label { Text = "THEME", Font = Theme.F(7.5f, FontStyle.Bold), Tag = "muted" }, 24, 524, 300, 18);
            var modes = new[] { "system", "light", "dark" };
            var theme = new ChoiceStrip { Options = new[] { "Match Windows", "Light", "Dark" }, Font = Theme.F(9.5f), AccessibleName = "Theme" };
            theme.Selected = Array.IndexOf(modes, Theme.Mode);
            Theme.Place(theme, 24, 550, 412, 44);
            theme.Picked += (s, e) => { Theme.Mode = modes[theme.Selected]; Theme.Refresh(); };
            Put(theme);

            // ---------- Privacy ----------
            group = privacy;

            var strict = new ToggleSwitch { Checked = Settings.RequireEncryption, AccessibleName = "Require encryption" };
            Row(124, "Require encryption",
                "Never fall back to unencrypted lookups, in Windows or in browsers. On networks that block encrypted DNS, websites won’t load until you turn this off.",
                strict);
            strict.CheckedChanged += (s, e) => Settings.RequireEncryption = strict.Checked;

            var leaks = new ToggleSwitch { Checked = Settings.StopLeaks, AccessibleName = "Stop DNS leaks" };
            Row(212, "Stop DNS leaks",
                "Stops Windows sending lookups to other networks’ DNS, and stops your PC announcing its name on local networks. Fully applies after a restart.",
                leaks);
            leaks.CheckedChanged += (s, e) => Settings.StopLeaks = leaks.Checked;

            var browsers = new ToggleSwitch { Checked = Settings.BrowserDoh, AccessibleName = "Set browsers to Quad9" };
            Row(300, "Set browsers to Quad9",
                "Makes Chrome, Edge, Brave and Firefox use Quad9’s encrypted DNS. They’ll say they’re “managed by your organisation”, which is expected.",
                browsers);
            browsers.CheckedChanged += (s, e) => Settings.BrowserDoh = browsers.Checked;

            var sharing = new ToggleSwitch { Checked = Settings.NoUpdateSharing, AccessibleName = "Stop update sharing" };
            Row(388, "Stop update sharing",
                "Stops Windows sharing update files with other PCs, which shows them your IP address. Updates still come from Microsoft.",
                sharing);
            sharing.CheckedChanged += (s, e) => Settings.NoUpdateSharing = sharing.Checked;

            var count = new ToggleSwitch { Checked = Settings.CountBlocks, AccessibleName = "Count blocked sites" };
            Row(476, "Count blocked sites",
                "Shows how many dangerous sites Quad9 blocked. To count them, Windows keeps a log of the sites you look up while this is on.",
                count);
            count.CheckedChanged += (s, e) => Settings.CountBlocks = count.Checked;

            var recent = new TextLink { Text = "See recent blocks", Font = Theme.F(9.5f) };
            Theme.Place(recent, 22, 560, 200, 26);
            recent.Click += (s, e) =>
            {
                var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
                if (main != null) main.ShowBlocks(this);
            };
            Put(recent);
            var reset = new TextLink { Text = "Reset count", Font = Theme.F(9.5f), AlignRight = true };
            Theme.Place(reset, 236, 560, 200, 26);
            reset.Click += (s, e) => { Blocks.Reset(); if (Settings.CountBlocks) Settings.Set("blocks.since", DateTime.Now.ToString("o", CultureInfo.InvariantCulture)); Settings.Save(); };
            Put(reset);

            Add(new Label { Text = "These only apply while protection is on. Turning protection off puts everything back as it was.", Font = Theme.F(9f), Tag = "muted" }, 24, 602, 412, 44);

            // ---------- Network ----------
            group = network;
            NetRow(124, "Lock DNS to Quad9", "Blocks apps from using any other DNS server. Turn off if a hotel or work network won’t load.",
                Settings.LockDns, v => Settings.LockDns = v);
            NetRow(206, "Block internet if the VPN drops", "If your VPN disconnects, the internet stops until it’s back. Connect your VPN once while this is on.",
                Settings.VpnLock, v => Settings.VpnLock = v);
            NetRow(288, "Turn off proxy auto-detect", "Stops Windows looking for a proxy (WPAD), which attackers can fake on public Wi-Fi.",
                Settings.NoWpad, v => Settings.NoWpad = v);
            NetRow(370, "Turn off multicast DNS", "Stops your PC announcing itself to nearby devices. Casting and finding some printers may stop working.",
                Settings.NoMdns, v => Settings.NoMdns = v);
            var history = new TextLink { Text = "Clear network history…", Font = Theme.F(9.5f) };
            Theme.Place(history, 22, 456, 300, 26);
            history.Click += (s, e) => ClearHistory();
            Put(history);
            Add(new Label { Text = "Removes Windows’ list of every network you’ve joined, with dates. Saved Wi-Fi passwords are kept.", Font = Theme.F(9f), Tag = "muted" }, 24, 484, 412, 40);
            Add(new Label { Text = "These only apply while protection is on. Turning protection off puts everything back as it was.", Font = Theme.F(9f), Tag = "muted" }, 24, 616, 412, 40);

            // ---------- Wi-Fi ----------
            group = wifiTab;
            var wifi = new ToggleSwitch { Checked = Settings.RandomWifi, AccessibleName = "Random Wi-Fi address" };
            Row(124, "Random Wi-Fi address",
                "A different hardware address for each Wi-Fi network, so networks can’t recognise your PC. If Windows can’t do it, Aegis DNS uses the Wi-Fi driver.",
                wifi);
            wifi.CheckedChanged += (s, e) => Settings.RandomWifi = wifi.Checked;
            NetRow(212, "Hide this PC on public Wi-Fi", "No network discovery or file sharing on public networks. Home networks aren’t changed.",
                Settings.HidePublic, v => Settings.HidePublic = v);
            NetRow(294, "Block incoming on public Wi-Fi", "Blocks all incoming connections on public networks. Some games and file-sharing apps may stop working.",
                Settings.BlockInbound, v => Settings.BlockInbound = v);
            NetRow(376, "Don’t join open hotspots", "Windows won’t connect to Wi-Fi with no password by itself, including ones you’ve used before.",
                Settings.NoOpenHotspots, v => Settings.NoOpenHotspots = v);
            Add(new Label { Text = "These only apply while protection is on. Turning protection off puts everything back as it was.", Font = Theme.F(9f), Tag = "muted" }, 24, 616, 412, 40);

            // ---------- bottom ----------
            group = null;
            var done = new PillButton { Text = "Done", Font = Theme.F(10.5f, FontStyle.Bold) };
            Theme.Place(done, 24, 664, 412, 48);
            done.Click += (s, e) => Close();
            Controls.Add(done);

            ShowGroup(general);
        }

        void ShowGroup(List<Control> show)
        {
            SuspendLayout();
            foreach (var c in general) c.Visible = show == general;
            foreach (var c in privacy) c.Visible = show == privacy;
            foreach (var c in network) c.Visible = show == network;
            foreach (var c in wifiTab) c.Visible = show == wifiTab;
            ResumeLayout();
        }

        void Put(Control c)
        {
            Controls.Add(c);
            if (group != null) group.Add(c);
        }

        void ClearHistory()
        {
            using (var ask = new InfoForm("Clear network history?",
                "Windows keeps a list of every network you’ve joined, with their names and the dates you first and last connected. " +
                "This removes it, except for the networks you’re on now.\n\nSaved Wi-Fi passwords are kept. Windows may ask again whether a network is public or private the next time you join it.\n\nThis can’t be undone.",
                "Clear history", () =>
                {
                    int n = Privacy.ClearNetworkHistory();
                    BeginInvoke(new Action(() =>
                    {
                        using (var done = new InfoForm("Network history cleared",
                            n == 0 ? "There was nothing to remove." : "Removed " + n + (n == 1 ? " network" : " networks") + " from Windows’ history. It fully takes effect after a restart."))
                            done.ShowDialog(this);
                    }));
                }))
                ask.ShowDialog(this);
        }

        void NetRow(int y, string title, string desc, bool on, Action<bool> set)
        {
            var sw = new ToggleSwitch { Checked = on, AccessibleName = title };
            Add(new Label { Text = title, Font = Theme.F(10.5f, FontStyle.Bold) }, 24, y, 320, 24);
            Add(new Label { Text = desc, Font = Theme.F(9f), Tag = "muted" }, 24, y + 26, 330, 48);
            Theme.Place(sw, 388, y + 2, 48, 26);
            Put(sw);
            sw.CheckedChanged += (s, e) => set(sw.Checked);
        }

        void Row(int y, string title, string desc, ToggleSwitch sw)
        {
            Add(new Label { Text = title, Font = Theme.F(10.5f, FontStyle.Bold) }, 24, y, 320, 24);
            var d = new Label { Text = desc, Font = Theme.F(9f), Tag = "muted" };
            Add(d, 24, y + 26, 330, 58);
            Theme.Place(sw, 388, y + 2, 48, 26);
            Put(sw);
        }

        void Add(Label l, int x, int y, int w, int h)
        {
            l.AutoSize = false;
            l.BackColor = Theme.Bg;
            l.ForeColor = (l.Tag as string) == "muted" ? Theme.Muted : Theme.Ink;
            Theme.Place(l, x, y, w, h);
            Put(l);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); TitleBar.Apply(Handle); }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            bool tray = args.Contains("--tray");
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try { SetProcessDPIAware(); } catch { }
                var principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
                if (!principal.IsInRole(WindowsBuiltInRole.Administrator) && !args.Contains("--no-elevate"))
                {
                    try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args)) { UseShellExecute = true, Verb = "runas" }); }
                    catch (Win32Exception)
                    {
                        if (!tray)
                            MessageBox.Show("Aegis DNS needs administrator permission to change your network settings.\n\nNothing was changed.",
                                "Aegis DNS", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return;
                }
            }

            // Only one copy at a time: a second launch brings the first one forward
            bool created;
            using (var mutex = new Mutex(true, "Local\\AegisDNS-Instance", out created))
            {
                if (!created)
                {
                    try { using (var ev = EventWaitHandle.OpenExisting("Local\\AegisDNS-Show")) ev.Set(); } catch { }
                    return;
                }
                Settings.Load();
                Theme.Apply(Theme.WantDark());
                Theme.InitScale(736);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new MainForm(tray);
                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\AegisDNS-Show"))
                {
                    var t = new Thread(() => { while (true) { show.WaitOne(); form.Ui(form.ShowFromTray); } }) { IsBackground = true };
                    t.Start();
                    Application.Run(form);
                }
            }
        }
    }
}
