using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ImageTranslate
{
    /// <summary>A font to draw translations with, brought to the same size and height as the others.</summary>
    sealed class LetterFont
    {
        readonly FontFamily _family;
        readonly FontStyle _style;
        readonly float _scale;
        /// <summary>How far down a text must go, for a font of size 1, to have its capitals in the middle of the line.</summary>
        public readonly float Drop;
        /// <summary>How far its letters lean by themselves.</summary>
        public float Leans;
        readonly HashSet<int> _has; // null when it is not known
        readonly PrivateFontCollection _keep; // must stay alive for as long as its font is used

        LetterFont(FontFamily family, bool bold, float capital, HashSet<int> has, PrivateFontCollection keep)
        {
            _family = family; _has = has; _keep = keep;
            _style = bold && family.IsStyleAvailable(FontStyle.Bold) || !family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Bold : FontStyle.Regular;
            _scale = capital > 0 ? ComicCapital / capital : 1;
            if (capital > 0)
            {
                float em = family.GetEmHeight(_style), up = family.GetCellAscent(_style) / em, line = family.GetLineSpacing(_style) / em;
                Drop = (line / 2 - up + capital / 2) * _scale;
            }
        }
        const float ComicCapital = 0.675f;

        public void AddTo(System.Drawing.Drawing2D.GraphicsPath path, string text, float size, PointF at, StringFormat format) => path.AddString(text, _family, (int)_style, size * _scale, at, format);

        public Font At(float size) => new Font(_family, size * _scale, _style, GraphicsUnit.Pixel);

        bool Has(string text) => _has == null || text.All(c => c <= ' ' || char.IsSurrogate(c) || _has.Contains(c) || !char.IsLetter(c));

        static readonly Dictionary<string, LetterFont> Loaded = new Dictionary<string, LetterFont>();

        /// <summary>A font file from the program's folder, or else the same font from Windows, or null.</summary>
        static LetterFont Own(string file, string name, float capital)
        {
            LetterFont font;
            if (Loaded.TryGetValue(file, out font)) return font;
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, file));
            try
            {
                if (File.Exists(path))
                {
                    var fonts = new PrivateFontCollection();
                    fonts.AddFontFile(path);
                    if (fonts.Families.Length > 0) font = new LetterFont(fonts.Families[0], false, capital, Characters(File.ReadAllBytes(path)), fonts);
                }
                else font = new LetterFont(new FontFamily(name), file.Contains("Bold"), capital, null, null); // installed by the person, perhaps
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ExternalException || e is ArgumentException || e is IndexOutOfRangeException) { }
            return Loaded[file] = font;
        }

        /// <summary>A font of Windows, or null when it is not installed.</summary>
        static LetterFont Installed(string name, bool bold)
        {
            LetterFont font;
            string key = name + (bold ? " bold" : "");
            if (Loaded.TryGetValue(key, out font)) return font;
            try { font = new LetterFont(new FontFamily(name), bold, 0, null, null); }
            catch (ArgumentException) { }
            return Loaded[key] = font;
        }

        /// <summary>The font for a text in this style and language. Only for one thread at a time.</summary>
        public static LetterFont For(string text, LetterStyle style, string language)
        {
            foreach (char c in text)
            {
                // Vietnamese is in Latin letters too, but not all fonts have them.
                if (c <= '\u024F' || c >= '\u1E00' && c <= '\u1EFF' || !char.IsLetter(c)) continue;
                bool bold = style.Kind == LetterKind.Heavy || style.Kind == LetterKind.Marker || style.Bold, serif = style.Kind == LetterKind.Serif;
                string[] names =
                    TextTools.IsKana(c) || TextTools.IsHan(c) && language == "ja" ? new[] { serif ? "Yu Mincho" : null, "Yu Gothic UI" }
                    : TextTools.IsHan(c) && language == "zh-TW" ? new[] { serif ? "PMingLiU" : null, "Microsoft JhengHei UI" }
                    : TextTools.IsHan(c) ? new[] { serif ? "SimSun" : null, "Microsoft YaHei UI" }
                    : TextTools.IsHangul(c) ? new[] { serif ? "Batang" : null, "Malgun Gothic" }
                    : c >= '\u0900' && c <= '\u0DFF' ? new[] { "Nirmala UI" }
                    : c >= '\u0E00' && c <= '\u0E7F' ? new[] { "Leelawadee UI" }
                    : c < '\u0530' && serif ? new[] { "Georgia" } : new string[0];
                return names.Concat(new[] { "Segoe UI" }).Where(n => n != null).Select(n => Installed(n, bold)).FirstOrDefault(f => f != null)
                    ?? Installed(FontFamily.GenericSansSerif.Name, bold);
            }
            var wanted = new List<LetterFont>();
            switch (style.Kind)
            {
                case LetterKind.Heavy: wanted.Add(style.Lean > 0 ? Leaning(Own("fonts/Bangers-Regular.ttf", "Bangers", 0.74f), 0.18f) : Own("fonts/LuckiestGuy-Regular.ttf", "Luckiest Guy", 0.702f)); break;
                case LetterKind.Serif: wanted.Add(style.Bold ? Own("fonts/CrimsonText-Bold.ttf", "Crimson Text", 0.646f) : Own("fonts/CrimsonText-SemiBold.ttf", "Crimson Text SemiBold", 0.646f)); break;
                case LetterKind.Marker: wanted.Add(Own("fonts/PermanentMarker-Regular.ttf", "Permanent Marker", 0.74f)); break;
            }
            if (style.Kind != LetterKind.Hand) wanted.Add(Own("ComicNeue-Bold.ttf", "Comic Neue", ComicCapital));
            wanted.Add(Own("fonts/PatrickHand-Regular.ttf", "Patrick Hand", 0.662f)); // has more letters than the others, such as the Turkish ones
            return wanted.FirstOrDefault(f => f != null && f.Has(text)) ?? Installed("Comic Sans MS", true) ?? Installed("Segoe UI", true) ?? Installed(FontFamily.GenericSansSerif.Name, true);
        }

        static LetterFont Leaning(LetterFont font, float leans) { if (font != null) font.Leans = leans; return font; }

        /// <summary>The characters that a font file has, from its table of them.</summary>
        static HashSet<int> Characters(byte[] font)
        {
            Func<int, int> two = i => font[i] << 8 | font[i + 1], four = i => two(i) << 16 | two(i + 2);
            var found = new HashSet<int>();
            for (int t = 0; t < two(4); t++)
            {
                int entry = 12 + t * 16;
                if (font[entry] != 'c' || font[entry + 1] != 'm' || font[entry + 2] != 'a' || font[entry + 3] != 'p') continue;
                int table = four(entry + 8);
                for (int n = 0; n < two(table + 2); n++)
                {
                    int part = table + four(table + 4 + n * 8 + 4);
                    if (two(part) != 4) continue; // the form that all these fonts have
                    int twice = two(part + 6), ends = part + 14, starts = ends + twice + 2, deltas = starts + twice, offsets = deltas + twice;
                    for (int s = 0; s < twice; s += 2)
                        for (int c = two(starts + s); c <= two(ends + s) && c < 0xFFFF; c++)
                        {
                            int offset = two(offsets + s), glyph = offset == 0 ? c : two(offsets + s + offset + (c - two(starts + s)) * 2);
                            if (glyph != 0 && (glyph + two(deltas + s) & 0xFFFF) != 0) found.Add(c);
                        }
                    return found;
                }
            }
            return null;
        }
    }
}
