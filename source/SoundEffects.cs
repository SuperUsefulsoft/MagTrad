using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>Why sound effects could not be read. The message is meant for the person. Everything else goes on without them.</summary>
    public sealed class EffectsException : Exception
    {
        public EffectsException(string message) : base(message) { }
    }

    /// <summary>Finds and translates words like BOOM that are drawn into the picture, which ordinary text recognition misses.</summary>
    public interface IEffectReader
    {
        /// <summary>What a saved result depends on, such as the name of the model.</summary>
        string Id { get; }
        Task<List<TextBlock>> FindAsync(byte[] image, CancellationToken cancel);
        /// <summary>The text in one part of an image, and whether it is a sound effect.</summary>
        Task<KeyValuePair<string, bool>> ReadAreaAsync(byte[] image, Rectangle area, CancellationToken cancel);
        Task<List<string>> TranslateAsync(IList<string> effects, TargetLanguage target, CancellationToken cancel);
    }

    /// <summary>Brings sound effects together with the text that was read in the usual way.</summary>
    public static class SoundEffects
    {
        public static TextBlock Block(string text, Rectangle box)
        {
            var block = new TextBlock { Text = text, Effect = true };
            block.Lines.Add(new TextLine { Text = text, Left = box.Left, Top = box.Top, Right = box.Right, Bottom = box.Bottom });
            return block;
        }

        public static Rectangle Box(TextBlock b) => Rectangle.FromLTRB((int)b.Left, (int)b.Top, (int)Math.Ceiling(b.Right), (int)Math.Ceiling(b.Bottom));

        // ---- Reading ----

        /// <summary>Adds the sound effects to a reading. Without them, the reading says why.</summary>
        public static async Task AddAsync(OcrOutput reading, IEffectReader reader, CancellationToken cancel)
        {
            try { Merge(reading, await reader.FindAsync(reading.Image, cancel).ConfigureAwait(false)); }
            catch (EffectsException e) { reading.EffectsProblem = e.Message; }
        }

        public static void Merge(OcrOutput reading, IList<TextBlock> effects)
        {
            var blocks = reading.Blocks.ToList();
            // Effects that were read in the second language. Their places are exact, where the model only comes close.
            var known = blocks.Where(b => b.Effect).ToList();
            foreach (var effect in effects)
            {
                var box = Box(effect);
                var twin = known.FirstOrDefault(b => b.Text == effect.Text && Near(Box(b), box));
                if (twin != null && blocks.Contains(twin)) { known.Remove(twin); continue; }
                var same = blocks.Where(b => (!b.Effect || reading.Blocks.Contains(b)) && (Share(Box(b), box) > 0.5 || Share(box, Box(b)) > 0.5)).ToList();
                // A whole sentence was read there, so it is speech that was taken for a sound effect.
                if (same.Any(b => !IsShort(b.Text))) continue;
                blocks.RemoveAll(b => same.Contains(b));
                blocks.Add(effect);
            }
            reading.Blocks = blocks;
            if (string.IsNullOrEmpty(reading.Language) && blocks.Count > 0) reading.Language = LanguageOf(string.Concat(blocks.Select(b => b.Text)));
        }

        /// <summary>Takes what the local model read in an area, when that is a sound effect or when nothing else could be read.</summary>
        public static void Choose(OcrOutput found, Rectangle area, KeyValuePair<string, bool> read)
        {
            if (read.Key.Length == 0 || !read.Value && found.Blocks.Count > 0) return;
            var block = Block(read.Key, area);
            block.Effect = read.Value;
            found.Blocks = new List<TextBlock> { block };
            found.Language = LanguageOf(read.Key);
        }

        /// <summary>Whether two boxes are closer together than the size of the larger one.</summary>
        static bool Near(Rectangle a, Rectangle b)
        {
            int size = new[] { a.Width, a.Height, b.Width, b.Height }.Max();
            return Math.Abs(a.X + a.Width / 2 - b.X - b.Width / 2) < size && Math.Abs(a.Y + a.Height / 2 - b.Y - b.Height / 2) < size;
        }

        /// <summary>The share of the first box that the second one covers.</summary>
        public static double Share(Rectangle of, Rectangle by)
        {
            var both = Rectangle.Intersect(of, by);
            return both.Width * (double)both.Height / Math.Max(1, of.Width * (double)of.Height);
        }

        static string LanguageOf(string text) => text.Any(TextTools.IsKana) ? "ja" : text.Any(TextTools.IsHangul) ? "ko" : text.Any(TextTools.IsHan) ? "zh-Hans" : "en";

        /// <summary>Whether a text is short enough for a sound effect.</summary>
        public static bool IsShort(string text) => text.Count(char.IsLetter) <= (text.Any(c => TextTools.IsCjk(c) || TextTools.IsHangul(c)) ? 8 : 16);

        /// <summary>Whether a second reading, up close, can take the place of the first. In another script it is more likely a guess.</summary>
        public static bool IsBetter(string close, string first) =>
            close.Any(char.IsLetter) && !close.Contains("\n") && close.Length <= first.Length * 2 + 2 && LanguageOf(close) == LanguageOf(first);

        // ---- Translating ----

        /// <summary>Translates sound effects with the local model and everything else with the service.</summary>
        /// <param name="effects">Which of the texts are sound effects.</param>
        /// <param name="reader">Null when there is none. Sound effects then go to the service as well.</param>
        /// <param name="known">Translations by the same service from before, so that nothing is sent twice. Can be null.</param>
        public static async Task<List<string>> TranslateAsync(IList<string> texts, IList<bool> effects, string language, TargetLanguage target, ITranslator translator, IEffectReader reader, IDictionary<string, string> known, CancellationToken cancel)
        {
            var result = new string[texts.Count];
            var ask = new List<int>();
            for (int i = 0; i < texts.Count; i++)
            {
                string before;
                if (!effects[i]) { if (known != null && known.TryGetValue(texts[i], out before)) result[i] = before; continue; }
                // An English sound effect can stay as it was drawn.
                if (target.Code == "en" && !texts[i].Any(c => char.IsLetter(c) && c > '\u024F')) result[i] = texts[i];
                else if (target.Code == "en" && English(texts[i]) != null) result[i] = English(texts[i]);
                else ask.Add(i);
            }
            if (ask.Count > 0 && reader != null)
                try
                {
                    var answers = await reader.TranslateAsync(ask.Select(i => texts[i] + (English(texts[i]) == null ? "" : " (" + English(texts[i]) + ")")).ToList(), target, cancel).ConfigureAwait(false);
                    for (int n = 0; n < ask.Count; n++) if (answers[n].Length > 0 && answers[n].Length <= 40) result[ask[n]] = answers[n];
                }
                catch (EffectsException) { } // the service then does these too
            var rest = Enumerable.Range(0, texts.Count).Where(i => result[i] == null).ToList();
            if (rest.Count > 0)
            {
                var translated = await translator.TranslateAsync(rest.Select(i => texts[i]).ToList(), language, target, cancel).ConfigureAwait(false);
                for (int n = 0; n < rest.Count; n++) result[rest[n]] = translated[n];
            }
            return result.ToList();
        }

        // Common ones, which models tend to spell out instead of translating. A star stands for a part that is repeated.
        static readonly Dictionary<string, string> Common = new Dictionary<string, string>
        {
            { "ド*", "RUMBLE" }, { "ゴ*", "RUMBLE" }, { "ゴロ*", "RUMBLE" }, { "ドキ*", "BA-DUMP" }, { "ドクン", "BA-DUMP" }, { "ザワ*", "MURMUR" }, { "ガタ*", "RATTLE" }, { "ガヤ*", "CHATTER" },
            { "バン", "BAM" }, { "バン*", "BAM BAM" }, { "ドン", "BOOM" }, { "ドン*", "BOOM BOOM" }, { "ドカン", "KABOOM" }, { "ドガン", "KABOOM" }, { "ガシャン", "CRASH" }, { "パリン", "SMASH" },
            { "ザ", "FSSSH" }, { "シン", "SILENCE" }, { "キラ*", "SPARKLE" }, { "ニヤ", "GRIN" }, { "ビク", "FLINCH" }, { "ヒュ", "WHOOSH" }, { "ビュ", "WHOOSH" }, { "ゴクリ", "GULP" }, { "コン*", "KNOCK KNOCK" },
            { "砰", "BANG" }, { "砰*", "BANG BANG" }, { "轰", "BOOM" }, { "轟", "BOOM" }, { "轰隆", "RUMBLE" }, { "轰隆隆", "RUMBLE" }, { "咚", "THUD" }, { "咚*", "THUD THUD" }, { "啪", "SMACK" }, { "嗖", "WHOOSH" }, { "咔嚓", "CRACK" }, { "哗啦", "SPLASH" },
            { "쾅", "BOOM" }, { "쾅*", "BOOM BOOM" }, { "쿵", "THUD" }, { "쿵*", "THUD THUD" }, { "두근*", "BA-DUMP" }, { "덜컹", "CLATTER" }, { "휙", "WHOOSH" }, { "우르르", "RUMBLE" }, { "쨍그랑", "CRASH" }
        };

        /// <summary>The usual English for a common sound effect, or null.</summary>
        public static string English(string text)
        {
            // Long vowels and small marks only change how it is drawn out. Hiragana and katakana are the same sounds.
            string plain = new string(text.Where(c => char.IsLetter(c) && !"ーっッ".Contains(c)).Select(c => c >= '\u3041' && c <= '\u3096' ? (char)(c + 0x60) : c).ToArray());
            string found;
            if (!Common.TryGetValue(plain, out found))
                for (int part = 1; part <= plain.Length / 2 && found == null; part++)
                    if (plain.Length % part == 0 && Enumerable.Range(0, plain.Length).All(i => plain[i] == plain[i % part])) Common.TryGetValue(plain.Substring(0, part) + "*", out found);
            return found == null ? null : found + (text.Contains("!") || text.Contains("！") ? "!" : "");
        }
    }
}
