package core

import kotlin.math.max
import kotlin.math.min

/** One line of recognised text and where it is in the image. */
data class TextLine(val text: String, val box: Box) {
    /** A column of Japanese or Chinese, written from top to bottom. */
    val vertical get() = box.height > box.width * 1.8f && text.count(TextTools::isCjk) >= 2
}

/** Lines that belong together, as one piece of text to translate and place. */
class TextBlock(val text: String, val lines: List<TextLine>) {
    val box get() = Box(lines.minOf { it.box.left }, lines.minOf { it.box.top }, lines.maxOf { it.box.right }, lines.maxOf { it.box.bottom })
    /** About the height of one character. */
    val glyph get() = lines.map { if (it.vertical) it.box.width else it.box.height }.average().toFloat()
    fun withText(t: String) = TextBlock(t, lines)
}

/** What was read in an image. */
class Reading(val language: String, val blocks: List<TextBlock>)

object TextTools {
    /** How text in Latin letters is read, whatever the language. The others are ja, zh, ko, and hi for all in Devanagari. */
    const val LATIN = "latin"

    fun isKana(c: Char) = c in '\u3040'..'\u30FF' || c in '\uFF66'..'\uFF9D'
    fun isHan(c: Char) = c in '\u3400'..'\u9FFF' || c in '\uF900'..'\uFAFF'
    fun isHangul(c: Char) = c in '\uAC00'..'\uD7A3' || c in '\u1100'..'\u11FF'
    fun isDevanagari(c: Char) = c in '\u0900'..'\u097F'
    fun isLatin(c: Char) = c.isLetter() && Character.UnicodeScript.of(c.code) == Character.UnicodeScript.LATIN
    fun isCjk(c: Char) = isKana(c) || isHan(c)
    private fun isCjkMark(c: Char) = c in '\u3000'..'\u303F' || c in '\uFF00'..'\uFF65'

    // Korean puts spaces between words, so it is deliberately not in this list.
    private fun joins(c: Char) = isKana(c) || isHan(c) || isCjkMark(c)

    /** Removes spaces between Japanese or Chinese characters. */
    fun clean(s: String): String {
        val out = StringBuilder(s.length)
        for (i in s.indices) {
            val c = if (s[i].isWhitespace()) ' ' else s[i]
            if (c == ' ' && out.isNotEmpty() && i + 1 < s.length && (out.last() == ' ' || joins(out.last()) && joins(s[i + 1]))) continue
            out.append(c)
        }
        return out.toString().trim()
    }

    /** The text of two lines after each other. */
    fun join(a: String, b: String): String = when {
        a.isEmpty() -> b
        b.isEmpty() -> a
        a.length > 1 && a.endsWith("-") && a[a.length - 2].isLetter() && (b[0].isLowerCase() || b[0].isUpperCase() && a[a.length - 2].isUpperCase()) -> a.dropLast(1) + b
        joins(a.last()) && joins(b[0]) -> a + b
        else -> "$a $b"
    }

    /** Groups lines that belong together, in the order in which they are read, so that sentences are translated whole. */
    fun toBlocks(all: List<TextLine>): List<TextBlock> {
        val lines = all.map { TextLine(clean(it.text), it.box) }.filter { it.text.isNotEmpty() && it.box.area > 0 }
        val group = IntArray(lines.size) { it }
        fun root(i: Int): Int { var r = i; while (group[r] != r) r = group[r]; return r }
        for (i in lines.indices) for (j in lines.indices)
            if (i != j && belong(lines[i], lines[j])) group[root(j)] = root(i)
        return lines.indices.groupBy(::root).values.map { members ->
            val own = members.map { lines[it] }
            val sorted = if (own[0].vertical) own.sortedByDescending { it.box.centreX } else own.sortedBy { it.box.centreY }
            TextBlock(sorted.fold("") { text, l -> join(text, l.text) }, sorted)
        }.sortedWith(compareBy({ it.box.top }, { -it.box.right }))
    }

    /** True when b is the line right after a. */
    private fun belong(a: TextLine, b: TextLine): Boolean {
        if (a.vertical != b.vertical) return false
        val p = a.box; val q = b.box
        if (a.vertical) {
            // Columns run from right to left.
            val narrow = min(p.width, q.width); val wide = max(p.width, q.width); val space = p.left - q.right
            return q.centreX < p.centreX && wide <= narrow * 1.7f && space <= narrow * 1.1f && space >= -narrow * 0.6f
                && min(p.bottom, q.bottom) > max(p.top, q.top)
        }
        val small = min(p.height, q.height); val large = max(p.height, q.height); val gap = q.top - p.bottom
        return q.centreY > p.centreY && large <= small * 1.7f && gap <= small * 0.9f && gap >= -small * 0.6f
            && min(p.right, q.right) > max(p.left, q.left)
    }

    private fun native(c: Char, language: String) = when (language) {
        "ja" -> isCjk(c)
        "zh" -> isHan(c)
        "ko" -> isHangul(c)
        "hi" -> isDevanagari(c) && c.isLetter()
        else -> isLatin(c)
    }

    /** How many letters belong to the language. */
    fun nativeLetters(text: String, language: String) = text.count { native(it, language) }

    /** Whether a text is surely Japanese, Chinese or Korean. A few characters are also seen in other writing, such as Hindi. */
    fun surely(text: String, language: String) = nativeLetters(text, language) >= text.count(Char::isLetter) * 0.6 &&
        when (language) { "ja" -> text.count(::isKana) >= 3; "ko" -> text.count(::isHangul) >= 4; "zh" -> text.count(::isHan) >= 12; else -> false }

