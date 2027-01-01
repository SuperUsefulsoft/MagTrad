using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>Measures the lettering of a piece of text: how thick, how even and in which directions its strokes are.</summary>
    public sealed class LetterMeasure
    {
        /// <summary>Letters are brought to this size first, in pixels, so that the measures do not depend on the image.</summary>
        const int Size = 48;
        const int Directions = 12;

        /// <summary>The usual thickness of a stroke, as a part of the height of a letter.</summary>
        public double Weight;
        /// <summary>How far upright strokes lean to the right, in degrees.</summary>
        public double Slant;
        /// <summary>All measures, in the order that the recognition was made with.</summary>
        public double[] Values;

        /// <param name="ink">How much of a pixel is ink, from 0 to 1.</param>
        /// <returns>Null when there is too little to go by.</returns>
        public static LetterMeasure Take(IEnumerable<RectangleF> lines, float glyph, Func<int, int, float> ink)
        {
            if (glyph < 9) return null;
            var ridge = new List<double>(); var across = new List<int>(); var down = new List<int>();
            var bins = new double[Directions]; var fine = new double[180];
            double area = 0, all = 0, edge = 0, turns = 0, turned = 0, letters = 0;
            float scale = glyph / Size;
            foreach (var line in lines)
            {
                int w = (int)(line.Width / scale), h = (int)(line.Height / scale);
                if (w < 8 || h < 8) continue;
                if (w > h) w = Math.Min(w, Size * 16); else h = Math.Min(h, Size * 16);
                var soft = new float[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) soft[y * w + x] = Sample(ink, line.X + (x + 0.5f) * scale - 0.5f, line.Y + (y + 0.5f) * scale - 0.5f);
                var on = soft.Select(v => v > 0.5f).ToArray();
                var room = Bubble.Room(on, w, h, false);
                all += on.Length; letters += (double)w * h / (Size * Size);
                for (int y = 1; y < h - 1; y++)
                    for (int x = 1; x < w - 1; x++)
                    {
                        int p = y * w + x;
                        if (on[p])
                        {
                            area++;
                            float d = room[p];
                            if (d >= room[p - 1] && d >= room[p + 1] && d >= room[p - w] && d >= room[p + w] && d >= room[p - w - 1] && d >= room[p - w + 1] && d >= room[p + w - 1] && d >= room[p + w + 1])
                                ridge.Add((2 * d - 1) / Size);
                            if (!on[p - 1] || !on[p + 1] || !on[p - w] || !on[p + w]) edge++;
                        }
                    }
                Runs(on, w, h, across, down);

                // The direction of the edges, on slightly blurred letters.
                var blurred = Blur(Blur(soft, w, h), w, h);
                var angle = new double[w * h];
                for (int y = 1; y < h - 1; y++)
                    for (int x = 1; x < w - 1; x++)
                    {
                        int p = y * w + x;
                        angle[p] = double.NaN;
                        double gx = blurred[p + 1] - blurred[p - 1], gy = blurred[p + w] - blurred[p - w], size = Math.Sqrt(gx * gx + gy * gy);
                        if (size < 0.12) continue;
                        double a = Math.Atan2(gy, gx) * 180 / Math.PI; // 0 for the side of an upright stroke
                        if (a < 0) a += 180;
                        if (a >= 180) a -= 180;
                        angle[p] = a;
                        bins[(int)((a + 180.0 / Directions / 2) % 180 / (180.0 / Directions))] += size;
                        fine[(int)a] += size;
                        foreach (int q in new[] { p - 1, p - w })
                        {
                            if (q % w == 0 || q < w || double.IsNaN(angle[q])) continue;
                            double turn = Math.Abs(a - angle[q]);
                            turned += Math.Min(turn, 180 - turn); turns++;
                        }
                    }
            }
            if (letters < 1.5 || ridge.Count < 40 || area < all * 0.03 || area > all * 0.75) return null;

            ridge.Sort(); across.Sort(); down.Sort();
            double middle = At(ridge, 0.5), mean = ridge.Average(), total = bins.Sum();
            var values = new List<double>
            {
                middle, mean, At(ridge, 0.9) / middle, At(ridge, 0.75) / middle, At(ridge, 0.15) / middle,
                Math.Sqrt(ridge.Average(r => (r - mean) * (r - mean))) / mean,
                area / all, edge * middle * Size / area,
                Math.Log((double)At(across, 0.5) / At(down, 0.5)), Math.Log((double)At(across, 0.25) / At(down, 0.25)),
                (double)At(across, 0.25) / Size, (double)At(down, 0.25) / Size, (double)At(across, 0.75) / Size, (double)At(down, 0.75) / Size,
                turned / Math.Max(1, turns)
            };
            // Printed type has strokes that are exactly level, while written ones rise a little.
            double size1 = fine.Sum(), level = 0, most = -1;
            for (int a = 70; a <= 110; a++)
            {
                double sum = fine[a - 1] + fine[a] + fine[a + 1];
                if (sum > most) { most = sum; level = a; }
            }
            Func<int, int, double> share = (from, to) => Enumerable.Range(from, to - from + 1).Sum(a => fine[(a + 180) % 180]) / size1;
            values.Add(Math.Abs(level - 90)); values.Add(share(88, 91)); values.Add(share(-2, 1)); values.Add(share(80, 99)); values.Add(share(-10, 9));
            values.Add(most / size1); values.Add(area / edge / Size);
            values.AddRange(bins.Select(b => b / total));
            return new LetterMeasure { Weight = mean, Slant = Lean(fine), Values = values.ToArray() };
        }

        static double At(List<double> sorted, double part) => sorted[(int)((sorted.Count - 1) * part)];
        static int At(List<int> sorted, double part) => sorted.Count == 0 ? 1 : sorted[(int)((sorted.Count - 1) * part)];

        /// <summary>The direction that stands out among the nearly upright strokes.</summary>
        static double Lean(double[] fine)
        {
            double best = 0, most = 0, around = 0;
            for (int a = -32; a <= 32; a++)
            {
                double sum = 0;
                for (int d = -2; d <= 2; d++) sum += fine[((a + d) % 180 + 180) % 180] * (3 - Math.Abs(d));
                around += sum / 65;
                if (sum > most) { most = sum; best = a; }
            }
            // An edge at angle a belongs to a stroke whose top is moved to the right by tan(a).
            return most > around * 1.7 ? best : 0;
        }

        static float Sample(Func<int, int, float> ink, float x, float y)
        {
            int left = (int)Math.Floor(x), top = (int)Math.Floor(y);
            float dx = x - left, dy = y - top;
            return (ink(left, top) * (1 - dx) + ink(left + 1, top) * dx) * (1 - dy) + (ink(left, top + 1) * (1 - dx) + ink(left + 1, top + 1) * dx) * dy;
        }

        static float[] Blur(float[] from, int w, int h)
        {
            var to = (float[])from.Clone();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int p = y * w + x;
                    to[p] = (from[p] * 4 + (from[p - 1] + from[p + 1] + from[p - w] + from[p + w]) * 2 + from[p - w - 1] + from[p - w + 1] + from[p + w - 1] + from[p + w + 1]) / 16;
                }
            return to;
        }

        static void Runs(bool[] on, int w, int h, List<int> across, List<int> down)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0, n = 0; x <= w; x++)
                    if (x < w && on[y * w + x]) n++; else if (n > 0) { across.Add(n); n = 0; }
            for (int x = 0; x < w; x++)
                for (int y = 0, n = 0; y <= h; y++)
                    if (y < h && on[y * w + x]) n++; else if (n > 0) { down.Add(n); n = 0; }
        }
    }
}

