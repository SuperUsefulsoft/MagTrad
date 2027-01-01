using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ImageTranslate
{
    public sealed class OcrOutput
    {
        public string Language = "";
        public List<TextBlock> Blocks = new List<TextBlock>();
        /// <summary>The image as it was read, as a JPEG. The positions of the blocks are in its pixels.</summary>
        public byte[] Image;
        /// <summary>Why sound effects are missing from a reading that should have them, or null.</summary>
        public string EffectsProblem;
    }

    public sealed class OcrLanguage
    {
        public string Tag, Name;
        public override string ToString() => Name;
    }

    /// <summary>A failure to read the image whose message is meant for the person.</summary>
    public sealed class ImageException : Exception
    {
        public ImageException(string message) : base(message) { }
    }

    public interface IOcr
    {
        List<OcrLanguage> Languages();
        /// <summary>Opens an image without reading it. The result is the same picture that ReadAsync works on.</summary>
        Task<byte[]> LoadAsync(byte[] image, CancellationToken cancel);
        /// <summary>A small version of an image, as a JPEG.</summary>
        Task<byte[]> ThumbnailAsync(byte[] image, int size, CancellationToken cancel);
        Task<OcrOutput> ReadAsync(byte[] image, string language, Action<byte[]> loaded, CancellationToken cancel);
        /// <summary>Reads one part again, in more ways than ReadAsync does.</summary>
        /// <param name="image">The picture that came from ReadAsync.</param>
        /// <param name="expected">The language of the rest of the image, or null.</param>
        Task<OcrOutput> ReadAreaAsync(byte[] image, Rectangle area, string language, string expected, CancellationToken cancel);
    }

    /// <summary>The OCR built into Windows 10 and 11. Runs on this computer; the image is never uploaded.</summary>
    public sealed class WindowsOcr : IOcr
    {
        public List<OcrLanguage> Languages() =>
            OcrEngine.AvailableRecognizerLanguages.Select(l => new OcrLanguage { Tag = l.LanguageTag, Name = l.DisplayName }).ToList();

        public async Task<byte[]> LoadAsync(byte[] image, CancellationToken cancel)
        {
            using (var bitmap = await DecodeAsync(image, cancel).ConfigureAwait(false)) return ToJpeg(bitmap);
        }

        public async Task<byte[]> ThumbnailAsync(byte[] image, int size, CancellationToken cancel)
        {
            using (var bitmap = await DecodeAsync(image, cancel, size).ConfigureAwait(false)) return ToJpeg(bitmap);
        }

        /// <param name="language">A language tag, or null to try every installed one.</param>
        /// <param name="loaded">Called with the picture as soon as it is open, before its text is read.</param>
        public async Task<OcrOutput> ReadAsync(byte[] image, string language, Action<byte[]> loaded, CancellationToken cancel)
        {
            var languages = Chosen(language);
            using (var bitmap = await DecodeAsync(image, cancel).ConfigureAwait(false))
            {
                var output = new OcrOutput { Image = ToJpeg(bitmap) };
                loaded(output.Image);
                if (languages.Count == 0)
                    throw NotInstalled(language);
                var texts = new List<OcrCandidate>();
                var blocks = new List<List<TextBlock>>();
                foreach (Language l in languages)
                {
                    var engine = OcrEngine.TryCreateFromLanguage(l);
                    if (engine == null) continue;
                    var result = await engine.RecognizeAsync(bitmap).AsTask(cancel).ConfigureAwait(false);
                    var found = TextTools.ToBlocks(result.Lines.Select(ToLine));
                    blocks.Add(found);
                    texts.Add(new OcrCandidate { Language = l.LanguageTag, Text = string.Join("\n", found.Select(b => b.Text)) });
                }
                int best = TextTools.PickBest(texts);
                if (best >= 0) { output.Language = texts[best].Language; output.Blocks = blocks[best]; }
                return output;
            }
        }

        public Task<OcrOutput> ReadAreaAsync(byte[] image, Rectangle area, string language, string expected, CancellationToken cancel)
        {
            var engines = Chosen(language)
                .Select(l => new { l.LanguageTag, Engine = OcrEngine.TryCreateFromLanguage(l) }).Where(e => e.Engine != null).ToDictionary(e => e.LanguageTag, e => e.Engine);
            if (engines.Count == 0) throw NotInstalled(language);
            return AreaReader.ReadAsync(image, area, engines.Keys.ToList(), expected, (int)OcrEngine.MaxImageDimension, async (picture, tag) =>
            {
                using (var bitmap = ToSoftwareBitmap(picture))
                    return (await engines[tag].RecognizeAsync(bitmap).AsTask(cancel).ConfigureAwait(false)).Lines.Select(ToLine).ToList();
            });
        }

        static List<Language> Chosen(string language)
        {
            var tags = SourceLanguage.Choose(OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag), language);
            return OcrEngine.AvailableRecognizerLanguages.Where(l => tags.Contains(l.LanguageTag)).ToList();
        }

        static ImageException NotInstalled(string language) => new ImageException(language == null
            ? "Windows has no OCR language installed. Run \"Add languages.cmd\"."
            : "Windows cannot read " + (SourceLanguage.NameOf(language) ?? language) + " yet. Open Settings and click Save to install it.");

        static SoftwareBitmap ToSoftwareBitmap(Bitmap bitmap)
        {
            var bits = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var pixels = new byte[bitmap.Width * bitmap.Height * 4]; // 4 bytes a pixel, so rows have no padding
            Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
            bitmap.UnlockBits(bits);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, bitmap.Width, bitmap.Height, BitmapAlphaMode.Premultiplied);
        }

        /// <summary>Puts see-through images on white. Otherwise black text on nothing would be black on black.</summary>
        static void Flatten(SoftwareBitmap bitmap)
        {
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyToBuffer(pixels.AsBuffer());
            bool changed = false;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int white = 255 - pixels[i + 3];
                if (white == 0) continue;
                for (int c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, pixels[i + c] + white);
                pixels[i + 3] = 255;
                changed = true;
            }
            if (changed) bitmap.CopyFromBuffer(pixels.AsBuffer());
        }

        static byte[] ToJpeg(SoftwareBitmap source)
        {
            var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
            source.CopyToBuffer(pixels.AsBuffer());
            using (var bitmap = new Bitmap(source.PixelWidth, source.PixelHeight, PixelFormat.Format32bppRgb))
            using (var stream = new MemoryStream())
            using (var quality = new EncoderParameters(1))
            {
                var bits = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                Marshal.Copy(pixels, 0, bits.Scan0, pixels.Length); // 4 bytes a pixel, so rows have no padding
                bitmap.UnlockBits(bits);
                quality.Param[0] = new EncoderParameter(Encoder.Quality, 93L);
                bitmap.Save(stream, ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid), quality);
                return stream.ToArray();
            }
        }

        static TextLine ToLine(OcrLine line) => new TextLine
        {
            Text = line.Text,
            Left = line.Words.Min(w => w.BoundingRect.Left),
            Top = line.Words.Min(w => w.BoundingRect.Top),
            Right = line.Words.Max(w => w.BoundingRect.Right),
            Bottom = line.Words.Max(w => w.BoundingRect.Bottom),
        };

        static async Task<SoftwareBitmap> DecodeAsync(byte[] image, CancellationToken cancel, int largest = 0)
        {
            using (var stream = new MemoryStream(image))
            using (var random = stream.AsRandomAccessStream())
            {
                try
                {
                    var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(random).AsTask(cancel).ConfigureAwait(false);
                    double longest = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
                    // Small text reads much better enlarged, and the engine refuses images over its limit.
                    double scale = Math.Min(longest < 1300 ? 2 : 1, OcrEngine.MaxImageDimension / longest);
                    if (largest > 0) scale = Math.Min(1, largest / longest);
                    var transform = new BitmapTransform
                    {
                        ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)),
                        ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)),
                        InterpolationMode = BitmapInterpolationMode.Fant
                    };
                    var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                        ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(cancel).ConfigureAwait(false);
                    Flatten(bitmap);
                    return bitmap;
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    throw new ImageException("Windows cannot open this image format. Save it as PNG or JPEG in another program and try again.");
                }
            }
        }
    }
}