    /**
     * Chooses between the readings of one picture in several languages, by script: a language wins when
     * it really found its own script, and otherwise the reading with the most letters does.
     * @param all pairs of language and text
     */
    fun pickBest(all: List<Pair<String, String>>): Int {
        var best = -1; var most = 0.0
        all.forEachIndexed { i, (language, text) ->
            val letters = text.count(Char::isLetter)
            var score = nativeLetters(text, language).toDouble()
            if (score < 2 || score < letters * 0.3) return@forEachIndexed
            // Japanese with hardly any kana is more likely Chinese.
            if (language == "ja" && !looksJapanese(text)) score *= 0.5
            // Chinese cannot read kana, so it turns them into a few odd characters. Kana found next to them decide it.
            if (language == "zh" && all.any { it.first == "ja" && looksJapanese(it.second) && it.second.count(::isKana) >= 3 }) score *= 0.5
            // Hangul is never in Japanese or Chinese, so a real amount of it decides it.
            if (language == "ko" && score >= letters * 0.6) score *= 1.5
            // Every reader finds some Latin letters in what it does not know.
            if (language == LATIN) score *= 0.34
            if (score > most) { best = i; most = score }
        }
        if (best >= 0) return best
        val most2 = all.maxOfOrNull { p -> p.second.count(Char::isLetterOrDigit) } ?: 0
        return if (most2 == 0) -1 else all.indexOfFirst { p -> p.second.count(Char::isLetterOrDigit) == most2 }
    }

    /** True when kana is a real share of the text, not one misread stroke in Chinese. */
    fun looksJapanese(text: String): Boolean {
        val kana = text.count(::isKana)
        return kana > 0 && kana >= 0.15 * text.count(::isCjk)
    }

    private const val TRADITIONAL = "這個們來時說對會為國學發還沒過後裡麼嗎讓給從開關門見問話誰點樣實現應該認識讀書買賣東車馬飛龍愛氣電視頭體聽聲歲歡樂鐘錢長張場陽雲風與萬無業親覺難雖"

    /** The language of a text when its script gives it away, or null. Chinese is "zh-CN" or "zh-TW". */
    fun guessLanguage(text: String, read: String): String? = when {
        looksJapanese(text) -> "ja"
        text.any(::isHangul) -> "ko"
        text.any(::isDevanagari) -> if (read in listOf("hi", "mr", "ne")) read else "hi"
        // Latin letters in a Japanese page can be in any language.
        !text.any(::isCjk) -> read.takeIf { it != LATIN && it !in listOf("ja", "zh", "ko", "hi", "mr", "ne") && text.any(::isLatin) }
        read == "ja" -> "ja"
        text.any { it in TRADITIONAL } -> "zh-TW"
        else -> "zh-CN"
    }

    /** Comics are lettered in capitals, which are translated badly. This is the text in normal writing. */
    fun calm(text: String, language: String?): String {
        val large = text.count(Char::isUpperCase); val small = text.count(Char::isLowerCase)
        if (large < 4 || small > large * 0.25) return text
        val out = StringBuilder(text.lowercase(java.util.Locale.forLanguageTag(language ?: "")))
        var start = true
        for (i in out.indices) {
            val c = out[i]
            if (start && c.isLetter()) { out[i] = c.titlecaseChar(); start = false }
            else if (c in ".!?\u2026") start = true
        }
        return if (language == null || language == "en") out.replace(Regex("\\bi\\b"), "I") else out.toString()
    }

    /** Splits a text so that no piece is over the limit in UTF-8, at the end of a sentence or at a space where possible. */
    fun splitByBytes(text: String, most: Int): List<String> {
        val parts = ArrayList<String>()
        var start = 0
        while (start < text.length) {
            var end = start; var bytes = 0; var sentence = -1; var space = -1
            while (end < text.length) {
                val length = if (text[end].isHighSurrogate() && end + 1 < text.length) 2 else 1
                val size = text.substring(end, end + length).toByteArray().size
                if (bytes + size > most) break
                bytes += size
                val c = text[end]
                end += length
                if (c in "。！？" || c in ".!?" && (end == text.length || text[end] == ' ')) sentence = end
                if (c == ' ') space = end
            }
            if (end < text.length) {
                if (sentence > start + (end - start) / 3) end = sentence else if (space > start) end = space
            }
            if (end == start) end = start + 1 // cannot happen with a sane limit, but never loop forever
            val part = text.substring(start, end).trim()
            if (part.isNotEmpty()) parts.add(part)
            start = end
        }
        return parts
    }

    /** Compares names so that "page 2" comes before "page 10". */
    val byName = Comparator<String> { a, b ->
        var i = 0; var j = 0
        fun digits(s: String, from: Int): Int { var e = from; while (e < s.length && s[e] in '0'..'9') e++; return e }
        while (i < a.length && j < b.length) {
            if (a[i] in '0'..'9' && b[j] in '0'..'9') {
                val e = digits(a, i); val f = digits(b, j)
                val x = a.substring(i, e).trimStart('0'); val y = b.substring(j, f).trimStart('0')
                val order = if (x.length != y.length) x.length.compareTo(y.length) else x.compareTo(y)
                if (order != 0) return@Comparator order
                i = e; j = f
            } else {
                val order = a[i].lowercaseChar().compareTo(b[j].lowercaseChar())
                if (order != 0) return@Comparator order
                i++; j++
            }
        }
        val order = (a.length - i).compareTo(b.length - j)
        if (order != 0) order else a.compareTo(b)
    }
}
