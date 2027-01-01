using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ImageTranslate
{
    /// <summary>One line of recognised text and where it sits in the image.</summary>
    public sealed class TextLine
    {
        public string Text;
        public double Left, Top, Right, Bottom;
        public double Height => Bottom - Top;
        public double Width => Right - Left;
        /// <summary>A column of Japanese or Chinese text written from top to bottom.</summary>
        public bool IsVertical => Height > Width * 1.8 && (Text ?? "").Count(TextTools.IsCjk) >= 2;
    }

    /// <summary>Lines that belong together, as one piece of text to translate and place.</summary>
    public sealed class TextBlock
    {
        public string Text;
        /// <summary>A sound effect that is drawn into the picture, such as BOOM.</summary>
        public bool Effect;
        public readonly List<TextLine> Lines = new List<TextLine>();
        public double Left => Lines.Min(l => l.Left);
        public double Top => Lines.Min(l => l.Top);
        public double Right => Lines.Max(l => l.Right);
        public double Bottom => Lines.Max(l => l.Bottom);
        /// <summary>About the height of one character.</summary>
        public double GlyphSize => Lines.Average(l => l.IsVertical ? l.Width : l.Height);
        public bool IsVertical => Lines.All(l => l.IsVertical);
        /// <summary>A tall, narrow block of vertical text. Horizontal text would not fit in its place.</summary>
        public bool IsColumn => IsVertical && Bottom - Top >= (Right - Left) * 2;
    }

    /// <summary>The text one OCR language read from an image.</summary>
    public sealed class OcrCandidate
    {
        public string Language;
        public string Text;
    }

    public static class TextTools
    {
        public static bool IsKana(char c) => c >= '\u3040' && c <= '\u30FF' || c >= '\uFF66' && c <= '\uFF9D';
        public static bool IsHan(char c) => c >= '\u3400' && c <= '\u9FFF' || c >= '\uF900' && c <= '\uFAFF';
        public static bool IsHangul(char c) => c >= '\uAC00' && c <= '\uD7A3' || c >= '\u1100' && c <= '\u11FF';
        public static bool IsCjk(char c) => IsKana(c) || IsHan(c);
        static bool IsCjkMark(char c) => c >= '\u3000' && c <= '\u303F' || c >= '\uFF00' && c <= '\uFF65';

        // Korean puts spaces between words, so it is deliberately not in this list.
        static bool JoinsWithoutSpace(char c) => IsKana(c) || IsHan(c) || IsCjkMark(c);

        /// <summary>Windows OCR puts a space between every Japanese or Chinese character. Remove those.</summary>
        public static string CleanSpaces(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == ' ' && sb.Length > 0 && i + 1 < s.Length
                    && JoinsWithoutSpace(sb[sb.Length - 1]) && JoinsWithoutSpace(s[i + 1]))
                    continue;
                sb.Append(s[i]);
            }
            return sb.ToString().Trim();
        }

        /// <summary>Joins lines that belong together, so sentences are translated whole.</summary>
        public static List<TextBlock> ToBlocks(IEnumerable<TextLine> lines)
        {
            var result = new List<TextBlock>();
            TextLine previous = null;
            foreach (var line in lines)
            {
                string text = CleanSpaces(line.Text ?? "");
                if (text.Length == 0) continue;
                if (previous != null && BelongTogether(previous, line))
                {
                    string before = result[result.Count - 1].Text;
                    if (before.Length > 1 && before.EndsWith("-") && char.IsLetter(before[before.Length - 2]) && char.IsLower(text[0]))
                        before = before.Substring(0, before.Length - 1);
                    else if (!(JoinsWithoutSpace(before[before.Length - 1]) && JoinsWithoutSpace(text[0])))
                        before += " ";
                    result[result.Count - 1].Text = before + text;
                }
                else result.Add(new TextBlock { Text = text });
                result[result.Count - 1].Lines.Add(line);
                previous = line;
            }
            return result;
        }

        static bool BelongTogether(TextLine a, TextLine b)
        {
            if (a.IsVertical != b.IsVertical) return false;
            if (a.IsVertical)
            {
                // Columns run from right to left.
                double narrow = Math.Min(a.Width, b.Width), wide = Math.Max(a.Width, b.Width), space = a.Left - b.Right;
                return narrow > 0 && wide <= narrow * 1.7 && space <= narrow * 1.1 && space >= -narrow * 0.6
                    && Math.Min(a.Bottom, b.Bottom) > Math.Max(a.Top, b.Top);
            }
            double small = Math.Min(a.Height, b.Height), large = Math.Max(a.Height, b.Height);
            if (small <= 0 || large > small * 1.7) return false;
            double gap = b.Top - a.Bottom;
            if (gap > small * 0.9 || gap < -small * 0.6) return false;
            return Math.Min(a.Right, b.Right) > Math.Max(a.Left, b.Left);
        }

        static bool IsNative(char c, string language)
        {
            string l = language.ToLowerInvariant();
            if (l.StartsWith("ja")) return IsKana(c) || IsHan(c);
            if (l.StartsWith("zh")) return IsHan(c);
            if (l.StartsWith("ko")) return IsHangul(c);
            if (l.StartsWith("ru") || l.StartsWith("uk") || l.StartsWith("bg") || l.StartsWith("sr-cyrl"))
                return c >= '\u0400' && c <= '\u04FF';
            if (l.StartsWith("el")) return c >= '\u0370' && c <= '\u03FF';
            if (l.StartsWith("ar")) return c >= '\u0600' && c <= '\u06FF';
            return false;
        }

        /// <summary>The letters that belong to the language, or all letters for a language in Latin script.</summary>
        public static int NativeLetters(string text, string language) =>
            HasOwnScript(language) ? text.Count(c => IsNative(c, language)) : text.Count(char.IsLetter);

        public static bool HasOwnScript(string language) =>
            new[] { "ja", "zh", "ko", "ru", "uk", "bg", "sr-cyrl", "el", "ar" }
                .Any(p => language.StartsWith(p, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Windows OCR reports no confidence, so choose by script: a language with its own script wins
        /// when it really found that script, and otherwise the reading with the most letters does.
        /// </summary>
        public static int PickBest(IList<OcrCandidate> all)
        {
            int best = -1, bestLetters = 0;
            double bestLatin = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (HasOwnScript(all[i].Language)) continue;
                int n = all[i].Text.Count(char.IsLetter);
                // They all find about the same letters, but only the right one gets its accents, and so its words, right.
                double score = n * (1 + CommonWords.Share(all[i].Text, all[i].Language));
                if (score > bestLatin) { best = i; bestLatin = score; }
                bestLetters = Math.Max(bestLetters, n);
            }
            int bestNative = -1;
            double bestScore = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (!HasOwnScript(all[i].Language)) continue;
                int letters = all[i].Text.Count(char.IsLetter);
                double native = all[i].Text.Count(c => IsNative(c, all[i].Language));
                bool cjk = all[i].Text.Any(c => IsHan(c) || IsKana(c) || IsHangul(c));
                // One Chinese character carries about as much as three Latin letters.
                if (native < 2 || native < letters * 0.3 || letters * (cjk ? 3 : 1) < bestLetters * 0.6) continue;
                // Japanese with hardly any kana is more likely Chinese.
                if (all[i].Language.StartsWith("ja", StringComparison.OrdinalIgnoreCase) && !LooksJapanese(all[i].Text)) native *= 0.5;
                native *= 1 + CommonWords.Share(all[i].Text, all[i].Language); // tells Russian from Ukrainian, for example
                if (native > bestScore) { bestNative = i; bestScore = native; }
            }
            if (bestNative >= 0) return bestNative;
            if (best >= 0) return best;
            for (int i = 0; i < all.Count; i++)
                if (all[i].Text.Any(char.IsLetterOrDigit)) return i;
            return -1;
        }

        /// <summary>True when kana is a real share of the text, not one misread stroke in Chinese.</summary>
        static bool LooksJapanese(string text)
        {
            int kana = text.Count(IsKana);
            return kana > 0 && kana >= 0.15 * text.Count(IsCjk);
        }

        /// <summary>The source language when its script or its words give it away, or null.</summary>
        /// <param name="chosen">The language the person chose for the images, or null.</param>
        public static string GuessLanguage(string text, string ocrLanguage, string chosen = null)
        {
            string l = chosen ?? ocrLanguage ?? "";
            if (LooksJapanese(text)) return "ja";
            if (text.Any(IsHangul)) return "ko";
            if (text.Any(IsCjk))
            {
                if (l.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "ja";
                bool traditional = l.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0
                    || l.EndsWith("TW", StringComparison.OrdinalIgnoreCase) || l.EndsWith("HK", StringComparison.OrdinalIgnoreCase);
                return traditional ? "zh-TW" : "zh-CN";
            }
            int letters = text.Count(char.IsLetter);
            if (HasOwnScript(l))
            {
                if (letters > 0 && NativeLetters(text, l) * 2 > letters) return Plain((chosen == null ? CommonWords.Guess(text) : null) ?? l);
            }
            // Serbian in Latin letters has the same code as in Cyrillic, which a service would take it for.
            else if (chosen != null) return Plain(chosen) == "sr" ? null : Plain(chosen);
            string guess = CommonWords.Guess(text);
            return guess == "sr-latn" ? null : Plain(guess);
        }

        static string Plain(string tag) => tag == null ? null : TargetLanguage.Find(tag)?.Code;

        static bool IsThai(char c) => c >= '\u0E00' && c <= '\u0E7F';

        /// <summary>The places where text without spaces may go to the next line: after any character, or after a word in Thai.</summary>
        public static List<string> Pieces(string text)
        {
            if (text.Any(IsThai)) return ThaiWords(text);
            var pieces = new List<string>();
            string piece = "";
            foreach (char c in text)
            {
                if (piece.Length > 0 && (IsCjk(c) || IsCjk(piece[piece.Length - 1])) && !char.IsPunctuation(c)) { pieces.Add(piece); piece = ""; }
                piece += c;
            }
            pieces.Add(piece);
            return pieces;
        }

        static List<string> ThaiWords(string text)
        {
            try
            {
                var words = WindowsWords.Split(text);
                if (words.Count > 0 && string.Concat(words) == text) return words;
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { } // not on this Windows
            // Never between a letter and the marks above or below it.
            var letters = new List<string>();
            for (var all = System.Globalization.StringInfo.GetTextElementEnumerator(text); all.MoveNext();)
            {
                string letter = (string)all.Current, before = letters.Count > 0 ? letters[letters.Count - 1] : "";
                bool stays = before.Length > 0 && (before[before.Length - 1] >= '\u0E40' && before[before.Length - 1] <= '\u0E44' || "\u0E30\u0E32\u0E33\u0E45\u0E46\u0E2F".IndexOf(letter[0]) >= 0 || !IsThai(letter[0]));
                if (stays) letters[letters.Count - 1] += letter; else letters.Add(letter);
            }
            return letters;
        }

        /// <summary>Splits text so no piece is over the limit in UTF-8, at sentence ends or spaces where possible.</summary>
        public static List<string> SplitByBytes(string text, int maxBytes)
        {
            var parts = new List<string>();
            int start = 0;
            while (start < text.Length)
            {
                int end = start, bytes = 0, sentence = -1, space = -1;
                while (end < text.Length)
                {
                    int len = char.IsHighSurrogate(text[end]) && end + 1 < text.Length ? 2 : 1;
                    int size = Encoding.UTF8.GetByteCount(text.Substring(end, len));
                    if (bytes + size > maxBytes) break;
                    bytes += size;
                    char c = text[end];
                    end += len;
                    if ("。！？".IndexOf(c) >= 0 || ".!?".IndexOf(c) >= 0 && (end == text.Length || text[end] == ' ')) sentence = end;
                    if (c == ' ') space = end;
                }
                if (end < text.Length)
                {
                    if (sentence > start + (end - start) / 3) end = sentence;
                    else if (space > start) end = space;
                }
                if (end == start) end = start + 1; // cannot happen with a sane limit, but never loop forever
                string part = text.Substring(start, end - start).Trim();
                if (part.Length > 0) parts.Add(part);
                start = end;
            }
            return parts;
        }
    }

    /// <summary>Apart from the rest, so that a system without this part of Windows only fails when it is called.</summary>
    static class WindowsWords
    {
        public static List<string> Split(string text)
        {
            var starts = new SortedSet<int> { 0 };
            foreach (var word in new Windows.Data.Text.WordsSegmenter("th").GetTokens(text))
            {
                int start = (int)word.SourceTextSegment.StartPosition;
                if (start < text.Length) starts.Add(start);
            }
            // What is between two words, such as punctuation, stays with the one before it.
            var ends = starts.Skip(1).Concat(new[] { text.Length });
            return starts.Zip(ends, (from, to) => text.Substring(from, to - from)).ToList();
        }
    }
}
