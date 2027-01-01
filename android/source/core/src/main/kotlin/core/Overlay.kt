package core

import kotlin.math.max
import kotlin.math.min

/** Works out how translated text takes the place of the original text in an image. */
object Overlay {
    /** A plain patch behind text that is not on a plain background. */
    class Patch(val box: Box, val round: Float, val color: Int)
    class Words(val lettering: Lettering, val color: Int)
    class Result(val pixels: IntArray, val patches: List<Patch>, val words: List<Words>)

    private val CASED = setOf(Character.UnicodeScript.LATIN, Character.UnicodeScript.CYRILLIC, Character.UnicodeScript.GREEK)

    /** @param capitals the language whose capitals are used, or null for none
     *  @param measurer gives the function that measures a text, for a font of size 1 */
    fun plan(image: Picture, blocks: List<TextBlock>, translations: List<String>, capitals: java.util.Locale?, measurer: (String) -> (String) -> Float): Result {
        val whole = image.bounds.box()
        val boxes = blocks.map { it.box.grow(it.glyph * 0.15f).within(whole) }
        val pixels = Pixels(image)
        // Numbers and text that is already in the target language stay as they are.
        val drawn = blocks.indices.filter { val t = translations[it].trim(); t.isNotEmpty() && t != blocks[it].text && boxes[it].width >= 2 && boxes[it].height >= 2 }
        val bubbles = arrayOfNulls<Bubble>(blocks.size)
        drawn.parallelStream().forEach { bubbles[it] = Bubble.find(pixels, blocks, boxes, it) }
        // Only the letters are painted over, so a bubble keeps its outline and shape.
        for (bubble in bubbles) bubble?.clear(pixels)

        val patches = ArrayList<Patch>(); val words = ArrayList<Words>()
        for (i in drawn) {
            val text = translations[i].trim().let { if (capitals != null && it.any { c -> Character.UnicodeScript.of(c.code) in CASED }) it.uppercase(capitals) else it }
            val measure = measurer(text)
            val glyph = blocks[i].glyph
            val largest = max(8f, glyph * 0.95f)
            val smallest = min(largest, max(9f, min(image.width, image.height) / 70f))
            val bubble = bubbles[i]
            val stand = stand(blocks[i], text)
            if (bubble != null) {
                val fitted = inBubble(bubble, blocks[i], text, boxes[i], largest, smallest, stand, measure)
                // Outside a real bubble the plain part can be too cramped. Then a box is easier to read.
                val cramped = fitted != null && (!bubble.closed && fitted.size < smallest * 0.8f ||
                    fitted.stand != Stand.LEVEL && fitted.size < largest * 0.65f && (Lettering.fit(boxes[i], text, largest, 4f, stand, measure = measure)?.size ?: 0f) > fitted.size * 1.3f)
                if (fitted != null && !cramped) {
                    words.add(Words(fitted, pixels.ink(boxes[i], bubble.back)))
                    continue
                }
            }
            val back = pixels.around(boxes[i])
            val others = boxes.filterIndexed { n, _ -> n != i }
            // First use empty space nearby to keep the text a good size.
            // Cover part of the picture only when the text would be too small to read.
            var box = grow(text, boxes[i], max(smallest, largest * 0.65f), whole, others, 40, stand, measure) { pixels.isPlain(it, back) }
            box = grow(text, box, smallest, whole, others, 12, stand, measure) { true }
            for (b in listOf(boxes[i], box)) patches.add(Patch(b, min(glyph * 0.35f, min(b.width, b.height) / 3), back))
            Lettering.fit(box, text, largest, 4f, stand, measure = measure)?.let { words.add(Words(it, pixels.ink(boxes[i], back))) }
        }
        return Result(pixels.painted, patches, words)
    }

    /**
     * Whether the translation of a column stays a column. Chinese, Japanese and Korean do, as they are written like that.
     * Other writing is only turned for a long column, where level lines would spread over the drawing.
     */
    private fun stand(block: TextBlock, text: String): Stand {
        // A stray mark beside a column can be read as a short level line.
        if (block.lines.filter { it.vertical }.sumOf { it.text.length } < block.lines.sumOf { it.text.length } * 0.7f) return Stand.LEVEL
        val own = text.count { TextTools.isCjk(it) || TextTools.isHangul(it) }
        return if (own > 0 && own >= text.count(Char::isLetter) * 0.5f) Stand.STACKED
        else if (block.box.height >= block.box.width * LONG) Stand.TURNED else Stand.LEVEL
    }

    private fun inBubble(bubble: Bubble, block: TextBlock, text: String, box: Box, largest: Float, smallest: Float, stand: Stand, measure: (String) -> Float): Lettering? {
        fun fit(stand: Stand, limit: Box? = null) = Lettering.fit(bubble, text, box, largest, smallest, stand, limit, measure)
        if (stand == Stand.LEVEL) return fit(stand)
        if (bubble.closed) {
            // Columns of about the original height look better than one from the top to the bottom of the bubble.
            val even = if (stand == Stand.STACKED) fit(stand, box.grow(box.height + box.width, block.glyph * 0.4f))?.takeIf { it.size >= largest * 0.9f } else null
            val column = even ?: fit(stand); val level = if (stand == Stand.STACKED && column != null) null else fit(Stand.LEVEL)
            // Level lines are easier to read, so a bubble only gets turned ones when they can be clearly larger, or for a very long column.
            val least = if (block.box.height >= block.box.width * VERY_LONG) 0.75f else 1.3f
            return if (column != null && (level == null || column.size >= level.size * least)) column else level
        }
        // Outside a bubble the text keeps to its column. That gets longer only when the text would be too small to read.
        var best: Lettering? = null
        for (more in listOf(0.08f, 0.6f)) {
            best = fit(stand, box.grow(block.glyph * 0.5f, box.height * more)) ?: best
            if (best != null && best.size >= max(smallest, largest * 0.65f)) break
        }
        return best
    }

    /** How many times as high as wide a long column is. */
    private const val LONG = 2f
    private const val VERY_LONG = 4f

    /** English needs more room than Japanese, so widen a tight box while it stays clear of the other text. */
    private fun grow(text: String, start: Box, size: Float, whole: Box, others: List<Box>, steps: Int, stand: Stand, measure: (String) -> Float, allowed: (Box) -> Boolean): Box {
        var box = start
        var sideways = true; var upright = true
        val step = max(4f, min(start.width, start.height) * 0.15f)
        for (i in 0 until steps) {
            if (!sideways && !upright || Lettering.fit(box, text, size, size, stand, measure = measure) != null) break
            // Grow the shorter side first, which is the width for a column of vertical text.
            // A column that stays one gets longer first, so that it covers less beside it.
            val wide = sideways && (!upright || stand == Stand.LEVEL && box.width <= box.height)
            val next = (if (wide) box.grow(step, 0f) else box.grow(0f, step)).within(whole)
            if (next == box || !allowed(next) || others.any { it.meets(next) && !it.meets(start) }) { if (wide) sideways = false else upright = false }
            else box = next
        }
        return box
    }
}
