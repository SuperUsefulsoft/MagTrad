package core

import kotlin.math.ceil
import kotlin.math.max
import kotlin.math.min

/** The plain area that a piece of text is on, such as a speech bubble, in its own shape. */
class Bubble private constructor(
    /** The part of the image that the other fields describe, row by row. */
    val window: Rect,
    val back: Int,
    /** The background itself, without the letters. */
    private val area: BooleanArray,
    /** Where new text may go. */
    val shape: BooleanArray,
    /** The original letters, to be painted over. */
    private val letters: BooleanArray,
    /** True for a closed shape. False for part of a larger plain area, such as the page itself. */
    val closed: Boolean
) {
    /** Paints over the letters, with the background around them carried on inwards. */
    fun clear(pixels: Pixels) {
        val w = window.width; val h = window.height
        val known = BooleanArray(w * h) { area[it] && !letters[it] }
        fun at(p: Int) = (window.top + p / w) * pixels.width + window.left + p % w
        var edge = Ints()
        for (p in letters.indices) if (letters[p]) edge.add(p)
        while (edge.count > 0) {
            val done = Ints(); val rest = Ints()
            edge.each { p ->
                val x = p % w; val y = p / w
                var n = 0; var r = 0; var g = 0; var b = 0
                for (ny in max(0, y - 1)..min(h - 1, y + 1)) for (nx in max(0, x - 1)..min(w - 1, x + 1)) {
                    if (!known[ny * w + nx]) continue
                    val c = pixels.painted[at(ny * w + nx)]
                    r += red(c); g += green(c); b += blue(c); n++
                }
                if (n == 0) rest.add(p) else { pixels.painted[at(p)] = rgb((r + n / 2) / n, (g + n / 2) / n, (b + n / 2) / n); done.add(p) }
            }
            done.each { known[it] = true }
            if (done.count == 0) { rest.each { pixels.painted[at(it)] = back }; break }
            edge = rest
        }
    }

    companion object {
        /** Finds the shape around block i, or null when the text is not on a plain background. */
        fun find(pixels: Pixels, blocks: List<TextBlock>, boxes: List<Box>, i: Int): Bubble? =
            pixels.around(boxes[i]).let { around ->
                // Most bubbles are not much larger than their text, and looking only there is much faster.
                find(pixels, blocks, boxes, i, around, true) ?: find(pixels, blocks, boxes, i, around, false) ?: find(pixels, blocks, boxes, i, pixels.main(boxes[i]), false)
            }

        /** @param quick looks only close to the text, for a closed shape without gaps */
        private fun find(pixels: Pixels, blocks: List<TextBlock>, boxes: List<Box>, i: Int, back: Int, quick: Boolean): Bubble? {
            val glyph = blocks[i].glyph
            val reach = max(boxes[i].width, boxes[i].height) * if (quick) 0.8f else 2.5f
            val window = boxes[i].grow(reach).round().within(Rect(0, 0, pixels.width, pixels.height))
            val w = window.width; val h = window.height
            if (w < 3 || h < 3) return null
            val plain = BooleanArray(w * h) { pixels.isNear(window.left + it % w, window.top + it / w, back) }
            val lines = blocks[i].lines.map { local(it.box, window) }.filter { !it.isEmpty() }
            val box = local(boxes[i], window)
            if (lines.isEmpty()) return null
            val others = boxes.filterIndexed { n, _ -> n != i }.map { local(it, window) }

            var room: FloatArray? = null
            var open: BooleanArray? = null
            // Many bubbles have a small gap in their outline. When the area runs out through one, try again without the narrow passages.
            for (gap in floatArrayOf(0f, 0.08f, 0.16f, 0.3f)) {
                val area = if (gap == 0f) flood(plain, w, h, lines) else {
                    val space = room ?: room(plain, w, h, false).also { room = it }
                    val narrow = max(1.5f, glyph * gap)
                    widen(flood(BooleanArray(w * h) { space[it] > narrow }, w, h, lines), plain, w, h, ceil(narrow).toInt() + 1)
                }
                val letters = fillLetters(area, w, h, lines, box, glyph, others)
                if (!covers(area, letters, w, lines)) { if (gap == 0f) return null; break }
                // What is left after leaving out the narrow passages must really hold all of the text.
                if (gap > 0 && !covers(area, letters, w, lines, 0.96)) break
                if (gap == 0f) open = area
                if (!isClosed(area, letters, window, pixels, boxes) || !addSmall(area, letters, w, h, glyph, box, others)) { if (quick) return null; continue }
                return make(area, letters, true, window, back, boxes, i, glyph)
            }

            // Part of something larger: use the plain area close to the text.
            val part = open ?: return null
            val near = max(glyph, max(boxes[i].width, boxes[i].height) * 0.6f)
            val close = local(boxes[i].grow(near), window)
            for (p in part.indices) if (!close.has(p % w, p / w)) part[p] = false
            val inside = fillLetters(part, w, h, lines, box, glyph, others)
            if (!covers(part, inside, w, lines)) return null
            // Letters can run into the drawing around them, so everything in the lines goes.
            for (r in lines) for (y in r.top until r.bottom) for (x in r.left until r.right) if (!part[y * w + x]) inside[y * w + x] = true
            return make(part, inside, false, window, back, boxes, i, glyph)
        }

        private fun make(area: BooleanArray, letters: BooleanArray, closed: Boolean, window: Rect, back: Int, boxes: List<Box>, i: Int, glyph: Float): Bubble {
            val w = window.width; val h = window.height
            // Several pieces of text can share one bubble. Each gets the part that is closest to it.
            val others = boxes.filterIndexed { n, b -> n != i && b.width > 0 && b.meets(window.box()) }
            val shape = BooleanArray(w * h) { p ->
                if (!area[p] && !letters[p]) false else {
                    val x = window.left + p % w + 0.5f; val y = window.top + p / w + 0.5f
                    val own = away(boxes[i], x, y)
                    others.all { own <= away(it, x, y) }
                }
            }
            // Around letters, a photo or JPEG has traces that are close to the background, but not the same.
            val wide = widen(letters, area, w, h, (glyph * 0.25f).toInt().coerceIn(1, 8))
            return Bubble(window, back, area, shape, wide, closed)
        }

        private fun local(b: Box, window: Rect) = b.outer().move(-window.left, -window.top).within(Rect(0, 0, window.width, window.height))

        private fun away(b: Box, x: Float, y: Float): Float {
            val dx = max(0f, max(b.left - x, x - b.right)); val dy = max(0f, max(b.top - y, y - b.bottom))
            return dx * dx + dy * dy
        }

        /** Everything that connects to a true pixel in one of the rectangles. */
        private fun flood(allowed: BooleanArray, w: Int, h: Int, from: List<Rect>): BooleanArray {
            val found = BooleanArray(w * h)
            val next = Ints(1024)
            for (r in from) for (y in r.top until r.bottom) for (x in r.left until r.right) visit(y * w + x, allowed, found, next)
            spread(allowed, found, next, w, h, null)
            return found
        }

        private fun visit(p: Int, allowed: BooleanArray, found: BooleanArray, next: Ints) {
            if (allowed[p] && !found[p]) { found[p] = true; next.add(p) }
        }

        private fun around(p: Int, allowed: BooleanArray, found: BooleanArray, next: Ints, w: Int, h: Int) {
            val x = p % w
            if (x > 0) visit(p - 1, allowed, found, next)
            if (x < w - 1) visit(p + 1, allowed, found, next)
            if (p >= w) visit(p - w, allowed, found, next)
            if (p < w * (h - 1)) visit(p + w, allowed, found, next)
        }

        private fun spread(allowed: BooleanArray, found: BooleanArray, next: Ints, w: Int, h: Int, all: Ints?) {
            while (next.count > 0) { val p = next.pop(); all?.add(p); around(p, allowed, found, next, w, h) }
        }

        /** The area with a border of this many pixels added, as far as that border is allowed. */
        private fun widen(area: BooleanArray, allowed: BooleanArray, w: Int, h: Int, steps: Int): BooleanArray {
            val result = area.copyOf()
            var edge = Ints(1024)
            for (p in area.indices) if (area[p]) edge.add(p)
            repeat(steps) {
                val next = Ints(1024)
                edge.each { around(it, allowed, result, next, w, h) }
                edge = next
            }
            return result
        }

        /**
         * The distance from each true pixel to the nearest false one, in pixels.
         * @param edge whether the edge of the window counts as false
         */
        fun room(area: BooleanArray, w: Int, h: Int, edge: Boolean): FloatArray {
            val diagonal = 1.414f
            val beyond = if (edge) 0f else 1e6f
            val d = FloatArray(w * h)
            fun at(x: Int, y: Int) = if (x < 0 || y < 0 || x >= w || y >= h) beyond else d[y * w + x]
            for (y in 0 until h) for (x in 0 until w) if (area[y * w + x])
                d[y * w + x] = min(min(at(x - 1, y), at(x, y - 1)) + 1, min(at(x - 1, y - 1), at(x + 1, y - 1)) + diagonal)
            for (y in h - 1 downTo 0) for (x in w - 1 downTo 0) if (area[y * w + x])
                d[y * w + x] = min(d[y * w + x], min(min(at(x + 1, y), at(x, y + 1)) + 1, min(at(x + 1, y + 1), at(x - 1, y + 1)) + diagonal))
            return d
        }

        private class Hole(val pixels: Ints, val size: Rect)

        /** The holes in the area: groups of pixels that it encloses. */
        private fun holes(area: BooleanArray, w: Int, h: Int): List<Hole> {
            val free = BooleanArray(w * h) { !area[it] }
            val outside = flood(free, w, h, listOf(Rect(0, 0, w, 1), Rect(0, h - 1, w, h), Rect(0, 0, 1, h), Rect(w - 1, 0, w, h)))
            val holes = ArrayList<Hole>()
            val next = Ints()
            for (p in free.indices) {
                if (!free[p] || outside[p]) continue
                val hole = Ints()
                visit(p, free, outside, next)
                spread(free, outside, next, w, h, hole)
                var left = w; var right = 0; var top = h; var bottom = 0
                hole.each { val x = it % w; val y = it / w; if (x < left) left = x; if (x > right) right = x; if (y < top) top = y; if (y > bottom) bottom = y }
                holes.add(Hole(hole, Rect(left, top, right + 1, bottom + 1)))
            }
            return holes
        }

        private fun fillLetters(area: BooleanArray, w: Int, h: Int, lines: List<Rect>, box: Rect, glyph: Float, others: List<Rect>): BooleanArray {
            val letters = BooleanArray(w * h)
            val reach = box.grow((glyph * 0.35f).toInt())
            for (hole in holes(area, w, h)) {
                if (!hole.size.meets(box) || others.any { it.has(hole.size) }) continue
                // A letter can touch a drawing in the bubble. Then only the part in the text box goes.
                val letter = reach.has(hole.size) || hole.size.width < glyph * 1.5f && hole.size.height < glyph * 1.5f
                hole.pixels.each { if (letter || box.has(it % w, it / w)) letters[it] = true }
            }
            // Letters that touch the outline are no holes. They do have background on all four sides, unlike the outline.
            val left = IntArray(h) { w }; val right = IntArray(h) { -1 }; val top = IntArray(w) { h }; val bottom = IntArray(w) { -1 }
            for (y in 0 until h) for (x in 0 until w) if (area[y * w + x]) {
                if (x < left[y]) left[y] = x
                right[y] = x
                if (y < top[x]) top[x] = y
                bottom[x] = y
            }
            for (r in lines) for (y in r.top until r.bottom) for (x in r.left until r.right)
                if (!area[y * w + x] && x > left[y] && x < right[y] && y > top[x] && y < bottom[x]) letters[y * w + x] = true
            return letters
        }

        /**
         * Adds marks close to the text that were not read, such as small kana. Drawings stay.
         * @return false when there is so much more in the area that it is a drawing itself
         */
        private fun addSmall(area: BooleanArray, letters: BooleanArray, w: Int, h: Int, glyph: Float, box: Rect, others: List<Rect>): Boolean {
            val close = box.grow(glyph.toInt())
            val marks = ArrayList<Hole>()
            var more = 0
            for (hole in holes(area, w, h)) {
                if (letters[hole.pixels.items[0]] || others.any { it.meets(hole.size) }) continue
                if (close.has(hole.size) && hole.size.width < glyph * 1.4f && hole.size.height < glyph * 1.4f) marks.add(hole)
                else if (hole.pixels.count > 6) more++
            }
            if (more > 12) return false
            for (hole in marks) hole.pixels.each { letters[it] = true }
            return true
        }

        /** True when the text really is on this area, and not on a drawing with some of the same colour. */
        private fun covers(area: BooleanArray, letters: BooleanArray, w: Int, lines: List<Rect>, least: Double = 0.85): Boolean {
            var all = 0; var plain = 0; var covered = 0
            for (r in lines) for (y in r.top until r.bottom) for (x in r.left until r.right) {
                all++
                if (area[y * w + x]) plain++
                if (area[y * w + x] || letters[y * w + x]) covered++
            }
            return plain > all * 0.2 && covered > all * least
        }

        private fun isClosed(area: BooleanArray, letters: BooleanArray, window: Rect, pixels: Pixels, boxes: List<Box>): Boolean {
            val w = window.width; val h = window.height
            var count = 0; var left = w; var top = h; var right = -1; var bottom = -1
            for (y in 0 until h) for (x in 0 until w) if (area[y * w + x] || letters[y * w + x]) {
                count++
                if (x < left) left = x; if (x > right) right = x
                if (y < top) top = y; if (y > bottom) bottom = y
            }
            if (count == 0) return false
            // Running on past the window means that it is large. At the edge of the image it is only cut off.
            if (left == 0 && window.left > 0 || top == 0 && window.top > 0 || right == w - 1 && window.right < pixels.width || bottom == h - 1 && window.bottom < pixels.height) return false
            val found = Rect(window.left + left, window.top + top, window.left + right + 1, window.top + bottom + 1).box()
            val text = boxes.filter { it.width > 0 && it.centreX in found.left..found.right && it.centreY in found.top..found.bottom }.sumOf { it.area.toDouble() }
            return count > found.area * 0.5f && count < text * 14 && count < pixels.width * pixels.height.toDouble() * 0.6
        }
    }
}
