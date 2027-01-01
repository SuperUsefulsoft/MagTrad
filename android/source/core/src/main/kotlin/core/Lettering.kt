package core

import kotlin.math.max
import kotlin.math.min

/** How a line of text stands: level, turned a quarter to the right, or as a column of upright characters. */
enum class Stand { LEVEL, TURNED, STACKED }

/** Lines of text with a size. X and Y are the middle of each line, in the image. */
class Lettering(val size: Float, val lines: List<Line>, val stand: Stand = Stand.LEVEL) {
    class Line(val text: String, val x: Float, val y: Float)
    private class Word(val text: String, val width: Float, val space: Boolean)

    companion object {
        private const val SPACING = 1.08f // the height of a line, for a font of size 1

        /** How much more height a line needs for letters with marks above and below them. */
        private fun tall(text: String) = text.maxOfOrNull { when (it) {
            in '\u0E00'..'\u0EFF', in '\u1000'..'\u109F', in '\u1780'..'\u17FF' -> 1.4f // Thai, Lao, Burmese, Khmer
            in '\u0600'..'\u06FF', in '\u0900'..'\u0DFF' -> 1.25f // Arabic letters, and those of India
            in '\u1EA0'..'\u1EF9' -> 1.15f // Vietnamese
            else -> 1f
        } } ?: 1f

        /**
         * Fits text inside a shape: each line gets the width that the shape has at its height.
         * @param measure the width of a text, for a font of size 1
         */
        fun fit(bubble: Bubble, text: String, original: Box, largest: Float, readable: Float, stand: Stand = Stand.LEVEL, limit: Box? = null, measure: (String) -> Float): Lettering? {
            val window = bubble.window
            val own = original.move(-window.left.toFloat(), -window.top.toFloat())
            val w = window.width; val h = window.height
            val part = limit?.move(-window.left.toFloat(), -window.top.toFloat())
            val shape = if (part == null) bubble.shape else BooleanArray(w * h) { bubble.shape[it] && it % w + 0.5f in part.left..part.right && it / w + 0.5f in part.top..part.bottom }
            if (stand == Stand.LEVEL) return fit(shape, w, h, own, bubble.closed, text, largest, readable, 1f, measure)?.let { f -> Lettering(f.size, f.lines.map { Line(it.text, it.x + window.left, it.y + window.top) }) }
            // The same with the shape lying on its side: what goes down goes to the right, and the first line is on the right.
            val side = BooleanArray(w * h) { shape[it % h * w + w - 1 - it / h] }
            return fit(side, h, w, lying(own, w.toFloat()), bubble.closed, text, largest, readable, apart(stand), along(stand, measure))?.let { upright(it, window.box(), stand) }
        }

        /** Characters fill their whole place, so columns of them need more space between them. */
        private fun apart(stand: Stand) = if (stand == Stand.STACKED) 1.12f else 1f
        private fun lying(b: Box, width: Float) = Box(b.top, width - b.right, b.bottom, width - b.left)
        private fun upright(f: Lettering, within: Box, stand: Stand) = Lettering(f.size, f.lines.map { Line(it.text, within.right - it.y, within.top + it.x) }, stand)
        private fun along(stand: Stand, measure: (String) -> Float): (String) -> Float = if (stand == Stand.STACKED) { s -> cells(s).sumOf { length(it, measure).toDouble() }.toFloat() } else measure

        /** The parts of a column, from top to bottom: single characters that stand upright, and words in other letters that are turned. */
        fun cells(text: String): List<String> {
            val cells = ArrayList<String>()
            var word = ""
            for (c in text) {
                if (stands(c)) { if (word.isNotEmpty()) cells.add(word); word = ""; cells.add(c.toString()) } else word += c
            }
            if (word.isNotEmpty()) cells.add(word)
            return cells
        }

        /** The length of a part of a column, for a font of size 1. */
        fun length(cell: String, measure: (String) -> Float) = if (stands(cell[0])) 1f else measure(cell)

        private fun stands(c: Char) = TextTools.isCjk(c) || TextTools.isHangul(c) || c in '\u3000'..'\u303F' || c in '\uFF00'..'\uFFEF' || c in "!?\u2026\u2014\u2015"

        /** Whether a part of a column lies on its side: words in other letters, and dashes, dots and brackets. */
        fun turns(cell: String) = !stands(cell[0]) || cell[0] in "\u30FC\uFF70\u301C\uFF5E\u2026\u2014\u2015\uFF0D\uFF1A\uFF1B\uFF08\uFF09\uFF3B\uFF3D\uFF5B\uFF5D\uFF1D" || cell[0] in '\u3008'..'\u3011' || cell[0] in '\u3014'..'\u301B'

        /** Whether it is a comma or full stop, which is at the top right of its place in a column. */
        fun stops(cell: String) = cell[0] in "\u3001\u3002\uFF0C\uFF0E"

        private fun fit(shape: BooleanArray, w: Int, h: Int, own: Box, closed: Boolean, text: String, largest: Float, readable: Float, apart: Float, measure: (String) -> Float): Lettering? {
            val room = Bubble.room(shape, w, h, true)
            val centres = centres(room, w, h, own, closed)
            if (centres.isEmpty()) return null
            val words = words(text, measure)
            val space = measure("n n") - measure("nn")
            var best: Lettering? = null
            // Leave some air along the outline, unless the text can be clearly larger without. Divide long words only when it is too small to read.
            for ((air, cut) in listOf(0.45f to false, 0.25f to false, 0.12f to false, 0.12f to true)) {
                val b = best
                if (b != null && (b.size > largest * 0.9f || cut && b.size >= readable * 0.75f)) break
                val tried = centres.mapNotNull { at(it, room, w, h, words, space, largest, SPACING * apart * tall(text), air, cut, measure) }
                if (tried.isEmpty()) continue
                val size = tried.maxOf { it.size }
                val good = tried.first { it.size >= size * 0.92f } // the first centres look best
                if (b == null || good.size > b.size * 1.2f) best = good
            }
            return best
        }

        /** Fits text inside a box. Returns null when it does not fit at the smallest size. */
        fun fit(box: Box, text: String, largest: Float, smallest: Float, stand: Stand = Stand.LEVEL, apart: Float = 1f, measure: (String) -> Float): Lettering? {
            if (stand != Stand.LEVEL) return fit(Box(0f, 0f, box.height, box.width), text, largest, smallest, Stand.LEVEL, apart(stand), along(stand, measure))?.let { upright(it, box, stand) }
            val words = words(text, measure)
            val space = measure("n n") - measure("nn")
            val tall = tall(text) * apart
            fun at(size: Float): Lettering? {
                val step = size * 1.15f * tall
                val count = (box.height / step).toInt()
                if (count < 1) return null
                val lines = divide(words, space, FloatArray(count) { box.width * 0.96f / size }, false, measure) ?: return null
                return Lettering(size, lines.mapIndexed { n, line -> Line(line, box.centreX, box.centreY + (n + 0.5f - lines.size / 2f) * step) })
            }
            at(largest)?.let { return it }
            var best = at(smallest) ?: return null
            var low = smallest; var high = largest
            repeat(9) {
                val middle = (low + high) / 2
                val found = at(middle)
                if (found != null) { best = found; low = middle } else high = middle
            }
            return best
        }

        private fun words(text: String, measure: (String) -> Float): List<Word> {
            val words = ArrayList<Word>()
            for (part in text.split(Regex("\\s+")).filter { it.isNotEmpty() }) {
                // Chinese and Japanese may go to the next line after any character.
                var first = true
                var piece = ""
                if (part.any { it in '\u0E00'..'\u0EFF' || it in '\u1000'..'\u109F' || it in '\u1780'..'\u17FF' }) {
                    // Thai, Lao, Burmese and Khmer have no spaces between words.
                    val breaks = java.text.BreakIterator.getLineInstance(java.util.Locale.forLanguageTag("th")).apply { setText(part) }
                    var from = breaks.first(); var to = breaks.next()
                    while (to != java.text.BreakIterator.DONE) { part.substring(from, to).let { words.add(Word(it, measure(it), from == 0)) }; from = to; to = breaks.next() }
                    continue
                }
                for (c in part) {
                    if (piece.isNotEmpty() && (TextTools.isCjk(c) || TextTools.isCjk(piece.last())) && c.isLetterOrDigit()) {
                        words.add(Word(piece, measure(piece), first)); piece = ""; first = false
                    }
                    piece += c
                }
                words.add(Word(piece, measure(piece), first))
            }
            return words
        }

        /** Points to put the middle of the text, best first, as x and y. */
        private fun centres(room: FloatArray, w: Int, h: Int, own: Box, closed: Boolean): List<Pair<Int, Int>> {
            var sx = 0.0; var sy = 0.0; var n = 0; var widest = 0f
            for (p in room.indices) if (room[p] > 0) { sx += p % w; sy += p / w; n++; if (room[p] > widest) widest = room[p] }
            if (n == 0) return emptyList()
            val middle = (sx / n).toInt() to (sy / n).toInt()
            val first = own.centreX.toInt() to own.centreY.toInt()
            // The roomiest spot, which is not pulled aside by the tail of the bubble.
            val near = if (closed) middle else first
            var roomy = near; var least = Double.MAX_VALUE
            for (p in room.indices) if (room[p] >= widest * 0.95f) {
                val dx = (p % w - near.first).toDouble(); val dy = (p / w - near.second).toDouble(); val d = dx * dx + dy * dy
                if (d < least) { least = d; roomy = p % w to p / w }
            }
            val all = if (closed) listOf(roomy, middle, first) else listOf(first, roomy, middle)
            return all.filter { (x, y) -> x in 0 until w && y in 0 until h && room[y * w + x] > 0 }.distinct()
        }

        private fun at(centre: Pair<Int, Int>, room: FloatArray, w: Int, h: Int, words: List<Word>, space: Float, largest: Float, spacing: Float, air: Float, cut: Boolean, measure: (String) -> Float): Lettering? {
            var best: Lettering? = null
            var low = 3f; var high = largest
            for (i in 0 until 9) {
                // The largest size first, since it often fits.
                val size = if (i == 0) largest else (low + high) / 2
                val found = wrap(centre, room, w, h, words, space, size, size * spacing, size * air, cut, measure)
                if (found != null) { best = found; low = size; if (i == 0) break } else high = size
            }
            return best
        }

        private fun wrap(centre: Pair<Int, Int>, room: FloatArray, w: Int, h: Int, words: List<Word>, space: Float, size: Float, step: Float, air: Float, cut: Boolean, measure: (String) -> Float): Lettering? {
            val (cx, cy) = centre
            // How far a line can reach to both sides of the centre, for each row of pixels.
            val half = IntArray(h) { y ->
                var x = 0
                while (cx - x >= 0 && cx + x < w && room[y * w + cx - x] > air && room[y * w + cx + x] > air) x++
                x
            }
            // Text from the very top to the very bottom of a bubble looks crammed.
            var above = cy; var below = cy
            while (above > 0 && half[above] > 0) above--
            while (below < h - 1 && half[below] > 0) below++
            var count = 1
            while (count == 1 || count * step <= (below - above) * 0.85f) {
                val top = cy - count * step / 2
                val widths = FloatArray(count)
                for (n in 0 until count) {
                    // Letters do not fill the whole height of a line.
                    val from = (top + n * step + step * 0.1f).toInt(); val to = (top + (n + 1) * step - step * 0.1f).toInt()
                    if (from < 0 || to >= h) return null
                    var least = Int.MAX_VALUE
                    for (y in from..to) least = min(least, half[y])
                    widths[n] = least * 2 / size
                }
                val lines = divide(words, space, widths, cut, measure)
                if (lines != null) return Lettering(size, lines.mapIndexed { n, line -> Line(line, cx + 0.5f, top + (n + 0.5f + (count - lines.size) / 2f) * step) })
                count++
            }
            return null
        }

        private fun cased(c: Char) = c.isUpperCase() || c.isLowerCase()

        /** Divides the words over the lines, or returns null when they do not all fit. */
        private fun divide(words: List<Word>, space: Float, widths: FloatArray, cut: Boolean, measure: (String) -> Float): List<String>? {
            val lines = ArrayList<String>()
            var line = ""; var used = 0f
            val widest = widths.maxOrNull() ?: return null
            for (word in words) {
                var text = word.text; var width = word.width
                while (true) {
                    if (lines.size == widths.size) return null
                    val before = if (line.isNotEmpty() && word.space) space else 0f
                    val left = widths[lines.size] - used - before
                    val gap = if (before > 0) " " else ""
                    if (width <= left) { line += gap + text; used += before + width; break }
                    if (cut && text.length > 6 && width > widest) {
                        // At least three letters on each side of the hyphen.
                        var n = text.length - 3
                        while (n >= 3 && !(cased(text[n - 1]) && cased(text[n]) && measure(text.substring(0, n) + "-") <= left)) n--
                        if (n >= 3) { line += gap + text.substring(0, n) + "-"; text = text.substring(n); width = measure(text) }
                    }
                    if (line.isEmpty()) return null // too narrow here for any word
                    lines.add(line); line = ""; used = 0f
                }
            }
            lines.add(line)
            return lines
        }
    }
}
