package app.comictranslator

import android.content.Intent
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.util.LruCache
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.addCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.view.WindowCompat
import androidx.lifecycle.lifecycleScope
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.RecyclerView
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** The browser: the subfolders and images of the open folder. */
class MainActivity : ComponentActivity() {
    private lateinit var title: TextView
    private lateinit var up: View
    private lateinit var grid: RecyclerView
    private lateinit var welcome: View
    private lateinit var empty: TextView
    private lateinit var status: TextView
    private lateinit var bar: ProgressBar
    private lateinit var problem: TextView
    private lateinit var bottom: View
    private val files = Files()
    private val back by lazy { onBackPressedDispatcher.addCallback(this, false) { goUp() } }

    private val pick = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { tree ->
        if (tree != null) {
            val read = Intent.FLAG_GRANT_READ_URI_PERMISSION; val write = Intent.FLAG_GRANT_WRITE_URI_PERMISSION
            try { contentResolver.takePersistableUriPermission(tree, read or write) }
            catch (e: SecurityException) { try { contentResolver.takePersistableUriPermission(tree, read) } catch (e: SecurityException) { } }
            Library.openTree(tree) { Toast.makeText(this, "This folder could not be opened.", Toast.LENGTH_LONG).show() }
        }
    }

    private fun choose() {
        try { pick.launch(Library.folder.value?.tree) }
        catch (e: android.content.ActivityNotFoundException) { Toast.makeText(this, "This device has no app to choose a folder with.", Toast.LENGTH_LONG).show() }
    }

