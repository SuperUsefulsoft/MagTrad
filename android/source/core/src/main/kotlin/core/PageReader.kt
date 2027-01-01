package core

import kotlin.math.abs
import kotlin.math.min

/** Reads a whole image. */
object PageReader {
    val EASTERN = listOf("ja", "zh", "ko")

    /**
     * @param languages the languages to try. The one that fits the image best is used.
     * @param likely the language of the page before this one, or null. When it clearly fits, the others are not tried.
     * @param known whether a text in Latin letters is in a real language, and not what is seen in other writing
     */
    suspend fun read(image: Picture, languages: List<String>, likely: String? = null, known: suspend (String) -> Boolean = { false }, recognize: Recognize): Reading {
        suspend fun blocks(language: String) = language to TextTools.toBlocks(columns(lines(image, language, recognize)))
        val first = likely?.takeIf { it in languages }?.let { blocks(it) }
        val text = first?.second?.joinToString("") { it.text } ?: ""
        val clear = first?.first == "ja" && TextTools.looksJapanese(text) && text.count(TextTools::isKana) >= 6 || first?.first == "ko" && text.count(TextTools::isHangul) >= 6 ||
            first?.first == "hi" && text.count(TextTools::isDevanagari) >= 6 || first?.first == TextTools.LATIN && text.count(TextTools::isLatin) >= 20 && known(text)
        fun pick(found: List<Pair<String, List<TextBlock>>>) = found.getOrNull(if (found.size == 1) 0 else TextTools.pickBest(found.map { (l, blocks) -> l to blocks.joinToString("\n") { it.text } }))
        fun all(p: Pair<String, List<TextBlock>>) = p.second.joinToString("\n") { it.text }
        val found = ArrayList<Pair<String, List<TextBlock>>>()
        if (first != null && clear) found.add(first)
        else for (eastern in listOf(true, false)) { // the others are only tried when it is not surely Japanese, Chinese or Korean
            if (eastern || pick(found)?.let { TextTools.surely(all(it), it.first) } != true) languages.filter { (it in EASTERN) == eastern }.forEach { found.add(if (it == likely && first != null) first else blocks(it)) }
        }
        // Letters that make no words in any language do not win from a few real characters.
        val chosen = pick(found)
        val best = (if (chosen?.first == TextTools.LATIN && found.size > 1 && !known(all(chosen))) pick(found - chosen) else chosen)
            ?: return Reading(languages.first(), emptyList())
        val (language, blocks) = best
        return Reading(language, blocks.flatMap { again(image, it, blocks, language, recognize) }.filter { b -> b.text.any(Char::isLetterOrDigit) })
    }

    /** Columns of text are often misread as they are. Each is read once more, laid out as normal lines. */
    private suspend fun again(image: Picture, block: TextBlock, all: List<TextBlock>, language: String, recognize: Recognize): List<TextBlock> {
        if (language == "ko" || !block.lines[0].vertical) return listOf(block)
        val area = block.box.grow(block.glyph * 0.5f).outer()
        if (all.any { it !== block && it.box.outer().meets(area) }) return listOf(block)
        val better = AreaReader.read(image, area, listOf(language), language, recognize) ?: return listOf(block)
        fun letters(blocks: List<TextBlock>) = blocks.sumOf { TextTools.nativeLetters(it.text, language) }
        return if (letters(better.blocks) >= letters(listOf(block)) * 0.8) better.blocks else listOf(block)
    }

    /** Long strips are read in parts, because they would otherwise be made too small to read. */
    private suspend fun lines(image: Picture, language: String, recognize: Recognize): List<TextLine> {
        val height = (image.width * 1.6f).toInt().coerceAtLeast(800)
        if (image.height <= height * 1.3f) return recognize(image, language)
        val step = (height * 0.75f).toInt(); val shared = (height - step) / 2f
        val lines = ArrayList<TextLine>()
        var top = 0
        while (true) {
            val bottom = min(image.height, top + height)
            val last = bottom == image.height
            val found = recognize(image.crop(Rect(0, top, image.width, bottom)), language).map { TextLine(it.text, it.box.move(0f, top.toFloat())) }
            // What is in two parts is taken from the one where it is further from the edge.
            val from = if (top == 0) 0f else top + shared; val to = if (last) image.height.toFloat() else bottom - shared
            lines += found.filter { it.box.centreY >= from && (last || it.box.centreY < to) }
            if (last) return lines
            top += step
        }
    }

    /** Joins characters that were each found as a line of their own, one below the other, to the column that they are. */
    private fun columns(lines: List<TextLine>): List<TextLine> {
        val rest = lines.sortedBy { it.box.top }.toMutableList()
        val result = ArrayList<TextLine>()
        fun small(l: TextLine) = l.text.count(TextTools::isCjk) in 1..2 && l.box.height < l.box.width * 2.6f && l.text.length <= 3
        while (rest.isNotEmpty()) {
            val first = rest.removeAt(0)
            if (!small(first)) { result.add(first); continue }
            val column = arrayListOf(first)
            while (true) {
                val end = column.last().box
                val size = column.maxOf { it.box.width }
                val next = rest.firstOrNull { small(it) && abs(it.box.centreX - end.centreX) < size * 0.3f && it.box.top - end.bottom in -size * 0.4f..size * 0.5f && it.box.width in size * 0.3f..size * 1.6f } ?: break
                column.add(next); rest.remove(next)
            }
            if (column.size < 3) { result.addAll(column); continue }
            val box = Box(column.minOf { it.box.left }, column.minOf { it.box.top }, column.maxOf { it.box.right }, column.maxOf { it.box.bottom })
            result.add(TextLine(column.joinToString("") { it.text }, box))
        }
        return result
    }

    /** Puts newly read blocks among the ones that there were, in place of those in the same spot. */
    fun merge(old: List<Pair<TextBlock, String>>, new: List<Pair<TextBlock, String>>, area: Rect): List<Pair<TextBlock, String>> {
        fun covered(b: Box, by: Box) = b.within(by).area > b.area * 0.5f
        val gone = old.map { (b, _) -> covered(b.box, area.box()) || new.any { covered(b.box, it.first.box) } }
        val at = gone.indexOf(true).let { if (it < 0) old.size else it }
        val kept = old.filterIndexed { i, _ -> !gone[i] }
        return kept.take(at) + new + kept.drop(at)
    }

}
