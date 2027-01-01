using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>The plain area that a piece of text sits on, such as a speech bubble, in its own shape.</summary>
    sealed class Bubble
    {
        /// <summary>The part of the image that Shape and Letters describe, row by row.</summary>
        public Rectangle Window;
        public Color Back;
        /// <summary>The background itself, without the letters.</summary>
        public bool[] Area;
        /// <summary>Where new text may go.</summary>
        public bool[] Shape;
        /// <summary>The original letters, to be painted over.</summary>
        public bool[] Letters;
        /// <summary>True for a closed shape. False for part of a larger plain area, such as the page itself.</summary>
        public bool Closed;

        /// <summary>Finds the shape around block i, or null when the text is not on a plain background.</summary>
        public static Bubble Find(Pixels pixels, IList<TextBlock> blocks, IList<RectangleF> boxes, int i)
        {
            Color around = pixels.Around(boxes[i]);
            return Find(pixels, blocks, boxes, i, around) ?? Find(pixels, blocks, boxes, i, pixels.Main(boxes[i]));
        }

        static Bubble Find(Pixels pixels, IList<TextBlock> blocks, IList<RectangleF> boxes, int i, Color back)
        {
            float glyph = (float)blocks[i].GlyphSize, reach = Math.Max(boxes[i].Width, boxes[i].Height) * 2.5f;
            var window = Rectangle.Intersect(new Rectangle(0, 0, pixels.Width, pixels.Height), Rectangle.Round(RectangleF.Inflate(boxes[i], reach, reach)));
            int w = window.Width, h = window.Height;
            if (w < 3 || h < 3) return null;
            var plain = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) plain[y * w + x] = pixels.IsNear(window.X + x, window.Y + y, back);

            var lines = blocks[i].Lines.Select(l => Local(RectangleF.FromLTRB((float)l.Left, (float)l.Top, (float)l.Right, (float)l.Bottom), window)).Where(r => r.Width > 0 && r.Height > 0).ToList();
            var box = Local(boxes[i], window);
            if (lines.Count == 0) return null;

            float[] room = null;
            bool[] open = null;
            // Many bubbles have a small gap in their outline. When the area runs out through one, try again without the narrow passages.
            foreach (float gap in new[] { 0, 0.08f, 0.16f, 0.3f })
            {
                bool[] area;
                if (gap == 0) area = Flood(plain, w, h, lines);
                else
                {
                    if (room == null) room = Room(plain, w, h, false);
                    float narrow = Math.Max(1.5f, glyph * gap);
                    area = Widen(Flood(room.Select(d => d > narrow).ToArray(), w, h, lines), plain, w, h, (int)Math.Ceiling(narrow) + 1);
                }
                var letters = FillLetters(area, w, h, lines, box, glyph, boxes.Where((b, n) => n != i).Select(b => Local(b, window)).ToList());
                if (!Covers(area, letters, w, lines)) { if (gap == 0) return null; break; }
                // What is left after leaving out the narrow passages must really hold all of the text.
                if (gap > 0 && !Covers(area, letters, w, lines, 0.96)) break;
                if (gap == 0) open = area;
                if (!IsClosed(area, letters, window, pixels, boxes) || !AddSmall(area, letters, w, h, glyph, box, Enumerable.Range(0, boxes.Count).Where(n => n != i).Select(n => Local(boxes[n], window)).ToList())) continue;
                return Make(area, letters, true, window, back, boxes, i, glyph);
            }

            // Part of something larger: use the plain area close to the text.
            float near = Math.Max(glyph, Math.Max(boxes[i].Width, boxes[i].Height) * 0.6f);
            var close = Local(RectangleF.Inflate(boxes[i], near, near), window);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (!close.Contains(x, y)) open[y * w + x] = false;
            var inside = FillLetters(open, w, h, lines, box, glyph, boxes.Where((b, n) => n != i).Select(b => Local(b, window)).ToList());
            if (!Covers(open, inside, w, lines)) return null;
            // Letters can run into the drawing around them, so everything in the lines goes.
            foreach (var r in lines)
                for (int y = r.Top; y < r.Bottom; y++)
                    for (int x = r.Left; x < r.Right; x++)
                        if (!open[y * w + x]) inside[y * w + x] = true;
            return Make(open, inside, false, window, back, boxes, i, glyph);
        }

        /// <summary>Whether the background goes on at some distance from the text.</summary>
        public bool IsPlainAround(TextBlock block)
        {
            float glyph = (float)block.GlyphSize;
            Func<float, List<RectangleF>> wider = by => block.Lines.Select(l => RectangleF.FromLTRB((float)l.Left - by, (float)l.Top - by, (float)l.Right + by, (float)l.Bottom + by)).ToList();
            List<RectangleF> near = wider(glyph * 0.3f), far = wider(glyph * 0.9f);
            int all = 0, plain = 0, step = Math.Max(1, (int)(glyph / 20));
            for (int y = 0; y < Window.Height; y += step)
                for (int x = 0; x < Window.Width; x += step)
                {
                    float px = Window.X + x, py = Window.Y + y;
                    if (!far.Any(r => r.Contains(px, py)) || near.Any(r => r.Contains(px, py))) continue;
                    all++;
                    if (Area[y * Window.Width + x]) plain++;
                }
            return all == 0 || plain > all * 0.9;
        }

        /// <summary>Paints over the letters, with the background around them carried on inwards.</summary>
        public void Clear(Pixels pixels)
        {
            int w = Window.Width, h = Window.Height;
            var known = new bool[w * h];
            for (int p = 0; p < known.Length; p++) known[p] = Area[p] && !Letters[p];
            var edge = new List<int>();
            for (int p = 0; p < known.Length; p++) if (Letters[p]) edge.Add(p);
            while (edge.Count > 0)
            {
                var done = new List<int>(); var rest = new List<int>();
                foreach (int p in edge)
                {
                    int x = p % w, y = p / w, n = 0, red = 0, green = 0, blue = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || !known[ny * w + nx]) continue;
                            var c = pixels.Painted(Window.X + nx, Window.Y + ny);
                            red += c.R; green += c.G; blue += c.B; n++;
                        }
                    if (n == 0) { rest.Add(p); continue; }
                    pixels.Paint(Window.X + x, Window.Y + y, Color.FromArgb((red + n / 2) / n, (green + n / 2) / n, (blue + n / 2) / n));
                    done.Add(p);
                }
                foreach (int p in done) known[p] = true;
                if (done.Count == 0)
                {
                    foreach (int p in rest) pixels.Paint(Window.X + p % w, Window.Y + p / w, Back);
                    break;
                }
                edge = rest;
            }
        }

        static Bubble Make(bool[] area, bool[] letters, bool closed, Rectangle window, Color back, IList<RectangleF> boxes, int i, float glyph)
        {
            int w = window.Width, h = window.Height;
            var shape = new bool[w * h];
            // Several pieces of text can share one bubble. Each gets the part that is closest to it.
            var others = boxes.Where((b, n) => n != i && b.Width > 0 && b.IntersectsWith(window)).ToArray();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (area[y * w + x] || letters[y * w + x])
                    {
                        float px = window.X + x + 0.5f, py = window.Y + y + 0.5f, own = Away(boxes[i], px, py);
                        shape[y * w + x] = others.All(o => own <= Away(o, px, py));
                    }
            // Around letters, a photo or JPEG has traces that are close to the background, but not the same.
            var wide = Widen(letters, area, w, h, Math.Max(1, Math.Min(8, (int)(glyph * 0.25f))));
            return new Bubble { Window = window, Back = back, Shape = shape, Letters = wide, Area = area, Closed = closed };
        }

        static Rectangle Local(RectangleF r, Rectangle window)
        {
            var all = Rectangle.FromLTRB((int)Math.Floor(r.Left) - window.X, (int)Math.Floor(r.Top) - window.Y, (int)Math.Ceiling(r.Right) - window.X, (int)Math.Ceiling(r.Bottom) - window.Y);
            return Rectangle.Intersect(all, new Rectangle(0, 0, window.Width, window.Height));
        }

        static float Away(RectangleF r, float x, float y)
        {
            float dx = Math.Max(0, Math.Max(r.Left - x, x - r.Right)), dy = Math.Max(0, Math.Max(r.Top - y, y - r.Bottom));
            return dx * dx + dy * dy;
        }

        /// <summary>Everything that connects to a true pixel in one of the rectangles.</summary>
        static bool[] Flood(bool[] allowed, int w, int h, IEnumerable<Rectangle> from)
        {
            var found = new bool[w * h];
            var next = new Stack<int>();
            foreach (var r in from)
                for (int y = r.Top; y < r.Bottom; y++)
                    for (int x = r.Left; x < r.Right; x++) Visit(y * w + x, allowed, found, next);
            Spread(allowed, found, next, w, h);
            return found;
        }

        static void Visit(int p, bool[] allowed, bool[] found, Stack<int> next)
        {
            if (allowed[p] && !found[p]) { found[p] = true; next.Push(p); }
        }

        static void Spread(bool[] allowed, bool[] found, Stack<int> next, int w, int h, Action<int> each = null)
        {
            while (next.Count > 0)
            {
                int p = next.Pop(), x = p % w;
                each?.Invoke(p);
                if (x > 0) Visit(p - 1, allowed, found, next);
                if (x < w - 1) Visit(p + 1, allowed, found, next);
                if (p >= w) Visit(p - w, allowed, found, next);
                if (p < w * (h - 1)) Visit(p + w, allowed, found, next);
            }
        }

        /// <summary>The area with a border of this many pixels added, as far as that border is allowed.</summary>
        static bool[] Widen(bool[] area, bool[] allowed, int w, int h, int steps)
        {
            var result = (bool[])area.Clone();
            var edge = Enumerable.Range(0, area.Length).Where(p => area[p]).ToList();
            for (int n = 0; n < steps; n++)
            {
                var next = new Stack<int>();
                foreach (int p in edge)
                {
                    int x = p % w;
                    if (x > 0) Visit(p - 1, allowed, result, next);
                    if (x < w - 1) Visit(p + 1, allowed, result, next);
                    if (p >= w) Visit(p - w, allowed, result, next);
                    if (p < w * (h - 1)) Visit(p + w, allowed, result, next);
                }
                edge = next.ToList();
            }
            return result;
        }

        /// <summary>The distance from each true pixel to the nearest false one, in pixels.</summary>
        /// <param name="edge">Whether the edge of the window counts as false.</param>
        public static float[] Room(bool[] area, int w, int h, bool edge)
        {
            const float Diagonal = 1.414f;
            // One more pixel on every side, so that the edges need no special care.
            int wide = w + 2;
            var all = new float[wide * (h + 2)];
            if (!edge)
                for (int p = 0; p < all.Length; p++)
                    if (p < wide || p >= wide * (h + 1) || p % wide == 0 || p % wide == wide - 1) all[p] = 1e6f;
            for (int y = 0; y < h; y++)
                for (int x = 0, p = (y + 1) * wide + 1; x < w; x++, p++)
                    if (area[y * w + x]) all[p] = Math.Min(Math.Min(all[p - 1], all[p - wide]) + 1, Math.Min(all[p - wide - 1], all[p - wide + 1]) + Diagonal);
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1, p = (y + 1) * wide + w; x >= 0; x--, p--)
                    if (area[y * w + x]) all[p] = Math.Min(all[p], Math.Min(Math.Min(all[p + 1], all[p + wide]) + 1, Math.Min(all[p + wide + 1], all[p + wide - 1]) + Diagonal));
            var d = new float[w * h];
            for (int y = 0; y < h; y++) Array.Copy(all, (y + 1) * wide + 1, d, y * w, w);
            return d;
        }

        /// <summary>The holes in the area: groups of pixels that it encloses.</summary>
        static List<List<int>> Holes(bool[] area, int w, int h)
        {
            var free = area.Select(a => !a).ToArray();
            var outside = Flood(free, w, h, new[] { new Rectangle(0, 0, w, 1), new Rectangle(0, h - 1, w, 1), new Rectangle(0, 0, 1, h), new Rectangle(w - 1, 0, 1, h) });
            var holes = new List<List<int>>();
            var next = new Stack<int>();
            for (int p = 0; p < free.Length; p++)
            {
                if (!free[p] || outside[p]) continue;
                var hole = new List<int>();
                Visit(p, free, outside, next);
                Spread(free, outside, next, w, h, hole.Add);
                holes.Add(hole);
            }
            return holes;
        }

        static Rectangle Bounds(List<int> pixels, int w)
        {
            int left = int.MaxValue, right = 0;
            foreach (int p in pixels) { int x = p % w; if (x < left) left = x; if (x > right) right = x; }
            return Rectangle.FromLTRB(left, pixels.Min() / w, right + 1, pixels.Max() / w + 1);
        }

        static bool[] FillLetters(bool[] area, int w, int h, List<Rectangle> lines, Rectangle box, float glyph, List<Rectangle> others)
        {
            var letters = new bool[w * h];
            int pad = (int)(glyph * 0.35f);
            var reach = Rectangle.Inflate(box, pad, pad);
            foreach (var hole in Holes(area, w, h))
            {
                var size = Bounds(hole, w);
                if (!size.IntersectsWith(box) || others.Any(o => o.Contains(size))) continue;
                // A letter can touch a drawing in the bubble. Then only the part in the text box goes.
                bool letter = reach.Contains(size) || size.Width < glyph * 1.5f && size.Height < glyph * 1.5f;
                foreach (int p in hole)
                    if (letter || box.Contains(p % w, p / w)) letters[p] = true;
            }
            // Letters that touch the outline are no holes. They do have background on all four sides, unlike the outline.
            var left = new int[h]; var right = new int[h]; var top = new int[w]; var bottom = new int[w];
            for (int y = 0; y < h; y++) { left[y] = w; right[y] = -1; }
            for (int x = 0; x < w; x++) { top[x] = h; bottom[x] = -1; }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (area[y * w + x])
                    {
                        if (x < left[y]) left[y] = x;
                        right[y] = x;
                        if (y < top[x]) top[x] = y;
                        bottom[x] = y;
                    }
            foreach (var r in lines)
                for (int y = r.Top; y < r.Bottom; y++)
                    for (int x = r.Left; x < r.Right; x++)
                        if (!area[y * w + x] && x > left[y] && x < right[y] && y > top[x] && y < bottom[x]) letters[y * w + x] = true;
            return letters;
        }

        /// <summary>Adds marks close to the text that were not read, such as small kana. Drawings stay.</summary>
        /// <returns>False when there is so much more in the area that it is a drawing itself.</returns>
        static bool AddSmall(bool[] area, bool[] letters, int w, int h, float glyph, Rectangle box, List<Rectangle> others)
        {
            var close = Rectangle.Inflate(box, (int)glyph, (int)glyph);
            var marks = new List<List<int>>();
            int more = 0;
            foreach (var hole in Holes(area, w, h))
            {
                var size = Bounds(hole, w);
                if (letters[hole[0]] || others.Any(o => o.IntersectsWith(size))) continue;
                if (close.Contains(size) && size.Width < glyph * 1.4f && size.Height < glyph * 1.4f) marks.Add(hole);
                else if (hole.Count > 6) more++;
            }
            if (more > 12) return false;
            foreach (var hole in marks)
                foreach (int p in hole) letters[p] = true;
            return true;
        }

        /// <summary>True when the text really is on this area, and not on a drawing with some of the same colour.</summary>
        static bool Covers(bool[] area, bool[] letters, int w, List<Rectangle> lines, double least = 0.85)
        {
            int all = 0, plain = 0, covered = 0;
            foreach (var r in lines)
                for (int y = r.Top; y < r.Bottom; y++)
                    for (int x = r.Left; x < r.Right; x++)
                    {
                        all++;
                        if (area[y * w + x]) plain++;
                        if (area[y * w + x] || letters[y * w + x]) covered++;
                    }
            return plain > all * 0.2 && covered > all * least;
        }

        static bool IsClosed(bool[] area, bool[] letters, Rectangle window, Pixels pixels, IList<RectangleF> boxes)
        {
            int w = window.Width, h = window.Height, count = 0, left = w, top = h, right = -1, bottom = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (area[y * w + x] || letters[y * w + x])
                    {
                        count++;
                        if (x < left) left = x; if (x > right) right = x;
                        if (y < top) top = y; if (y > bottom) bottom = y;
                    }
            if (count == 0) return false;
            // Running on past the window means that it is large. At the edge of the image it is only cut off.
            if (left == 0 && window.Left > 0 || top == 0 && window.Top > 0 || right == w - 1 && window.Right < pixels.Width || bottom == h - 1 && window.Bottom < pixels.Height) return false;
            var found = new RectangleF(window.X + left, window.Y + top, right - left + 1, bottom - top + 1);
            float text = boxes.Where(b => b.Width > 0 && found.Contains(b.X + b.Width / 2, b.Y + b.Height / 2)).Sum(b => b.Width * b.Height);
            return count > found.Width * found.Height * 0.5f && count < text * 14 && count < pixels.Width * (double)pixels.Height * 0.6;
        }
    }
}
