package app.comictranslator

import android.graphics.Bitmap
import android.os.Bundle
import android.text.InputType
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.addCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.core.view.children
import androidx.lifecycle.lifecycleScope
import androidx.recyclerview.widget.RecyclerView
import androidx.viewpager2.widget.ViewPager2
import core.Rect
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.IOException

/** Shows the images one after the other. A swipe goes to the next. */
class ViewerActivity : ComponentActivity() {
    private lateinit var pager: ViewPager2
    private lateinit var title: TextView
    private lateinit var hint: TextView
    private lateinit var topBar: View
    private lateinit var bottomBar: View
    private lateinit var showOriginal: BarButton
    private lateinit var fitWidth: BarButton
    private lateinit var area: BarButton
    private val images by lazy { Library.folder.value?.images ?: emptyList() }
    private val side by lazy { Prefs.side }
    private var original = false
    private var choosing = false
    private var bars = true
    private var hiding: Job? = null
    private var toSave: Entry? = null
    private val leaveChoosing by lazy { onBackPressedDispatcher.addCallback(this, false) { choose(false) } }

    private val saveTo = registerForActivityResult(ActivityResultContracts.CreateDocument("image/jpeg")) { uri ->
        val image = toSave ?: return@registerForActivityResult
        if (uri != null) lifecycleScope.launch {
            try {
                val result = Library.work(image).result.await()
                withContext(Dispatchers.Default) {
                    val picture = Pictures.render(Pictures.decode(applicationContext, image), result.reading.blocks, result.translated, Prefs.capitals)
                    withContext(Dispatchers.IO) { (contentResolver.openOutputStream(uri) ?: throw IOException()).use { if (!picture.compress(Bitmap.CompressFormat.JPEG, 93, it)) throw IOException() } }
                }
                say("Saved")
            } catch (e: CancellationException) { throw e } catch (e: Exception) { say("The image could not be saved.") }
        }
    }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        if (images.isEmpty()) { finish(); return }
        WindowCompat.setDecorFitsSystemWindows(window, false)
        window.attributes = window.attributes.apply { layoutInDisplayCutoutMode = android.view.WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES }
        build()
        Library.imageOpened()
        lifecycleScope.launch { Library.changed.collect { id -> holders().forEach { h -> if (h.entries.any { it.id == id }) h.load(0) } } }
    }

    private fun build() {
        pager = ViewPager2(this).apply {
            adapter = Pages(); offscreenPageLimit = 1
            setCurrentItem(Library.index / side, false)
            registerOnPageChangeCallback(object : ViewPager2.OnPageChangeCallback() {
                override fun onPageSelected(position: Int) { Library.index = position * side; showTitle() }
            })
        }
        title = label("", 15f).apply { maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.MIDDLE; pad(8, 0) }
        topBar = row(iconButton(R.drawable.ic_back, "Back to the folder") { finish() }, title.size(0, WRAP_CONTENT, 1f)).apply { setBackgroundColor(Theme.bar and 0xF0FFFFFF.toInt()); pad(8, 4); avoidBars(top = true) }
        showOriginal = BarButton(this, R.drawable.ic_image, "Original") { original = !original; showOriginal.checked = original; holders().forEach { it.view.original = original } }
        fitWidth = BarButton(this, R.drawable.ic_width, "Fit width") { Prefs.fitWidth = !Prefs.fitWidth; fitWidth.checked = Prefs.fitWidth; holders().forEach { it.view.fitWidth = Prefs.fitWidth } }.apply { checked = Prefs.fitWidth }
        area = BarButton(this, R.drawable.ic_area, "Retry area") { choose(!choosing) }
        bottomBar = LinearLayout(this).apply {
            addView(showOriginal); addView(BarButton(context, R.drawable.ic_text, "Text") { one("Text of which image?", ::showText) }); addView(area); addView(fitWidth)
            addView(BarButton(context, R.drawable.ic_save, "Save") { one("Save which image?", ::save) })
            pad(6, 0)
        }.let { buttons -> column(credit().apply { show(Prefs.service in listOf(Service.DEVICE, Service.GOOGLE)) }, buttons).apply { setBackgroundColor(Theme.bar and 0xF0FFFFFF.toInt()); avoidBars(bottom = true) } }
        hint = label("", 14f).apply { background = rounded(Theme.accent, dp(18).toFloat()); pad(16, 9); show(false); gravity = Gravity.CENTER }
        setContentView(FrameLayout(this).apply {
            setBackgroundColor(Theme.back)
            addView(pager, fill)
            addView(topBar, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.TOP))
            addView(bottomBar, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.BOTTOM))
            addView(FrameLayout(context).apply { pad(24, 64); avoidBars(top = true); addView(hint, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER_HORIZONTAL)) }, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.TOP))
        })
        showTitle()
        hideSoon()
    }

    private fun entries(position: Int) = images.subList(position * side, minOf(images.size, position * side + side))
    private val current get() = entries(pager.currentItem)
    private fun holders() = (pager.getChildAt(0) as RecyclerView).let { r -> r.children.map { r.getChildViewHolder(it) as Holder }.toList() }

    private fun showTitle() {
        val first = pager.currentItem * side + 1; val last = first + current.size - 1
        title.text = "${current[0].name}   ${if (last > first) "$first-$last" else "$first"} of ${images.size}"
    }

    private fun say(text: String) = Toast.makeText(this, text, if (text.length > 60) Toast.LENGTH_LONG else Toast.LENGTH_SHORT).show()

    // ---- Bars ----

    private fun hideSoon() { hiding?.cancel(); hiding = lifecycleScope.launch { delay(3500); if (!choosing) setBars(false) } }

    private fun setBars(shown: Boolean) {
        hiding?.cancel()
        bars = shown
        for (b in listOf(topBar, bottomBar)) {
            if (shown) b.show(true)
            b.animate().alpha(if (shown) 1f else 0f).setDuration(150).withEndAction { b.show(bars) }
        }
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            if (shown) show(WindowInsetsCompat.Type.systemBars()) else hide(WindowInsetsCompat.Type.systemBars())
        }
    }

    private fun choose(on: Boolean) {
        choosing = on; area.checked = on; leaveChoosing.isEnabled = on
        hint.text = "Draw a rectangle closely around the text that was missed"
        hint.show(on)
        pager.isUserInputEnabled = !on
        holders().forEach { it.view.choosing = on }
        if (on) { setBars(true); if (original) showOriginal.performClick() }
    }

    // ---- Keys and mouse, on devices that have them ----

    override fun dispatchKeyEvent(e: KeyEvent): Boolean {
        val step = when (e.keyCode) { KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent.KEYCODE_PAGE_DOWN, KeyEvent.KEYCODE_SPACE -> 1; KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_PAGE_UP -> -1; else -> 0 }
        if (step == 0 || currentFocus is EditText) return super.dispatchKeyEvent(e)
        if (e.action == KeyEvent.ACTION_DOWN) pager.currentItem += step
        return true
    }

    override fun onGenericMotionEvent(e: MotionEvent): Boolean {
        val turn = if (e.action == MotionEvent.ACTION_SCROLL) e.getAxisValue(MotionEvent.AXIS_VSCROLL) else 0f
        if (turn == 0f) return super.onGenericMotionEvent(e)
        pager.currentItem += if (turn < 0) 1 else -1
        return true
    }

    // ---- Text and saving ----

    private fun one(question: String, then: (Entry) -> Unit) {
        val all = current
        if (all.size == 1) then(all[0]) else dialog().setTitle(question).setItems(all.map { it.name }.toTypedArray()) { _, i -> then(all[i]) }.show()
    }

    private fun finished(image: Entry): Result? {
        val work = Library.work(image).result
        if (!work.isCompleted) { say("This image is still being translated. Try again in a moment."); return null }
        work.getCompletionExceptionOrNull()?.let { say(Library.message(it)); return null }
        @OptIn(kotlinx.coroutines.ExperimentalCoroutinesApi::class) return work.getCompleted()
    }

    private fun save(image: Entry) {
        finished(image) ?: return
        toSave = image
        try { saveTo.launch(image.name.substringBeforeLast('.') + " (${Prefs.target.name}).jpg") } catch (e: android.content.ActivityNotFoundException) { say("This device has no app to choose a place with.") }
    }

    private fun showText(image: Entry) {
        val result = finished(image) ?: return
        val edits = result.reading.blocks.map { b ->
            EditText(this).apply {
                setText(b.text); textSize = 15f; setTextColor(Theme.dim); setHorizontallyScrolling(false); maxLines = 8; contentDescription = "Original text"
                inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            }
        }
        val list = column().apply { pad(20, 8) }
        if (edits.isEmpty()) list.addView(label("No text was found in this image.", 15f, Theme.dim))
        else list.addView(label("If a word was misread, correct it and tap Translate.", 13f, Theme.dim))
        edits.forEachIndexed { i, e ->
            list.addView(label(result.translated[i], 16f).apply { setTextIsSelectable(true); setPadding(0, dp(14), 0, 0) })
            list.addView(e, MATCH_PARENT, WRAP_CONTENT)
        }
        val d = dialog().setTitle(image.name).setView(ScrollView(this).apply { addView(list) }).setNegativeButton("Close", null)
            .setNeutralButton("Read again") { _, _ -> Library.again(image) }
        if (edits.isNotEmpty()) d.setPositiveButton("Translate") { _, _ ->
            val texts = edits.map { it.text.toString().trim().replace('\n', ' ') }
            if (texts == result.reading.blocks.map { it.text }) say("Nothing was changed.") else Library.correct(image, result, texts, ::tell)
        }
        d.show()
    }

    /** Shows what is going on for as long as it takes, and a result for a moment. */
    private fun tell(text: String) {
        if (isDestroyed) return
        val busy = text.endsWith("...")
        if (!choosing) { hint.text = text; hint.show(busy) }
        if (!busy) say(text)
    }

    // ---- The pages ----

    private inner class Holder(all: FrameLayout, val view: SpreadView, val status: TextView) : RecyclerView.ViewHolder(all) {
        var entries = emptyList<Entry>()
        private var job: Job? = null

        fun bind(position: Int) {
            entries = entries(position)
            view.start(entries.size)
            view.original = original; view.fitWidth = Prefs.fitWidth; view.choosing = choosing
            load(400)
        }

        /** @param pause time to wait before work starts, so that images only passed by are not sent anywhere */
        fun load(pause: Long) {
            job?.cancel()
            val said = arrayOfNulls<String>(entries.size)
            fun tell(i: Int, text: String?) {
                said[i] = text
                val shown = said.filterNotNull().distinct().joinToString("\n")
                status.text = shown; status.show(shown.isNotEmpty())
            }
            entries.indices.forEach { tell(it, null) }
            job = lifecycleScope.launch {
                entries.forEachIndexed { i, image ->
                    launch {
                        try {
                            val plain = view.plain(i) ?: withContext(Dispatchers.IO) { Pictures.decode(applicationContext, image) }.also { view.setPlain(i, it) }
                            delay(pause)
                            val work = Library.work(image)
                            val watch = launch { work.status.collect { tell(i, it) } }
                            val result = try { work.result.await() } finally { watch.cancel() }
                            Library.shown(image)
                            tell(i, "Drawing the translation...")
                            val drawn = if (result.reading.blocks.isEmpty()) null else withContext(Dispatchers.Default) { Pictures.render(plain, result.reading.blocks, result.translated, Prefs.capitals) }
                            view.setTranslated(i, drawn)
                            tell(i, null)
                        } catch (e: CancellationException) { throw e }
                        catch (e: OutOfMemoryError) { tell(i, "This image is too large for the memory of this device.") }
                        catch (e: Exception) { tell(i, Library.message(e) + " Tap here to try again.") }
                    }
                }
            }
        }

        fun stop() { job?.cancel(); view.clear() }
    }

    private inner class Pages : RecyclerView.Adapter<Holder>() {
        override fun getItemCount() = (images.size + side - 1) / side

        override fun onCreateViewHolder(parent: ViewGroup, type: Int): Holder {
            val view = SpreadView(this@ViewerActivity)
            val status = label("", 13f).apply { background = rounded(0xE0242D42.toInt(), dp(16).toFloat()); pad(14, 8); gravity = Gravity.CENTER }
            val all = FrameLayout(this@ViewerActivity).apply {
                layoutParams = RecyclerView.LayoutParams(MATCH_PARENT, MATCH_PARENT)
                addView(view, fill)
                addView(FrameLayout(context).apply { pad(24, 80); avoidBars(bottom = true); addView(status, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER)) }, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.BOTTOM))
            }
            val holder = Holder(all, view, status)
            status.setOnClickListener { if (status.text.endsWith("try again.")) holder.load(0) }
            view.onTap = { setBars(!bars) }
            view.onArea = { i, r: Rect -> choose(false); holder.entries.getOrNull(i)?.let { Library.retry(it, r, ::tell) } }
            return holder
        }

        override fun onBindViewHolder(holder: Holder, position: Int) = holder.bind(position)
        override fun onViewRecycled(holder: Holder) = holder.stop()
    }
}
