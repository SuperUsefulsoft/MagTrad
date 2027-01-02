using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>How a sound effect was drawn: its colours, outlines and shape. Measured from the picture, so that the translation can be drawn the same way.</summary>
    sealed class EffectLook
    {
        public struct Layer { public Color Color; public float Width; }

        /// <summary>The colour of the letters at their top and at their bottom.</summary>
        public Color Top, Bottom;
        /// <summary>The outlines, from the outside to the letters.</summary>
        public List<Layer> Outlines = new List<Layer>();
        /// <summary>The thickness of the strokes, as a part of the height of the letters.</summary>
        public float Weight;
        /// <summary>How much of the edges has notches, and whether that is so much that they are torn or jagged.</summary>
        public double Torn;
        public bool Rough => Torn > 0.3;
        /// <summary>The effect runs from top to bottom.</summary>
        public bool Down;
        /// <summary>Where it starts and ends along its direction.</summary>
        public float From, To;
        /// <summary>The two edges along it, as a + b*u + c*u*u with u from 0 to 1.</summary>
        public double[] Upper, Lower;

        static int Distance(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        const int Near = 90;
        const float Margin = 0.14f; // enough for a box of the model that is a tenth too small

        /// <param name="letters">How many letters the original has.</param>
        /// <returns>Null when the lettering cannot be told from the drawing.</returns>
        public static EffectLook Take(Pixels pixels, RectangleF box, bool down, int letters)
        {
            // A little around it is looked at too: what runs on to the edge there is not lettering.
            float more = Math.Max(8, Math.Min(box.Width, box.Height) * Margin);
            var window = Rectangle.Intersect(Rectangle.Round(RectangleF.Inflate(box, more, more)), new Rectangle(0, 0, pixels.Width, pixels.Height));
            if (window.Width < 24 || window.Height < 24) return null;
            // A large one is looked at with fewer pixels, which is much faster.
            int step = (int)Math.Ceiling(Math.Sqrt(window.Width * (double)window.Height / 220000)), w = window.Width / step, h = window.Height / step;
            var was = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) was[y * w + x] = pixels.Original(window.X + x * step, window.Y + y * step);
            // The edge of the picture cuts letters off, so reaching that says nothing.
            bool left = window.Left > 0, top = window.Top > 0, right = window.Right < pixels.Width, bottom = window.Bottom < pixels.Height;
            var edge = new bool[w * h];
            for (int i = 0; i < edge.Length; i++) edge[i] = left && i % w == 0 || right && i % w == w - 1 || top && i < w || bottom && i >= w * (h - 1);
            var solid = Lettering(was, edge, null, w, h, down);
            return solid == null ? null : Measure(was, solid, window, step, w, h, down, letters);
        }
        /// <summary>The look of letters that were found already.</summary>
        public static EffectLook Take(Letters found, bool down, int letters) => Measure(found.Was, found.Solid, found.Window, found.Step, found.W, found.Solid.Length / found.W, down, letters);

        static EffectLook Measure(Color[] was, bool[] solid, Rectangle window, int step, int w, int h, bool down, int letters)
        {
            var depth = Bubble.Room(solid, w, h, false);
            var ridge = Ridge(depth, w, h);
            if (ridge.Count < 10) return null;
            float half = ridge[ridge.Count * 6 / 10]; // half the usual thickness, outlines included
            var look = new EffectLook { Down = down };
            float at = look.FindLayers(was, depth, half);
            look.FindColours(was, depth, at, w, h);
            if (at == 0) look.FindAround(was, solid, w, h);
            if (!look.FindShape(solid, w, h, window, step, letters)) return null;
            look.Weight = (float)(2 * (half - at) * step / look.Middle);
            look.Outlines = look.Outlines.Select(o => new Layer { Color = o.Color, Width = o.Width * step }).ToList();
            // Only the letters themselves: the mixed pixels between two outlines look like thin lines with many gaps.
            var bare = was.Select((c, i) => solid[i] && depth[i] > at - 1 && look.Outlines.Take(at > 0 ? 9 : 0).All(o => Distance(c, o.Color) >= Near)).ToArray();
            look.Torn = Roughness(Without(bare, 1.5f, w, h), w, h);
            return look;
        }

        /// <summary>The pixels of an effect. Removing only these leaves the drawing between and beside the letters as it was.</summary>
        public sealed class Letters
        {
            internal Rectangle Window; internal int Step, W; internal bool[] On, Solid; internal Color[] Was;
            /// <summary>Around all that has to be removed.</summary>
            public Rectangle Bounds;
            public void Paint(Pixels pixels, Color color)
            {
                for (int y = Bounds.Top; y < Bounds.Bottom; y++)
                    for (int x = Bounds.Left; x < Bounds.Right; x++) if (Has(x, y)) pixels.Paint(x, y, color);
            }
            public bool Has(int x, int y)
            {
                if (!Bounds.Contains(x, y)) return false;
                int i = (y - Window.Y) / Step * W + (x - Window.X) / Step;
                return (x - Window.X) / Step < W && i < On.Length && On[i];
            }
        }

        /// <summary>Finds the whole letters with their outlines, also where they reach out of the box, as those of a model are often too small.</summary>
        /// <returns>Null when they cannot be told from the drawing.</returns>
        public static Letters Find(Pixels pixels, RectangleF box, bool down)
        {
            float more = Math.Max(24, Math.Min(box.Width, box.Height) * 0.6f);
            var window = Rectangle.Intersect(Rectangle.Round(RectangleF.Inflate(box, more, more)), new Rectangle(0, 0, pixels.Width, pixels.Height));
            if (window.Width < 24 || window.Height < 24) return null;
            int step = (int)Math.Ceiling(Math.Sqrt(window.Width * (double)window.Height / 320000)), w = window.Width / step, h = window.Height / step;
            var was = new Color[w * h]; var edge = new bool[w * h]; var place = new bool[w * h];
            bool left = window.Left > 0, top = window.Top > 0, right = window.Right < pixels.Width, bottom = window.Bottom < pixels.Height;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    was[i] = pixels.Original(window.X + x * step, window.Y + y * step);
                    edge[i] = left && x == 0 || right && x == w - 1 || top && y == 0 || bottom && y == h - 1;
                    place[i] = box.Contains(window.X + x * step, window.Y + y * step);
                }
            var solid = Lettering(was, edge, place, w, h, down);
            if (solid == null) return null;

            // An outline that runs into a background of the same colour goes too, and the mixed pixels at the edge.
            var away = Bubble.Room(solid.Select(v => !v).ToArray(), w, h, false);
            float grow = Math.Max(2, 4f / step) + Halo(was, away, (int)Math.Max(6, Math.Min(box.Width, box.Height) * 0.2 / step));
            var found = new Letters { Window = window, Step = step, W = w, Was = was, Solid = solid, On = solid.Select((v, i) => v || away[i] <= grow).ToArray() };

            var at = Enumerable.Range(0, found.On.Length).Where(i => found.On[i]).ToList();
            found.Bounds = Rectangle.Intersect(window, Rectangle.FromLTRB(window.X + at.Min(i => i % w) * step, window.Y + at.Min(i => i / w) * step, window.X + (at.Max(i => i % w) + 1) * step, window.Y + (at.Max(i => i / w) + 1) * step));
            return found;
        }

        /// <summary>The width of an even band around the letters, or 0. One without an end is the background.</summary>
        static int Halo(Color[] was, float[] away, int most)
        {
            var rings = Enumerable.Range(0, was.Length).Where(i => away[i] >= 2 && away[i] < most + 2).GroupBy(i => (int)away[i]).ToDictionary(g => g.Key, g => g.Select(i => was[i]).ToList());
            List<Color> ring;
            if (!rings.TryGetValue(3, out ring)) return 0;
            var color = Pixels.Median(ring); int end = 2;
            while (rings.TryGetValue(end + 1, out ring) && ring.Count(c => Distance(c, color) < Near) >= ring.Count * 0.85) end++;
            if (end < 4 || end >= most) return 0;
            // It ends at once. A background with a few lines in it only seems to, here and there.
            Func<int, double> share = n => rings.TryGetValue(n, out ring) ? ring.Count(c => Distance(c, color) < Near) / (double)ring.Count : 0;
            return share(end - 1) - share(end + 3) > 0.12 ? end : 0;
        }

        public static double At(double[] edge, double u) => edge[0] + edge[1] * u + edge[2] * u * u;

        // ---- Which pixels are the lettering ----

        /// <summary>The letters with their outlines and without the holes in them, or null.</summary>
        /// <param name="edge">Where the drawing goes on past the window.</param>
        /// <param name="place">About where the letters are, or null when that is the whole window.</param>
        static bool[] Lettering(Color[] was, bool[] edge, bool[] place, int w, int h, bool down)
        {
            bool[] best = null, outlined = null; double most = 0, mostOutlined = 0;
            foreach (var color in Palette(was))
            {
                var on = was.Select(c => Distance(c, color) < Near).ToArray();
                // First without the thinnest lines only, and then also without thicker ones, which can connect letters with the drawing.
                foreach (float thin in place == null ? new[] { 1.2f, 2.6f } : new[] { 1.2f, 2.6f, 3.8f })
                {
                    int beyond; double size;
                    var own = Islands(Without(on, thin, w, h), edge, place, w, h, down, out beyond, out size);
                    if (own == null) continue;
                    int area = own.Count(v => v);
                    var inside = Inside(own, edge, w, h);
                    int within = inside.Count(v => v);
                    if (place != null)
                    {
                        double fits = Fits(own.Select((v, i) => v || inside[i]).ToArray(), place, w, h, down);
                        if (fits == 0) continue;
                        size *= fits;
                    }
                    // An outline has more within it than the holes that letters have.
                    if (within > area * 0.55 && area + within > mostOutlined) { mostOutlined = area + within; outlined = own.Select((v, i) => v || inside[i]).ToArray(); }
                    // The same colour all around makes it pieces of the background, such as paper between lines.
                    if (size > most && beyond < area) { most = size; best = own; }
                }
            }
            // Of an outline and its letters, the outline has both.
            if (outlined != null && mostOutlined >= (best == null ? 0 : best.Count(v => v) * 0.9)) return outlined;
            return best != null && best.Count(v => v) > w * h * 0.02 ? best : null;
        }
        /// <summary>The colours that there is most of.</summary>
        static List<Color> Palette(Color[] was)
        {
            var left = was.GroupBy(c => (c.R >> 4) << 8 | (c.G >> 4) << 4 | c.B >> 4).Select(g => new { Color = Pixels.Median(g.ToList()), Count = g.Count() }).OrderByDescending(g => g.Count).ToList();
            var found = new List<Color>();
            while (left.Count > 0 && found.Count < 10 && left[0].Count > was.Length * 0.004)
            {
                var color = left[0].Color; found.Add(color);
                left.RemoveAll(g => Distance(g.Color, color) < Near * 0.7);
            }
            return found;
        }

        static bool[] Without(bool[] on, float thin, int w, int h)
        {
            var core = Bubble.Room(on, w, h, false).Select(d => d <= thin).ToArray(); // all but the middle of what is thick enough
            var near = Bubble.Room(core, w, h, false);
            return on.Select((v, i) => v && near[i] <= thin + 0.5f).ToArray();
        }

        /// <summary>The parts that do not run on past the edge, or null when they are not spread over the place of the text.</summary>
        /// <param name="beyond">How much there is in the parts that do.</param>
        /// <param name="size">Counts a few large parts for more than many small ones, such as windows in a wall.</param>
        static bool[] Islands(bool[] on, bool[] edge, bool[] place, int w, int h, bool down, out int beyond, out double size)
        {
            var all = Parts(on, w, h); size = 0;
            var near = place == null ? null : Bubble.Room(place.Select(v => !v).ToArray(), w, h, false).Select(d => d <= Math.Min(w, h) * 0.12f).ToArray();
            // A line that crosses the window, such as the border of a panel, touches two sides of it.
            Func<List<int>, int> sides = p => (p.Any(i => edge[i] && i % w == 0) ? 1 : 0) + (p.Any(i => edge[i] && i % w == w - 1) ? 1 : 0) + (p.Any(i => edge[i] && i < w) ? 1 : 0) + (p.Any(i => edge[i] && i >= w * (h - 1)) ? 1 : 0);
            Func<List<int>, bool> crosses = p => p.Count(i => edge[i]) > (w + h) * 0.02 || sides(p) > 1;
            // With a place, there is room around the letters. Only a few lines of the drawing that touch them may reach the edge.
            Func<List<int>, bool> there = p =>
            {
                double part = p.Count(i => place[i]) / (double)p.Count, close = p.Count(i => near[i]) / (double)p.Count;
                return (part >= 0.35 && close >= 0.5 || part >= 0.25 && close >= 0.8) && (part >= 0.6 || !p.Any(i => edge[i]));
            };
            var parts = all.Where(p => !crosses(p) && (place == null || there(p))).ToList();
            beyond = all.Sum(p => p.Count) - parts.Sum(p => p.Count);
            if (parts.Count == 0) return null;
            int largest = parts.Max(p => p.Count);
            parts.RemoveAll(p => p.Count < Math.Max(20, largest * (place == null ? 0.04 : 0.012)));
            size = parts.Sum(p => Math.Pow(p.Count, 1.5));
            var found = new bool[w * h]; var filled = new HashSet<int>();
            foreach (int i in parts.SelectMany(p => p)) { found[i] = true; filled.Add((down ? i / w : i % w) * 20 / (down ? h : w)); }
            return place != null || filled.Count >= 10 ? found : null;
        }

        /// <summary>How well this fits the place of the letters, from 0 to 1. Letters fill it from side to side, and have little outside it.</summary>
        static double Fits(bool[] found, bool[] place, int w, int h, bool down)
        {
            int within = 0; var columns = new HashSet<int>(); var rows = new HashSet<int>(); var wide = new HashSet<int>(); var high = new HashSet<int>();
            for (int i = 0; i < place.Length; i++)
            {
                if (!place[i]) continue;
                wide.Add(i % w); high.Add(i / w);
                if (found[i]) { within++; columns.Add(i % w); rows.Add(i / w); }
            }
            if (within == 0) return 0;
            double filling = columns.Count * (double)rows.Count / (wide.Count * (double)high.Count), inside = within / (double)found.Count(v => v);
            // A model can also give a place that is half a letter too high. From the first letter to the last, little may be empty.
            var along = down ? rows : columns; var length = down ? high : wide;
            int first = length.Min(), spread = along.Select(i => (i - first) * 12 / length.Count).Distinct().Count();
            return filling >= 0.3 && spread >= 10 ? filling * filling * inside * inside : 0;
        }
        /// <summary>What an outline goes around. Letters have holes of their own inside that, which do not count.</summary>
        static bool[] Inside(bool[] own, bool[] edge, int w, int h)
        {
            var parts = Parts(own.Select(v => !v).ToArray(), w, h);
            var outside = new bool[w * h];
            foreach (var part in parts.Where(p => p.Any(i => edge[i]))) foreach (int i in part) outside[i] = true;
            var outer = new bool[w * h];
            foreach (var line in Parts(own, w, h).Where(l => l.Any(i => Beside(i, w, h).Any(n => outside[n])))) foreach (int i in line) outer[i] = true;
            var inside = new bool[w * h];
            foreach (var part in parts.Where(p => !outside[p[0]] && p.Any(i => Beside(i, w, h).Any(n => outer[n])))) foreach (int i in part) inside[i] = true;
            return inside;
        }
        static IEnumerable<int> Beside(int i, int w, int h)
        {
            if (i % w > 0) yield return i - 1;
            if (i % w < w - 1) yield return i + 1;
            if (i >= w) yield return i - w;
            if (i < w * (h - 1)) yield return i + w;
        }

        static List<List<int>> Parts(bool[] on, int w, int h)
        {
            var found = new List<List<int>>(); var seen = new bool[on.Length]; var open = new Stack<int>();
            for (int s = 0; s < on.Length; s++)
            {
                if (!on[s] || seen[s]) continue;
                var part = new List<int>(); open.Push(s); seen[s] = true;
                while (open.Count > 0)
                {
                    int i = open.Pop(); part.Add(i);
                    foreach (int n in Beside(i, w, h)) if (on[n] && !seen[n]) { seen[n] = true; open.Push(n); }
                }
                found.Add(part);
            }
            return found;
        }

        /// <summary>The depths along the middle of the strokes, sorted.</summary>
        static List<float> Ridge(float[] depth, int w, int h)
        {
            var ridge = new List<float>();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int p = y * w + x; float d = depth[p];
                    if (d > 1 && d >= depth[p - 1] && d >= depth[p + 1] && d >= depth[p - w] && d >= depth[p + w]) ridge.Add(d);
                }
            ridge.Sort();
            return ridge;
        }

        /// <summary>How uneven the edges are: how much shorter they get when small points and notches are smoothed away.</summary>
        static double Roughness(bool[] on, int w, int h)
        {
            // The size of a notch goes by the size of the letters, and not by what is around them.
            var at = Enumerable.Range(0, on.Length).Where(i => on[i]).ToList();
            if (at.Count == 0) return 0;
            float r = Math.Max(2, Math.Min(5, Math.Min(at.Max(i => i % w) - at.Min(i => i % w), at.Max(i => i / w) - at.Min(i => i / w)) * 1.28f / 50));
            var sum = new double[(w + 1) * (h + 1)];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) sum[(y + 1) * (w + 1) + x + 1] = (on[y * w + x] ? 1 : 0) + sum[y * (w + 1) + x + 1] + sum[(y + 1) * (w + 1) + x] - sum[y * (w + 1) + x];
            var smooth = new bool[w * h]; int n = (int)r;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int l = Math.Max(0, x - n), t = Math.Max(0, y - n), e = Math.Min(w, x + n + 1), b = Math.Min(h, y + n + 1);
                    smooth[y * w + x] = sum[b * (w + 1) + e] - sum[t * (w + 1) + e] - sum[b * (w + 1) + l] + sum[t * (w + 1) + l] > (e - l) * (b - t) / 2.0;
                }
            double before = Around(on, w, h), after = Around(smooth, w, h);
            return before == 0 || after == 0 ? 0 : before / after - 1;
        }

        /// <summary>The length of the edges, whatever their direction.</summary>
        static double Around(bool[] on, int w, int h)
        {
            double length = 0;
            for (int y = 0; y < h - 1; y++)
                for (int x = 0; x < w - 1; x++)
                {
                    int p = y * w + x, n = (on[p] ? 1 : 0) + (on[p + 1] ? 1 : 0) + (on[p + w] ? 1 : 0) + (on[p + w + 1] ? 1 : 0);
                    if (n == 1 || n == 3) length += 0.707; else if (n == 2) length += on[p] == on[p + w + 1] ? 1.414 : 1;
                }
            return length;
        }
        // ---- Colours ----

        /// <summary>Goes from the edge inward, one pixel at a time, and sees where the colour changes.</summary>
        /// <returns>The depth at which the letters themselves begin.</returns>
        float FindLayers(Color[] was, float[] depth, float half)
        {
            float start = 0;
            var rings = Enumerable.Range(0, was.Length).Where(i => depth[i] > 0).GroupBy(i => (int)depth[i]).ToDictionary(g => g.Key, g => g.Select(i => was[i]).ToList());
            for (int n = 0; n < 2; n++)
            {
                int first = (int)start + (start == 0 ? 2 : 3); // the pixels in between are a mixture
                List<Color> ring;
                if (first >= half * 0.8f || !rings.TryGetValue(first, out ring)) break;
                var color = Pixels.Median(ring);
                if (ring.Count(c => Distance(c, color) < Near) < ring.Count * 0.6) break;
                int end = first;
                while (rings.TryGetValue(end + 1, out ring) && ring.Count(c => Distance(c, color) < Near) >= ring.Count * 0.5) end++;
                if (end >= half * 0.85f) break; // it goes on to the middle, so these are the letters
                Outlines.Add(new Layer { Color = color, Width = end + 1 - start });
                start = end + 1;
            }
            return start;
        }

        /// <summary>Looks for an outline that is not a shape of its own, as it runs into a background of the same colour.</summary>
        void FindAround(Color[] was, bool[] solid, int w, int h)
        {
            var away = Bubble.Room(solid.Select(v => !v).ToArray(), w, h, false);
            var rings = Enumerable.Range(0, was.Length).Where(i => away[i] >= 1 && away[i] < 40).GroupBy(i => (int)away[i]).ToDictionary(g => g.Key, g => g.Select(i => was[i]).ToList());
            List<Color> ring;
            if (!rings.TryGetValue(3, out ring)) return;
            var color = Pixels.Median(ring); int end = 3;
            if (Distance(color, Top) < Near || ring.Count(c => Distance(c, color) < Near) < ring.Count * 0.85) return;
            while (rings.TryGetValue(end + 1, out ring) && ring.Count(c => Distance(c, color) < Near) >= ring.Count * 0.85) end++;
            Outlines.Add(new Layer { Color = color, Width = end });
        }

        void FindColours(Color[] was, float[] depth, float at, int w, int h)
        {
            var inner = Enumerable.Range(0, was.Length).Where(i => depth[i] > at + 2).ToList();
            if (inner.Count < 20) inner = Enumerable.Range(0, was.Length).Where(i => depth[i] > at).ToList();
            if (inner.Count == 0) { Top = Bottom = Color.Black; return; }
            // What is left of an outline, where strokes meet, is not the colour of the letters.
            var kept = inner.Where(i => Outlines.All(o => Distance(was[i], o.Color) >= Near)).ToList();
            if (kept.Count >= inner.Count * 0.3) inner = kept;
            var rows = inner.Select(i => i / w).OrderBy(y => y).ToList();
            int high = rows[rows.Count / 6], low = rows[rows.Count * 5 / 6];
            var all = Pixels.Median(inner.Select(i => was[i]).ToList());
            Top = Pixels.Median(inner.Where(i => i / w <= high).Select(i => was[i]).ToList());
            Bottom = Pixels.Median(inner.Where(i => i / w >= low).Select(i => was[i]).ToList());
            if (Distance(Top, Bottom) < 60) Top = Bottom = all;
        }

        // ---- Shape ----

        bool FindShape(bool[] on, int w, int h, Rectangle window, int step, int letters)
        {
            int length = Down ? h : w, across = Down ? w : h;
            var counts = new int[length]; int total = 0;
            for (int i = 0; i < on.Length; i++) if (on[i]) { counts[Down ? i / w : i % w]++; total++; }
            int from = 0, to = length - 1;
            for (int sum = counts[0]; sum < total * 0.004; sum += counts[++from]) { }
            for (int sum = counts[length - 1]; sum < total * 0.004; sum += counts[--to]) { }
            if (to - from < 12) return false;
            var us = new List<double>(); var ups = new List<double>(); var lows = new List<double>();
            for (int n = 0; n < 40; n++)
            {
                int a = from + (to - from) * n / 40, b = Math.Max(a + 1, from + (to - from) * (n + 1) / 40), high = int.MaxValue, low = -1;
                for (int s = a; s < b; s++)
                    for (int t = 0; t < across; t++)
                        if (on[Down ? s * w + t : t * w + s]) { high = Math.Min(high, t); low = Math.Max(low, t); }
                if (low < 0) continue;
                us.Add((n + 0.5) / 40); ups.Add(high); lows.Add(low + 1);
            }
            if (us.Count < 6) return false;
            // A curve only shows with several letters. The outline of a single one says more about the letter than about the lettering.
            int terms = letters >= 3 ? 3 : letters == 2 ? 2 : 1;
            Upper = Edge(us, ups, terms, -1); Lower = Edge(us, lows, terms, 1);
            double most = Enumerable.Range(0, 11).Max(i => At(Lower, i / 10.0) - At(Upper, i / 10.0));
            if (most < 8) return false;
            // Nowhere smaller than a third of the largest, as the word would end in a point.
            double least = Enumerable.Range(0, 11).Min(i => At(Lower, i / 10.0) - At(Upper, i / 10.0));
            if (least < most * 0.34)
            {
                double mix = (0.34 * most - least) / Math.Max(1, most - least), top = ups.Min(), bottom = lows.Max();
                for (int i = 0; i < 3; i++) { Upper[i] = Upper[i] * (1 - mix) + (i == 0 ? top * mix : 0); Lower[i] = Lower[i] * (1 - mix) + (i == 0 ? bottom * mix : 0); }
            }
            for (int i = 0; i < 3; i++) { Upper[i] *= step; Lower[i] *= step; }
            From = (Down ? window.Y : window.X) + from * step; To = (Down ? window.Y : window.X) + (to + 1) * step;
            Upper[0] += Down ? window.X : window.Y; Lower[0] += Down ? window.X : window.Y;
            return true;
        }

        /// <summary>A line or curve along the outermost points. Those further in, such as above a low stroke, count for little.</summary>
        static double[] Edge(List<double> us, List<double> vs, int terms, int outward)
        {
            var weight = vs.Select(v => 1.0).ToArray(); var fit = new double[3];
            for (int round = 0; round < 12; round++)
            {
                var m = new double[terms, terms + 1];
                for (int n = 0; n < us.Count; n++)
                {
                    var p = new[] { 1, us[n], us[n] * us[n] };
                    for (int i = 0; i < terms; i++) { for (int j = 0; j < terms; j++) m[i, j] += weight[n] * p[i] * p[j]; m[i, terms] += weight[n] * p[i] * vs[n]; }
                }
                for (int i = 1; i < terms; i++) m[i, i] += us.Count * 0.0015 * i; // keeps it from bending for a single letter
                for (int i = 0; i < terms; i++)
                    for (int r = 0; r < terms; r++)
                    {
                        if (r == i || Math.Abs(m[i, i]) < 1e-9) continue;
                        double f = m[r, i] / m[i, i];
                        for (int c = i; c <= terms; c++) m[r, c] -= f * m[i, c];
                    }
                for (int i = 0; i < terms; i++) fit[i] = m[i, terms] / m[i, i];
                for (int n = 0; n < us.Count; n++) weight[n] = (vs[n] - At(fit, us[n])) * outward > 0 ? 1 : 0.06;
            }
            return fit;
        }

        // ---- Drawing ----

        /// <summary>The font that suits the lettering, out of those that have the text.</summary>
        LetterFont Font(string text, string language)
        {
            Func<LetterKind, bool, LetterFont> of = (kind, lean) => LetterFont.For(text, new LetterStyle { Kind = kind, Bold = true, Lean = lean ? 0.18f : 0 }, language);
            if (Weight < 0.045f) return of(LetterKind.Hand, false);
            // Strokes of Chinese and Japanese characters are thinner than those of Latin letters that look as heavy.
            if (Weight < 0.065f) return of(LetterKind.Marker, false);
            // Of the two heavy ones, one is wide and one is narrow.
            var wide = of(LetterKind.Heavy, false); var narrow = of(LetterKind.Heavy, true);
            double room = (To - From) / Middle;
            return Math.Abs(Math.Log(room / Wide(wide, text))) <= Math.Abs(Math.Log(room / Wide(narrow, text))) ? wide : narrow;
        }

        double Middle => Math.Max(1, Enumerable.Range(0, 9).Average(i => At(Lower, i / 8.0) - At(Upper, i / 8.0)));

        static double Wide(LetterFont font, string text)
        {
            using (var path = Plain(font, text)) { var b = path.GetBounds(); return b.Height < 1 ? 1 : b.Width / b.Height; }
        }

        static GraphicsPath Plain(LetterFont font, string text)
        {
            var path = new GraphicsPath(FillMode.Winding);
            font.AddTo(path, text, 200, PointF.Empty, StringFormat.GenericTypographic);
            return path;
        }

        /// <summary>The translation in the shape of the original, or null when it would be too small to read.</summary>
        public GraphicsPath Shape(string text, string language, float smallest, Rectangle page)
        {
            using (var plain = Plain(Font(text, language), text))
            {
                if (plain.PointCount == 0) return null;
                var b = plain.GetBounds();
                if (b.Width < 1 || b.Height < 1) return null;
                double length = To - From, height = Middle, natural = b.Width / b.Height, stretch = length / height / natural, size = 1, reach = 1;
                // Letters can be made a little narrower or wider. Beyond that, the whole word gets smaller or shorter.
                const double Narrowest = 0.62, Widest = 1.55;
                if (stretch < Narrowest) { size = Math.Pow(stretch / Narrowest, 0.75); reach = size * Narrowest / stretch; }
                else if (stretch > Widest) reach = Widest / stretch;
                if (height * size < smallest) return null;

                plain.Flatten(null, 0.4f);
                var points = plain.PathPoints; var kinds = plain.PathTypes;
                var shape = new GraphicsPath(FillMode.Winding); var random = new Random(text.Length * 31 + 7);
                double step = b.Height / (Rough ? 11 : 40), tear = Rough ? height * size * 0.035 : 0;
                for (int s = 0; s < points.Length;)
                {
                    int e = s + 1;
                    while (e < points.Length && (kinds[e] & 7) != 0) e++;
                    var line = new List<PointF>();
                    for (int i = s; i < e; i++)
                    {
                        PointF p = points[i], q = points[i + 1 == e ? s : i + 1];
                        int cuts = Math.Max(1, (int)(Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)) / step));
                        for (int k = 0; k < cuts; k++)
                        {
                            double u = (p.X + (q.X - p.X) * k / cuts - b.X) / b.Width, v = (p.Y + (q.Y - p.Y) * k / cuts - b.Y) / b.Height;
                            double along = 0.5 + (u - 0.5) * reach, limited = Math.Max(0, Math.Min(1, along));
                            double upper = At(Upper, limited), lower = At(Lower, limited), middle = (upper + lower) / 2;
                            double a = From + along * length + (random.NextDouble() - 0.5) * tear;
                            // Turned text has the top of its letters on the right.
                            double c = middle + (Down ? 0.5 - v : v - 0.5) * (lower - upper) * size + (random.NextDouble() - 0.5) * tear;
                            line.Add(Down ? new PointF((float)c, (float)a) : new PointF((float)a, (float)c));
                        }
                    }
                    if (line.Count > 2) shape.AddPolygon(line.ToArray());
                    s = e;
                }
                // A longer word can reach past the side of the picture. It is moved back.
                var around = shape.GetBounds();
                float dx = Math.Max(page.Left + 3 - around.Left, 0) + Math.Min(page.Right - 3 - around.Right, 0), dy = Math.Max(page.Top + 3 - around.Top, 0) + Math.Min(page.Bottom - 3 - around.Bottom, 0);
                if (dx != 0 || dy != 0) using (var move = new Matrix(1, 0, 0, 1, dx, dy)) shape.Transform(move);
                return shape;
            }
        }

        /// <param name="drawing">The text is straight on a drawing, and needs an outline to stand out.</param>
        public void Draw(Graphics g, GraphicsPath shape, bool drawing)
        {
            var bounds = shape.GetBounds();
            float most = Math.Max(1.5f, (float)Middle * 0.085f);
            var outlines = Outlines.Select(o => new Layer { Color = o.Color, Width = Math.Min(o.Width, most) }).ToList();
            if (outlines.Count == 0 && drawing) outlines.Add(new Layer { Color = Pixels.IsLight(Top) ? Color.Black : Color.White, Width = most * 0.8f });
            for (int i = 0; i < outlines.Count; i++)
                using (var pen = new Pen(outlines[i].Color, outlines.Skip(i).Sum(o => o.Width) * 2) { LineJoin = LineJoin.Round }) g.DrawPath(pen, shape);
            if (Top == Bottom) using (var brush = new SolidBrush(Top)) g.FillPath(brush, shape);
            else using (var brush = new LinearGradientBrush(new RectangleF(bounds.X, bounds.Y - 1, bounds.Width, bounds.Height + 2), Top, Bottom, 90f)) g.FillPath(brush, shape);
        }
    }
}
