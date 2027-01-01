package core

import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** A rectangle with fractions of pixels. */
data class Box(val left: Float, val top: Float, val right: Float, val bottom: Float) {
    val width get() = right - left
    val height get() = bottom - top
    val centreX get() = (left + right) / 2
    val centreY get() = (top + bottom) / 2
    val area get() = max(0f, width) * max(0f, height)

    fun grow(x: Float, y: Float = x) = Box(left - x, top - y, right + x, bottom + y)
    fun move(x: Float, y: Float) = Box(left + x, top + y, right + x, bottom + y)
    fun meets(o: Box) = left < o.right && o.left < right && top < o.bottom && o.top < bottom
    fun within(o: Box) = Box(max(left, o.left), max(top, o.top), max(max(left, o.left), min(right, o.right)), max(max(top, o.top), min(bottom, o.bottom)))
    fun round() = Rect(left.roundToInt(), top.roundToInt(), right.roundToInt(), bottom.roundToInt())
    fun outer() = Rect(floor(left).toInt(), floor(top).toInt(), ceil(right).toInt(), ceil(bottom).toInt())
}

/** A rectangle of whole pixels. */
data class Rect(val left: Int, val top: Int, val right: Int, val bottom: Int) {
    val width get() = right - left
    val height get() = bottom - top

    fun isEmpty() = width <= 0 || height <= 0
    fun move(x: Int, y: Int) = Rect(left + x, top + y, right + x, bottom + y)
    fun grow(n: Int) = Rect(left - n, top - n, right + n, bottom + n)
    fun within(o: Rect): Rect {
        val l = max(left, o.left); val t = max(top, o.top)
        return Rect(l, t, max(l, min(right, o.right)), max(t, min(bottom, o.bottom)))
    }
    fun meets(o: Rect) = left < o.right && o.left < right && top < o.bottom && o.top < bottom
    fun has(x: Int, y: Int) = x in left until right && y in top until bottom
    fun has(o: Rect) = o.left >= left && o.top >= top && o.right <= right && o.bottom <= bottom
    fun box() = Box(left.toFloat(), top.toFloat(), right.toFloat(), bottom.toFloat())
}

/** A picture as plain pixels (0xAARRGGBB, row by row), so that this code needs no Android. */
class Picture(val width: Int, val height: Int, val data: IntArray = IntArray(width * height)) {
    val bounds get() = Rect(0, 0, width, height)

    fun crop(r: Rect): Picture {
        val part = Picture(r.width, r.height)
        for (y in 0 until r.height) System.arraycopy(data, (r.top + y) * width + r.left, part.data, y * r.width, r.width)
        return part
    }

    /**
     * Draws a part of another picture into a box, resized smoothly, and turned a quarter to the right if asked.
     * When turned, the box is where the result goes.
     */
    fun draw(from: Picture, part: Rect, to: Box, turned: Boolean = false) {
        if (part.isEmpty() || to.width <= 0 || to.height <= 0) return
        val area = to.round().within(bounds)
        val sx = (if (turned) part.height else part.width) / to.width
        val sy = (if (turned) part.width else part.height) / to.height
        // When it gets smaller, several points are averaged for each pixel.
        val n = ceil(max(sx, sy)).toInt().coerceIn(1, 4)
        for (y in area.top until area.bottom) for (x in area.left until area.right) {
            var r = 0f; var g = 0f; var b = 0f
            for (j in 0 until n) for (i in 0 until n) {
                val u = (x + (i + 0.5f) / n - to.left) * sx
                val v = (y + (j + 0.5f) / n - to.top) * sy
                val px = part.left - 0.5f + if (turned) v else u
                val py = part.top - 0.5f + if (turned) part.height - u else v
                val x0 = floor(px).toInt(); val y0 = floor(py).toInt()
                val fx = px - x0; val fy = py - y0
                for (k in 0..3) {
                    val weight = (if (k and 1 == 0) 1 - fx else fx) * (if (k and 2 == 0) 1 - fy else fy)
                    val c = from.data[(y0 + (k shr 1)).coerceIn(part.top, part.bottom - 1) * from.width + (x0 + (k and 1)).coerceIn(part.left, part.right - 1)]
                    r += red(c) * weight; g += green(c) * weight; b += blue(c) * weight
                }
            }
            val all = (n * n).toFloat()
            data[y * width + x] = rgb((r / all).roundToInt(), (g / all).roundToInt(), (b / all).roundToInt())
        }
    }
}

const val WHITE = -1
const val BLACK = 0xFF shl 24

fun red(c: Int) = c shr 16 and 255
fun green(c: Int) = c shr 8 and 255
fun blue(c: Int) = c and 255
fun rgb(r: Int, g: Int, b: Int) = (255 shl 24) or (r.coerceIn(0, 255) shl 16) or (g.coerceIn(0, 255) shl 8) or b.coerceIn(0, 255)
fun distance(a: Int, b: Int) = abs(red(a) - red(b)) + abs(green(a) - green(b)) + abs(blue(a) - blue(b))
fun light(c: Int) = 0.299 * red(c) + 0.587 * green(c) + 0.114 * blue(c)

/** A growing list of whole numbers, without an object for each. */
class Ints(size: Int = 64) {
    var items = IntArray(size); private set
    var count = 0; private set
    fun add(v: Int) { if (count == items.size) items = items.copyOf(count * 2); items[count++] = v }
    fun pop() = items[--count]
    fun clear() { count = 0 }
    inline fun each(f: (Int) -> Unit) { for (i in 0 until count) f(items[i]) }
}