    private fun goUp() { Library.folder.value?.parent?.let { Library.open(it, false) } }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        build()
        lifecycleScope.launch { Library.folder.collect(::showFolder) }
        lifecycleScope.launch { Library.done.collect { files.done = it; files.notifyItemRangeChanged(0, files.itemCount, "done") } }
        lifecycleScope.launch {
            Library.progress.collect {
                status.text = it.text
                bar.progress = (it.part * 1000).toInt()
                bar.show(it.text.isNotEmpty() && it.part < 1)
                problem.text = it.problem?.let { p -> "$p What is done is saved. Tap here for Settings." }
                problem.show(it.problem != null)
            }
        }
        if (Library.folder.value == null && Prefs.lastFolder.isNotEmpty()) Library.openTree(Uri.parse(Prefs.lastFolder))
    }

    private fun website() = startActivity(Intent(this, WebActivity::class.java))
    private fun settings() = startActivity(Intent(this, SettingsActivity::class.java))

    private fun build() {
        title = label(getString(R.string.app_name), 18f).apply { maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.MIDDLE; pad(8, 0) }
        up = iconButton(R.drawable.ic_back, "Folder above") { goUp() }
        val top = row(up, title.size(0, WRAP_CONTENT, 1f), iconButton(R.drawable.ic_web, "Open a website") { website() }, iconButton(R.drawable.ic_folder, "Open folder") { choose() }, iconButton(R.drawable.ic_settings, "Settings") { settings() })
            .apply { setBackgroundColor(Theme.bar); pad(8, 4); avoidBars(top = true) }

        grid = RecyclerView(this).apply { adapter = files; layoutManager = GridLayoutManager(context, 3); clipToPadding = false; pad(6) }
        grid.addOnLayoutChangeListener { _, l, _, r, _, ol, _, or, _ ->
            val count = maxOf(2, (r - l) / dp(125))
            val manager = grid.layoutManager as GridLayoutManager
            if (r - l != or - ol && manager.spanCount != count) grid.post { manager.spanCount = count }
        }
        empty = label("There are no images in this folder.", 15f, Theme.dim).apply { gravity = Gravity.CENTER; pad(32) }
        welcome = column(
            ImageView(this).apply { setImageResource(R.drawable.logo); adjustViewBounds = true; clipToOutline = true; background = rounded(Color.WHITE, dp(22).toFloat()); contentDescription = getString(R.string.app_name); size(dp(250), WRAP_CONTENT) },
            View(this).size(1, dp(24)),
            button("Open a folder of images", true) { choose() }.size(dp(250), WRAP_CONTENT),
            View(this).size(1, dp(10)),
            button("Open a website") { website() }.size(dp(250), WRAP_CONTENT),
            label("Comics in Japanese, Chinese, Korean, French, Spanish and more, with the translation in place of the original text. Your images are never changed.", 13f, Theme.dim).apply { gravity = Gravity.CENTER; pad(32, 16) }
        ).apply { gravity = Gravity.CENTER }
        val middle = FrameLayout(this).apply { addView(grid, fill); addView(empty, fill); addView(welcome, fill); avoidBars() }

        status = label("", 12f, Theme.dim)
        bar = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply { max = 1000; progressTintList = android.content.res.ColorStateList.valueOf(Theme.accent) }
        problem = label("", 13f).apply { background = pressable(Theme.warn); pad(12, 10); setOnClickListener { settings() } }
        bottom = column(problem.size(MATCH_PARENT, WRAP_CONTENT), status.pad(0, 4), bar.size(MATCH_PARENT, dp(6))).apply { setBackgroundColor(Theme.bar); pad(12, 6); avoidBars(bottom = true) }
        setContentView(column(top, middle.size(MATCH_PARENT, 0, 1f), bottom).apply { setBackgroundColor(Theme.back) })
    }

    private fun showFolder(folder: Folder?) {
        welcome.show(folder == null)
        bottom.show(folder != null)
        grid.show(folder != null)
        empty.show(folder != null && folder.images.isEmpty() && folder.folders.isEmpty())
        up.show(folder?.parent != null)
        back.isEnabled = folder?.parent != null
        title.text = folder?.name ?: getString(R.string.app_name)
        files.folder = folder
        files.notifyDataSetChanged()
        grid.scrollToPosition(0)
    }

    override fun onResume() {
        super.onResume()
        Library.resume()
        if (Library.folder.value != null && Library.index > 0) grid.scrollToPosition(files.folders + Library.index)
    }

    override fun onConfigurationChanged(c: Configuration) { super.onConfigurationChanged(c); grid.requestLayout() }

    // ---- The grid ----

    private inner class Cell(view: FrameLayout, val picture: ImageView, val name: TextView, val check: View) : RecyclerView.ViewHolder(view) { var load: Job? = null }

    private inner class Files : RecyclerView.Adapter<Cell>() {
        var folder: Folder? = null
        var done = emptySet<String>()
        val folders get() = folder?.folders?.size ?: 0
        override fun getItemCount() = folders + (folder?.images?.size ?: 0)

        override fun onCreateViewHolder(parent: ViewGroup, type: Int): Cell {
            val picture = ImageView(this@MainActivity).apply { clipToOutline = true; background = rounded(Theme.bar, dp(6).toFloat()) }
            val name = label("", 12f).apply { gravity = Gravity.CENTER; maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.MIDDLE; pad(2, 5) }
            val check = icon(R.drawable.ic_check, Color.WHITE).apply { background = rounded(Theme.good, dp(12).toFloat()); pad(4); contentDescription = "Translated" }
            val card = column(picture.size(MATCH_PARENT, dp(150)), name.size(MATCH_PARENT, WRAP_CONTENT)).apply { background = pressable(Theme.card); pad(6, 6); isFocusable = true }
            val all = FrameLayout(this@MainActivity).apply {
                pad(4)
                addView(card, MATCH_PARENT, WRAP_CONTENT)
                addView(check, FrameLayout.LayoutParams(dp(24), dp(24), Gravity.TOP or Gravity.END).apply { setMargins(0, dp(2), dp(2), 0) })
                layoutParams = RecyclerView.LayoutParams(MATCH_PARENT, WRAP_CONTENT)
            }
            val cell = Cell(all, picture, name, check)
            card.setOnClickListener { open(cell.bindingAdapterPosition) }
            return cell
        }

        override fun onBindViewHolder(cell: Cell, position: Int, payloads: MutableList<Any>) { if (payloads.isEmpty()) onBindViewHolder(cell, position) else showCheck(cell, position) }

        private fun showCheck(cell: Cell, position: Int) { cell.check.show(position >= folders && folder!!.images[position - folders].id in done) }

        override fun onBindViewHolder(cell: Cell, position: Int) {
            cell.load?.cancel()
            showCheck(cell, position)
            if (position < folders) {
                cell.name.text = folder!!.folders[position].name
                cell.picture.scaleType = ImageView.ScaleType.CENTER
                cell.picture.setImageResource(R.drawable.ic_folder_big); cell.picture.setColorFilter(Theme.accent)
                return
            }
            val image = folder!!.images[position - folders]
            cell.name.text = image.name
            cell.picture.clearColorFilter()
            cell.picture.scaleType = ImageView.ScaleType.CENTER_CROP
            val known = thumbnails[image.key]
            cell.picture.setImageBitmap(known)
            if (known == null) cell.load = lifecycleScope.launch {
                try {
                    val made = withContext(few) { Pictures.thumbnail(applicationContext, image, dp(150)) }
                    thumbnails.put(image.key, made)
                    cell.picture.setImageBitmap(made)
                } catch (e: CancellationException) { throw e }
                catch (e: Exception) { cell.picture.scaleType = ImageView.ScaleType.CENTER; cell.picture.setImageResource(R.drawable.ic_broken); cell.picture.setColorFilter(Theme.dim) }
            }
        }

        override fun onViewRecycled(cell: Cell) { cell.load?.cancel() }

        private fun open(position: Int) {
            val f = folder ?: return
            if (position < 0) return
            if (position < folders) { val s = f.folders[position]; Library.open(Folder(applicationContext, f.tree, s.id, s.name, f), false); return }
            Library.index = position - folders
            startActivity(Intent(this@MainActivity, ViewerActivity::class.java))
        }
    }

    private companion object {
        val few = Dispatchers.IO.limitedParallelism(3)
        val thumbnails = object : LruCache<String, Bitmap>(40 shl 20) { override fun sizeOf(key: String, b: Bitmap) = b.byteCount }
    }
}
