package app.comictranslator

import core.TextTools

/**
 * A language with its code in each service. Null where the service does not have it.
 * @param code the code in the settings and saved results, also used for Google and MyMemory
 * @param device the code for translation on the device
 * @param read whether text in it can be read in images
 */
class Language(val name: String, val code: String, val device: String?, val deepL: String?, val microsoft: String?, val libre: String?, val read: Boolean = false) {
    fun on(service: Service): String? = when (service) {
        Service.DEVICE -> device
        Service.MYMEMORY -> when (code) { "no" -> "nb-NO"; "tl" -> "tl-PH"; "sr" -> "sr-Cyrl-RS"; "mn" -> "mn-MN"; else -> code }
        Service.DEEPL -> deepL
        Service.GOOGLE -> if (code == "pt-BR") "pt" else code
        Service.MICROSOFT -> microsoft
        Service.LIBRE -> libre
    }

    companion object {
        private const val READ = "read"
        /** name, code, device, DeepL, Microsoft, LibreTranslate. "=" is the same as the code, "-" is none. */
        private val table = """
            Afrikaans|af|=|AF|=|-|read
            Albanian|sq|=|SQ|=|=|read
            Amharic|am|-|-|=|-
            Arabic|ar|=|AR|=|=
            Armenian|hy|-|HY|=|-
            Azerbaijani|az|-|AZ|=|=
            Basque|eu|-|EU|=|=
            Belarusian|be|=|BE|-|-
            Bengali|bn|=|BN|=|=
            Bosnian|bs|-|BS|=|-
            Bulgarian|bg|=|BG|=|=
            Burmese|my|-|-|=|-
            Catalan|ca|=|CA|=|=|read
            Chinese (Simplified)|zh-CN|zh|ZH-HANS|zh-Hans|zh|read
            Chinese (Traditional)|zh-TW|zh|ZH-HANT|zh-Hant|zt|read
            Croatian|hr|=|HR|=|-|read
            Czech|cs|=|CS|=|=|read
            Danish|da|=|DA|=|=|read
            Dutch|nl|=|NL|=|=|read
            English|en|=|EN-US|=|=|read
            Esperanto|eo|=|-|-|=
            Estonian|et|=|ET|=|=|read
            Filipino|tl|=|TL|fil|=|read
            Finnish|fi|=|FI|=|=|read
            French|fr|=|FR|=|=|read
            Galician|gl|=|GL|=|=
            Georgian|ka|=|KA|=|-
            German|de|=|DE|=|=|read
            Greek|el|=|EL|=|=
            Gujarati|gu|=|GU|=|-
            Haitian Creole|ht|=|-|=|-
            Hebrew|he|=|HE|=|=
            Hindi|hi|=|HI|=|=|read
            Hungarian|hu|=|HU|=|=|read
            Icelandic|is|=|IS|=|-|read
            Indonesian|id|=|ID|=|=|read
            Irish|ga|=|GA|=|=
            Italian|it|=|IT|=|=|read
            Japanese|ja|=|JA|=|=|read
            Kannada|kn|=|-|=|-
            Kazakh|kk|-|KK|=|-
            Khmer|km|-|-|=|-
            Korean|ko|=|KO|=|=|read
            Lao|lo|-|-|=|-
            Latvian|lv|=|LV|=|=|read
            Lithuanian|lt|=|LT|=|=|read
            Macedonian|mk|=|MK|=|-
            Malay|ms|=|MS|=|=|read
            Malayalam|ml|-|-|=|-
            Maltese|mt|=|-|=|-
            Marathi|mr|=|MR|=|-|read
            Mongolian|mn|-|MN|mn-Cyrl|-
            Nepali|ne|-|NE|=|-|read
            Norwegian|no|=|NB|nb|nb|read
            Persian|fa|=|FA|=|=
            Polish|pl|=|PL|=|=|read
            Portuguese (Brazil)|pt-BR|pt|PT-BR|pt|pb|read
            Portuguese (Portugal)|pt-PT|pt|PT-PT|pt-pt|pt|read
            Punjabi|pa|-|PA|=|-
            Romanian|ro|=|RO|=|=|read
            Russian|ru|=|RU|=|=
            Serbian|sr|-|SR|sr-Cyrl|-
            Sinhala|si|-|-|=|-
            Slovak|sk|=|SK|=|=|read
            Slovenian|sl|=|SL|=|=|read
            Spanish|es|=|ES|=|=|read
            Swahili|sw|=|SW|=|=
            Swedish|sv|=|SV|=|=|read
            Tamil|ta|=|TA|=|-
            Telugu|te|=|TE|=|-
            Thai|th|=|TH|=|=
            Turkish|tr|=|TR|=|=|read
            Ukrainian|uk|=|UK|=|=
            Urdu|ur|=|UR|=|=
            Uzbek|uz|-|UZ|=|-
            Vietnamese|vi|=|VI|=|=|read
            Welsh|cy|=|CY|=|-
        """.trimIndent()

        val all = table.lines().map { l ->
            val p = l.split('|')
            fun own(i: Int) = when (p[i]) { "=" -> p[1]; "-" -> null; else -> p[i] }
            Language(p[0], p[1], own(2), own(3), own(4), own(5), p.getOrNull(6) == READ)
        }

        /** By code. "zh" and "pt", as they are found in images, give the first of their kind. */
        fun of(code: String) = all.firstOrNull { it.code == code } ?: all.firstOrNull { it.code.startsWith("$code-") }

        fun targets(service: Service) = all.filter { it.on(service) != null }

        /** What can be chosen as the language in the images, as code and name. */
        fun sources(service: Service) = all.filter { it.read && it.on(service) != null }.map { it.code.substringBefore('-') to it.name.substringBefore(" (") }.distinct()

        /** Whether a text needs no translation. The two kinds of Chinese are different in writing. */
        fun same(a: String, b: String) = a == b || a.substringBefore('-') == b.substringBefore('-') && !a.startsWith("zh")

        /** The reader for a language: one each for Japanese, Chinese and Korean, one for Hindi and the like, and one for all Latin letters. */
        fun reader(code: String) = when (code) { "ja", "zh", "ko" -> code; "hi", "mr", "ne" -> "hi"; else -> TextTools.LATIN }
    }
}
