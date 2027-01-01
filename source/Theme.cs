using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ImageTranslate
{
    public static class Theme
    {
        public static readonly Color Back = Color.FromArgb(17, 22, 34), Bar = Color.FromArgb(26, 33, 50), Card = Color.FromArgb(36, 45, 66),
            Hover = Color.FromArgb(50, 61, 88), Line = Color.FromArgb(66, 78, 106), Text = Color.FromArgb(235, 236, 240),
            Dim = Color.FromArgb(158, 168, 190), Accent = Color.FromArgb(41, 163, 220), Yellow = Color.FromArgb(252, 208, 46), Good = Color.FromArgb(63, 185, 112), Warn = Color.FromArgb(92, 72, 24);

        public static readonly Font Normal = new Font("Segoe UI", 9.5f), Large = new Font("Segoe UI", 17f), Medium = new Font("Segoe UI", 11f);

        static readonly float Scale = GetScale();
        static float GetScale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); }

        /// <summary>A size in pixels for the display scaling that is set in Windows.</summary>
        public static int S(int size) => (int)Math.Round(size * Scale);

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

        /// <summary>Asks Windows for a dark title bar. Older versions keep the normal one.</summary>
        public static void DarkTitle(Form form)
        {
            form.HandleCreated += (s, e) =>
            {
                int on = 1;
                try { DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)); }
                catch (Exception x) when (x is DllNotFoundException || x is EntryPointNotFoundException) { }
            };
        }

        public static void DarkScrollBar(Control control)
        {
            control.HandleCreated += (s, e) =>
            {
                try { SetWindowTheme(control.Handle, "DarkMode_Explorer", null); }
                catch (Exception x) when (x is DllNotFoundException || x is EntryPointNotFoundException) { }
            };
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public enum Glyph { None, Folder, Grid, Up, Left, Right, Original, Width, Text, Save, Full, Settings, Close, Tree, Area, Web }

    /// <summary>A flat toolbar button with a drawn icon. It never takes the keyboard from the images.</summary>
    public sealed class FlatButton : Control
    {
        readonly Glyph _icon;
        readonly string _label;
        bool _hover, _down, _checked, _compact;
        public bool Primary;

        public FlatButton(Glyph icon, string label)
        {
            _icon = icon; _label = label;
            Text = label;
            Font = Theme.Normal;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Margin = new Padding(Theme.S(2));
            Cursor = Cursors.Hand;
            Measure();
        }

        public bool Checked { get => _checked; set { _checked = value; Invalidate(); } }

        /// <summary>Icon only, for narrow windows.</summary>
        public bool Compact { get => _compact; set { if (_compact == value) return; _compact = value; Measure(); } }

        bool ShowsLabel => _label.Length > 0 && !(_compact && _icon != Glyph.None);

        public int FullWidth => WidthFor(true);
        public int CompactWidth => WidthFor(_icon == Glyph.None);

        int WidthFor(bool label)
        {
            int width = Theme.S(16);
            if (_icon != Glyph.None) width += Theme.S(20);
            if (label && _label.Length > 0) width += TextRenderer.MeasureText(_label, Font).Width + (_icon != Glyph.None ? Theme.S(4) : Theme.S(8));
            return width;
        }

        void Measure() { Size = new Size(WidthFor(ShowsLabel), Theme.S(34)); Invalidate(); }

        public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bar);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color? fill = Primary ? (_hover ? ControlPaint.Light(Theme.Accent, 0.2f) : Theme.Accent)
                : _down && Enabled ? Theme.Line : _hover && Enabled ? Theme.Hover : _checked ? Theme.Card : (Color?)null;
            if (fill != null)
                using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Theme.S(6)))
                using (var brush = new SolidBrush(fill.Value)) g.FillPath(brush, path);
            var ink = !Enabled ? Theme.Line : Primary ? Color.White : _checked ? Theme.Accent : Theme.Text;
            int x = Theme.S(8);
            if (_icon != Glyph.None)
            {
                var box = new RectangleF(ShowsLabel ? x : (Width - Theme.S(20)) / 2f, (Height - Theme.S(20)) / 2f, Theme.S(20), Theme.S(20));
                Icons.Draw(g, _icon, box, ink);
                x += Theme.S(24);
            }
            if (ShowsLabel)
                TextRenderer.DrawText(g, _label, Font, _icon != Glyph.None ? new Rectangle(x, 0, Width - x, Height) : ClientRectangle, ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | (_icon != Glyph.None ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter));
        }
    }

    public static class Icons
    {
        /// <summary>Draws an icon that is designed on a 20 by 20 grid.</summary>
        public static void Draw(Graphics g, Glyph icon, RectangleF box, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(box.X, box.Y);
            g.ScaleTransform(box.Width / 20f, box.Height / 20f);
            using (var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
                switch (icon)
                {
                    case Glyph.Folder:
                        g.DrawPolygon(pen, P(2.5f, 5, 8, 5, 10, 7, 17.5f, 7, 17.5f, 16, 2.5f, 16)); break;
                    case Glyph.Grid:
                        foreach (float x in new[] { 3f, 11f }) foreach (float y in new[] { 3f, 11f }) g.DrawRectangle(pen, x, y, 6, 6);
                        break;
                    case Glyph.Up: g.DrawLines(pen, P(5, 9, 10, 4, 15, 9)); g.DrawLine(pen, 10, 4, 10, 16); break;
                    case Glyph.Left: g.DrawLines(pen, P(12, 4, 6, 10, 12, 16)); break;
                    case Glyph.Right: g.DrawLines(pen, P(8, 4, 14, 10, 8, 16)); break;
                    case Glyph.Original:
                        g.DrawRectangle(pen, 2.5f, 4, 15, 12); g.DrawLines(pen, P(3, 14, 7.5f, 9.5f, 11, 13, 13, 11, 17, 15)); g.FillEllipse(brush, 12, 6, 3, 3); break;
                    case Glyph.Width:
                        g.DrawLine(pen, 2.5f, 4, 2.5f, 16); g.DrawLine(pen, 17.5f, 4, 17.5f, 16); g.DrawLine(pen, 5.5f, 10, 14.5f, 10);
                        g.DrawLines(pen, P(8, 7.5f, 5.5f, 10, 8, 12.5f)); g.DrawLines(pen, P(12, 7.5f, 14.5f, 10, 12, 12.5f)); break;
                    case Glyph.Text:
                        g.DrawLine(pen, 3, 5, 17, 5); g.DrawLine(pen, 3, 10, 17, 10); g.DrawLine(pen, 3, 15, 11, 15); break;
                    case Glyph.Save:
                        g.DrawLine(pen, 10, 3, 10, 12); g.DrawLines(pen, P(6, 8.5f, 10, 12.5f, 14, 8.5f)); g.DrawLines(pen, P(3, 13, 3, 17, 17, 17, 17, 13)); break;
                    case Glyph.Full:
                        g.DrawLines(pen, P(3, 7, 3, 3, 7, 3)); g.DrawLines(pen, P(13, 3, 17, 3, 17, 7)); g.DrawLines(pen, P(17, 13, 17, 17, 13, 17)); g.DrawLines(pen, P(7, 17, 3, 17, 3, 13)); break;
                    case Glyph.Settings:
                        foreach (var row in new[] { new[] { 5f, 13f }, new[] { 10f, 7f }, new[] { 15f, 11f } })
                        {
                            g.DrawLine(pen, 3, row[0], row[1] - 2, row[0]); g.DrawLine(pen, row[1] + 2, row[0], 17, row[0]);
                            g.DrawEllipse(pen, row[1] - 2, row[0] - 2, 4, 4);
                        }
                        break;
                    case Glyph.Tree:
                        g.DrawLines(pen, P(4, 3, 4, 15, 8, 15)); g.DrawLine(pen, 4, 8, 8, 8);
                        g.DrawRectangle(pen, 10, 5.5f, 7, 5); g.DrawRectangle(pen, 10, 12.5f, 7, 5); break;
                    case Glyph.Web:
                        g.DrawEllipse(pen, 2.5f, 2.5f, 15, 15); g.DrawEllipse(pen, 6.5f, 2.5f, 7, 15); g.DrawLine(pen, 2.5f, 10, 17.5f, 10); break;
                    case Glyph.Area:
                        g.DrawLines(pen, P(3, 6, 3, 3, 6, 3)); g.DrawLines(pen, P(14, 3, 17, 3, 17, 6)); g.DrawLines(pen, P(3, 14, 3, 17, 6, 17));
                        g.DrawLine(pen, 9, 3, 11, 3); g.DrawLine(pen, 3, 9, 3, 11); g.DrawLine(pen, 14, 10, 14, 18); g.DrawLine(pen, 10, 14, 18, 14); break;
                    case Glyph.Close: g.DrawLine(pen, 5, 5, 15, 15); g.DrawLine(pen, 15, 5, 5, 15); break;
                }
            g.Restore(state);
        }

        static PointF[] P(params float[] v)
        {
            var points = new PointF[v.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new PointF(v[i * 2], v[i * 2 + 1]);
            return points;
        }
    }
}
