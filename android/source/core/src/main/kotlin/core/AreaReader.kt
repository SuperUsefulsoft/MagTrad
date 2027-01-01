package core

import kotlin.math.floor
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** Reads the lines in a picture, for one language. */
typealias Recognize = suspend (Picture, String) -> List<TextLine>

/**
 * Reads a small part of an image that was missed or misread. Reading it again in the same way would give the same
 * result, so it is enlarged, cleaned, and for columns of text laid out as normal lines. The readings that agree win.
 */
object AreaReader {
    /** One way to present the area, and how to find back where a line of it was. */
    private class Version(val picture: Picture, val trust: Double, val place: (List<TextLine>) -> List<TextBlock>)
    private class Found(val language: String, val blocks: List<TextBlock>, val trust: Double) { val text = blocks.joinToString("\n") { it.text } }

    private const val MARGIN = 40
    private const val LARGEST = 3000

    /**
     * @param languages the languages to try
     * @param expected the language of the rest of the image, or null
     * @return the text with its place in the whole image, or null when nothing could be read
     */
    suspend fun read(image: Picture, chosen: Rect, languages: List<String>, expected: String?, recognize: Recognize): Reading? {
        val area = chosen.within(image.bounds)
        if (area.width < 4 || area.height < 4) return null
        val versions = versions(image.crop(area))
        val all = ArrayList<Found>()
        // The language of the page comes first. When it fits, the others need not be tried.
        for (language in languages.sortedByDescending { it == expected }) {
            if (language != expected && language !in PageReader.EASTERN && best(all, expected)?.let { TextTools.surely(it.text, it.language) } == true) continue
            for (version in versions) {
                val blocks = version.place(recognize(version.picture, language)).filter { b -> b.text.any(Char::isLetterOrDigit) }
                if (blocks.isNotEmpty()) all.add(Found(language, blocks, version.trust))
            }
            if (language == expected && best(all, expected)?.let { fits(it) } == true) break
        }
        val best = best(all, expected) ?: return null
        val inside = Box(0f, 0f, area.width.toFloat(), area.height.toFloat())
        return Reading(best.language, best.blocks.map { b ->
            TextBlock(b.text, b.lines.map { TextLine(it.text, it.box.within(inside).move(area.left.toFloat(), area.top.toFloat())) })
        }.filter { b -> b.box.area > 0 })
    }

    // ---- Choosing ----

    private fun best(all: List<Found>, expected: String?): Found? {
        // For each language, the reading that has much text and that the others confirm.
        val each = all.groupBy { it.language }.values.map { own ->
            own.maxByOrNull { r ->
                val rest = own.filter { it !== r }
                val agree = if (rest.isEmpty()) 0.0 else rest.map { alike(it.text, r.text) }.average()
                max(0.5, TextTools.nativeLetters(r.text, r.language).toDouble()) * (0.3 + agree) * r.trust
            }!!
        }
        if (each.isEmpty()) return null
        // A page is mostly in one language, and a few letters are not enough to tell.
        each.firstOrNull { it.language == expected }?.let { same ->
            if (fits(same)) return same
        }
        return each.getOrNull(TextTools.pickBest(each.map { it.language to it.text }))
    }

    private fun fits(f: Found) = TextTools.nativeLetters(f.text, f.language) >= max(1.0, f.text.count(Char::isLetter) * 0.5)

    /** From 0 to 1: the share of pairs of characters that two texts have in common. */
    fun alike(a: String, b: String): Double {
        fun pairs(s: String) = (" " + s.filter(Char::isLetterOrDigit)).windowed(2).toMutableList()
        val x = pairs(a); val y = pairs(b)
        val total = x.size + y.size
        return if (total == 0) 0.0 else 2.0 * x.count { y.remove(it) } / total
    }

    // ---- Preparing ----

    private class Strip(val from: Int, val to: Int) { val size get() = to - from }

