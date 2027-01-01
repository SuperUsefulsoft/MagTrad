using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>The browser: subfolders and images of one folder as tiles. Only the tiles on screen are loaded.</summary>
    public sealed class ThumbnailGrid : Control
    {
        const int Kept = 400, AtOnce = 2;
        readonly Func<string, Task<Bitmap>> _load;
        readonly VScrollBar _bar = new VScrollBar { Dock = DockStyle.Right, Visible = false };
        readonly Dictionary<string, Bitmap> _thumbnails = new Dictionary<string, Bitmap>();
        readonly Queue<string> _oldest = new Queue<string>();
        readonly HashSet<string> _busy = new HashSet<string>(), _failed = new HashSet<string>();
        List<string> _folders = new List<string>(), _images = new List<string>();
        int _selected = -1, _hover = -1, _generation;

        /// <summary>Images whose translation is ready. They get a mark.</summary>
        public HashSet<string> Ready = new HashSet<string>();
        public event Action<string> FolderOpened, ImageOpened;

        public ThumbnailGrid(Func<string, Task<Bitmap>> load)
        {
            _load = load;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Theme.Back;
            Font = Theme.Normal;
            Theme.DarkScrollBar(_bar);
            Controls.Add(_bar);
            _bar.ValueChanged += (s, e) => Invalidate();
        }

        public int Count => _folders.Count + _images.Count;
        public int Loaded => _thumbnails.Count;
        public string Selected => _selected < 0 || _selected >= Count ? null : PathAt(_selected);
        bool IsFolder(int i) => i < _folders.Count;
        string PathAt(int i) => IsFolder(i) ? _folders[i] : _images[i - _folders.Count];

        public void Show(List<string> folders, List<string> images, string selected)
        {
            _folders = folders; _images = images;
            _generation++;
            _failed.Clear();
            Clear();
            _selected = -1;
            _bar.Value = 0;
            Arrange();
            Select(selected);
            Invalidate();
        }

        /// <summary>Forgets the thumbnails, so that changed images are loaded again.</summary>
        void Clear() { foreach (var b in _thumbnails.Values) b.Dispose(); _thumbnails.Clear(); _oldest.Clear(); }

        public void Select(string path)
        {
            int i = path == null ? -1 : _images.IndexOf(path);
            if (i >= 0) SelectAt(i + _folders.Count); else if (_selected < 0 && Count > 0) _selected = _folders.Count < Count ? _folders.Count : 0;
        }

        void SelectAt(int i)
        {
            if (Count == 0) return;
            _selected = Math.Max(0, Math.Min(Count - 1, i));
            var r = TileAt(_selected);
            if (r.Top < 0) ScrollBy(r.Top - Gap); else if (r.Bottom > Height) ScrollBy(r.Bottom - Height + Gap);
            Invalidate();
        }

        // ---- Layout ----

        static int Gap => Theme.S(12);
        static Size Tile => new Size(Theme.S(176), Theme.S(206));
        int Room => Math.Max(1, Width - (_bar.Visible ? _bar.Width : 0));
        int Columns => Math.Max(1, (Room - Gap) / (Tile.Width + Gap));
        int ContentHeight => (Count + Columns - 1) / Columns * (Tile.Height + Gap) + Gap;

        Rectangle TileAt(int i)
        {
            int left = Math.Max(Gap, (Room - Columns * (Tile.Width + Gap) + Gap) / 2);
            return new Rectangle(left + i % Columns * (Tile.Width + Gap), Gap + i / Columns * (Tile.Height + Gap) - _bar.Value, Tile.Width, Tile.Height);
        }

        int HitTest(Point p) { for (int i = FirstVisible(); i < Count; i++) { var r = TileAt(i); if (r.Top > Height) break; if (r.Contains(p)) return i; } return -1; }
        int FirstVisible() => Math.Max(0, (_bar.Value - Gap) / (Tile.Height + Gap) * Columns);

        void Arrange()
        {
            if (Height < 1) return;
            _bar.Visible = false;
            _bar.Visible = ContentHeight > Height;
            _bar.LargeChange = Math.Max(1, Height);
            _bar.SmallChange = Tile.Height / 3;
            _bar.Maximum = Math.Max(0, ContentHeight - 1);
            ScrollBy(0);
        }

        public void ScrollBy(int distance)
        {
            int last = Math.Max(0, ContentHeight - Height);
            _bar.Value = Math.Max(0, Math.Min(_bar.Visible ? last : 0, _bar.Value + distance));
        }

        protected override void OnResize(EventArgs e) { Arrange(); base.OnResize(e); }

        // ---- Input ----

        public void Wheel(int delta) => ScrollBy(-delta * (Tile.Height + Gap) / 240);

        public bool HandleKey(Keys key)
        {
            int page = Math.Max(1, Height / (Tile.Height + Gap)) * Columns;
            switch (key)
            {
                case Keys.Left: SelectAt(_selected - 1); return true;
                case Keys.Right: SelectAt(_selected + 1); return true;
                case Keys.Up: if (_selected >= Columns) SelectAt(_selected - Columns); return true;
                case Keys.Down: if (_selected + Columns < Count) SelectAt(_selected + Columns); return true;
                case Keys.PageUp: SelectAt(_selected - page); return true;
                case Keys.PageDown: SelectAt(_selected + page); return true;
                case Keys.Home: SelectAt(0); return true;
                case Keys.End: SelectAt(Count - 1); return true;
                case Keys.Enter: OpenSelected(); return true;
            }
            return false;
        }

        public void OpenSelected()
        {
            string path = Selected;
            if (path == null) return;
            if (IsFolder(_selected)) FolderOpened?.Invoke(path); else ImageOpened?.Invoke(path);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = HitTest(e.Location);
            if (i != _hover) { _hover = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = HitTest(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0) { SelectAt(i); OpenSelected(); }
            base.OnMouseClick(e);
        }

        // ---- Thumbnails ----

        void LoadVisible()
        {
            for (int i = FirstVisible(); i < Count && _busy.Count < AtOnce; i++)
            {
                if (TileAt(i).Top > Height) return;
                if (IsFolder(i)) continue;
                string path = PathAt(i);
                if (!_thumbnails.ContainsKey(path) && !_failed.Contains(path) && !_busy.Contains(path)) LoadOne(path);
            }
        }

        async void LoadOne(string path)
        {
            int generation = _generation;
            _busy.Add(path);
            Bitmap bitmap = null;
            try { bitmap = await _load(path); }
            catch (Exception) { } // shown as a plain tile
            _busy.Remove(path);
            if (IsDisposed || generation != _generation) bitmap?.Dispose();
            else if (bitmap == null) _failed.Add(path);
            else
            {
                _thumbnails[path] = bitmap;
                _oldest.Enqueue(path);
                while (_oldest.Count > Kept) { string old = _oldest.Dequeue(); _thumbnails[old].Dispose(); _thumbnails.Remove(old); }
            }
            if (!IsDisposed) Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            if (Count == 0) TextRenderer.DrawText(g, "There are no images in this folder.", Theme.Medium, ClientRectangle, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            for (int i = FirstVisible(); i < Count; i++)
            {
                var r = TileAt(i);
                if (r.Top > Height) break;
                DrawTile(g, i, r);
            }
            if (Visible) LoadVisible();
        }

        void DrawTile(Graphics g, int i, Rectangle r)
        {
            string path = PathAt(i);
            using (var card = Theme.Rounded(r, Theme.S(8)))
            {
                using (var brush = new SolidBrush(i == _hover ? Theme.Hover : Theme.Card)) g.FillPath(brush, card);
                if (i == _selected) using (var pen = new Pen(Theme.Accent, Theme.S(2))) g.DrawPath(pen, card);
            }
            int pad = Theme.S(8), label = Theme.S(28);
            var area = new Rectangle(r.X + pad, r.Y + pad, r.Width - pad * 2, r.Height - pad - label);
            Bitmap picture;
            if (IsFolder(i))
                Icons.Draw(g, Glyph.Folder, new RectangleF(area.X + area.Width / 2f - Theme.S(36), area.Y + area.Height / 2f - Theme.S(36), Theme.S(72), Theme.S(72)), Theme.Accent);
            else if (_thumbnails.TryGetValue(path, out picture))
            {
                double scale = Math.Min(1.0 * area.Width / picture.Width, 1.0 * area.Height / picture.Height);
                int w = Math.Max(1, (int)(picture.Width * scale)), h = Math.Max(1, (int)(picture.Height * scale));
                g.DrawImage(picture, new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
            }
            else
                Icons.Draw(g, Glyph.Original, new RectangleF(area.X + area.Width / 2f - Theme.S(20), area.Y + area.Height / 2f - Theme.S(20), Theme.S(40), Theme.S(40)), Theme.Line);
            if (Ready.Contains(path))
            {
                var dot = new RectangleF(r.Right - Theme.S(28), r.Y + Theme.S(8), Theme.S(20), Theme.S(20));
                using (var brush = new SolidBrush(Theme.Good)) g.FillEllipse(brush, dot);
                using (var pen = new Pen(Color.White, Theme.S(2)))
                    g.DrawLines(pen, new[] { new PointF(dot.X + dot.Width * .28f, dot.Y + dot.Height * .52f), new PointF(dot.X + dot.Width * .44f, dot.Y + dot.Height * .68f), new PointF(dot.X + dot.Width * .73f, dot.Y + dot.Height * .34f) });
            }
            TextRenderer.DrawText(g, Path.GetFileName(path), Font, new Rectangle(r.X + pad, r.Bottom - label, r.Width - pad * 2, label), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing) { if (disposing) { _generation++; Clear(); } base.Dispose(disposing); }
    }
}
