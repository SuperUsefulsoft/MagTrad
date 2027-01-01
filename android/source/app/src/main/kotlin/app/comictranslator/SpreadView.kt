package app.comictranslator

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.DashPathEffect
import android.graphics.Paint
import android.graphics.RectF
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.view.ViewConfiguration
import android.widget.OverScroller
import core.Rect
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/** Shows one image, or two or three next to each other, which move and zoom together. */
@SuppressLint("ViewConstructor")
class SpreadView(context: Context) : View(context) {
    private class Slot { var plain: Bitmap? = null; var translated: Bitmap? = null }
    private var slots = emptyList<Slot>()

    var original = false; set(v) { field = v; invalidate() }
    var fitWidth = false; set(v) { if (field != v) { field = v; reset() } }
    /** While true, dragging draws a rectangle. */
    var choosing = false; set(v) { field = v; chosen = null; invalidate() }

    var onTap: () -> Unit = {}
    /** Called with the number of the image and the part of it that was chosen. */
    var onArea: (Int, Rect) -> Unit = { _, _ -> }

    private val paint = Paint(Paint.FILTER_BITMAP_FLAG or Paint.DITHER_FLAG)
    private val frame = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; color = Theme.accent; strokeWidth = context.dp(2.5).toFloat(); pathEffect = DashPathEffect(floatArrayOf(context.dp(8).toFloat(), context.dp(5).toFloat()), 0f) }
    private val shade = Paint().apply { color = Theme.accent; alpha = 50 }
    private var zoom = 1f
    private var x = 0f; private var y = 0f // the top left corner of the content, on the screen
    private val scroller = OverScroller(context)
    private val slop = ViewConfiguration.get(context).scaledTouchSlop
    private var downX = 0f; private var downY = 0f; private var decided = false
    private var chosen: RectF? = null

    fun start(count: Int) { slots = List(count) { Slot() }; reset() }
    fun clear() { slots = emptyList(); invalidate() }

    fun setPlain(i: Int, b: Bitmap) { slots.getOrNull(i)?.let { it.plain = b; if (zoom == 1f) reset() else keep(); invalidate() } }
    fun setTranslated(i: Int, b: Bitmap?) { slots.getOrNull(i)?.let { it.translated = b; invalidate() } }
    fun plain(i: Int) = slots.getOrNull(i)?.plain

    // ---- Sizes. All images get the same height; the whole row is scaled by "base", and then by the zoom. ----

    private fun ratio(s: Slot) = s.plain?.let { it.width.toFloat() / it.height } ?: 0.7f
    private val across get() = slots.sumOf { ratio(it).toDouble() }.toFloat()
    /** The height of the images on the screen, without zoom. */
    private val base: Float get() {
        if (width == 0 || height == 0 || slots.isEmpty()) return 1f
        val byWidth = width / across
        // Long strips are always as wide as the screen, since they would be too small otherwise.
        return if (fitWidth || slots.size == 1 && byWidth > height * 2.2f) byWidth else min(byWidth, height.toFloat())
    }
    private val contentHeight get() = base * zoom
    private val contentWidth get() = contentHeight * across

    private fun reset() { zoom = 1f; scroller.forceFinished(true); x = 0f; y = 0f; keep(); invalidate() }

    private fun keep() {
        val w = contentWidth; val h = contentHeight
        x = if (w <= width) (width - w) / 2 else x.coerceIn(width - w, 0f)
        y = if (h <= height) (height - h) / 2 else y.coerceIn(height - h, 0f)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) = reset()

    private fun place(i: Int): RectF {
        val h = contentHeight
        val left = x + slots.take(i).sumOf { (ratio(it) * h).toDouble() }.toFloat()
        return RectF(left, y, left + ratio(slots[i]) * h, y + h)
    }

    override fun onDraw(canvas: Canvas) {
        for (i in slots.indices) {
            val b = slots[i].let { if (original) it.plain else it.translated ?: it.plain } ?: continue
            canvas.drawBitmap(b, null, place(i), paint)
        }
        chosen?.let { val r = RectF(it).apply { sort() }; canvas.drawRect(r, shade); canvas.drawRect(r, frame) }
    }

    override fun computeScroll() {
        if (!scroller.computeScrollOffset()) return
        x = scroller.currX.toFloat(); y = scroller.currY.toFloat(); keep()
        postInvalidateOnAnimation()
    }

    // ---- Touch ----

    private fun zoomTo(next: Float, fx: Float, fy: Float) {
        val old = zoom
        zoom = next.coerceIn(1f, 8f)
        x = fx - (fx - x) * zoom / old; y = fy - (fy - y) * zoom / old
        keep(); invalidate()
    }

    private val pinch = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
        override fun onScale(d: ScaleGestureDetector): Boolean { zoomTo(zoom * d.scaleFactor, d.focusX, d.focusY); return true }
    })
    private val gestures = GestureDetector(context, object : GestureDetector.SimpleOnGestureListener() {
        override fun onDown(e: MotionEvent): Boolean { scroller.forceFinished(true); return true }
        override fun onSingleTapConfirmed(e: MotionEvent): Boolean { performClick(); return true }
        override fun onDoubleTap(e: MotionEvent): Boolean { zoomTo(if (zoom > 1.05f) 1f else 2.5f, e.x, e.y); return true }
        override fun onScroll(a: MotionEvent?, b: MotionEvent, dx: Float, dy: Float): Boolean {
            if (pinch.isInProgress) return false
            x -= dx; y -= dy; keep(); invalidate(); return true
        }
        override fun onFling(a: MotionEvent?, b: MotionEvent, vx: Float, vy: Float): Boolean {
            val w = contentWidth; val h = contentHeight
            scroller.fling(x.toInt(), y.toInt(), vx.toInt(), vy.toInt(), min(x, width - w).toInt(), max(x, 0f).toInt(), min(y, height - h).toInt(), max(y, 0f).toInt())
            postInvalidateOnAnimation(); return true
        }
    })

    override fun performClick(): Boolean { super.performClick(); onTap(); return true }

    private fun canMove(dx: Float) = if (dx > 0) x < -1 else x + contentWidth > width + 1

    @SuppressLint("ClickableViewAccessibility") // performClick is called for a tap
    override fun onTouchEvent(e: MotionEvent): Boolean {
        if (choosing) { choose(e); return true }
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> { parent.requestDisallowInterceptTouchEvent(canMove(1f) || canMove(-1f)); downX = e.x; downY = e.y; decided = false }
            MotionEvent.ACTION_POINTER_DOWN -> { parent.requestDisallowInterceptTouchEvent(true); decided = true }
            MotionEvent.ACTION_MOVE -> if (!decided) {
                val dx = e.x - downX; val dy = e.y - downY
                if (max(abs(dx), abs(dy)) > slop / 2) {
                    decided = true
                    // A swipe to the side goes to the next image, unless this one can still move that way.
                    parent.requestDisallowInterceptTouchEvent(abs(dx) <= abs(dy) || canMove(dx))
                }
            }
        }
        pinch.onTouchEvent(e)
        gestures.onTouchEvent(e)
        return true
    }

    private fun choose(e: MotionEvent) {
        parent.requestDisallowInterceptTouchEvent(true)
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> chosen = RectF(e.x, e.y, e.x, e.y)
            MotionEvent.ACTION_MOVE -> chosen?.let { it.right = e.x; it.bottom = e.y }
            MotionEvent.ACTION_CANCEL -> chosen = null
            MotionEvent.ACTION_UP -> {
                val r = chosen?.apply { sort() } ?: return
                if (r.width() < context.dp(12) || r.height() < context.dp(12)) { chosen = null; invalidate(); return }
                // The image that most of it is on.
                val i = slots.indices.maxByOrNull { n -> RectF(place(n)).let { if (it.intersect(r)) it.width() * it.height() else 0f } } ?: return
                val on = place(i); val b = slots[i].plain
                if (b != null && RectF.intersects(on, r)) {
                    val scale = b.width / on.width()
                    onArea(i, Rect(((r.left - on.left) * scale).toInt(), ((r.top - on.top) * scale).toInt(), ((r.right - on.left) * scale).toInt(), ((r.bottom - on.top) * scale).toInt()).within(Rect(0, 0, b.width, b.height)))
                }
            }
        }
        invalidate()
    }
}
