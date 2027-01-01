using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>Shows one image or a few side by side, fitted to the window or to its width, with short messages on top.</summary>
    public sealed class ImageCanvas : Control
    {
        readonly Timer _toastTimer = new Timer { Interval = 2500 };
        List<Bitmap> _images = new List<Bitmap>();
        List<string> _messages = new List<string>();
        Bitmap _scaled;
        int _marked = -1;
        bool _fitWidth;
        int _top, _dragFrom = -1, _dragTop;
        string _toast, _busy;
        bool _choosing;
        int _areaIn = -1;
        Point _areaFrom, _areaTo;

        /// <summary>A rectangle was drawn on an image, in pixels of that image. It ends choosing.</summary>
        public event Action<int, Rectangle> AreaChosen;

        public ImageCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Theme.Back;
            Font = Theme.Normal;
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); _toast = null; Invalidate(); };
        }

        /// <summary>
        /// Sets the images from left to right. Where one is null, its message is shown in its place.
        /// The bitmaps stay the caller's to dispose, after others are set.
        /// </summary>
        public void SetImages(List<Bitmap> images, List<string> messages)
        {
            if (images.SequenceEqual(_images) && messages.SequenceEqual(_messages)) return;
            _images = images; _messages = messages;
            if (_areaIn >= images.Count) _areaIn = -1;
            DropScaled();
            ScrollTo(_top);
            Invalidate();
        }

        public List<Bitmap> Images => _images;
        public List<string> Messages => _messages;

        /// <summary>The image with a line around it, or -1.</summary>
        public int Marked { get => _marked; set { if (_marked == value) return; _marked = value; Invalidate(); } }

        public bool FitWidth { get => _fitWidth; set { _fitWidth = value; DropScaled(); ScrollTo(_top); Invalidate(); } }

        /// <summary>While true, dragging draws a rectangle on an image.</summary>
        public bool Choosing
        {
            get => _choosing;
            set { _choosing = value; _areaIn = -1; _dragFrom = -1; Cursor = value ? Cursors.Cross : Cursors.Default; Invalidate(); }
        }

        /// <summary>What is going on now, such as "Translating...", or null.</summary>
        public string Busy { get => _busy; set { if (_busy == value) return; _busy = value; Invalidate(); } }

        public string ToastText => _toast;
        public void Toast(string text) { _toast = text; _toastTimer.Stop(); _toastTimer.Start(); Invalidate(); }

        public int ScrollTop => _top;
        public int ScrollRoom => Math.Max(0, ImageSize().Height - Height);
        public void ScrollTo(int top) { top = Math.Max(0, Math.Min(ScrollRoom, top)); if (top != _top) { _top = top; Invalidate(); } }

        static int Gap => Theme.S(6);

        /// <summary>Width divided by height. A missing image gets the shape of a page.</summary>
        static double Shape(Bitmap image) => image == null ? 0.7 : (double)image.Width / image.Height;

        /// <summary>The size of all images together. They get the same height, as the pages of an open book.</summary>
        Size ImageSize()
        {
            if (_images.Count == 0 || Width < 1 || Height < 1) return Size.Empty;
            int gaps = Gap * (_images.Count - 1);
            double shapes = _images.Sum(Shape), height = Math.Max(1, Width - gaps) / shapes;
            // A small image is not blown up to the full width of a large screen.
            if (_fitWidth) height = Math.Min(height, Math.Max(Height, 1.5 * _images.Max(i => i == null ? 0 : i.Height)));
            else height = Math.Min(height, Height);
            return new Size(Math.Max(1, (int)Math.Round(shapes * height)) + gaps, Math.Max(1, (int)Math.Round(height)));
        }

        /// <summary>Where one image goes, with all of them starting at 0, 0.</summary>
        Rectangle Part(int index, Size all)
        {
            double left = 0;
            for (int i = 0; i < index; i++) left += Shape(_images[i]) * all.Height + Gap;
            int x = (int)Math.Round(left), right = index == _images.Count - 1 ? all.Width : (int)Math.Round(left + Shape(_images[index]) * all.Height);
            return new Rectangle(x, 0, Math.Max(1, right - x), all.Height);
        }

        Point Origin(Size size) => new Point((Width - size.Width) / 2, size.Height <= Height ? (Height - size.Height) / 2 : -_top);

        /// <summary>The image at a point of the control, or -1.</summary>
        public int IndexAt(Point point)
        {
            for (int i = 0; i < _images.Count; i++) if (PlaceOf(i).Contains(point)) return i;
            return -1;
        }

        /// <summary>Where an image is in the control now.</summary>
        public Rectangle PlaceOf(int index)
        {
            var size = ImageSize();
            var part = Part(index, size);
            part.Offset(Origin(size));
            return part;
        }

        /// <summary>The rectangle being drawn, in the control and within its image.</summary>
        Rectangle Area() => Rectangle.Intersect(PlaceOf(_areaIn), Rectangle.FromLTRB(Math.Min(_areaFrom.X, _areaTo.X), Math.Min(_areaFrom.Y, _areaTo.Y), Math.Max(_areaFrom.X, _areaTo.X), Math.Max(_areaFrom.Y, _areaTo.Y)));

        void DropScaled() { _scaled?.Dispose(); _scaled = null; }

        protected override void OnResize(EventArgs e) { DropScaled(); ScrollTo(_top); base.OnResize(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (_choosing)
            {
                int index = IndexAt(e.Location);
                _areaIn = e.Button == MouseButtons.Left && index >= 0 && _images[index] != null ? index : -1;
                _areaFrom = _areaTo = e.Location;
                Invalidate();
            }
            else if (e.Button == MouseButtons.Left && ScrollRoom > 0) { _dragFrom = e.Y; _dragTop = _top; }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e) 
        {
            if (_areaIn >= 0) { _areaTo = e.Location; Invalidate(); }
            else if (_dragFrom >= 0) ScrollTo(_dragTop + _dragFrom - e.Y);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) 
        {
            _dragFrom = -1;
            if (_areaIn >= 0)
            {
                _areaTo = e.Location;
                int index = _areaIn;
                var area = Area();
                _areaIn = -1;
                Invalidate();
                // A click, or a twitch of the hand, is not a rectangle yet.
                if (index < _images.Count && _images[index] != null && area.Width >= Theme.S(8) && area.Height >= Theme.S(8))
                {
                    var place = PlaceOf(index);
                    double scale = (double)_images[index].Height / place.Height;
                    var inImage = Rectangle.Intersect(new Rectangle(Point.Empty, _images[index].Size), Rectangle.FromLTRB(
                        (int)((area.Left - place.Left) * scale), (int)((area.Top - place.Top) * scale), (int)Math.Ceiling((area.Right - place.Left) * scale), (int)Math.Ceiling((area.Bottom - place.Top) * scale)));
                    Choosing = false;
                    AreaChosen?.Invoke(index, inImage);
                }
            }
            base.OnMouseUp(e);
        }


        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var size = ImageSize();
            if (!size.IsEmpty)
            {
                var origin = Origin(size);
                // Scaling well is slow, so it is done once and kept while the images are scrolled.
                if (_scaled == null && (long)size.Width * size.Height < 60000000)
                {
                    _scaled = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var draw = Graphics.FromImage(_scaled))
                    {
                        draw.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        draw.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        DrawImages(draw, size, Point.Empty);
                    }
                }
                if (_scaled != null) g.DrawImage(_scaled, new Rectangle(origin, size)); else DrawImages(g, size, origin);
                for (int i = 0; i < _images.Count; i++)
                {
                    var part = Part(i, size);
                    part.Offset(origin);
                    if (_images[i] == null && _messages[i] != null)
                        TextRenderer.DrawText(g, _messages[i], Theme.Medium, Rectangle.Inflate(Rectangle.Intersect(part, ClientRectangle), -Theme.S(16), 0), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    if (i == _marked && _images.Count > 1)
                        using (var pen = new Pen(Theme.Accent, Theme.S(3))) g.DrawRectangle(pen, Rectangle.Inflate(part, -Theme.S(1), -Theme.S(1)));
                }
                if (_areaIn >= 0)
                {
                    var area = Area();
                    using (var brush = new SolidBrush(Color.FromArgb(50, Theme.Accent))) g.FillRectangle(brush, area);
                    using (var pen = new Pen(Theme.Accent, Theme.S(2))) g.DrawRectangle(pen, area);
                }
                if (ScrollRoom > 0)
                {
                    float length = Math.Max(Theme.S(30), Height * (float)Height / size.Height), at = (Height - length) * _top / ScrollRoom;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var path = Theme.Rounded(new RectangleF(Width - Theme.S(9), at, Theme.S(5), length), Theme.S(3)))
                    using (var brush = new SolidBrush(Color.FromArgb(150, 150, 155, 165))) g.FillPath(brush, path);
                }
            }
            if (_busy != null) Pill(g, _busy, false);
            if (_toast != null) Pill(g, _toast, true);
        }

        void DrawImages(Graphics g, Size size, Point origin)
        {
            for (int i = 0; i < _images.Count; i++)
            {
                if (_images[i] == null) continue;
                var part = Part(i, size);
                part.Offset(origin);
                g.DrawImage(_images[i], part);
            }
        }

        void Pill(Graphics g, string text, bool centred)
        {
            var size = TextRenderer.MeasureText(text, Font, new Size(Math.Max(100, Width - Theme.S(80)), 0), TextFormatFlags.WordBreak);
            size.Width += Theme.S(28); size.Height += Theme.S(14);
            var box = new Rectangle(centred ? (Width - size.Width) / 2 : Theme.S(14), Height - size.Height - Theme.S(centred ? 40 : 14), size.Width, size.Height);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Rounded(box, Theme.S(14)))
            using (var brush = new SolidBrush(Color.FromArgb(225, 30, 31, 35))) g.FillPath(brush, path);
            TextRenderer.DrawText(g, text, Font, Rectangle.Inflate(box, -Theme.S(12), 0), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing) { if (disposing) { DropScaled(); _toastTimer.Dispose(); } base.Dispose(disposing); }
    }
}
