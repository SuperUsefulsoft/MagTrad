using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>Fits text inside a shape: each line gets the width that the shape has at its height.</summary>
    sealed class Lettering
    {
        public sealed class Line { public string Text; public float X, Y; }
        public readonly List<Line> Lines = new List<Line>();
        /// <summary>The size of the font, in pixels.</summary>
        public float Size;
        /// <summary>The lines run from top to bottom, and the first one is on the right. Latin letters lie on their side.</summary>
        public bool Turned;

        /// <summary>Fits text that runs from top to bottom, as in Japanese and Chinese.</summary>
        public static Lettering FitTurned(Bubble bubble, string text, RectangleF original, float largest, float readable, Func<string, float> measure)
        {
            // Lay the shape on its side, fit the text as usual, and turn the result back.
            int w = bubble.Window.Width, h = bubble.Window.Height, right = bubble.Window.Right, top = bubble.Window.Top;
            var shape = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) shape[(w - 1 - x) * h + y] = bubble.Shape[y * w + x];
            var lying = new Bubble { Window = new Rectangle(0, 0, h, w), Shape = shape, Closed = bubble.Closed };
            var result = Fit(lying, text, new RectangleF(original.Top - top, right - original.Right, original.Height, original.Width), largest, readable, measure);
            if (result == null) return null;
            result.Turned = true;
            foreach (var line in result.Lines) { float along = line.X; line.X = right - line.Y; line.Y = top + along; }
            return result;
        }

        const float Spacing = 1.08f; // the height of a line, for a font of size 1

        sealed class Word { public string Text; public float Width; public bool Space; }

        /// <param name="measure">The width of a text, for a font of size 1.</param>
        public static Lettering Fit(Bubble bubble, string text, RectangleF original, float largest, float readable, Func<string, float> measure)
        {
            int w = bubble.Window.Width, h = bubble.Window.Height;
            var room = Bubble.Room(bubble.Shape, w, h, true);
            var centres = Centres(room, w, h, original, bubble);
            if (centres.Count == 0) return null;
            var words = Words(text, measure);
            float space = measure("n n") - measure("nn");

            Lettering best = null;
            // Leave some air along the outline, unless the text can be clearly larger without. Divide long words only when it is too small to read.
            foreach (var attempt in new[] { new { Air = 0.45f, Cut = false }, new { Air = 0.25f, Cut = false }, new { Air = 0.12f, Cut = false }, new { Air = 0.12f, Cut = true } })
            {
                if (best != null && (best.Size > largest * 0.9f || attempt.Cut && best.Size >= readable * 0.75f)) break;
                var tried = centres.Select(c => At(c, room, w, h, words, space, largest, attempt.Air, attempt.Cut, measure)).Where(l => l != null).ToList();
                if (tried.Count == 0) continue;
                float size = tried.Max(l => l.Size);
                var good = tried.First(l => l.Size >= size * 0.92f); // the first centres look best
                if (best == null || good.Size > best.Size * 1.2f) best = good;
            }
            if (best != null)
                foreach (var line in best.Lines) { line.X += bubble.Window.X; line.Y += bubble.Window.Y; }
            return best;
        }

        static List<Word> Words(string text, Func<string, float> measure)
        {
            var words = new List<Word>();
            foreach (string part in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                bool first = true;
                foreach (string piece in TextTools.Pieces(part)) { words.Add(new Word { Text = piece, Space = first }); first = false; }
            }
            foreach (var word in words) word.Width = measure(word.Text);
            return words;
        }

        /// <summary>Points to put the middle of the text, best first.</summary>
        static List<Point> Centres(float[] room, int w, int h, RectangleF original, Bubble bubble)
        {
            double sx = 0, sy = 0; long n = 0; float widest = 0;
            for (int p = 0; p < room.Length; p++)
                if (room[p] > 0) { sx += p % w; sy += p / w; n++; if (room[p] > widest) widest = room[p]; }
            if (n == 0) return new List<Point>();
            var middle = new Point((int)(sx / n), (int)(sy / n));
            var own = new Point((int)(original.X + original.Width / 2) - bubble.Window.X, (int)(original.Y + original.Height / 2) - bubble.Window.Y);
            // The roomiest spot, which is not pulled aside by the tail of the bubble.
            var near = bubble.Closed ? middle : own;
            var roomy = near; double least = double.MaxValue;
            for (int p = 0; p < room.Length; p++)
                if (room[p] >= widest * 0.95f)
                {
                    double dx = p % w - near.X, dy = p / w - near.Y, d = dx * dx + dy * dy;
                    if (d < least) { least = d; roomy = new Point(p % w, p / w); }
                }
            var all = bubble.Closed ? new[] { roomy, middle, own } : new[] { own, roomy, middle };
            return all.Where(c => c.X >= 0 && c.Y >= 0 && c.X < w && c.Y < h && room[c.Y * w + c.X] > 0).Distinct().ToList();
        }

        static Lettering At(Point centre, float[] room, int w, int h, List<Word> words, float space, float largest, float air, bool cut, Func<string, float> measure)
        {
            Lettering best = null;
            float low = 3, high = largest;
            for (int i = 0; i < 9; i++)
            {
                // The largest size first, since it often fits.
                float size = i == 0 ? largest : (low + high) / 2;
                var found = Wrap(centre, room, w, h, words, space, size, size * air, cut, measure);
                if (found != null) { best = found; low = size; if (i == 0) break; } else high = size;
            }
            return best;
        }

        static Lettering Wrap(Point centre, float[] room, int w, int h, List<Word> words, float space, float size, float air, bool cut, Func<string, float> measure)
        {
            // How far a line can reach to both sides of the centre, for each row of pixels.
            var half = new float[h];
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (centre.X - x >= 0 && centre.X + x < w && room[y * w + centre.X - x] > air && room[y * w + centre.X + x] > air) x++;
                half[y] = x;
            }
            float step = size * Spacing;
            // Text from the very top to the very bottom of a bubble looks crammed.
            int above = centre.Y, below = centre.Y;
            while (above > 0 && half[above] > 0) above--;
            while (below < h - 1 && half[below] > 0) below++;
            for (int count = 1; count == 1 || count * step <= (below - above) * 0.85f; count++)
            {
                float top = centre.Y - count * step / 2;
                var widths = new float[count];
                for (int n = 0; n < count; n++)
                {
                    // Letters do not fill the whole height of a line.
                    int from = (int)(top + n * step + step * 0.1f), to = (int)(top + (n + 1) * step - step * 0.1f);
                    if (from < 0 || to >= h) return null;
                    float least = float.MaxValue;
                    for (int y = from; y <= to; y++) least = Math.Min(least, half[y]);
                    widths[n] = least * 2 / size;
                }
                var lines = Break(words, space, widths, cut, measure);
                if (lines == null) continue;
                var result = new Lettering { Size = size };
                for (int n = 0; n < lines.Count; n++)
                    result.Lines.Add(new Line { Text = lines[n], X = centre.X + 0.5f, Y = top + (n + 0.5f + (count - lines.Count) / 2f) * step });
                return result;
            }
            return null;
        }

        /// <summary>Divides the words over the lines, or returns null when they do not all fit.</summary>
        static List<string> Break(List<Word> words, float space, float[] widths, bool cut, Func<string, float> measure)
        {
            var lines = new List<string>();
            string line = ""; float used = 0;
            for (int i = 0; i < words.Count; i++)
            {
                string text = words[i].Text; float width = words[i].Width; bool gap = words[i].Space;
                while (true)
                {
                    if (lines.Count == widths.Length) return null;
                    float before = line.Length > 0 && gap ? space : 0, left = widths[lines.Count] - used - before;
                    if (width <= left) { line += (before > 0 ? " " : "") + text; used += before + width; break; }
                    if (cut && text.Length > 6 && text.All(c => c < '\u0530' || c >= '\u1E00' && c < '\u2100') && width > widths.Max())
                    {
                        // At least three letters on each side of the hyphen. Arabic, Hindi or Thai words cannot be divided this way.
                        int n = text.Length - 3;
                        while (n >= 3 && !(char.IsLetter(text[n - 1]) && char.IsLetter(text[n]) && measure(text.Substring(0, n) + "-") <= left)) n--;
                        if (n >= 3)
                        {
                            line += (before > 0 ? " " : "") + text.Substring(0, n) + "-";
                            text = text.Substring(n); width = measure(text);
                        }
                    }
                    if (line.Length == 0) return null; // too narrow here for any word
                    lines.Add(line); line = ""; used = 0;
                }
            }
            lines.Add(line);
            return lines;
        }
    }
}
