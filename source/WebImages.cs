using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>Translates single images from websites. The text is kept for a while, so that a page seen again costs nothing.</summary>
    public sealed class WebImages
    {
        readonly IOcr _ocr;
        readonly Func<Settings, ITranslator> _makeTranslator;
        readonly Func<IArtFill> _fill;
        readonly string _store;
        static readonly TimeSpan Kept = TimeSpan.FromDays(60);

        public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImageTranslate");

        /// <param name="fill">Gives what fills in drawings, or null when that is not possible.</param>
        public WebImages(IOcr ocr, Func<Settings, ITranslator> makeTranslator, string store, Func<IArtFill> fill = null)
        {
            _ocr = ocr; _makeTranslator = makeTranslator; _store = store; _fill = fill ?? (() => null);
            try
            {
                if (Directory.Exists(store))
                    foreach (var old in new DirectoryInfo(store).GetFiles("*.json").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow - Kept)) old.Delete();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <param name="always">Also translate text in Latin script. Otherwise that is left alone unless its language was chosen in Settings, as websites are full of it.</param>
        /// <returns>The translated image as a JPEG, or null when there is nothing to translate.</returns>
        public async Task<byte[]> TranslateAsync(byte[] image, Settings settings, bool always, CancellationToken cancel)
        {
            string readWith = settings.OcrLanguage ?? "Automatic: " + string.Join(",", _ocr.Languages().Select(l => l.Tag).OrderBy(t => t));
            string also = OtherLanguage.Of(settings);
            if (also != null) readWith += " and " + also;
            var effects = LocalAi.For(settings);
            var reworder = LocalAi.Reworder(settings);
            string plainReadWith = readWith;
            if (effects != null) readWith += ", effects: " + effects.Id;
            string translatedWith = Translators.SavedAs(settings, false), secondWith = Translators.Second(settings) == null ? null : Translators.SavedAs(settings, true);
            string file = FileFor(image);
            var saved = Load(file, readWith);
            OcrOutput reading;
            if (saved == null)
            {
                reading = await _ocr.ReadAsync(image, settings.OcrLanguage, also, i => { }, cancel).ConfigureAwait(false);
                if (effects != null) await SoundEffects.AddAsync(reading, effects, cancel).ConfigureAwait(false);
                if (reading.EffectsProblem != null) readWith = plainReadWith; // looked for again the next time
                saved = new FolderStore.SavedImage { Format = 1, ReadWith = readWith, Language = reading.Language, Blocks = FolderStore.ToSaved(reading.Blocks), Translations = new Dictionary<string, List<string>>() };
                Save(file, saved);
            }
            else reading = new OcrOutput { Language = saved.Language, Blocks = FolderStore.Blocks(saved) };
            if (reading.Blocks.Count == 0 || !always && settings.OcrLanguage == null && !TextTools.HasOwnScript(reading.Language ?? "") && !reading.Blocks.Any(b => b.Effect && b.Text.Any(c => TextTools.IsCjk(c) || TextTools.IsHangul(c)))) return null;

            bool bySecond;
            var translated = FolderStore.Translation(saved, translatedWith, secondWith, out bySecond);
            if (translated == null)
            {
                var translator = _makeTranslator(settings);
                bool draftBySecond = false;
                var draft = reworder == null ? null : FolderStore.Translation(saved, Rewording.Draft(translatedWith), Rewording.Draft(secondWith), out draftBySecond);
                translated = draft ?? await SoundEffects.TranslateAsync(reading.Blocks.Select(b => b.Text).ToList(), reading.Blocks.Select(b => b.Effect).ToList(), reading.Language, TargetLanguage.For(settings.Target), translator, effects, null, cancel).ConfigureAwait(false);
                string savedAs = draftBySecond || SecondService.IsUsed(translator) ? secondWith : translatedWith;
                saved.Translations[Rewording.Draft(savedAs)] = translated;
                if (reworder != null)
                    try
                    {
                        if (reading.Image == null) reading.Image = await _ocr.LoadAsync(image, cancel).ConfigureAwait(false);
                        translated = await Rewording.ApplyAsync(reworder, reading.Image, reading.Blocks, translated, TargetLanguage.For(settings.Target), cancel).ConfigureAwait(false);
                        saved.Translations[savedAs] = translated;
                    }
                    catch (EffectsException) { } // the draft is shown, and this is tried again the next time
                Save(file, saved);
            }
            if (translated.Zip(reading.Blocks, (t, b) => t.Trim() == b.Text).All(same => same)) return null;
            var picture = reading.Image ?? await _ocr.LoadAsync(image, cancel).ConfigureAwait(false);
            using (var drawn = Overlay.Render(picture, reading.Blocks, translated, settings.Capitals, settings.Target, settings.MatchStyle, settings.FillArt ? _fill() : null))
            using (var stream = new MemoryStream())
            using (var quality = new EncoderParameters(1))
            {
                quality.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
                drawn.Save(stream, ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid), quality);
                return stream.ToArray();
            }
        }

        string FileFor(byte[] image)
        {
            using (var sha = SHA256.Create()) return Path.Combine(_store, BitConverter.ToString(sha.ComputeHash(image)).Replace("-", "").Substring(0, 40) + ".json");
        }

        static FolderStore.SavedImage Load(string file, string readWith)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var saved = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<FolderStore.SavedImage>(File.ReadAllText(file));
                return FolderStore.IsWhole(saved) && saved.ReadWith == readWith ? saved : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException) { return null; }
        }

        static void Save(string file, FolderStore.SavedImage saved)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(saved));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // it only costs time the next time
        }
    }
}
