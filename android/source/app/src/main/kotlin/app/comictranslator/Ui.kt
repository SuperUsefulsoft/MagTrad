package app.comictranslator

import android.app.AlertDialog
import android.content.Context
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.content.res.ColorStateList
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat

/** The colours of the Windows app. */
object Theme {
    val back = Color.rgb(17, 22, 34); val bar = Color.rgb(26, 33, 50); val card = Color.rgb(36, 45, 66); val line = Color.rgb(66, 78, 106)
    val text = Color.rgb(235, 236, 240); val dim = Color.rgb(158, 168, 190); val accent = Color.rgb(41, 163, 220); val good = Color.rgb(63, 185, 112); val warn = Color.rgb(92, 72, 24)
}

fun Context.dp(v: Number) = (v.toFloat() * resources.displayMetrics.density + 0.5f).toInt()

fun rounded(color: Int, radius: Float, stroke: Int = 0, width: Int = 0) = GradientDrawable().apply { setColor(color); cornerRadius = radius; if (width > 0) setStroke(width, stroke) }
fun Context.pressable(color: Int, radius: Number = 10) =
    RippleDrawable(ColorStateList.valueOf(Theme.line), rounded(color, dp(radius).toFloat()), rounded(Color.WHITE, dp(radius).toFloat()))

fun Context.label(text: String = "", size: Float = 14f, color: Int = Theme.text) = TextView(this).apply { this.text = text; setTextSize(TypedValue.COMPLEX_UNIT_SP, size); setTextColor(color) }
fun Context.icon(id: Int, color: Int = Theme.text) = ImageView(this).apply { setImageResource(id); setColorFilter(color); scaleType = ImageView.ScaleType.CENTER_INSIDE }

fun Context.row(vararg children: View) = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL; children.forEach(::addView) }
fun Context.column(vararg children: View) = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; children.forEach(::addView) }
fun <T : View> T.size(w: Int, h: Int, weight: Float = 0f) = apply { layoutParams = LinearLayout.LayoutParams(w, h, weight) }
fun <T : View> T.pad(h: Number, v: Number = h) = apply { setPadding(context.dp(h), context.dp(v), context.dp(h), context.dp(v)) }

/** A button with only an icon. */
fun Context.iconButton(id: Int, name: String, click: () -> Unit) = icon(id).apply {
    contentDescription = name; tooltipText = name
    background = pressable(Color.TRANSPARENT, 24); pad(12)
    setOnClickListener { click() }
    size(dp(48), dp(48))
}

/** A button with an icon and its name below it. */
class BarButton(context: Context, id: Int, name: String, click: () -> Unit) : LinearLayout(context) {
    private val image = context.icon(id); private val name = context.label(name, 11f)
    init {
        orientation = VERTICAL; gravity = Gravity.CENTER; background = context.pressable(Color.TRANSPARENT); pad(2, 7)
        addView(image, context.dp(22), context.dp(22))
        addView(this.name.apply { gravity = Gravity.CENTER; maxLines = 1; setPadding(0, context.dp(3), 0, 0) }, MATCH_PARENT, WRAP_CONTENT)
        contentDescription = name; isFocusable = true
        setOnClickListener { click() }
        size(0, WRAP_CONTENT, 1f)
    }
    var checked = false
        set(v) { field = v; isSelected = v; val c = if (v) Theme.accent else Theme.text; image.setColorFilter(c); name.setTextColor(c) }
}

fun Context.button(text: String, primary: Boolean = false, click: () -> Unit) = label(text, 15f, if (primary) Color.WHITE else Theme.accent).apply {
    gravity = Gravity.CENTER; pad(20, 12); minHeight = dp(48); background = pressable(if (primary) Color.rgb(20, 118, 168) else Theme.card); isFocusable = true
    setOnClickListener { click() }
}

/** Google asks for this wherever its translations are shown. */
fun Context.credit() = label("Powered by Google Translate", 11f, Theme.dim).apply { gravity = Gravity.CENTER; setPadding(0, dp(4), 0, 0) }

fun Context.dialog() = AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)

fun View.show(visible: Boolean) { visibility = if (visible) View.VISIBLE else View.GONE }

/** Keeps a view clear of the system bars and the camera cut-out. */
fun View.avoidBars(top: Boolean = false, bottom: Boolean = false, keyboard: Boolean = false) {
    val l = paddingLeft; val t = paddingTop; val r = paddingRight; val b = paddingBottom
    ViewCompat.setOnApplyWindowInsetsListener(this) { v, all ->
        val i = all.getInsetsIgnoringVisibility(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
        val ime = if (keyboard) all.getInsets(WindowInsetsCompat.Type.ime()).bottom else 0
        v.setPadding(l + i.left, t + if (top) i.top else 0, r + i.right, b + maxOf(if (bottom) i.bottom else 0, ime))
        all
    }
}

val fill = ViewGroup.LayoutParams(MATCH_PARENT, MATCH_PARENT)