    private fun versions(part: Picture): List<Version> {
        val w = part.width; val h = part.height
        val (ink, back) = ink(part)
        removeOutlines(ink, w, h)
        val marks = BooleanArray(ink.size) { ink[it] > 110 }
        val columns = strips(marks, w, h, true); val rows = strips(marks, w, h, false)
        // The space between columns or lines is wider than the space between letters.
        val betweenColumns = between(columns); val betweenRows = between(rows)
        val upright = when {
            columns.isEmpty() -> 0.0
            columns.size == 1 || rows.size == 1 -> if (columns.size == 1 && rows.size > 1) 2.0 else 0.5
            betweenColumns > betweenRows * 1.2 -> 2.0
            betweenRows > betweenColumns * 1.2 -> 0.5
            else -> 1.0
        }
        val size = if (columns.isEmpty()) h.toDouble() else middle((if (upright >= 1) columns else rows).map { it.size.toDouble() })
        val clean = Picture(w, h, IntArray(ink.size) { val v = 255 - ink[it]; rgb(v, v, v) })
        val versions = ArrayList<Version>()
        for ((from, paper, letter) in listOf(Triple(part, back, 40.0), Triple(clean, WHITE, 32.0), Triple(clean, WHITE, 56.0))) {
            val scale = (letter / max(4.0, size)).coerceIn(0.5, 6.0)
            versions.add(enlarged(from, paper, min(scale, (LARGEST - 100.0) / max(w, h)), 1 / max(1.0, upright)))
        }
        if (upright >= 1) for (letter in listOf(36, 52)) laidOut(clean, marks, columns, letter, upright)?.let { versions.add(it) }
        return versions
    }

    /** How far each pixel is from the background towards the letters, from 0 to 255, and the colour of the background. */
    private fun ink(part: Picture): Pair<IntArray, Int> {
        // The colour with the most pixels is the paper. Letters are thin.
        fun bin(c: Int) = red(c) shr 5 shl 6 or (green(c) shr 5 shl 3) or (blue(c) shr 5)
        val counts = IntArray(512)
        for (c in part.data) counts[bin(c)]++
        val most = counts.indices.maxByOrNull { counts[it] }!!
        var r = 0L; var g = 0L; var b = 0L
        for (c in part.data) if (bin(c) == most) { r += red(c); g += green(c); b += blue(c) }
        val n = counts[most]
        val back = rgb((r / n).toInt(), (g / n).toInt(), (b / n).toInt())
        val away = IntArray(part.data.size) { distance(part.data[it], back) }
        val full = max(90, away.copyOf().also { it.sort() }[away.size - 1 - away.size / 25]) // about the colour of the letters
        return IntArray(away.size) { min(255, away[it] * 255 / full) } to back
    }

    /** Takes away the outline of the bubble and drawings around it: large shapes that run off the edge. */
    private fun removeOutlines(ink: IntArray, w: Int, h: Int) {
        val marks = BooleanArray(ink.size) { ink[it] >= 70 }
        val paper = shapes(BooleanArray(ink.size) { !marks[it] }, w, h, false).maxByOrNull { it.count } ?: return
        val main = BooleanArray(w * h)
        paper.each { main[it] = true }
        for (shape in shapes(marks, w, h, true)) {
            var left = w; var right = 0; var top = h; var bottom = 0
            var onPaper = false
            shape.each { p ->
                val x = p % w; val y = p / w
                left = min(left, x); right = max(right, x); top = min(top, y); bottom = max(bottom, y)
                if (x > 0 && main[p - 1] || x < w - 1 && main[p + 1] || y > 0 && main[p - w] || y < h - 1 && main[p + w]) onPaper = true
            }
            val edges = listOf(left == 0, top == 0, right == w - 1, bottom == h - 1).count { it }
            val wide = (right - left + 1.0) / w; val high = (bottom - top + 1.0) / h
            val filled = shape.count / ((right - left + 1.0) * (bottom - top + 1))
            val frame = wide > 0.8 && high > 0.8 && filled < 0.25
            val line = edges > 0 && (wide > 0.4 || high > 0.4) && filled < 0.45
            if (onPaper && !frame && !line && edges < 2) continue
            shape.each { p -> // with its soft edge
                for (y in max(0, p / w - 1)..min(h - 1, p / w + 1)) for (x in max(0, p % w - 1)..min(w - 1, p % w + 1)) ink[y * w + x] = 0
            }
        }
    }

