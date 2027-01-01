package app.comictranslator

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorSpace
import android.graphics.ImageDecoder
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import core.Lettering
import core.Overlay
import core.Picture
import core.Stand
import core.TextBlock
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/** Opens images and draws translations in them. */
object Pictures {
    private const val MOST = 10_000_000.0
    private lateinit var comic: Typeface
    private val plain = Typeface.create(Typeface.DEFAULT, Typeface.BOLD)

    fun open(context: Context) { comic = context.resources.getFont(R.font.comic_neue_bold) }

    /** An image in the size that it is read in, so that positions in it always mean the same. */
    fun decode(context: Context, image: Entry): Bitmap = decode(context, image) { w, h -> min(1.0, sqrt(MOST / (w.toDouble() * h))) }

    fun thumbnail(context: Context, image: Entry, size: Int): Bitmap = decode(context, image) { w, h -> min(1.0, max(size.toDouble() / w, size.toDouble() / h)) }

    /** An image from a website. Null if it moves or is not an image that this device can open. */
    fun decode(bytes: ByteArray): Bitmap? {
        var moves = false
        val image = try { decode(ImageDecoder.createSource(java.nio.ByteBuffer.wrap(bytes)), { moves = it.isAnimated }) { w, h -> min(1.0, sqrt(MOST / (w.toDouble() * h))) } }
            catch (e: java.io.IOException) { return null }
        return image.takeIf { !moves }
    }

    private fun decode(context: Context, image: Entry, scale: (Int, Int) -> Double) = decode(ImageDecoder.createSource(context.contentResolver, image.uri), {}, scale)

    private fun decode(source: ImageDecoder.Source, look: (ImageDecoder.ImageInfo) -> Unit, scale: (Int, Int) -> Double): Bitmap {
        val bitmap = ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
            look(info)
            val s = scale(info.size.width, info.size.height)
            if (s < 1) decoder.setTargetSize(max(1, (info.size.width * s).toInt()), max(1, (info.size.height * s).toInt()))
            decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
            decoder.setTargetColorSpace(ColorSpace.get(ColorSpace.Named.SRGB))
        }
        if (bitmap.config == Bitmap.Config.ARGB_8888 && !bitmap.hasAlpha()) return bitmap
        // See-through images go on white. Otherwise black text on nothing would be black on black.
        val flat = Bitmap.createBitmap(bitmap.width, bitmap.height, Bitmap.Config.ARGB_8888)
        Canvas(flat).apply { drawColor(Color.WHITE); drawBitmap(bitmap, 0f, 0f, null) }
        flat.setHasAlpha(false)
        return flat
    }

    fun pixels(b: Bitmap) = Picture(b.width, b.height).also { b.getPixels(it.data, 0, b.width, 0, 0, b.width, b.height) }
    fun bitmap(p: Picture): Bitmap = Bitmap.createBitmap(p.data, p.width, p.height, Bitmap.Config.ARGB_8888)

    /** The comic font has the letters of western Europe. Other languages use the normal font, so that one text does not mix two. */
    private const val MISSING = "ĀĊċĒēĔĕĖėĞğĠġĢģĦħĨĩĪīĬĭĮįİĲĳĶķĸĻļĿŀŅņŉŊŋŌōŎŏŖŗŢŦŧŨũŪūŲųŴŵŶŷſ"
    private fun face(text: String) = if (text.any { it.isLetter() && (it > '\u017F' || it in MISSING) }) plain else comic

    fun render(original: Bitmap, blocks: List<TextBlock>, translations: List<String>, capitals: Boolean): Bitmap {
        // The same Chinese character looks different in Japanese, and in the two kinds of Chinese.
        val locale = java.util.Locale.forLanguageTag(Prefs.target.code)
        val plan = Overlay.plan(pixels(original), blocks, translations, if (capitals) locale else null) { text ->
            val paint = Paint().apply { typeface = face(text); textSize = 100f; textLocale = locale };
            { s -> paint.measureText(s) / 100 }
        }
        val result = Bitmap.createBitmap(original.width, original.height, Bitmap.Config.ARGB_8888)
        result.setPixels(plan.pixels, 0, original.width, 0, 0, original.width, original.height)
        result.setHasAlpha(false)
        val canvas = Canvas(result)
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.SUBPIXEL_TEXT_FLAG)
        for (p in plan.patches) {
            paint.color = p.color
            canvas.drawRoundRect(RectF(p.box.left, p.box.top, p.box.right, p.box.bottom), p.round, p.round, paint)
        }
        paint.textAlign = Paint.Align.CENTER; paint.textLocale = locale
        for (w in plan.words) {
            paint.color = w.color
            paint.textSize = w.lettering.size
            paint.typeface = face(w.lettering.lines.joinToString("") { it.text })
            val metrics = paint.fontMetrics
            val down = (metrics.ascent + metrics.descent) / 2
            fun draw(text: String, x: Float, y: Float, turned: Boolean) {
                if (!turned) return canvas.drawText(text, x, y - down, paint)
                canvas.save(); canvas.rotate(90f, x, y); canvas.drawText(text, x, y - down, paint); canvas.restore()
            }
            for (line in w.lettering.lines) when (w.lettering.stand) {
                Stand.LEVEL -> draw(line.text, line.x, line.y, false)
                Stand.TURNED -> draw(line.text, line.x, line.y, true)
                Stand.STACKED -> {
                    val cells = Lettering.cells(line.text).map { it to Lettering.length(it) { s -> paint.measureText(s) / paint.textSize } * paint.textSize }
                    var y = line.y - cells.map { it.second }.sum() / 2
                    for ((cell, length) in cells) {
                        // A comma is at the bottom left of its place, except in Traditional Chinese, where it is in the middle.
                        val bounds = android.graphics.Rect().also { paint.getTextBounds(cell, 0, cell.length, it) }
                        val move = if (Lettering.stops(cell) && bounds.exactCenterX() < paint.textSize * 0.4f) paint.textSize * 0.55f else 0f
                        draw(cell, line.x + move, y + length / 2 - move, Lettering.turns(cell)); y += length
                    }
                }
            }
        }
        return result
    }
}
