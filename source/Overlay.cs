using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>Paints translated text over the original text in a copy of the image.</summary>
    public static class Overlay
    {
        static string Target = "en"; // only used while Drawing is locked
        static readonly object Drawing = new object();

        /// <param name="fill">Fills in the drawing behind text that is not in a bubble. Without it, such text gets a plain patch.</param>
        /// <param name="painted">Sound effects that were painted by a model, by the number of their text. They take the place of lettering.</param>
        /// <param name="match">Use fonts in the style of the original lettering.</param>
        public static Bitmap Render(byte[] image, IList<TextBlock> blocks, IList<string> translations, bool capitals = false, string target = "en", bool match = false, IArtFill fill = null, IDictionary<int, PaintedEffect> painted = null)
        {
            // Images side by side are drawn at the same time, but a font may only be used by one thread at once.
            lock (Drawing) { Target = target; return Draw(image, blocks, translations, capitals, match, fill, painted ?? new Dictionary<int, PaintedEffect>()); }
        }

        static Bitmap Draw(byte[] image, IList<TextBlock> blocks, IList<string> translations, bool capitals, bool match, IArtFill fill, IDictionary<int, PaintedEffect> painted)
        {
            Bitmap result;
            using (var stream = new MemoryStream(image))
            using (var original = Image.FromStream(stream))
            {
                result = new Bitmap(original.Width, original.Height, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(result)) g.DrawImage(original, 0, 0, original.Width, original.Height);
            }
            if (translations == null) return result;

            var whole = new RectangleF(0, 0, result.Width, result.Height);
            var boxes = blocks.Select(b =>
            {
                float pad = (float)b.GlyphSize * 0.15f;
                return RectangleF.Intersect(whole, RectangleF.FromLTRB((float)b.Left - pad, (float)b.Top - pad, (float)b.Right + pad, (float)b.Bottom + pad));
            }).ToArray();
            var pixels = new Pixels(result);
            // Numbers and text that is already in the target language stay as they are.
            Func<int, bool> kept = i => painted.ContainsKey(i) || translations[i].Trim().Length == 0 || translations[i].Trim() == blocks[i].Text || boxes[i].Width < 2 || boxes[i].Height < 2;
            var bubbles = new Bubble[blocks.Count]; var effects = new EffectLook.Letters[blocks.Count];
            var styles = new LetterStyle[blocks.Count]; var inks = new Color[blocks.Count];
            Parallel.For(0, blocks.Count, i =>
            {
                if (kept(i)) return;
                if (blocks[i].Effect) effects[i] = EffectLook.Find(pixels, SoundEffects.Box(blocks[i]), blocks[i].IsColumn);
                bubbles[i] = Bubble.Find(pixels, blocks, boxes, i);
                // A light outline around letters, or the letters themselves, can pass for a plain background. The model does better there.
                if ((fill != null || effects[i] != null) && bubbles[i] != null && (!bubbles[i].Closed || blocks[i].Effect) && !bubbles[i].IsPlainAround(blocks[i])) bubbles[i] = null;
                // On a drawing, lines of the drawing would be measured as well.
                if (match && bubbles[i] != null) styles[i] = StyleIn(pixels, blocks[i], bubbles[i], pixels.Ink(boxes[i], bubbles[i].Back));
            });
            // Only the letters are painted over, so a bubble keeps its outline and shape.
            foreach (var bubble in bubbles) bubble?.Clear(pixels);
            for (int i = 0; i < blocks.Count; i++) if (bubbles[i] != null) effects[i]?.Paint(pixels, bubbles[i].Back);
            var filled = new bool[blocks.Count];
            if (fill != null || effects.Any(e => e != null))
            {
                var areas = blocks.Select((b, i) => kept(i) || bubbles[i] != null || fill == null && effects[i] == null ? new Rectangle[0] : effects[i] != null ? new[] { effects[i].Bounds } : b.Lines.Select(l => Around(l, (float)b.GlyphSize * 0.2f)).ToArray()).ToArray();
                try
                {
                    for (int i = 0; i < blocks.Count; i++)
                    {
                        if (areas[i].Length == 0) continue;
                        ArtFill.Remove(pixels, areas[i], areas.Skip(i + 1).SelectMany(a => a).ToArray(), fill ?? new SoftFill(), effects[i] == null ? null : (Func<int, int, bool>)effects[i].Has);
                        filled[i] = true;
                        inks[i] = pixels.Removed(areas[i]);
                        if (match) styles[i] = StyleOf(blocks[i], (x, y) => x < 0 || y < 0 || x >= pixels.Width || y >= pixels.Height ? 0 : pixels.Part(x, y, pixels.Painted(x, y), inks[i]));
                    }
                }
                // The graphics card can be taken away at any time, such as by an update of its driver. The rest then gets plain patches.
                catch (Exception e) when (!(e is OutOfMemoryException)) { System.Diagnostics.Trace.WriteLine(e); }
            }
            // Sound effects are always heavy and leaning, as they are in most comics.
            for (int i = 0; i < blocks.Count; i++) if (blocks[i].Effect) styles[i] = new LetterStyle { Kind = LetterKind.Heavy, Bold = true, Lean = 0.18f };
            // With the style to be matched, they are measured instead. What was removed is then still known.
            var looks = new EffectLook[blocks.Count];
            if (match)
                Parallel.For(0, blocks.Count, i =>
                {
                    if (blocks[i].Effect && !kept(i) && (bubbles[i] != null || filled[i])) 
                    {
                        int letters = blocks[i].Text.Count(char.IsLetter);
                        looks[i] = effects[i] != null ? EffectLook.Take(effects[i], blocks[i].IsColumn, letters) : EffectLook.Take(pixels, SoundEffects.Box(blocks[i]), blocks[i].IsColumn, letters);
                    }
                });
            pixels.Commit(result);

            using (var g = Graphics.FromImage(result))
            using (var format = Centred(new StringFormat()))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var effect in painted.Values) g.DrawImage(effect.Picture, effect.Place);
                var letterings = new List<Action>(); // last, so that no background covers them
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (kept(i)) continue;
                    string text = translations[i].Trim();
                    if (capitals) text = Capitals(text);
                    // Chinese, Japanese and Korean are at home in vertical text, whatever its shape.
                    bool upright = blocks[i].IsVertical && new[] { "ja", "zh", "ko" }.Any(l => Target.StartsWith(l, StringComparison.OrdinalIgnoreCase));
                    float largest = Math.Max(8, (float)blocks[i].GlyphSize * 0.95f);
                    float smallest = Math.Min(largest, Math.Max(9, Math.Min(result.Width, result.Height) / 70f));

                    if (looks[i] != null && !upright)
                    {
                        var look = looks[i]; bool drawing = filled[i];
                        var shape = look.Shape(text, Target, smallest * 0.8f, new Rectangle(0, 0, result.Width, result.Height));
                        if (shape != null)
                        {
                            letterings.Add(() => { using (shape) look.Draw(g, shape, drawing); });
                            continue;
                        }
                    }

                    if (bubbles[i] != null)
                    {
                        Color letters = pixels.Ink(boxes[i], bubbles[i].Back);
                        var lettersOf = LetterFont.For(text, styles[i], Target);
                        var fitted = Fit(g, bubbles[i], lettersOf, text, boxes[i], largest, smallest);
                        if (upright || blocks[i].IsColumn)
                        {
                            if (!bubbles[i].Closed) fitted = FitColumn(g, bubbles[i], lettersOf, text, boxes[i], largest, smallest, whole, boxes.Where((b, n) => n != i).ToArray()) ?? fitted;
                            else
                            {
                                // A tall, narrow bubble can have more room for text that runs from top to bottom.
                                var turned = Fit(g, bubbles[i], lettersOf, text, boxes[i], largest, smallest, true);
                                // In a very slim one, horizontal text would become a stack of single words.
                                bool slim = blocks[i].Bottom - blocks[i].Top >= (blocks[i].Right - blocks[i].Left) * 4;
                                if (turned != null && (upright || fitted == null || turned.Size > fitted.Size * (slim ? 0.75f : 1.3f))) fitted = turned;
                            }
                        }
                        // Outside a real bubble the plain part can be too cramped. Then a box is easier to read.
                        if (fitted != null && (bubbles[i].Closed || fitted.Size >= smallest * 0.8f))
                        {
                            float lean = Math.Max(0, styles[i].Lean - lettersOf.Leans);
                            letterings.Add(() => Write(g, fitted, lettersOf, lean, letters));
                            continue;
                        }
                    }

                    if (filled[i])
                    {
                        // Straight on the drawing, in the place of the original, with an outline to stand out.
                        var font = LetterFont.For(text, styles[i], Target);
                        var fitted = upright || blocks[i].IsColumn ? FitColumn(g, null, font, text, boxes[i], largest, smallest, whole, boxes.Where((b, n) => n != i).ToArray()) : null;
                        if (fitted == null)
                        {
                            var room = Rectangle.Intersect(Rectangle.Round(blocks[i].Effect ? boxes[i] : Grow(g, format, text, boxes[i], Math.Max(smallest, largest * 0.7f), whole, boxes.Where((b, n) => n != i).ToArray(), 16, b => true)), new Rectangle(0, 0, result.Width, result.Height));
                            var space = Enumerable.Repeat(true, room.Width * room.Height).ToArray();
                            fitted = Fit(g, new Bubble { Window = room, Shape = space }, font, text, boxes[i], largest, smallest);
                        }
                        if (fitted != null)
                        {
                            float lean = Math.Max(0, styles[i].Lean - font.Leans);
                            Color letters = inks[i], outline = Pixels.IsLight(letters) ? Color.Black : Color.White;
                            letterings.Add(() => Write(g, fitted, font, lean, letters, outline));
                            continue;
                        }
                    }

                    Color back = pixels.Around(boxes[i]), ink = pixels.Ink(boxes[i], back);
                    var others = boxes.Where((b, n) => n != i).ToArray();
                    if (upright || blocks[i].IsColumn)
                    {
                        var font = LetterFont.For(text, styles[i], Target);
                        var fitted = FitColumn(g, null, font, text, boxes[i], largest, smallest, whole, null);
                        if (fitted != null)
                        {
                            using (var brush = new SolidBrush(back))
                            using (var path = Theme.Rounded(boxes[i], Math.Min((float)blocks[i].GlyphSize * 0.35f, boxes[i].Width / 3))) g.FillPath(brush, path);
                            letterings.Add(() => Write(g, fitted, font, 0, ink));
                            continue;
                        }
                    }
                    // First use empty space nearby to keep the text a good size.
                    // Cover part of the picture only when the text would be too small to read.
                    RectangleF box = Grow(g, format, text, boxes[i], Math.Max(smallest, largest * 0.65f), whole, others, 40, b => pixels.IsPlain(b, back));
                    box = Grow(g, format, text, box, smallest, whole, others, 12, b => true);
                    using (var brush = new SolidBrush(back))
                        foreach (var r in new[] { boxes[i], box })
                            using (var path = Theme.Rounded(r, Math.Min((float)blocks[i].GlyphSize * 0.35f, Math.Min(r.Width, r.Height) / 3))) g.FillPath(brush, path);
                    letterings.Add(() =>
                    {
                        using (var font = Fit(g, format, text, box, largest))
                        using (var brush = new SolidBrush(ink))
                            g.DrawString(text, font, brush, box, format);
                    });
                }
                foreach (var write in letterings) write();
            }
            return result;
        }

        static StringFormat Centred(StringFormat format)
        {
            format.Alignment = format.LineAlignment = StringAlignment.Center;
            if (TargetLanguage.RightToLeft(Target)) format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
            return format;
        }

        /// <summary>A translation with the letters that are drawn for it.</summary>
        public static string AsDrawn(string text, bool capitals, string target)
        {
            lock (Drawing) { Target = target; return capitals ? Capitals(text.Trim()) : text.Trim(); }
        }

        static string Capitals(string text)
        {
            text = text.ToUpper(Culture());
            if (Target != "el") return text;
            // Greek capitals have no accents, though they keep a diaeresis.
            return new string(text.Normalize(NormalizationForm.FormD).Where(c => c != '\u0301').ToArray()).Normalize(NormalizationForm.FormC);
        }

        /// <summary>For capitals: Turkish has its own for the letter i.</summary>
        static CultureInfo Culture()
        {
            try { return CultureInfo.GetCultureInfo(Target); }
            catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
        }

        static Lettering Fit(Graphics g, Bubble bubble, LetterFont letters, string text, RectangleF original, float largest, float smallest, bool turned = false)
        {
            using (var font = letters.At(100))
            {
                Func<string, float> measure = s => g.MeasureString(s, font, PointF.Empty, StringFormat.GenericTypographic).Width / 100;
                return turned ? Lettering.FitTurned(bubble, text, original, largest, smallest, measure) : Lettering.Fit(bubble, text, original, largest, smallest, measure);
            }
        }

        /// <summary>Fits text in the place of a column of vertical text. Only when it would be too small to read, the column gets longer over plain space, and then a little wider.</summary>
        /// <param name="plain">Where the background is plain, or null when the text may go over the drawing.</param>
        /// <param name="others">The places of the other texts, or null when the column has to stay as it is.</param>
        static Lettering FitColumn(Graphics g, Bubble plain, LetterFont letters, string text, RectangleF column, float largest, float smallest, RectangleF whole, RectangleF[] others)
        {
            Lettering best = null;
            var box = column;
            for (int n = 0; n < 8; n++)
            {
                var room = Rectangle.Intersect(Rectangle.Round(box), Rectangle.Round(whole));
                var shape = new bool[room.Width * room.Height];
                for (int y = 0; y < room.Height; y++)
                    for (int x = 0; x < room.Width; x++)
                    {
                        int px = room.X + x, py = room.Y + y;
                        shape[y * room.Width + x] = plain == null || column.Contains(px, py) || plain.Window.Contains(px, py) && plain.Shape[(py - plain.Window.Y) * plain.Window.Width + px - plain.Window.X];
                    }
                var fitted = Fit(g, new Bubble { Window = room, Shape = shape }, letters, text, column, largest, smallest, true);
                if (fitted != null && (best == null || fitted.Size > best.Size)) best = fitted;
                if (best != null && best.Size >= smallest) break;
                if (others == null) break;
                var next = n < 4 ? RectangleF.Inflate(box, 0, column.Height * 0.12f) : RectangleF.Inflate(box, largest * 0.15f, 0);
                bool free = !others.Any(o => o.IntersectsWith(next) && !o.IntersectsWith(column));
                if (n < 4 && (plain == null || !free)) { n = 3; continue; }
                if (!free) break;
                box = next;
            }
            return best;
        }

        const string Lying = "ー〜～…‥—–―（）「」『』【】《》〈〉［］｛｝〔〕：；＝｜";

        /// <summary>In text that runs from top to bottom, Chinese, Japanese and Korean characters stand upright. Other letters lie on their side.</summary>
        static bool Stands(char c) => !Lying.Contains(c) && (TextTools.IsCjk(c) || TextTools.IsHangul(c) || c >= '\u3000' && c <= '\u303F' || c >= '\uFF01' && c <= '\uFF65');

        static IEnumerable<string> Parts(string line)
        {
            for (int i = 0, from = 0; i < line.Length; i++)
                if (i + 1 == line.Length || Stands(line[i]) || Stands(line[i + 1])) { yield return line.Substring(from, i + 1 - from); from = i + 1; }
        }

        static void Write(Graphics g, Lettering lettering, LetterFont letters, float lean, Color ink, Color? outline = null)
        {
            using (var font = letters.At(lettering.Size))
            using (var brush = new SolidBrush(ink))
            using (var format = Centred(new StringFormat(StringFormat.GenericTypographic)))
            using (var measured = new StringFormat(StringFormat.GenericTypographic))
                foreach (var line in lettering.Lines)
                {
                    var before = g.Save();
                    g.TranslateTransform(line.X, line.Y);
                    if (lettering.Turned) g.RotateTransform(90);
                    if (lettering.Turned && line.Text.Any(Stands))
                    {
                        measured.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                        var parts = Parts(line.Text).Select(p => new { Text = p, Width = g.MeasureString(p, font, PointF.Empty, measured).Width }).ToList();
                        float at = -parts.Sum(p => p.Width) / 2;
                        // All outlines go under all letters.
                        foreach (bool under in outline != null ? new[] { true, false } : new[] { false })
                        {
                            float along = at;
                            foreach (var part in parts)
                            {
                                var turned = g.Save();
                                g.TranslateTransform(along + part.Width / 2, 0);
                                if (Stands(part.Text[0])) g.RotateTransform(-90);
                                // These are in the lower left of their square, and belong in the upper right here.
                                if ("、。，．".Contains(part.Text[0])) g.TranslateTransform(lettering.Size * 0.55f, -lettering.Size * 0.55f);
                                using (var path = new GraphicsPath())
                                {
                                    letters.AddTo(path, part.Text, lettering.Size, new PointF(0, letters.Drop * lettering.Size), format);
                                    if (under) using (var pen = new Pen(outline.Value, lettering.Size * 0.22f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, path);
                                    else g.FillPath(brush, path);
                                }
                                g.Restore(turned);
                                along += part.Width;
                            }
                        }
                        g.Restore(before);
                        continue;
                    }
                    if (lean > 0) using (var skew = new Matrix(1, 0, -lean, 1, 0, 0)) g.MultiplyTransform(skew);
                    if (outline != null)
                        using (var path = new GraphicsPath())
                        using (var pen = new Pen(outline.Value, lettering.Size * 0.22f) { LineJoin = LineJoin.Round })
                        {
                            letters.AddTo(path, line.Text, lettering.Size, new PointF(0, letters.Drop * lettering.Size), format);
                            g.DrawPath(pen, path); g.FillPath(brush, path);
                        }
                    else g.DrawString(line.Text, font, brush, 0, letters.Drop * lettering.Size, format);
                    g.Restore(before);
                }
        }

        static Rectangle Around(TextLine line, float pad) =>
            Rectangle.FromLTRB((int)Math.Floor(line.Left - pad), (int)Math.Floor(line.Top - pad), (int)Math.Ceiling(line.Right + pad), (int)Math.Ceiling(line.Bottom + pad));

        static LetterStyle StyleIn(Pixels pixels, TextBlock block, Bubble bubble, Color ink)
        {
            var w = bubble.Window;
            return StyleOf(block, (x, y) => w.Contains(x, y) && bubble.Letters[(y - w.Y) * w.Width + x - w.X] ? pixels.Part(x, y, bubble.Back, ink) : 0);
        }

        static LetterStyle StyleOf(TextBlock block, Func<int, int, float> ink)
        {
            var lines = block.Lines.Select(l => RectangleF.FromLTRB((float)l.Left, (float)l.Top, (float)l.Right, (float)l.Bottom));
            return LetterStyle.Of(LetterMeasure.Take(lines, (float)block.GlyphSize, ink));
        }

        static Font NewFont(string text, float size) => LetterFont.For(text, new LetterStyle(), Target).At(size);

        static bool Fits(Graphics g, StringFormat format, string text, RectangleF box, float size)
        {
            using (var font = NewFont(text, size))
            {
                if (g.MeasureString(text, font, new SizeF(box.Width, 100000), format).Height > box.Height) return false;
                // A word wider than the box would be cut in the middle.
                return text.Split(' ').All(word => g.MeasureString(word, font).Width <= box.Width);
            }
        }

        static Font Fit(Graphics g, StringFormat format, string text, RectangleF box, float largest)
        {
            if (Fits(g, format, text, box, largest)) return NewFont(text, largest);
            float low = 4, high = largest;
            for (int i = 0; i < 9; i++)
            {
                float middle = (low + high) / 2;
                if (Fits(g, format, text, box, middle)) low = middle; else high = middle;
            }
            return NewFont(text, low);
        }

        /// <summary>English needs more room than Japanese, so widen a tight box while it stays clear of the other text.</summary>
        static RectangleF Grow(Graphics g, StringFormat format, string text, RectangleF box, float smallest, RectangleF whole, RectangleF[] others, int steps, Func<RectangleF, bool> allowed)
        {
            var start = box;
            bool sideways = true, upright = true;
            for (int i = 0; i < steps && (sideways || upright) && !Fits(g, format, text, box, smallest); i++)
            {
                // Grow the shorter side first, which is the width for a column of vertical text.
                bool wide = sideways && (box.Width <= box.Height || !upright);
                float step = Math.Max(4, Math.Min(start.Width, start.Height) * 0.15f);
                var next = RectangleF.Intersect(whole, wide ? RectangleF.Inflate(box, step, 0) : RectangleF.Inflate(box, 0, step));
                if (next == box || !allowed(next) || others.Any(o => o.IntersectsWith(next) && !o.IntersectsWith(start)))
                {
                    if (wide) sideways = false; else upright = false;
                }
                else box = next;
            }
            return box;
        }
    }
}