    /** Groups of true pixels that touch each other. */
    private fun shapes(marks: BooleanArray, w: Int, h: Int, diagonal: Boolean): List<Ints> {
        val left = marks.copyOf()
        val shapes = ArrayList<Ints>()
        val next = Ints()
        for (start in left.indices) {
            if (!left[start]) continue
            val shape = Ints(16)
            left[start] = false; next.add(start)
            while (next.count > 0) {
                val p = next.pop(); val x = p % w; val y = p / w
                shape.add(p)
                for (ny in max(0, y - 1)..min(h - 1, y + 1)) for (nx in max(0, x - 1)..min(w - 1, x + 1)) {
                    val n = ny * w + nx
                    if ((diagonal || nx == x || ny == y) && left[n]) { left[n] = false; next.add(n) }
                }
            }
            shapes.add(shape)
        }
        return shapes
    }

    /** The columns of text (or the lines), as ranges with ink between empty ones. */
    private fun strips(marks: BooleanArray, w: Int, h: Int, columns: Boolean): List<Strip> {
        val used = BooleanArray(if (columns) w else h)
        for (p in marks.indices) if (marks[p]) used[if (columns) p % w else p / w] = true
        val found = runs(used).toMutableList()
        if (found.isEmpty()) return found
        val most = found.maxOf { it.size }
        val size = middle(found.filter { it.size >= most * 0.6 }.map { it.size.toDouble() })
        // Parts of one character, such as the two strokes of a single "i" in kana.
        var i = 0
        while (i + 1 < found.size) {
            if (found[i + 1].to - found[i].from <= size * 1.1) { found[i] = Strip(found[i].from, found[i + 1].to); found.removeAt(i + 1) } else i++
        }
        // Small kana beside a column, or above a line, only repeat how it is read.
        return found.filter { it.size >= size * 0.62 }
    }

    private fun runs(used: BooleanArray): List<Strip> {
        val runs = ArrayList<Strip>()
        var i = 0
        while (i < used.size) {
            if (!used[i]) { i++; continue }
            val from = i
            while (i < used.size && used[i]) i++
            runs.add(Strip(from, i))
        }
        return runs
    }

    private fun between(strips: List<Strip>) = middle(strips.zipWithNext { a, b -> (b.from - a.to).toDouble() })
    private fun middle(values: List<Double>) = if (values.isEmpty()) 0.0 else values.sorted()[values.size / 2]

    private fun blank(w: Int, h: Int, paper: Int) = Picture(w, h).also { it.data.fill(paper) }

    /** The area larger, with a margin, since text close to the edge is often missed. */
    private fun enlarged(from: Picture, paper: Int, scale: Double, trust: Double): Version {
        val w = max(1, (from.width * scale).toInt()); val h = max(1, (from.height * scale).toInt())
        val picture = blank(w + 2 * MARGIN, h + 2 * MARGIN, paper)
        picture.draw(from, from.bounds, Rect(MARGIN, MARGIN, MARGIN + w, MARGIN + h).box())
        fun back(v: Float) = ((v - MARGIN) / scale).toFloat()
        return Version(picture, trust) { lines ->
            TextTools.toBlocks(lines.map { TextLine(it.text, Box(back(it.box.left), back(it.box.top), back(it.box.right), back(it.box.bottom))) })
        }
    }

    // ---- Columns ----

