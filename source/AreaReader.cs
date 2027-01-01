using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>
    /// Reads a small part of an image that was missed or misread. Reading it again in the same way would give the same
    /// result, so it is enlarged, cleaned, and for columns of text laid out as normal lines. The readings that agree win.
    /// </summary>
    public static class AreaReader
    {
        /// <summary>One way to present the area, and how to find back where a line of it was.</summary>
        sealed class Version : IDisposable
        {
            public Bitmap Image;
            /// <summary>Turns the lines that were read into blocks, in pixels of the area.</summary>
            public Func<List<TextLine>, List<TextBlock>> Place;
            public double Trust = 1;
            public void Dispose() => Image.Dispose();
        }

        sealed class Reading { public string Language, Text; public List<TextBlock> Blocks; public double Trust; }

        /// <param name="languages">The languages to try.</param>
        /// <param name="expected">The language of the rest of the image, or null.</param>
        /// <param name="also">A second language that the image has, or null. A small area can well be in that one.</param>
        /// <param name="recognize">Reads the lines in a picture, for one language.</param>
        /// <returns>The text with its place in the whole image. Without any blocks when nothing could be read.</returns>
        public static async Task<OcrOutput> ReadAsync(byte[] image, Rectangle area, IList<string> languages, string expected, int largest, Func<Bitmap, string, Task<List<TextLine>>> recognize, string also = null)
        {
            var output = new OcrOutput { Image = image };
            var versions = new List<Version>();
            try
            {
                using (var stream = new MemoryStream(image))
                using (var whole = System.Drawing.Image.FromStream(stream))
                {
                    area.Intersect(new Rectangle(0, 0, whole.Width, whole.Height));
                    if (area.Width < 4 || area.Height < 4) return output;
                    using (var part = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb))
                    {
                        using (var g = Graphics.FromImage(part)) g.DrawImage(whole, new Rectangle(0, 0, area.Width, area.Height), area, GraphicsUnit.Pixel);
                        versions = Versions(part, largest);
                    }
                }
                var readings = new List<Reading>();
                foreach (string language in languages)
                    foreach (var version in versions)
                    {
                        var blocks = version.Place(await recognize(version.Image, language).ConfigureAwait(false));
                        blocks.RemoveAll(b => !b.Text.Any(char.IsLetterOrDigit));
                        if (blocks.Count > 0) readings.Add(new Reading { Language = language, Text = string.Join("\n", blocks.Select(b => b.Text)), Blocks = blocks, Trust = version.Trust });
                    }
                var best = Best(readings, expected, also);
                if (best == null) return output;
                output.Language = best.Language;
                foreach (var line in best.Blocks.SelectMany(b => b.Lines))
                {
                    line.Left = Math.Max(0, line.Left) + area.X; line.Right = Math.Min(area.Width, line.Right) + area.X;
                    line.Top = Math.Max(0, line.Top) + area.Y; line.Bottom = Math.Min(area.Height, line.Bottom) + area.Y;
                }
                output.Blocks = best.Blocks;
                return output;
            }
            finally { foreach (var version in versions) version.Dispose(); }
        }

        // ---- Choosing ----

        static Reading Best(List<Reading> readings, string expected, string also)
        {
            // For each language, the reading that has much text and that the others confirm.
            var perLanguage = readings.GroupBy(r => r.Language).Select(all => all.OrderByDescending(r =>
            {
                var rest = all.Where(o => o != r).ToList();
                double agree = rest.Count == 0 ? 0 : rest.Average(o => Alike(o.Text, r.Text));
                return Math.Max(0.5, TextTools.NativeLetters(r.Text, r.Language)) * (0.3 + agree) * r.Trust;
            }).First()).ToList();
            if (perLanguage.Count == 0) return null;
            var clear = also == null ? null : perLanguage.FirstOrDefault(r => SourceLanguage.Same(r.Language, also) && OtherLanguage.IsClearly(r.Text, also, expected ?? perLanguage.FirstOrDefault(o => o != r)?.Language));
            if (clear != null) return clear;
            // A page is mostly in one language, and a few letters are not enough to tell.
            var same = perLanguage.FirstOrDefault(r => r.Language == expected);
            if (same != null && TextTools.HasOwnScript(expected) && TextTools.NativeLetters(same.Text, expected) >= same.Text.Count(char.IsLetter) * 0.5) return same;
            int i = TextTools.PickBest(perLanguage.Select(r => new OcrCandidate { Language = r.Language, Text = r.Text }).ToList());
            return i < 0 ? null : perLanguage[i];
        }

        /// <summary>From 0 to 1: the share of pairs of characters that two texts have in common.</summary>
        static double Alike(string a, string b)
        {
            Func<string, List<string>> pairs = s => { s = " " + new string(s.Where(char.IsLetterOrDigit).ToArray()); return Enumerable.Range(0, s.Length - 1).Select(i => s.Substring(i, 2)).ToList(); };
            List<string> x = pairs(a), y = pairs(b);
            int total = x.Count + y.Count, same = 0;
            foreach (string p in x) if (y.Remove(p)) same++;
            return total == 0 ? 0 : 2.0 * same / total;
        }

        // ---- Preparing ----

        static List<Version> Versions(Bitmap part, int largest)
        {
            int w = part.Width, h = part.Height;
            var ink = Ink(part, out Color back);
            RemoveOutlines(ink, w, h);
            bool[] marks = ink.Select(v => v > 110).ToArray();

            var columns = Strips(marks, w, h, true);
            var rows = Strips(marks, w, h, false);
            var versions = new List<Version>();
            // The space between columns or lines is wider than the space between letters.
            double betweenColumns = Between(columns), betweenRows = Between(rows);
            bool single = columns.Count == 1 || rows.Count == 1;
            double upright = columns.Count == 0 ? 0 : single ? (columns.Count == 1 && rows.Count > 1 ? 2 : 0.5) : betweenColumns > betweenRows * 1.2 ? 2 : betweenRows > betweenColumns * 1.2 ? 0.5 : 1;

            double size = columns.Count == 0 ? h : Middle((upright >= 1 ? columns : rows).Select(s => (double)s.Size));
            using (var clean = Picture(ink, w, h))
            {
                foreach (var v in new[] { new { From = part, Paper = back, Letter = 48.0 }, new { From = clean, Paper = Color.White, Letter = 44.0 }, new { From = clean, Paper = Color.White, Letter = 72.0 } })
                {
                    double scale = Math.Max(0.5, Math.Min(6, v.Letter / Math.Max(4, size)));
                    versions.Add(Enlarged(v.From, v.Paper, Math.Min(scale, (largest - 100.0) / Math.Max(w, h)), 1 / Math.Max(1, upright)));
                }
                if (upright >= 1)
                    foreach (int letter in new[] { 48, 64 })
                    {
                        var version = LaidOut(clean, marks, w, h, columns, letter, largest, upright);
                        if (version != null) versions.Add(version);
                    }
            }
            return versions;
        }

        /// <summary>How far each pixel is from the background towards the letters, from 0 to 255.</summary>
        static byte[] Ink(Bitmap part, out Color back)
        {
            int w = part.Width, h = part.Height;
            var bits = part.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var data = new byte[bits.Stride * h];
            Marshal.Copy(bits.Scan0, data, 0, data.Length);
            int stride = bits.Stride;
            part.UnlockBits(bits);
            // The colour with the most pixels is the paper. Letters are thin.
            var most = Enumerable.Range(0, w * h).GroupBy(p => { int i = p / w * stride + p % w * 4; return (data[i + 2] >> 5) << 6 | (data[i + 1] >> 5) << 3 | data[i] >> 5; }).OrderByDescending(g => g.Count()).First().ToList();
            Func<int, int> mean = c => (int)most.Average(p => data[p / w * stride + p % w * 4 + c]);
            int blue = mean(0), green = mean(1), red = mean(2);
            back = Color.FromArgb(red, green, blue);
            var away = new int[w * h];
            for (int p = 0; p < away.Length; p++)
            {
                int i = p / w * stride + p % w * 4;
                away[p] = Math.Abs(data[i] - blue) + Math.Abs(data[i + 1] - green) + Math.Abs(data[i + 2] - red);
            }
            int full = Math.Max(90, away.OrderByDescending(v => v).ElementAt(w * h / 25)); // about the colour of the letters
            return away.Select(v => (byte)Math.Min(255, v * 255 / full)).ToArray();
        }

        /// <summary>Takes away the outline of the bubble and drawings around it: large shapes that run off the edge.</summary>
        static void RemoveOutlines(byte[] ink, int w, int h)
        {
            var marks = ink.Select(v => v >= 70).ToArray();
            var paper = Shapes(marks.Select(m => !m).ToArray(), w, h, false).OrderByDescending(s => s.Count).FirstOrDefault();
            if (paper == null) return;
            var main = new bool[w * h];
            foreach (int p in paper) main[p] = true;
            foreach (var shape in Shapes(marks, w, h, true))
            {
                int left = w, right = 0, top = h, bottom = 0;
                bool onPaper = false;
                foreach (int p in shape)
                {
                    int x = p % w, y = p / w;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    onPaper |= x > 0 && main[p - 1] || x < w - 1 && main[p + 1] || y > 0 && main[p - w] || y < h - 1 && main[p + w];
                }
                int edges = (left == 0 ? 1 : 0) + (top == 0 ? 1 : 0) + (right == w - 1 ? 1 : 0) + (bottom == h - 1 ? 1 : 0);
                double wide = (right - left + 1.0) / w, high = (bottom - top + 1.0) / h, filled = shape.Count / ((right - left + 1.0) * (bottom - top + 1));
                bool frame = wide > 0.8 && high > 0.8 && filled < 0.25, line = edges > 0 && (wide > 0.4 || high > 0.4) && filled < 0.45;
                if (onPaper && !frame && !line && edges < 2) continue;
                foreach (int p in shape)
                    for (int dy = -1; dy <= 1; dy++) // with its soft edge
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = p % w + dx, ny = p / w + dy;
                            if (nx >= 0 && ny >= 0 && nx < w && ny < h) ink[ny * w + nx] = 0;
                        }
            }
        }

        /// <summary>Groups of true pixels that touch each other.</summary>
        static List<List<int>> Shapes(bool[] marks, int w, int h, bool diagonal)
        {
            var left = (bool[])marks.Clone();
            var shapes = new List<List<int>>();
            var next = new Stack<int>();
            for (int start = 0; start < left.Length; start++)
            {
                if (!left[start]) continue;
                var shape = new List<int>();
                left[start] = false; next.Push(start);
                while (next.Count > 0)
                {
                    int p = next.Pop(), x = p % w, y = p / w;
                    shape.Add(p);
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy, n = ny * w + nx;
                            if ((diagonal || dx == 0 || dy == 0) && nx >= 0 && ny >= 0 && nx < w && ny < h && left[n]) { left[n] = false; next.Push(n); }
                        }
                }
                shapes.Add(shape);
            }
            return shapes;
        }

        struct Strip { public int From, To; public int Size => To - From; }

        /// <summary>The columns of text (or the lines), as ranges with ink between empty ones.</summary>
        static List<Strip> Strips(bool[] marks, int w, int h, bool columns)
        {
            int length = columns ? w : h;
            var used = new int[length];
            for (int p = 0; p < marks.Length; p++) if (marks[p]) used[columns ? p % w : p / w]++;
            var found = Runs(used.Select(n => n > 0).ToArray());
            if (found.Count == 0) return found;
            double most = found.Max(r => r.Size), size = Middle(found.Where(r => r.Size >= most * 0.6).Select(r => (double)r.Size));
            // Parts of one character, such as the two strokes of a single "i" in kana.
            for (int i = 0; i + 1 < found.Count; i++)
                if (found[i + 1].To - found[i].From <= size * 1.1) { found[i] = new Strip { From = found[i].From, To = found[i + 1].To }; found.RemoveAt(i + 1); i--; }
            // Small kana beside a column, or above a line, only repeat how it is read.
            return found.Where(r => r.Size >= size * 0.62).ToList();
        }

        static List<Strip> Runs(bool[] used)
        {
            var runs = new List<Strip>();
            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i]) continue;
                int from = i;
                while (i < used.Length && used[i]) i++;
                runs.Add(new Strip { From = from, To = i });
            }
            return runs;
        }

        /// <summary>The usual space between columns, or between lines.</summary>
        static double Between(List<Strip> strips) => Middle(strips.Skip(1).Select((s, i) => (double)s.From - strips[i].To));

        static double Middle(IEnumerable<double> values) { var all = values.OrderBy(v => v).ToList(); return all.Count == 0 ? 0 : all[all.Count / 2]; }

        static Bitmap Picture(byte[] ink, int w, int h)
        {
            var bitmap = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            var data = new byte[bits.Stride * h];
            for (int p = 0; p < ink.Length; p++)
            {
                int i = p / w * bits.Stride + p % w * 4;
                data[i] = data[i + 1] = data[i + 2] = (byte)(255 - ink[p]);
            }
            Marshal.Copy(data, 0, bits.Scan0, data.Length);
            bitmap.UnlockBits(bits);
            return bitmap;
        }

        static Graphics Canvas(Bitmap bitmap, Color paper)
        {
            var g = Graphics.FromImage(bitmap);
            g.Clear(paper);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            return g;
        }

        /// <summary>The area larger, with a margin, since text close to the edge is often missed.</summary>
        static Version Enlarged(Bitmap from, Color paper, double scale, double trust)
        {
            const int Margin = 40;
            int w = Math.Max(1, (int)(from.Width * scale)), h = Math.Max(1, (int)(from.Height * scale));
            var bitmap = new Bitmap(w + 2 * Margin, h + 2 * Margin, PixelFormat.Format32bppRgb);
            using (var g = Canvas(bitmap, paper))
            using (var edges = new ImageAttributes())
            {
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(from, new Rectangle(Margin, Margin, w, h), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel, edges);
            }
            return new Version
            {
                Image = bitmap, Trust = trust,
                Place = lines =>
                {
                    foreach (var l in lines) { l.Left = (l.Left - Margin) / scale; l.Right = (l.Right - Margin) / scale; l.Top = (l.Top - Margin) / scale; l.Bottom = (l.Bottom - Margin) / scale; }
                    return TextTools.ToBlocks(lines);
                }
            };
        }

        // ---- Columns ----

        /// <summary>Puts the characters of each column next to each other, because Windows reads lines much better than columns.</summary>
        static Version LaidOut(Bitmap clean, bool[] marks, int w, int h, List<Strip> columns, int letter, int largest, double trust)
        {
            const int Margin = 40;
            double size = Middle(columns.Select(c => (double)c.Size));
            var filled = columns.OrderByDescending(c => c.From).Select(c => new { Column = c, Cells = Cells(marks, w, h, c, size) }).Where(c => c.Cells.Count > 0).ToList(); // right to left
            var cells = filled.Select(c => c.Cells).ToList();
            if (cells.Count == 0) return null;
            int step = (int)(letter * 1.12), line = letter * 2;
            int width = Margin * 2 + cells.Max(c => c.Count) * step, height = Margin * 2 + cells.Count * line;
            if (width > largest || height > largest) return null;
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            double scale = letter / Math.Max(1, size);
            using (var g = Canvas(bitmap, Color.White))
                for (int n = 0; n < cells.Count; n++)
                    for (int i = 0; i < cells[n].Count; i++)
                    {
                        var from = cells[n][i];
                        float cw = (float)(from.Width * scale), ch = (float)(from.Height * scale), left = Margin + i * step, top = Margin + n * line + letter * 0.3f;
                        // The mark for a long vowel stands upright in a column, and lies down in a line.
                        bool turn = from.Width < size * 0.3 && from.Height > size * 0.55 && !Gap(marks, w, from);
                        // A comma or full stop is at the top right of its place in a column, and at the bottom left in a line.
                        bool stop = !turn && from.Width < size * 0.45 && from.Height < size * 0.45 && from.X + from.Width / 2.0 > filled[n].Column.From + size * 0.55;
                        var state = g.Save();
                        if (turn)
                        {
                            g.TranslateTransform(left + letter / 2f, top + letter / 2f);
                            g.RotateTransform(90);
                            g.DrawImage(clean, new RectangleF(-cw / 2, -ch / 2, cw, ch), from, GraphicsUnit.Pixel);
                        }
                        else g.DrawImage(clean, new RectangleF(stop ? left : left + (letter - cw) / 2, stop ? top + letter - ch : top + (letter - ch) / 2, cw, ch), from, GraphicsUnit.Pixel);
                        g.Restore(state);
                    }
            return new Version
            {
                Image = bitmap, Trust = trust,
                Place = lines =>
                {
                    var blocks = new List<TextBlock>();
                    TextLine before = null;
                    for (int n = 0; n < cells.Count; n++)
                    {
                        string text = TextTools.CleanSpaces(string.Join(" ", lines.Where(l => (int)Math.Floor(((l.Top + l.Bottom) / 2 - Margin) / line) == n).OrderBy(l => l.Left).Select(l => l.Text)));
                        if (text.Length == 0) continue;
                        var place = new TextLine { Text = text, Left = cells[n].Min(c => c.Left), Right = cells[n].Max(c => c.Right), Top = cells[n].Min(c => c.Top), Bottom = cells[n].Max(c => c.Bottom) };
                        bool joined = before != null && before.Left - place.Right < size * 1.5 && Math.Min(before.Bottom, place.Bottom) > Math.Max(before.Top, place.Top);
                        if (!joined) blocks.Add(new TextBlock { Text = "" });
                        var block = blocks[blocks.Count - 1];
                        block.Text = TextTools.CleanSpaces(block.Text + (block.Text.Length > 0 ? " " : "") + text);
                        block.Lines.Add(place);
                        before = place;
                    }
                    return blocks;
                }
            };
        }

        /// <summary>The characters of one column, from top to bottom.</summary>
        static List<Rectangle> Cells(bool[] marks, int w, int h, Strip column, double size)
        {
            var used = new bool[h];
            for (int y = 0; y < h; y++)
                for (int x = column.From; x < column.To && !used[y]; x++) used[y] = marks[y * w + x];
            var parts = new List<Strip>();
            foreach (var run in Runs(used))
            {
                // Characters that touch: divide them evenly.
                int count = run.Size > size * 1.35 ? (int)Math.Round(run.Size / size) : 1;
                if (count > 1) for (int i = 0; i < count; i++) parts.Add(new Strip { From = run.From + run.Size * i / count, To = run.From + run.Size * (i + 1) / count });
                else if (parts.Count > 0 && run.To - parts[parts.Count - 1].From <= size * 1.12) parts[parts.Count - 1] = new Strip { From = parts[parts.Count - 1].From, To = run.To };
                else parts.Add(run);
            }
            var cells = new List<Rectangle>();
            foreach (var part in parts)
            {
                int left = column.To, right = column.From;
                for (int y = part.From; y < part.To; y++)
                    for (int x = column.From; x < column.To; x++)
                        if (marks[y * w + x]) { left = Math.Min(left, x); right = Math.Max(right, x + 1); }
                if (right <= left || right - left < size * 0.08 && part.Size < size * 0.08) continue;
                // With the soft edge, but not that of a neighbour.
                cells.Add(Rectangle.FromLTRB(Math.Max(0, left - 1), Math.Max(0, part.From - 1), Math.Min(w, right + 1), Math.Min(h, part.To + 1)));
            }
            return cells;
        }

        /// <summary>Whether there is an empty row in it, as in an exclamation mark.</summary>
        static bool Gap(bool[] marks, int w, Rectangle r)
        {
            for (int y = r.Top + 2; y < r.Bottom - 2; y++)
            {
                bool any = false;
                for (int x = r.Left; x < r.Right && !any; x++) any = marks[y * w + x];
                if (!any) return true;
            }
            return false;
        }
    }
}
