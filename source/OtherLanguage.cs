using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>A second language in the images, such as Japanese sound effects in a Chinese comic.</summary>
    public sealed class OtherLanguage : ITranslator, IHelped
    {
        readonly ITranslator _usual, _other;
        readonly string _from, _also;

        public bool Used { get; private set; }
        public string Problem { get; private set; }

        /// <param name="usual">Translates from the first language, and the other one from the second.</param>
        /// <param name="from">The first language, or null for automatic.</param>
        public OtherLanguage(ITranslator usual, ITranslator other, string from, string also) { _usual = usual; _other = other; _from = from; _also = also; }

        /// <summary>The second language from Settings, or null when there is none.</summary>
        public static string Of(Settings s) => s.AlsoLanguage == null || s.OcrLanguage != null && SourceLanguage.Same(s.AlsoLanguage, s.OcrLanguage) ? null : s.AlsoLanguage;

        // ---- Translating: what fails is sent again as the other language ----

        public async Task<List<string>> TranslateAsync(IList<string> paragraphs, string ocrLanguage, TargetLanguage target, CancellationToken cancel)
        {
            Used = false; Problem = null;
            List<string> result;
            try { result = await Ask(_usual, paragraphs, ocrLanguage, target, cancel).ConfigureAwait(false); }
            // When nothing more is taken or nobody answers, another language makes no difference.
            catch (TranslationException e) when (!e.LimitReached && !e.Unreachable && paragraphs.Any(p => Differs(p, ocrLanguage)))
            {
                // One by one, as the others are still in the first language.
                result = new List<string>();
                foreach (string text in paragraphs)
                {
                    var one = new[] { text };
                    try { result.AddRange(await Ask(_usual, one, ocrLanguage, target, cancel).ConfigureAwait(false)); }
                    catch (TranslationException again) when (!again.LimitReached && !again.Unreachable && Differs(text, ocrLanguage)) { result.AddRange(await Ask(_other, one, ocrLanguage, target, cancel).ConfigureAwait(false)); }
                }
            }
            var left = Enumerable.Range(0, result.Count).Where(i => Untranslated(paragraphs[i], result[i], target) && Differs(paragraphs[i], ocrLanguage)).ToList();
            if (left.Count == 0) return result;
            try
            {
                var second = await Ask(_other, left.Select(i => paragraphs[i]).ToList(), ocrLanguage, target, cancel).ConfigureAwait(false);
                for (int n = 0; n < left.Count; n++) if (!Untranslated(paragraphs[left[n]], second[n], target)) result[left[n]] = second[n];
            }
            catch (TranslationException) { } // the rest is still worth showing
            return result;
        }

        async Task<List<string>> Ask(ITranslator translator, IList<string> texts, string ocrLanguage, TargetLanguage target, CancellationToken cancel)
        {
            var result = await translator.TranslateAsync(texts, ocrLanguage, target, cancel).ConfigureAwait(false);
            if (SecondService.IsUsed(translator)) { Used = true; Problem = SecondService.ProblemOf(translator); }
            return result;
        }

        /// <summary>Whether the text would be sent as another language the second time.</summary>
        bool Differs(string text, string ocrLanguage) => text.Any(char.IsLetter) && TextTools.GuessLanguage(text, ocrLanguage, _from) != TextTools.GuessLanguage(text, ocrLanguage, _also);

        /// <summary>Whether a service gave back nothing of use.</summary>
        public static bool Untranslated(string text, string result, TargetLanguage target)
        {
            if (!text.Any(char.IsLetter)) return false;
            if (!result.Any(char.IsLetterOrDigit)) return true;
            Func<char, bool> asian = c => TextTools.IsCjk(c) || TextTools.IsHangul(c);
            if (!text.Any(asian)) return false; // a name can well stay as it is
            if (new[] { "ja", "zh", "ko" }.Contains(target.Code.Split('-')[0])) return false; // 大丈夫 can be right in both
            return result.Count(asian) * 2 >= result.Count(char.IsLetter);
        }

        // ---- Reading: what only the other language can read is added ----

        /// <summary>Adds what is clearly in the other language, in the place of what it was misread as.</summary>
        /// <returns>Places with text that the first language missed, and that is not clearly in the other one.</returns>
        public static List<Rectangle> Add(OcrOutput reading, IEnumerable<TextBlock> others, string language)
        {
            var blocks = reading.Blocks.ToList(); var missed = new List<Rectangle>();
            foreach (var other in others)
            {
                var box = SoundEffects.Box(other);
                int letters = other.Text.Count(char.IsLetter);
                var same = blocks.Where(b => SoundEffects.Share(SoundEffects.Box(b), box) > 0.3 || SoundEffects.Share(box, SoundEffects.Box(b)) > 0.3).ToList();
                if (!IsClearly(other.Text, language, reading.Language, string.Concat(same.Select(b => b.Text))))
                {
                    if (same.Count == 0 && letters >= 3 && !other.Text.Any(char.IsSymbol)) missed.Add(box);
                    continue;
                }
                // A small piece of a longer text, or a longer text that was read well, stays as it is.
                if (same.Any(b => SoundEffects.Share(SoundEffects.Box(b), box) < 0.5 || b.Text.Count(char.IsLetter) > letters * 1.5 + 1)) continue;
                blocks.RemoveAll(same.Contains);
                // Drawn like a sound effect, and with its usual translation.
                other.Effect = SoundEffects.English(other.Text) != null;
                blocks.Add(other);
            }
            if (blocks.Count > 0 && !blocks.Any(reading.Blocks.Contains)) reading.Language = language; // nothing of the first one is left
            reading.Blocks = blocks;
            return missed;
        }

        /// <summary>Whether a text is in a script that the language has and the rest of the image does not.</summary>
        /// <param name="instead">What the same place was read as in the language of the rest.</param>
        public static bool IsClearly(string text, string language, string rest, string instead = "")
        {
            int letters = text.Count(char.IsLetter);
            string l = (language ?? "").Split('-')[0].ToLowerInvariant(), r = (rest ?? "").Split('-')[0].ToLowerInvariant();
            if (letters < 2 || l == r || !TextTools.HasOwnScript(language ?? "") || text.Any(char.IsSymbol)) return false;
            // Japanese and Chinese share characters, and only kana tells them apart. A few are misread strokes.
            if (l == "ja" && r == "zh") return HasKana(text);
            if (l == "zh" && r == "ja") return letters >= 4 && !HasKana(instead) && instead.Length > 0;
            return TextTools.NativeLetters(text, language) * 2 >= letters;
        }

        static bool HasKana(string text) { int kana = text.Count(TextTools.IsKana); return kana >= 2 && kana >= text.Count(char.IsLetter) * 0.3; }

        /// <summary>Whether most of an image is in the second language after all, which matters when the first one is automatic.</summary>
        public static bool IsMost(IEnumerable<TextBlock> blocks, string language)
        {
            var all = blocks.ToList();
            return all.Where(b => language.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? HasKana(b.Text) : TextTools.NativeLetters(b.Text, language) * 2 >= b.Text.Count(char.IsLetter)).Sum(b => b.Text.Count(char.IsLetter)) > all.Sum(b => b.Text.Count(char.IsLetter)) * 0.6;
        }
    }
}