    /** Puts the characters of each column next to each other, because lines are read much better than columns. */
    private fun laidOut(clean: Picture, marks: BooleanArray, columns: List<Strip>, letter: Int, trust: Double): Version? {
        val w = clean.width; val h = clean.height
        val size = middle(columns.map { it.size.toDouble() })
        val filled = columns.sortedByDescending { it.from }.map { it to cells(marks, w, h, it, size) }.filter { it.second.isNotEmpty() } // right to left
        if (filled.isEmpty()) return null
        val step = (letter * 1.12).toInt(); val line = letter * 2
        val width = MARGIN * 2 + filled.maxOf { it.second.size } * step; val height = MARGIN * 2 + filled.size * line
        if (width > LARGEST || height > LARGEST) return null
        val picture = blank(width, height, WHITE)
        val scale = letter / max(1.0, size)
        filled.forEachIndexed { n, (column, cells) ->
            cells.forEachIndexed { i, from ->
                val cw = (from.width * scale).toFloat(); val ch = (from.height * scale).toFloat()
                val left = MARGIN + i * step.toFloat(); val top = MARGIN + n * line + letter * 0.3f
                // The mark for a long vowel stands upright in a column, and lies down in a line.
                val turn = from.width < size * 0.3 && from.height > size * 0.55 && !gap(marks, w, from)
                // A comma or full stop is at the top right of its place in a column, and at the bottom left in a line.
                val stop = !turn && from.width < size * 0.45 && from.height < size * 0.45 && from.left + from.width / 2.0 > column.from + size * 0.55
                val to = when {
                    turn -> Box(left + (letter - ch) / 2, top + (letter - cw) / 2, left + (letter + ch) / 2, top + (letter + cw) / 2)
                    stop -> Box(left, top + letter - ch, left + cw, top + letter)
                    else -> Box(left + (letter - cw) / 2, top + (letter - ch) / 2, left + (letter + cw) / 2, top + (letter + ch) / 2)
                }
                picture.draw(clean, from, to, turn)
            }
        }
        return Version(picture, trust) { lines ->
            val placed = filled.mapIndexedNotNull { n, (_, cells) ->
                val own = lines.filter { floor((it.box.centreY - MARGIN) / line).toInt() == n }.sortedBy { it.box.left }
                val text = TextTools.clean(own.joinToString(" ") { it.text })
                if (text.isEmpty()) null else TextLine(text, Box(cells.minOf { it.left }.toFloat(), cells.minOf { it.top }.toFloat(), cells.maxOf { it.right }.toFloat(), cells.maxOf { it.bottom }.toFloat()))
            }
            val blocks = ArrayList<MutableList<TextLine>>()
            for (l in placed) {
                val before = blocks.lastOrNull()?.last()?.box
                if (before != null && before.left - l.box.right < size * 1.5 && min(before.bottom, l.box.bottom) > max(before.top, l.box.top)) blocks.last().add(l)
                else blocks.add(mutableListOf(l))
            }
            blocks.map { b -> TextBlock(b.fold("") { t, l -> TextTools.join(t, l.text) }, b) }
        }
    }

    /** The characters of one column, from top to bottom. */
    private fun cells(marks: BooleanArray, w: Int, h: Int, column: Strip, size: Double): List<Rect> {
        val used = BooleanArray(h) { y -> (column.from until column.to).any { marks[y * w + it] } }
        val parts = ArrayList<Strip>()
        for (run in runs(used)) {
            // Characters that touch: divide them evenly.
            val count = if (run.size > size * 1.35) (run.size / size).roundToInt() else 1
            val last = parts.lastOrNull()
            if (count > 1) for (i in 0 until count) parts.add(Strip(run.from + run.size * i / count, run.from + run.size * (i + 1) / count))
            else if (last != null && run.to - last.from <= size * 1.12) parts[parts.size - 1] = Strip(last.from, run.to)
            else parts.add(run)
        }
        return parts.mapNotNull { part ->
            var left = column.to; var right = column.from
            for (y in part.from until part.to) for (x in column.from until column.to) if (marks[y * w + x]) { left = min(left, x); right = max(right, x + 1) }
            if (right <= left || right - left < size * 0.08 && part.size < size * 0.08) null
            // With the soft edge, but not that of a neighbour.
            else Rect(max(0, left - 1), max(0, part.from - 1), min(w, right + 1), min(h, part.to + 1))
        }
    }

    /** Whether there is an empty row in it, as in an exclamation mark. */
    private fun gap(marks: BooleanArray, w: Int, r: Rect) = (r.top + 2 until r.bottom - 2).any { y -> (r.left until r.right).none { marks[y * w + it] } }
}
