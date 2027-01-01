using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace ImageTranslate
{
    /// <summary>A copy of the pixels, taken before anything is painted. What is painted here only shows after Commit.</summary>
    sealed class Pixels
    {
        readonly byte[] _data, _painted;
        readonly int _stride;
        public readonly int Width, Height;

        public Pixels(Bitmap bitmap)
        {
            Width = bitmap.Width; Height = bitmap.Height;
            var bits = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            _stride = bits.Stride;
            _data = new byte[_stride * Height];
            Marshal.Copy(bits.Scan0, _data, 0, _data.Length);
            bitmap.UnlockBits(bits);
            _painted = (byte[])_data.Clone();
        }

        public void Paint(int x, int y, Color c)
        {
            int i = y * _stride + x * 4;
            _painted[i] = c.B; _painted[i + 1] = c.G; _painted[i + 2] = c.R;
        }

        public Color Painted(int x, int y)
        {
            int i = y * _stride + x * 4;
            return Color.FromArgb(_painted[i + 2], _painted[i + 1], _painted[i]);
        }

        public void Commit(Bitmap bitmap)
        {
            var bits = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            Marshal.Copy(_painted, 0, bits.Scan0, _painted.Length);
            bitmap.UnlockBits(bits);
        }

        /// <summary>True when the pixel, which must be inside the image, has about this colour.</summary>
        public bool IsNear(int x, int y, Color c)
        {
            int i = y * _stride + x * 4;
            return Math.Abs(_data[i] - c.B) + Math.Abs(_data[i + 1] - c.G) + Math.Abs(_data[i + 2] - c.R) <= Near;
        }
        const int Near = 60;

        Color At(int x, int y)
        {
            x = Math.Max(0, Math.Min(Width - 1, x)); y = Math.Max(0, Math.Min(Height - 1, y));
            int i = y * _stride + x * 4;
            return Color.FromArgb(_data[i + 2], _data[i + 1], _data[i]);
        }

        /// <summary>The colour that the pixel, which must be inside the image, had at first.</summary>
        public Color Original(int x, int y) => At(x, y);

        /// <summary>How far the pixel is from one colour to the other, from 0 to 1.</summary>
        public float Part(int x, int y, Color from, Color to)
        {
            int i = y * _stride + x * 4, r = to.R - from.R, g = to.G - from.G, b = to.B - from.B, size = r * r + g * g + b * b;
            return size == 0 ? 0 : Math.Max(0, Math.Min(1, ((_data[i + 2] - from.R) * r + (_data[i + 1] - from.G) * g + (_data[i] - from.B) * b) / (float)size));
        }

        /// <summary>The colour of letters that were painted over: that of the pixels which changed most.</summary>
        public Color Removed(IEnumerable<Rectangle> boxes)
        {
            var changes = new List<KeyValuePair<int, Color>>();
            foreach (var r in boxes.Select(b => Rectangle.Intersect(b, new Rectangle(0, 0, Width, Height))))
            {
                int step = Math.Max(1, (int)Math.Sqrt(r.Width * (double)r.Height / 10000));
                for (int y = r.Top; y < r.Bottom; y += step)
                    for (int x = r.Left; x < r.Right; x += step) changes.Add(new KeyValuePair<int, Color>(Distance(At(x, y), Painted(x, y)), At(x, y)));
            }
            return changes.Count == 0 ? Color.Black : Median(changes.OrderByDescending(c => c.Key).Take(Math.Max(1, changes.Count / 10)).Select(c => c.Value).ToList());
        }

        public static bool IsLight(Color c) => Light(c) > 128;

        /// <summary>The usual colour along the edge of the box, where there is background and no text.</summary>
        public Color Around(RectangleF box)
        {
            var edge = new List<Color>();
            var r = Rectangle.Round(box);
            for (int n = 0; n < 100; n++)
            {
                int x = r.Left + r.Width * n / 100, y = r.Top + r.Height * n / 100;
                edge.Add(At(x, r.Top)); edge.Add(At(x, r.Bottom - 1));
                edge.Add(At(r.Left, y)); edge.Add(At(r.Right - 1, y));
            }
            return Median(edge);
        }

        /// <summary>The colour that covers most of the box.</summary>
        public Color Main(RectangleF box) =>
            Median(Inside(box).GroupBy(c => (c.R >> 5) << 10 | (c.G >> 5) << 5 | c.B >> 5).OrderByDescending(g => g.Count()).First().ToList());

        /// <summary>True when the edge of the box is all background.</summary>
        public bool IsPlain(RectangleF box, Color back)
        {
            var r = Rectangle.Round(box);
            for (int x = r.Left; x < r.Right; x++)
                if (Distance(At(x, r.Top), back) > Near || Distance(At(x, r.Bottom - 1), back) > Near) return false;
            for (int y = r.Top; y < r.Bottom; y++)
                if (Distance(At(r.Left, y), back) > Near || Distance(At(r.Right - 1, y), back) > Near) return false;
            return true;
        }

        /// <summary>The colour of the original letters: the pixels that differ most from the background.</summary>
        public Color Ink(RectangleF box, Color back)
        {
            var inside = Inside(box);
            var ink = Median(inside.OrderByDescending(c => Distance(c, back)).Take(Math.Max(1, inside.Count / 20)).ToList());
            if (Math.Abs(Light(ink) - Light(back)) > 70) return ink;
            return Light(back) > 128 ? Color.Black : Color.White;
        }

        /// <summary>At most about 10,000 pixels, spread over the box.</summary>
        List<Color> Inside(RectangleF box)
        {
            var r = Rectangle.Round(box);
            int step = Math.Max(1, (int)Math.Sqrt(r.Width * (double)r.Height / 10000));
            var inside = new List<Color> { At(r.Left, r.Top) };
            for (int y = r.Top; y < r.Bottom; y += step)
                for (int x = r.Left; x < r.Right; x += step) inside.Add(At(x, y));
            return inside;
        }

        static double Light(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        static int Distance(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

        public static Color Median(List<Color> colors)
        {
            int middle = colors.Count / 2;
            return Color.FromArgb(colors.Select(c => (int)c.R).OrderBy(v => v).ElementAt(middle),
                colors.Select(c => (int)c.G).OrderBy(v => v).ElementAt(middle),
                colors.Select(c => (int)c.B).OrderBy(v => v).ElementAt(middle));
        }
    }
}
