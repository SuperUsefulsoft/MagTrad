package core

import kotlin.math.max
import kotlin.math.sqrt

/** The pixels before anything is painted, and a second copy to paint on. */
class Pixels(private val source: Picture) {
    val width = source.width
    val height = source.height
    val painted = source.data.copyOf()

    fun isNear(x: Int, y: Int, c: Int) = distance(source.data[y * width + x], c) <= NEAR

    private fun at(x: Int, y: Int) = source.data[y.coerceIn(0, height - 1) * width + x.coerceIn(0, width - 1)]

    /** The usual colour along the edge of the box, where there is background and no text. */
    fun around(box: Box): Int {
        val r = box.round()
        val edge = Ints(400)
        for (n in 0 until 100) {
            val x = r.left + r.width * n / 100; val y = r.top + r.height * n / 100
            edge.add(at(x, r.top)); edge.add(at(x, r.bottom - 1)); edge.add(at(r.left, y)); edge.add(at(r.right - 1, y))
        }
        return median(edge.items.copyOf(edge.count))
    }

    /** The colour that covers most of the box. */
    fun main(box: Box): Int {
        fun bin(c: Int) = red(c) shr 5 shl 6 or (green(c) shr 5 shl 3) or (blue(c) shr 5)
        val inside = inside(box)
        val counts = IntArray(512)
        for (c in inside) counts[bin(c)]++
        val most = counts.indices.maxByOrNull { counts[it] }!!
        return median(inside.filter { bin(it) == most }.toIntArray())
    }

    /** True when the edge of the box is all background. */
    fun isPlain(box: Box, back: Int): Boolean {
        val r = box.round()
        for (x in r.left until r.right) if (distance(at(x, r.top), back) > NEAR || distance(at(x, r.bottom - 1), back) > NEAR) return false
        for (y in r.top until r.bottom) if (distance(at(r.left, y), back) > NEAR || distance(at(r.right - 1, y), back) > NEAR) return false
        return true
    }

    /** The colour of the original letters: the pixels that differ most from the background. */
    fun ink(box: Box, back: Int): Int {
        val inside = inside(box).sortedByDescending { distance(it, back) }
        val ink = median(inside.take(max(1, inside.size / 20)).toIntArray())
        if (kotlin.math.abs(light(ink) - light(back)) > 70) return ink
        return if (light(back) > 128) BLACK else WHITE
    }

    /** At most about 10,000 pixels, spread over the box. */
    private fun inside(box: Box): IntArray {
        val r = box.round()
        val step = max(1, sqrt(r.width.toDouble() * r.height / 10000).toInt())
        val inside = Ints(10000)
        inside.add(at(r.left, r.top))
        for (y in r.top until r.bottom step step) for (x in r.left until r.right step step) inside.add(at(x, y))
        return inside.items.copyOf(inside.count)
    }

    private fun median(colors: IntArray): Int {
        fun middle(part: (Int) -> Int) = IntArray(colors.size) { part(colors[it]) }.also { it.sort() }[colors.size / 2]
        return rgb(middle(::red), middle(::green), middle(::blue))
    }

    private companion object { const val NEAR = 60 }
}
