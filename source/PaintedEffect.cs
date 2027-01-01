using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ImageTranslate
{
    /// <summary>A sound effect that an image model painted in place of the original: only the pixels that changed, and where they go.</summary>
    public sealed class PaintedEffect : IDisposable
    {
        public Rectangle Place;
        public Bitmap Picture;
        public void Dispose() => Picture?.Dispose();

        const string Version = "1", Ending = ".paint";

        // ---- What is painted ----

        /// <summary>Whether a model can be trusted with it: a short word in Latin letters, from left to right.</summary>
        /// <param name="text">The translation as it would be drawn.</param>
        public static bool IsWanted(TextBlock block, string text)
        {
            if (!block.Effect || text.Length > 20 || text.Count(char.IsLetter) < 2 || text == block.Text) return false;
            if (text.Any(c => char.IsLetter(c) && c > '\u024F')) return false;
            var box = SoundEffects.Box(block);
            // From top to bottom, models leave out letters or repeat them.
            return box.Width >= 24 && box.Height >= 24 && box.Height <= box.Width * 1.4;
        }

        /// <summary>The part of the image that the model gets: the effect with some of the drawing around it.</summary>
        /// <param name="wider">For when the effect turned out to be larger than its box.</param>
        public static Rectangle Around(TextBlock block, Size image, bool wider = false)
        {
            var box = SoundEffects.Box(block);
            int more = wider ? Math.Max(80, (int)(Math.Min(box.Width, box.Height) * 0.6)) : Math.Max(40, (int)(Math.Min(box.Width, box.Height) * 0.18));
            box.Inflate(more, more);
            return Rectangle.Intersect(box, new Rectangle(Point.Empty, image));
        }

        /// <summary>The size to paint at: what the model is good at, in steps of 32.</summary>
        public static Size PaintSize(Size part)
        {
            double area = part.Width * (double)part.Height, scale = Math.Sqrt(Math.Max(832 * 832, Math.Min(1216 * 1216, area)) / area);
            Func<int, int> round = v => Math.Max(256, (int)Math.Round(v * scale / 32) * 32);
            return new Size(round(part.Width), round(part.Height));
        }

        // ---- Keeping only what changed ----

        /// <param name="page">The whole image.</param>
        /// <param name="before">What the model got, and what it gave back, in the same size.</param>
        /// <param name="others">The places of the other texts, which may not change.</param>
        /// <param name="changed">Where the letters are now, in pixels of the painting.</param>
        /// <param name="cutOff">Whether the old or the new letters go on past the part that the model got.</param>
        /// <returns>Null when nothing was painted, or when it runs into other text or past the edge.</returns>
        public static PaintedEffect Cut(Image page, Bitmap before, Bitmap after, Rectangle place, Rectangle effect, IEnumerable<Rectangle> others, out Rectangle changed, out bool cutOff)
        {
            int w = before.Width, h = before.Height;
            byte[] a = Bytes(before), b = Bytes(after);
            double sx = w / (double)place.Width, sy = h / (double)place.Height;
            Func<Rectangle, Rectangle> inside = r => Rectangle.Intersect(new Rectangle(0, 0, w, h), Rectangle.FromLTRB((int)((r.Left - place.X) * sx), (int)((r.Top - place.Y) * sy), (int)Math.Ceiling((r.Right - place.X) * sx), (int)Math.Ceiling((r.Bottom - place.Y) * sy)));
            var own = inside(effect);
            var closed = new bool[w * h];
            foreach (var other in others.Select(inside))
                for (int y = other.Top; y < other.Bottom; y++)
                    for (int x = other.Left; x < other.Right; x++) if (!own.Contains(x, y)) closed[y * w + x] = true;
            int strong = 0, lost = 0, edge = 0, left = w, top = h, right = 0, bottom = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4, most = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
                    bool shut = closed[y * w + x];
                    if (most > 60)
                    {
                        strong++; if (shut) lost++;
                        // The edge of the image itself is no problem.
                        if (x < 3 && place.X > 0 || y < 3 && place.Y > 0 || x >= w - 3 && place.Right < page.Width || y >= h - 3 && place.Bottom < page.Height) edge++;
                        left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
                    }
                }
            changed = strong == 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right, bottom);
            cutOff = edge > 3 * Math.Min(w, h) / 50;
            if (cutOff || strong < own.Width * own.Height * 0.02 || lost > strong * 0.02) return null;
            // Back at the size of the image, where hardly anything changed the original pixels stay. So there is no seam.
            using (var original = Scaled(page, place, place.Size))
            using (var old = Scaled(before, new Rectangle(0, 0, w, h), place.Size))
            using (var now = Scaled(after, new Rectangle(0, 0, w, h), place.Size))
            {
                byte[] o = Bytes(original), c = Bytes(old), d = Bytes(now);
                for (int y = 0; y < place.Height; y++)
                    for (int x = 0; x < place.Width; x++)
                    {
                        int i = (y * place.Width + x) * 4, most = Math.Max(Math.Abs(c[i] - d[i]), Math.Max(Math.Abs(c[i + 1] - d[i + 1]), Math.Abs(c[i + 2] - d[i + 2])));
                        bool shut = closed[Math.Min(h - 1, (int)((y + 0.5) * sy)) * w + Math.Min(w - 1, (int)((x + 0.5) * sx))];
                        double part = Math.Max(0, Math.Min(1, (most - 4) / 28.0));
                        for (int n = 0; n < 3; n++) d[i + n] = (byte)Math.Round(o[i + n] + (d[i + n] - o[i + n]) * part);
                        d[i + 3] = (byte)(shut || part == 0 ? 0 : 255);
                    }
                var cut = new Bitmap(place.Width, place.Height, PixelFormat.Format32bppArgb);
                var bits = cut.LockBits(new Rectangle(Point.Empty, place.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(d, 0, bits.Scan0, d.Length);
                cut.UnlockBits(bits);
                return new PaintedEffect { Place = place, Picture = cut };
            }
        }

        static byte[] Bytes(Bitmap picture)
        {
            var bits = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var data = new byte[picture.Width * picture.Height * 4];
            Marshal.Copy(bits.Scan0, data, 0, data.Length);
            picture.UnlockBits(bits);
            return data;
        }

        public static Bitmap Scaled(Image from, Rectangle part, Size size, PixelFormat format = PixelFormat.Format24bppRgb)
        {
            var result = new Bitmap(size.Width, size.Height, format);
            using (var g = Graphics.FromImage(result))
            using (var edges = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                edges.SetWrapMode(WrapMode.TileFlipXY); // no pale border
                g.DrawImage(from, new Rectangle(Point.Empty, size), part.X, part.Y, part.Width, part.Height, GraphicsUnit.Pixel, edges);
            }
            return result;
        }

        /// <summary>Whether what a model read in the painting is the word that was asked for. Marks such as ! do not count.</summary>
        public static bool IsSpelled(string read, string text) => Letters(read).Length > 0 && Letters(read) == Letters(text);

        static string Letters(string text) => new string((text ?? "").Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

        // ---- Saving, beside the translations ----

        static string FileFor(string image, TextBlock block, string text)
        {
            var info = new FileInfo(image); var box = SoundEffects.Box(block);
            string what = string.Join("|", Version, info.Length, info.LastWriteTimeUtc.Ticks, block.Text, text, box.X, box.Y, box.Width, box.Height);
            using (var sha = SHA256.Create())
                return Path.ChangeExtension(FolderStore.FileFor(image), null) + "." + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(what))).Replace("-", "").Substring(0, 12) + Ending;
        }

        static bool IsFileProblem(Exception e) => e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is ExternalException;

        /// <summary>Whether it was tried before, also when it did not work out.</summary>
        public static bool IsTried(string image, TextBlock block, string text)
        {
            try { return File.Exists(FileFor(image, block, text)); }
            catch (Exception e) when (IsFileProblem(e)) { return true; }
        }

        /// <param name="painted">Null when it did not work out. An empty file then keeps it from being tried each time.</param>
        /// <returns>Null, or why it could not be saved.</returns>
        public static string Save(string image, TextBlock block, string text, PaintedEffect painted)
        {
            try
            {
                string file = FileFor(image, block, text);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var stream = new MemoryStream())
                {
                    if (painted != null)
                    {
                        // Its place, and then the picture.
                        foreach (int v in new[] { painted.Place.X, painted.Place.Y, painted.Place.Width, painted.Place.Height }) stream.Write(BitConverter.GetBytes(v), 0, 4);
                        using (var png = new MemoryStream()) { painted.Picture.Save(png, ImageFormat.Png); png.WriteTo(stream); }
                    }
                    File.WriteAllBytes(file, stream.ToArray());
                }
                return null;
            }
            catch (Exception e) when (IsFileProblem(e)) { return e.Message; }
        }

        /// <summary>The paintings that there are for a page, by the number of the text.</summary>
        /// <param name="texts">The translations as they would be drawn.</param>
        public static Dictionary<int, PaintedEffect> Load(string image, IList<TextBlock> blocks, IList<string> texts, Size size)
        {
            var found = new Dictionary<int, PaintedEffect>();
            for (int i = 0; i < blocks.Count; i++)
                try
                {
                    if (!IsWanted(blocks[i], texts[i])) continue;
                    string file = FileFor(image, blocks[i], texts[i]);
                    if (!File.Exists(file)) continue;
                    var data = File.ReadAllBytes(file);
                    if (data.Length <= 16) continue;
                    var place = new Rectangle(BitConverter.ToInt32(data, 0), BitConverter.ToInt32(data, 4), BitConverter.ToInt32(data, 8), BitConverter.ToInt32(data, 12));
                    using (var stream = new MemoryStream(data, 16, data.Length - 16))
                    using (var picture = new Bitmap(stream))
                        if (picture.Size == place.Size && new Rectangle(Point.Empty, size).Contains(place)) found[i] = new PaintedEffect { Place = place, Picture = new Bitmap(picture) };
                }
                catch (Exception e) when (IsFileProblem(e)) { } // the usual lettering is drawn
            return found;
        }

        public static void Forget(string image)
        {
            try
            {
                string file = Path.ChangeExtension(FolderStore.FileFor(image), null), folder = Path.GetDirectoryName(file);
                if (Directory.Exists(folder))
                    foreach (string old in Directory.GetFiles(folder, Path.GetFileName(file) + ".*" + Ending)) File.Delete(old);
            }
            catch (Exception e) when (IsFileProblem(e)) { }
        }
    }
}
