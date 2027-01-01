using System;
using System.Collections.Generic;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>A language to translate to, with the code that each service has for it.</summary>
    public sealed class TargetLanguage
    {
        public readonly string Name, Code;
        readonly Dictionary<string, string> _codes = new Dictionary<string, string>();
        public override string ToString() => Name;

        /// <param name="special">Codes that differ, as "Service=code". Without a code, as "Service=", the service does not have the language.</param>
        TargetLanguage(string name, string code, params string[] special)
        {
            Name = name; Code = code;
            foreach (string service in Services.All.Select(s => s.Id)) _codes[service] = code;
            _codes["DeepL"] = code.ToUpperInvariant();
            foreach (var pair in special.Select(s => s.Split('='))) _codes[pair[0]] = pair[1].Length == 0 ? null : pair[1];
        }

        /// <summary>The code that the service uses, or null when it does not have the language.</summary>
        public string CodeFor(string service) { string code; return _codes.TryGetValue(service, out code) ? code : null; }

        const string NoLibre = "LibreTranslate=", NoMicrosoft = "Microsoft=";

        // Checked on 2027-01-01: Microsoft's list in its documentation, LibreTranslate's in the index of its language files.
        // DeepL has about 100 languages since 2026. Every service says so itself when it does not have a language after all.
        public static readonly TargetLanguage[] All =
        {
            new TargetLanguage("Afrikaans", "af", NoLibre),
            new TargetLanguage("Albanian", "sq"),
            new TargetLanguage("Arabic", "ar"),
            new TargetLanguage("Armenian", "hy", NoLibre),
            new TargetLanguage("Azerbaijani", "az"),
            new TargetLanguage("Basque", "eu"),
            new TargetLanguage("Belarusian", "be", NoLibre, NoMicrosoft),
            new TargetLanguage("Bengali", "bn"),
            new TargetLanguage("Bosnian", "bs", NoLibre),
            new TargetLanguage("Bulgarian", "bg"),
            new TargetLanguage("Catalan", "ca"),
            new TargetLanguage("Chinese (Simplified)", "zh-CN", "DeepL=ZH-HANS", "Microsoft=zh-Hans", "LibreTranslate=zh"),
            new TargetLanguage("Chinese (Traditional)", "zh-TW", "DeepL=ZH-HANT", "Microsoft=zh-Hant", "LibreTranslate=zt"),
            new TargetLanguage("Croatian", "hr", NoLibre),
            new TargetLanguage("Czech", "cs"),
            new TargetLanguage("Danish", "da"),
            new TargetLanguage("Dutch", "nl"),
            new TargetLanguage("English", "en", "DeepL=EN-US"),
            new TargetLanguage("Estonian", "et"),
            new TargetLanguage("Filipino", "tl", "MyMemory=tl-PH", "Microsoft=fil"),
            new TargetLanguage("Finnish", "fi"),
            new TargetLanguage("French", "fr"),
            new TargetLanguage("Galician", "gl"),
            new TargetLanguage("Georgian", "ka", NoLibre),
            new TargetLanguage("German", "de"),
            new TargetLanguage("Greek", "el"),
            new TargetLanguage("Gujarati", "gu", NoLibre),
            new TargetLanguage("Hebrew", "he"),
            new TargetLanguage("Hindi", "hi"),
            new TargetLanguage("Hungarian", "hu"),
            new TargetLanguage("Icelandic", "is", NoLibre),
            new TargetLanguage("Indonesian", "id"),
            new TargetLanguage("Irish", "ga"),
            new TargetLanguage("Italian", "it"),
            new TargetLanguage("Japanese", "ja"),
            new TargetLanguage("Kazakh", "kk", NoLibre),
            new TargetLanguage("Korean", "ko"),
            new TargetLanguage("Latvian", "lv"),
            new TargetLanguage("Lithuanian", "lt"),
            new TargetLanguage("Macedonian", "mk", NoLibre),
            new TargetLanguage("Malay", "ms"),
            new TargetLanguage("Marathi", "mr", NoLibre),
            new TargetLanguage("Mongolian", "mn", NoLibre, "MyMemory=mn-MN", "Microsoft=mn-Cyrl"),
            new TargetLanguage("Nepali", "ne", NoLibre),
            new TargetLanguage("Norwegian", "nb", "MyMemory=nb-NO", "Google=no"),
            new TargetLanguage("Persian", "fa"),
            new TargetLanguage("Polish", "pl"),
            new TargetLanguage("Portuguese (Brazil)", "pt-BR", "Microsoft=pt", "LibreTranslate=pb"),
            new TargetLanguage("Portuguese (Portugal)", "pt-PT", "Microsoft=pt-pt", "LibreTranslate=pt"),
            new TargetLanguage("Punjabi", "pa", NoLibre),
            new TargetLanguage("Romanian", "ro"),
            new TargetLanguage("Russian", "ru"),
            new TargetLanguage("Serbian", "sr", NoLibre, "MyMemory=sr-Cyrl-RS", "Microsoft=sr-Cyrl"),
            new TargetLanguage("Slovak", "sk"),
            new TargetLanguage("Slovenian", "sl"),
            new TargetLanguage("Spanish", "es"),
            new TargetLanguage("Swahili", "sw"),
            new TargetLanguage("Swedish", "sv"),
            new TargetLanguage("Tamil", "ta", NoLibre),
            new TargetLanguage("Telugu", "te", NoLibre),
            new TargetLanguage("Thai", "th"),
            new TargetLanguage("Turkish", "tr"),
            new TargetLanguage("Ukrainian", "uk"),
            new TargetLanguage("Urdu", "ur"),
            new TargetLanguage("Uzbek", "uz", NoLibre),
            new TargetLanguage("Vietnamese", "vi"),
            new TargetLanguage("Welsh", "cy", NoLibre),
        };

        public static List<TargetLanguage> OfService(string service) => All.Where(t => t.CodeFor(service) != null).ToList();

        static readonly TargetLanguage English = All.First(t => t.Code == "en");

        /// <summary>The entry for a culture such as fr-CA, or English.</summary>
        public static TargetLanguage For(string culture) => Find(culture) ?? English;

        public static TargetLanguage Find(string culture)
        {
            culture = culture ?? "";
            if (culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                bool traditional = new[] { "TW", "HK", "MO", "Hant" }.Any(x => culture.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
                return All.First(t => t.Code == (traditional ? "zh-TW" : "zh-CN"));
            }
            return All.FirstOrDefault(t => t.Code.Equals(culture, StringComparison.OrdinalIgnoreCase))
                ?? All.FirstOrDefault(t => t.Code.Split('-')[0].Equals(culture.Split('-')[0], StringComparison.OrdinalIgnoreCase));
        }

        public static bool RightToLeft(string code) => new[] { "ar", "he", "fa", "ur" }.Contains((code ?? "").Split('-')[0]);
    }

    /// <summary>A language that Windows can read in images, once its text recognition is installed.</summary>
    public sealed class SourceLanguage
    {
        /// <summary>The tag Windows uses for it in the name of the download.</summary>
        public readonly string Name, InstallTag;
        SourceLanguage(string name, string tag) { Name = name; InstallTag = tag; }

        // All that Windows offers as Language.OCR.
        public static readonly SourceLanguage[] All =
        {
            new SourceLanguage("Arabic", "ar-SA"), new SourceLanguage("Bosnian", "bs-LATN-BA"), new SourceLanguage("Bulgarian", "bg-BG"),
            new SourceLanguage("Chinese (Simplified)", "zh-CN"), new SourceLanguage("Chinese (Traditional)", "zh-TW"),
            new SourceLanguage("Croatian", "hr-HR"), new SourceLanguage("Czech", "cs-CZ"), new SourceLanguage("Danish", "da-DK"),
            new SourceLanguage("Dutch", "nl-NL"), new SourceLanguage("English", "en-US"), new SourceLanguage("Finnish", "fi-FI"),
            new SourceLanguage("French", "fr-FR"), new SourceLanguage("German", "de-DE"), new SourceLanguage("Greek", "el-GR"),
            new SourceLanguage("Hungarian", "hu-HU"), new SourceLanguage("Italian", "it-IT"), new SourceLanguage("Japanese", "ja-JP"),
            new SourceLanguage("Korean", "ko-KR"), new SourceLanguage("Norwegian", "nb-NO"), new SourceLanguage("Polish", "pl-PL"),
            new SourceLanguage("Portuguese (Brazil)", "pt-BR"), new SourceLanguage("Portuguese (Portugal)", "pt-PT"),
            new SourceLanguage("Romanian", "ro-RO"), new SourceLanguage("Russian", "ru-RU"),
            new SourceLanguage("Serbian (Cyrillic)", "sr-CYRL-RS"), new SourceLanguage("Serbian (Latin)", "sr-LATN-RS"),
            new SourceLanguage("Slovak", "sk-SK"), new SourceLanguage("Slovenian", "sl-SI"), new SourceLanguage("Spanish", "es-ES"),
            new SourceLanguage("Swedish", "sv-SE"), new SourceLanguage("Turkish", "tr-TR"),
        };

        /// <summary>Whether two tags are the same language in the same script, such as ja and ja-JP, or zh-CN and zh-Hans-CN.</summary>
        public static bool Same(string a, string b) => Group(a) == Group(b);

        static string Group(string tag)
        {
            string t = (tag ?? "").ToLowerInvariant(), first = t.Split('-')[0];
            if (first == "zh") return new[] { "tw", "hk", "mo", "hant" }.Any(t.Contains) ? "zh-hant" : "zh-hans";
            if (first == "sr") return t.Contains("latn") ? "sr-latn" : "sr-cyrl";
            if (first == "pt") return t.EndsWith("br") ? "pt-br" : "pt-pt";
            return first == "no" ? "nb" : first;
        }

        /// <summary>The installed languages to read with: the chosen one, or all of them for automatic (null).</summary>
        public static List<string> Choose(IEnumerable<string> installed, string chosen)
        {
            var all = installed.ToList();
            if (chosen == null) return all;
            return all.Contains(chosen) ? new List<string> { chosen } : all.Where(t => Same(t, chosen)).Take(1).ToList();
        }

        public static string NameOf(string tag) => All.FirstOrDefault(l => Same(l.InstallTag, tag))?.Name;
    }
}
