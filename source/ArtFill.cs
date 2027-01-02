using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>Draws what could have been behind a removed part of a picture.</summary>
    public interface IArtFill
    {
        /// <summary>Takes a picture of Size by Size as red, then green, then blue from 0 to 1, and where to fill it. Returns it filled, in the same form.</summary>
        float[] Fill(float[] picture, bool[] where);
    }

    /// <summary>Takes text off a drawing, in parts of the size that the model works with.</summary>
    static class ArtFill
    {
        public const int Size = 512;
        const int Longest = 380;

        /// <param name="boxes">The text to remove.</param>
        /// <param name="others">Text that is still there and will be removed too, so that it is not taken for part of the drawing.</param>
        /// <param name="only">Which pixels in the boxes are the text, or null for all of them.</param>
        public static void Remove(Pixels pixels, IList<Rectangle> boxes, IList<Rectangle> others, IArtFill model, Func<int, int, bool> only = null)
        {
            var all = new Rectangle(0, 0, pixels.Width, pixels.Height);
            var rest = boxes.Select(b => Rectangle.Intersect(b, all)).Where(b => b.Width > 0 && b.Height > 0).SelectMany(Divide).ToList();
            var unknown = new List<Rectangle>(rest);
            foreach (var box in rest)
            {
                // Lines close to each other are filled together, since there is no drawing to see between them.
                int side = Math.Max(Size, (int)(Math.Max(box.Width, box.Height) * 1.5));
                var window = new Rectangle(Place(box.X + box.Width / 2, side, pixels.Width), Place(box.Y + box.Height / 2, side, pixels.Height), side, side);
                if (!unknown.Contains(box)) continue;
                var now = rest.Where(b => unknown.Contains(b) && Rectangle.Inflate(window, -side / 10, -side / 10).Contains(b) || b == box).Distinct().ToList();
                FillWindow(pixels, window, now, unknown.Where(b => b.IntersectsWith(window)).ToList(), others.Where(b => b.IntersectsWith(window)).ToList(), model, only);
                foreach (var done in now) unknown.RemoveAll(b => b == done);
            }
        }

        /// <summary>The start of a window of this size around a point, inside the picture where it fits.</summary>
        static int Place(int middle, int side, int length) => side >= length ? (length - side) / 2 : Math.Max(0, Math.Min(length - side, middle - side / 2));

        static IEnumerable<Rectangle> Divide(Rectangle box)
        {
            int across = (int)Math.Ceiling(box.Width / (double)Longest), down = (int)Math.Ceiling(box.Height / (double)Longest);
            // A large area is better filled at once, from a smaller version, than in parts that have nothing around them.
            if (Math.Min(box.Width, box.Height) > Longest) across = down = 1;
            for (int y = 0; y < down; y++)
                for (int x = 0; x < across; x++)
                    yield return Rectangle.FromLTRB(box.X + box.Width * x / across, box.Y + box.Height * y / down, box.X + box.Width * (x + 1) / across, box.Y + box.Height * (y + 1) / down);
        }

        static void FillWindow(Pixels pixels, Rectangle window, List<Rectangle> now, List<Rectangle> unknown, List<Rectangle> others, IArtFill model, Func<int, int, bool> only)
        {
            const int Area = Size * Size;
            float scale = window.Width / (float)Size;
            var picture = new float[Area * 3]; var where = new bool[Area];
            bool grey = true;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int p = y * Size + x, left = window.X + (int)(x * scale), top = window.Y + (int)(y * scale), right = Math.Max(left + 1, window.X + (int)((x + 1) * scale)), bottom = Math.Max(top + 1, window.Y + (int)((y + 1) * scale));
                    int r = 0, g = 0, b = 0, n = 0;
                    for (int sy = top; sy < bottom; sy++)
                        for (int sx = left; sx < right; sx++)
                        {
                            var c = pixels.Painted(Mirror(sx, pixels.Width), Mirror(sy, pixels.Height));
                            r += c.R; g += c.G; b += c.B; n++;
                        }
                    picture[p] = r / 255f / n; picture[p + Area] = g / 255f / n; picture[p + 2 * Area] = b / 255f / n;
                    if (Math.Abs(r - g) > 14 * n || Math.Abs(b - g) > 14 * n) grey = false;
                    var spot = Rectangle.FromLTRB(Mirror(left, pixels.Width), Mirror(top, pixels.Height), Mirror(left, pixels.Width) + right - left, Mirror(top, pixels.Height) + bottom - top);
                    where[p] = others.Any(u => u.IntersectsWith(spot)) || unknown.Any(u => u.IntersectsWith(spot)) && (only == null || Any(spot, only));
                }
            var filled = model.Fill(picture, where);
            foreach (var box in now)
                for (int y = box.Top; y < box.Bottom; y++)
                    for (int x = box.Left; x < box.Right; x++)
                    {
                        if (only != null && !only(x, y)) continue;
                        float fx = (x - window.X + 0.5f) / scale - 0.5f, fy = (y - window.Y + 0.5f) / scale - 0.5f;
                        int red = At(filled, 0, fx, fy), green = At(filled, Area, fx, fy), blue = At(filled, 2 * Area, fx, fy);
                        if (grey) red = green = blue = (red + green + blue) / 3;
                        pixels.Paint(x, y, Color.FromArgb(red, green, blue));
                    }
        }

        static bool Any(Rectangle spot, Func<int, int, bool> only)
        {
            for (int y = spot.Top; y < spot.Bottom; y++)
                for (int x = spot.Left; x < spot.Right; x++) if (only(x, y)) return true;
            return false;
        }

        static int At(float[] filled, int from, float x, float y)
        {
            x = Math.Max(0, Math.Min(Size - 1.001f, x)); y = Math.Max(0, Math.Min(Size - 1.001f, y));
            int left = (int)x, top = (int)y, p = from + top * Size + left;
            float dx = x - left, dy = y - top;
            return Math.Max(0, Math.Min(255, (int)(((filled[p] * (1 - dx) + filled[p + 1] * dx) * (1 - dy) + (filled[p + Size] * (1 - dx) + filled[p + Size + 1] * dx) * dy) * 255 + 0.5f)));
        }

        /// <summary>A place past the edge shows the picture mirrored.</summary>
        static int Mirror(int i, int length)
        {
            if (length == 1) return 0;
            int turn = 2 * (length - 1);
            i = (i % turn + turn) % turn;
            return i < length ? i : turn - i;
        }
    }

    /// <summary>Fills in with the colours from around, without a model. Good enough between letters, and not for a large area.</summary>
    sealed class SoftFill : IArtFill
    {
        public float[] Fill(float[] picture, bool[] where)
        {
            var result = (float[])picture.Clone();
            for (int channel = 0; channel < 3; channel++) Fill(result, channel * ArtFill.Size * ArtFill.Size, where);
            return result;
        }

        /// <summary>Each level has half the size, and averages what is known. What is unknown then comes from the finest level that knows it.</summary>
        static void Fill(float[] all, int from, bool[] where)
        {
            var values = new List<float[]>(); var weights = new List<float[]>(); int size = ArtFill.Size;
            values.Add(where.Select((u, i) => u ? 0 : all[from + i]).ToArray()); weights.Add(where.Select(u => u ? 0f : 1f).ToArray());
            for (int n = size / 2; n >= 1; n /= 2)
            {
                float[] v = values[values.Count - 1], w = weights[weights.Count - 1], nv = new float[n * n], nw = new float[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        int p = (y * 2) * n * 2 + x * 2, d = n * 2; float sum = w[p] + w[p + 1] + w[p + d] + w[p + d + 1];
                        if (sum <= 0) continue;
                        nv[y * n + x] = (v[p] * w[p] + v[p + 1] * w[p + 1] + v[p + d] * w[p + d] + v[p + d + 1] * w[p + d + 1]) / sum; nw[y * n + x] = Math.Min(1, sum);
                    }
                values.Add(nv); weights.Add(nw);
            }
            for (int level = values.Count - 2; level >= 0; level--)
            {
                int n = size >> level, half = n / 2; float[] v = values[level], w = weights[level], up = values[level + 1];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        int i = y * n + x; if (w[i] >= 1) continue;
                        float fx = Math.Max(0, Math.Min(half - 1, x / 2f - 0.25f)), fy = Math.Max(0, Math.Min(half - 1, y / 2f - 0.25f));
                        int l = (int)fx, t = (int)fy, r = Math.Min(half - 1, l + 1), b = Math.Min(half - 1, t + 1); fx -= l; fy -= t;
                        float coarse = (up[t * half + l] * (1 - fx) + up[t * half + r] * fx) * (1 - fy) + (up[b * half + l] * (1 - fx) + up[b * half + r] * fx) * fy;
                        v[i] = v[i] * w[i] + coarse * (1 - w[i]);
                    }
            }
            for (int i = 0; i < where.Length; i++) if (where[i]) all[from + i] = values[0][i];
        }
    }
}
