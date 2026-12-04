// Aegis DNS - look and custom controls.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AegisDns
{
    static class Theme
    {
        // Colours. Dark is the original violet "Shield" look; light is its daytime twin.
        // Apply() swaps them, and every control paints from these, so a repaint is enough.
        public static Color Bg, Line, Tile, TileHover, Accent, AccentHover, AccentDown, AccentInk, Glow,
            Ink, Muted, TitleInk, RingOff, InnerOn, InnerOff, BtnOffBorder, Bad, Warn, WarnBg, WarnLine;
        public static bool IsDark { get; private set; }
        public static event Action Changed;

        // The icon keeps its own colours in both themes
        static readonly Color IconShield = C(0xA78BFA), IconInk = C(0x1A0F3D);

        static Color C(int rgb) { return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF); }

        static Theme() { Apply(true); }

        public static void Apply(bool dark)
        {
            IsDark = dark;
            if (dark)
            {
                Bg = C(0x0D0A1A); Line = C(0x1E1833); Tile = C(0x171228); TileHover = C(0x1F1836);
                Accent = C(0xA78BFA); AccentHover = C(0xC4B5FD); AccentDown = C(0x8B6FF0); AccentInk = C(0x1A0F3D); Glow = C(0xA78BFA);
                Ink = C(0xEEEAF8); Muted = C(0x9A91B5); TitleInk = C(0xB5ACCF);
                RingOff = C(0x3D355A); InnerOn = C(0x1F1838); InnerOff = C(0x141024); BtnOffBorder = C(0x2F2850);
                Bad = C(0xF89A9A); Warn = C(0xFBCF6B); WarnBg = C(0x2A2210); WarnLine = C(0x4A3B14);
            }
            else
            {
                // Deeper violet for text and buttons, so it stays readable on a light background
                Bg = C(0xFAF8FF); Line = C(0xE7E2F3); Tile = C(0xF0ECFA); TileHover = C(0xE8E2F8);
                Accent = C(0x6D4BD8); AccentHover = C(0x8064E6); AccentDown = C(0x5A39C4); AccentInk = C(0xFFFFFF); Glow = C(0xA78BFA);
                Ink = C(0x17132A); Muted = C(0x5E5875); TitleInk = C(0x4A4463);
                RingOff = C(0xCFC7E6); InnerOn = C(0xEDE7FD); InnerOff = C(0xF3F0FA); BtnOffBorder = C(0xD9D2EC);
                Bad = C(0xC62828); Warn = C(0x8A5A00); WarnBg = C(0xFFF4DB); WarnLine = C(0xF0D28A);
            }
        }

        // "system" (match Windows), "light" or "dark"
        public static string Mode
        {
            get { var m = Settings.Get("theme", "system"); return m == "light" || m == "dark" ? m : "system"; }
            set { Settings.Set("theme", value); }
        }

        // Dark unless the user picked light, or picked "match Windows" and Windows apps are set to light
        public static bool WantDark()
        {
            if (Mode == "light") return false;
            if (Mode == "dark") return true;
            return !WindowsUsesLight();
        }

        static bool WindowsUsesLight()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v != 0;
                }
            }
            catch { return false; }  // older Windows has no setting: keep the original dark look
        }

        // Switches theme if needed and repaints every open window. Returns true if it changed.
        public static bool Refresh()
        {
            bool dark = WantDark();
            if (dark == IsDark) return false;
            Apply(dark);
            foreach (Form f in Application.OpenForms) Restyle(f);
            if (Changed != null) Changed();
            return true;
        }

        // Labels say which colour they use in Tag: "muted", "title", or nothing for normal text
        public static void Restyle(Control c)
        {
            c.BackColor = Bg;
            var l = c as Label;
            if (l != null) l.ForeColor = (l.Tag as string) == "muted" ? Muted : (l.Tag as string) == "title" ? TitleInk : Ink;
            else c.ForeColor = Ink;
            foreach (Control child in c.Controls) Restyle(child);
            var f = c as Form;
            if (f != null && f.IsHandleCreated) TitleBar.Apply(f.Handle);
            c.Invalidate(true);
        }

        // Screen scale: 1 = 100%, 1.5 = 150% Windows scaling. Set once at start-up.
        public static float K = 1f;
        public static int S(float v) { return (int)Math.Round(v * K); }
        public static void Place(Control c, int x, int y, int w, int h) { c.SetBounds(S(x), S(y), S(w), S(h)); }

        // Sizes are given in points at 100% and turned into pixels at the current scale,
        // so text always grows and shrinks together with the layout.
        public static Font F(float size, FontStyle style = FontStyle.Regular, string face = "Segoe UI")
        {
            return new Font(face, size * 96f / 72f * K, style, GraphicsUnit.Pixel);
        }

        // Works out the scale for this screen, shrinking it if the window wouldn't fit.
        public static void InitScale(int designHeight)
        {
            float dpi = 96f;
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX; } catch { }
            float k = dpi / 96f;
            try
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                float fit = (wa.Height - 60f) / designHeight;  // leave room for the title bar
                if (fit < k) k = fit;
            }
            catch { }
            K = Math.Max(0.75f, k);
            // For testing: set AEGIS_SCALE=1.5 to force a scale
            float forced;
            if (float.TryParse(Environment.GetEnvironmentVariable("AEGIS_SCALE") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out forced) && forced > 0.5f && forced < 4f) K = forced;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Text(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, s, f, r, c, flags | TextFormatFlags.NoPadding);
        }

        // The app icon: a round Greek shield (aspis) with an A
        public static void DrawAspis(Graphics g, RectangleF r)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = r.Width / 100f;
            using (var p = Round(r, 22 * k)) using (var b = new SolidBrush(IsDark ? Line : Tile)) g.FillPath(b, p);
            float cx = r.X + 50 * k, cy = r.Y + 50 * k;
            using (var b = new SolidBrush(IconShield)) g.FillEllipse(b, cx - 34 * k, cy - 34 * k, 68 * k, 68 * k);
            using (var p = new Pen(IconInk, 3 * k)) g.DrawEllipse(p, cx - 26 * k, cy - 26 * k, 52 * k, 52 * k);
            using (var p = new Pen(IconInk, 7 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(r.X + 38 * k, r.Y + 64 * k), new PointF(r.X + 50 * k, r.Y + 35 * k), new PointF(r.X + 62 * k, r.Y + 64 * k) });
        }
    }

    abstract class DarkControl : Control
    {
        protected bool hover, down;
        protected DarkControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)) OnClick(EventArgs.Empty);
            base.OnKeyUp(e);
        }
        protected bool ShowFocus { get { return Focused && Enabled && ShowFocusCues; } }
    }

    class PillButton : DarkControl
    {
        public bool Filled = true;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color fill, ink, border;
            if (!Enabled) { fill = Theme.Tile; ink = Theme.Muted; border = Theme.BtnOffBorder; }
            else if (Filled) { fill = down ? Theme.AccentDown : hover ? Theme.AccentHover : Theme.Accent; ink = Theme.AccentInk; border = fill; }
            else { fill = down ? Theme.Line : hover ? Theme.Tile : Theme.Bg; ink = Theme.Ink; border = hover ? Theme.RingOff : Theme.BtnOffBorder; }
            using (var path = Theme.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border, 1.5f)) g.DrawPath(p, path);
            }
            if (ShowFocus)
                using (var p = new Pen(Filled ? Theme.AccentInk : Theme.Accent, 1.5f) { DashStyle = DashStyle.Dot })
                using (var inner = Theme.Round(RectangleF.Inflate(r, -5, -5), r.Height / 2 - 5)) g.DrawPath(p, inner);
            Theme.Text(g, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    class TextLink : DarkControl
    {
        public bool AlignRight;
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            using (var f = new Font(Font, hover || ShowFocus ? FontStyle.Underline : FontStyle.Regular))
                Theme.Text(e.Graphics, Text, f, ClientRectangle, hover ? Theme.AccentHover : Theme.Accent,
                    (AlignRight ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter);
        }
    }

    class GearButton : DarkControl
    {
        public GearButton() { AccessibleName = "Settings"; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            if (hover || ShowFocus)
                using (var p = Theme.Round(r, 8)) using (var b = new SolidBrush(Theme.Tile)) g.FillPath(b, p);
            float cx = Width / 2f, cy = Height / 2f, s = Width / 32f;
            Color c = hover ? Theme.Ink : Theme.TitleInk;
            using (var p = new Pen(c, 3.2f * s) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    g.DrawLine(p, cx + (float)Math.Cos(a) * 6f * s, cy + (float)Math.Sin(a) * 6f * s, cx + (float)Math.Cos(a) * 10f * s, cy + (float)Math.Sin(a) * 10f * s);
                }
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - 7.5f * s, cy - 7.5f * s, 15 * s, 15 * s);
            using (var b = new SolidBrush(hover || ShowFocus ? Theme.Tile : Theme.Bg)) g.FillEllipse(b, cx - 3f * s, cy - 3f * s, 6 * s, 6 * s);
        }
    }

    class ToggleSwitch : DarkControl
    {
        bool on;
        public event EventHandler CheckedChanged;
        public bool Checked { get { return on; } set { if (on != value) { on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } } }
        protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color track = !Enabled ? Theme.Tile : on ? (hover ? Theme.AccentHover : Theme.Accent) : Theme.Bg;
            Color border = !Enabled ? Theme.BtnOffBorder : on ? track : (hover ? Theme.Muted : Theme.RingOff);
            using (var p = Theme.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(track)) g.FillPath(b, p);
                using (var pen = new Pen(border, 1.5f)) g.DrawPath(pen, p);
            }
            float d = r.Height - 8;
            float x = on ? r.Right - d - 4 : r.X + 4;
            using (var b = new SolidBrush(!Enabled ? Theme.RingOff : on ? Theme.AccentInk : Theme.Muted)) g.FillEllipse(b, x, r.Y + 4, d, d);
            if (ShowFocus) using (var p = new Pen(Theme.Accent, 1f) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    class OptionCard : DarkControl
    {
        public string Title = "", Description = "";
        bool sel;
        public event EventHandler Picked;
        public bool Selected { get { return sel; } set { sel = value; Invalidate(); } }
        protected override void OnClick(EventArgs e) { if (!sel) { Selected = true; if (Picked != null) Picked(this, EventArgs.Empty); } base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float s = Height / 64f;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Theme.Round(r, 12 * s))
            {
                using (var b = new SolidBrush(sel ? Theme.InnerOn : hover ? Theme.TileHover : Theme.Tile)) g.FillPath(b, p);
                using (var pen = new Pen(sel ? Theme.Accent : ShowFocus ? Theme.Muted : Theme.Tile, 1.5f)) g.DrawPath(pen, p);
            }
            float rd = 9 * s, cx = 22 * s, cy = Height / 2f;
            using (var pen = new Pen(sel ? Theme.Accent : Theme.Muted, 1.8f)) g.DrawEllipse(pen, cx - rd, cy - rd, rd * 2, rd * 2);
            if (sel) using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, cx - rd + 4 * s, cy - rd + 4 * s, rd * 2 - 8 * s, rd * 2 - 8 * s);
            int tx = (int)(44 * s);
            Theme.Text(g, Title, Theme.F(10.5f, FontStyle.Bold), new Rectangle(tx, (int)(11 * s), Width - tx - (int)(12 * s), (int)(22 * s)), Theme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            Theme.Text(g, Description, Theme.F(9f), new Rectangle(tx, (int)(33 * s), Width - tx - (int)(12 * s), (int)(22 * s)), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // A row of options where one is picked, like "Match Windows | Light | Dark"
    class ChoiceStrip : DarkControl
    {
        public string[] Options = new string[0];
        int sel, hot = -1;
        public event EventHandler Picked;
        public int Selected { get { return sel; } set { sel = value; AccessibleDescription = sel >= 0 && sel < Options.Length ? Options[sel] : ""; Invalidate(); } }

        RectangleF Seg(int i)
        {
            float w = (Width - 2f) / Options.Length;
            return new RectangleF(1 + i * w, 1, w, Height - 3);
        }
        int HitTest(Point p) { for (int i = 0; i < Options.Length; i++) if (Seg(i).Contains(p)) return i; return -1; }
        void Pick(int i)
        {
            if (i < 0 || i >= Options.Length || i == sel) return;
            Selected = i;
            if (Picked != null) Picked(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e) { int h = HitTest(e.Location); if (h != hot) { hot = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e) { if (Enabled) Pick(HitTest(e.Location)); base.OnMouseClick(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Pick(sel - 1);
            else if (e.KeyCode == Keys.Right) Pick(sel + 1);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float s = Height / 44f;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Theme.Round(r, 12 * s)) using (var b = new SolidBrush(Theme.Tile)) g.FillPath(b, p);
            for (int i = 0; i < Options.Length; i++)
            {
                var sr = RectangleF.Inflate(Seg(i), -4 * s, -4 * s);
                bool on = i == sel;
                if (on || i == hot)
                    using (var p = Theme.Round(sr, 9 * s)) using (var b = new SolidBrush(on ? Theme.Accent : Theme.TileHover)) g.FillPath(b, p);
                if (on && ShowFocus)
                    using (var p = new Pen(Theme.AccentInk, 1.2f) { DashStyle = DashStyle.Dot })
                    using (var inner = Theme.Round(RectangleF.Inflate(sr, -3 * s, -3 * s), 7 * s)) g.DrawPath(p, inner);
                using (var f = new Font(Font, on ? FontStyle.Bold : FontStyle.Regular))
                    Theme.Text(g, Options[i], f, Rectangle.Round(sr), on ? Theme.AccentInk : Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }

    class Banner : DarkControl
    {
        public string Message = "", Action = "How to fix";
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            float s = Height / 44f;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Theme.Round(r, 12 * s))
            {
                using (var b = new SolidBrush(Theme.WarnBg)) g.FillPath(b, p);
                using (var pen = new Pen(hover || ShowFocus ? Theme.Warn : Theme.WarnLine, 1.2f)) g.DrawPath(pen, p);
            }
            // warning triangle
            float cx = 22 * s, cy = Height / 2f;
            using (var pen = new Pen(Theme.Warn, 1.8f * s) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawPolygon(pen, new[] { new PointF(cx, cy - 8 * s), new PointF(cx + 9 * s, cy + 7 * s), new PointF(cx - 9 * s, cy + 7 * s) });
                g.DrawLine(pen, cx, cy - 3 * s, cx, cy + 1.5f * s);
                g.DrawLine(pen, cx, cy + 4.2f * s, cx, cy + 4.4f * s);
            }
            int aw = TextRenderer.MeasureText(Action, Font).Width + (int)(16 * s);
            Theme.Text(g, Message, Font, new Rectangle((int)(42 * s), 0, Width - (int)(42 * s) - aw, Height), Theme.Warn, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (var f = new Font(Font, FontStyle.Bold | (hover ? FontStyle.Underline : FontStyle.Regular)))
                Theme.Text(g, Action, f, new Rectangle(Width - aw, 0, aw - (int)(14 * s), Height), Theme.Warn, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    // Makes the Windows title bar match the theme (dark or light, with our background colour)
    static class TitleBar
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        public static void Apply(IntPtr handle)
        {
            try
            {
                int on = Theme.IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(handle, 19, ref on, 4);
                int caption = Theme.Bg.R | (Theme.Bg.G << 8) | (Theme.Bg.B << 16);
                DwmSetWindowAttribute(handle, 35, ref caption, 4);
            }
            catch { }
        }
    }

    // A simple message window
    class InfoForm : Form
    {
        public InfoForm(string title, string message) : this(title, message, null, null) { }

        // With actionText and action, adds a main button that runs the action and closes
        public InfoForm(string title, string message, string actionText, Action action)
        {
            Text = title;
            Font = Theme.F(10f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg; ForeColor = Theme.Ink;
            int w = 460;
            Size need = TextRenderer.MeasureText(message, Font, new Size(Theme.S(w - 56), 4000), TextFormatFlags.WordBreak);
            ClientSize = new Size(Theme.S(w), need.Height + Theme.S(68 + 84));
            var head = new Label { Text = title, Font = Theme.F(13f, FontStyle.Bold, "Segoe UI Semibold"), ForeColor = Theme.Ink, BackColor = Theme.Bg, AutoSize = false };
            Theme.Place(head, 28, 22, w - 56, 32);
            var body = new Label { Text = message, Tag = "title", ForeColor = Theme.TitleInk, BackColor = Theme.Bg, AutoSize = false };
            body.SetBounds(Theme.S(28), Theme.S(66), Theme.S(w - 56), need.Height + Theme.S(4));
            var ok = new PillButton { Text = action != null ? "Close" : "OK", Font = Theme.F(10f, FontStyle.Bold), Filled = action == null };
            ok.SetBounds(Theme.S(w - 28 - 120), ClientSize.Height - Theme.S(28 + 42), Theme.S(120), Theme.S(42));
            ok.Click += (s, e) => Close();
            Controls.AddRange(new Control[] { head, body, ok });
            if (action != null)
            {
                var act = new PillButton { Text = actionText, Font = Theme.F(10f, FontStyle.Bold) };
                act.SetBounds(Theme.S(w - 28 - 120 - 12 - 140), ClientSize.Height - Theme.S(28 + 42), Theme.S(140), Theme.S(42));
                act.Click += (s, e) => { Cursor = Cursors.WaitCursor; try { action(); } catch { } Close(); };
                Controls.Add(act);
            }
            AcceptButton = null;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); TitleBar.Apply(Handle); }
    }
}