namespace ImageTranslate
{
    public enum LetterKind { Comic, Heavy, Serif, Hand, Marker }

    /// <summary>The style that a piece of text is lettered in.</summary>
    public struct LetterStyle
    {
        public LetterKind Kind;
        /// <summary>Thicker than usual for its kind.</summary>
        public bool Bold;
        /// <summary>How far the letters lean to the right, as the distance per pixel of height. 0 for upright.</summary>
        public float Lean;

        /// <summary>The style of what was measured. Comic, the usual one for speech, unless another is clear.</summary>
        public static LetterStyle Of(LetterMeasure m)
        {
            var style = new LetterStyle();
            if (m == null) return style;
            var chances = Chances(m.Values);
            double serif = chances["serif"], free = chances["free"];
            if (serif > 0.6) { style.Kind = LetterKind.Serif; style.Bold = m.Weight > 0.07; }
            else if (free > 0.75) style.Kind = m.Weight > 0.085 ? LetterKind.Marker : LetterKind.Hand;
            else if (m.Weight > 0.135) style.Kind = LetterKind.Heavy;
            // Writing by hand leans in all directions, so there it says little.
            if (m.Slant >= 7 && m.Slant <= 25 && style.Kind != LetterKind.Hand && style.Kind != LetterKind.Marker) style.Lean = (float)Math.Tan(Math.Min(16, m.Slant) * Math.PI / 180);
            return style;
        }

        public static Dictionary<string, double> Chances(double[] values)
        {
            var input = values.Select((v, i) => (v - LetterStyleModel.Middle[i]) / LetterStyleModel.Spread[i]).ToArray();
            var middle = Layer(LetterStyleModel.First, input).Select(v => Math.Max(0, v)).ToArray();
            var last = Layer(LetterStyleModel.Second, middle);
            double top = last.Max(), sum = last.Sum(v => Math.Exp(v - top));
            return last.Select((v, i) => new { Name = LetterStyleModel.Names[i], Chance = Math.Exp(v - top) / sum }).ToDictionary(c => c.Name, c => c.Chance);
        }

        // The last number of each row is added as it is.
        static double[] Layer(double[][] rows, double[] input) => rows.Select(r => input.Select((v, i) => v * r[i]).Sum() + r[r.Length - 1]).ToArray();
    }
}
