package app.comictranslator

import android.annotation.SuppressLint
import android.content.Intent
import android.graphics.Bitmap
import android.os.Bundle
import android.text.InputType
import android.util.Base64
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.webkit.RenderProcessGoneDetail
import android.webkit.ServiceWorkerClient
import android.webkit.ServiceWorkerController
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.addCallback
import androidx.core.view.WindowCompat
import androidx.lifecycle.lifecycleScope
import androidx.webkit.JavaScriptReplyProxy
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import core.Address
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException

/** Shows a website, with the comic images on it translated in place. Pages can be shared to it from other browsers. */
class WebActivity : ComponentActivity() {
    private lateinit var address: EditText
    private lateinit var place: FrameLayout
    private lateinit var start: View
    private lateinit var recent: LinearLayout
    private lateinit var loading: ProgressBar
    private lateinit var pill: TextView
    private lateinit var credit: TextView
    private lateinit var goBack: BarButton
    private lateinit var goForward: BarButton
    private lateinit var translate: BarButton
    private var web: WebView? = null
    private val frames = LinkedHashSet<JavaScriptReplyProxy>() // the page and the frames in it
    private val jobs = LinkedHashMap<Job, String>() // with what each is doing
    private var on = true
    private var usedSettings = ""
    private val settingsNow get() = "${Prefs.way}|${Prefs.capitals}"

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        usedSettings = settingsNow
        build()
        onBackPressedDispatcher.addCallback(this) { if (web?.canGoBack() == true) web!!.goBack() else if (web != null) closePage() else leave() }
        val saved = state?.getBundle("web")
        if (saved != null) browser().restoreState(saved) else if (state == null) openShared(intent)
        showPage()
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); setIntent(intent); openShared(intent) }
    override fun onSaveInstanceState(out: Bundle) { super.onSaveInstanceState(out); web?.let { w -> out.putBundle("web", Bundle().also { w.saveState(it) }) } }
    override fun onPause() { super.onPause(); web?.onPause() }
    override fun onResume() {
        super.onResume()
        web?.onResume()
        if (usedSettings != settingsNow) { usedSettings = settingsNow; web?.reload(); showButtons() }
        if (web == null) showPage()
    }
    override fun onDestroy() { dropBrowser(); super.onDestroy() }

    private fun leave() { if (isTaskRoot) startActivity(Intent(this, MainActivity::class.java)); finish() }

    private fun openShared(intent: Intent) {
        if (intent.action != Intent.ACTION_SEND) return
        val url = intent.getStringExtra(Intent.EXTRA_TEXT)?.let(Address::shared)
        if (url != null) open(url) else Toast.makeText(this, "There is no web address in what was shared.", Toast.LENGTH_LONG).show()
    }

    // ---- The screen ----

    private fun build() {
        address = EditText(this).apply {
            hint = "Web address or search"; setHintTextColor(Theme.dim); setTextColor(Theme.text); textSize = 15f; isSingleLine = true; setSelectAllOnFocus(true)
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI; imeOptions = EditorInfo.IME_ACTION_GO or EditorInfo.IME_FLAG_NO_EXTRACT_UI
            background = rounded(Theme.card, dp(20).toFloat()); pad(16, 9)
            setOnEditorActionListener { _, _, _ -> Address.typed(text.toString())?.let(::open); true }
            setOnFocusChangeListener { _, focus -> if (!focus) showAddress() else setText(web?.url ?: text) }
        }
        val top = row(iconButton(R.drawable.ic_back, "Close the website") { if (web != null) closePage() else leave() }, address.size(0, WRAP_CONTENT, 1f),
            iconButton(R.drawable.ic_settings, "Settings") { startActivity(Intent(this, SettingsActivity::class.java)) }).apply { setBackgroundColor(Theme.bar); pad(4, 4); avoidBars(top = true) }
        loading = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply { progressTintList = android.content.res.ColorStateList.valueOf(Theme.accent); visibility = View.INVISIBLE }

        recent = column()
        start = ScrollView(this).apply {
            addView(column(
                label("Open a website with comics", 20f),
                label("Type its address above. The comic images on the page are translated while you read.\n\nFrom Chrome, Edge or another browser: open the page there, tap Share, and choose ${getString(R.string.app_name)}.\n\nHold a finger on an image to translate one that was left out, or to see the original.", 14f, Theme.dim).pad(0, 10),
                recent).apply { pad(20, 20) })
        }
        pill = label("", 14f, android.graphics.Color.WHITE).apply { background = rounded(android.graphics.Color.rgb(20, 90, 130), dp(18).toFloat()); pad(16, 9); show(false); gravity = Gravity.CENTER }
        place = FrameLayout(this).apply {
            addView(start, fill)
            addView(FrameLayout(context).apply { pad(24, 12); addView(pill, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER_HORIZONTAL)) }, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.BOTTOM))
            avoidBars()
        }
        goBack = BarButton(this, R.drawable.ic_back, "Back") { web?.goBack() }
        goForward = BarButton(this, R.drawable.ic_forward, "Forward") { web?.goForward() }
        translate = BarButton(this, R.drawable.ic_text, "Translate") { on = !on; showButtons(); if (!on) stopWork(); tellFrames(true) }
        val bottom = row(goBack, goForward, BarButton(this, R.drawable.ic_reload, "Reload") { web?.reload() }, translate).apply { setBackgroundColor(Theme.bar); pad(4, 0); avoidBars(bottom = true, keyboard = true) }
        credit = credit().apply { setBackgroundColor(Theme.bar) }
        setContentView(column(top, loading.size(MATCH_PARENT, dp(4)), place.size(MATCH_PARENT, 0, 1f), credit.size(MATCH_PARENT, WRAP_CONTENT), bottom).apply { setBackgroundColor(Theme.back); isFocusableInTouchMode = true })
    }

    private fun showPage() {
        start.show(web == null)
        if (web == null) {
            recent.removeAllViews()
            val pages = Recent.all()
            if (pages.isNotEmpty()) recent.addView(label("Go on reading", 13f, Theme.accent).apply { setPadding(0, dp(18), 0, dp(6)) })
            for (p in pages) recent.addView(column(label(p.title.ifEmpty { p.host }, 15f).apply { maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.END }, label(p.host, 13f, Theme.dim))
                .apply { background = pressable(Theme.card); pad(14, 11); isFocusable = true; setOnClickListener { open(p.url) }; setOnLongClickListener { Recent.remove(p); showPage(); true } },
                LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(0, 0, 0, dp(6)) })
        }
        showAddress(); showButtons()
    }

    private fun showAddress() { if (!address.hasFocus()) address.setText(web?.url?.takeIf { it.startsWith("http") }?.let(Address::host) ?: "") }

    private fun showButtons() {
        goBack.alpha = if (web?.canGoBack() == true) 1f else 0.4f
        goForward.alpha = if (web?.canGoForward() == true) 1f else 0.4f
        translate.checked = on
        credit.show(web != null && on && Prefs.service in listOf(Service.DEVICE, Service.GOOGLE))
    }

    private fun showWork(problem: String? = null) {
        pill.removeCallbacks(hide)
        if (problem != null) { pill.text = problem; pill.show(true); pill.postDelayed(hide, 9000); held = true; return }
        if (held) return
        val now = jobs.values.filter { it.isNotEmpty() }
        pill.text = now.firstOrNull { it.startsWith("Downloading") } ?: now.firstOrNull() ?: ""
        pill.show(now.isNotEmpty())
    }
    private var held = false // a problem stays for a while
    private val hide = Runnable { held = false; showWork() }

    // ---- The website ----

    private fun open(url: String) {
        address.clearFocus()
        place.rootView.requestFocus()
        getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(address.windowToken, 0)
        browser().loadUrl(url)
        showPage()
    }

    private fun closePage() { dropBrowser(); showPage() }

    private fun dropBrowser() {
        stopWork(); frames.clear()
        loading.visibility = View.INVISIBLE
        web?.let { place.removeView(it); it.destroy() }
        web = null
    }

    private fun stopWork() { jobs.keys.toList().forEach { it.cancel() }; jobs.clear(); held = false; showWork() }

    @SuppressLint("SetJavaScriptEnabled")
    private fun browser(): WebView {
        web?.let { return it }
        val made = WebView(this)
        made.settings.apply {
            javaScriptEnabled = true; domStorageEnabled = true
            useWideViewPort = true; loadWithOverviewMode = true; builtInZoomControls = true; displayZoomControls = false
            allowFileAccess = false; allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_COMPATIBILITY_MODE
        }
        made.setBackgroundColor(android.graphics.Color.WHITE)
        made.webViewClient = Client(); made.webChromeClient = Chrome()
        // Some sites load their images through a service worker.
        ServiceWorkerController.getInstance().setServiceWorkerClient(object : ServiceWorkerClient() { override fun shouldInterceptRequest(request: WebResourceRequest) = WebPictures.answer(request.url) })
        if (WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER) && WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
            WebViewCompat.addWebMessageListener(made, "comicTranslatorApp", setOf("*")) { _, message, origin, _, reply -> message.data?.let { heard(it, origin.toString(), reply) } }
            WebViewCompat.addDocumentStartJavaScript(made, assets.open("page.js").use { it.readBytes().decodeToString() }, setOf("*"))
        } else showWork("This device's web component is too old to translate pages. Update \"Android System WebView\" and Chrome in Google Play.")
        place.addView(made, 0, fill)
        web = made
        return made
    }

    private inner class Chrome : WebChromeClient() {
        override fun onProgressChanged(view: WebView, part: Int) { loading.progress = part; loading.visibility = if (part in 1..99) View.VISIBLE else View.INVISIBLE }
        override fun onReceivedTitle(view: WebView, title: String?) { view.url?.let { Recent.add(it, title ?: "") } }
    }

    private inner class Client : WebViewClient() {
        /** Links stay in the app. Those that want to start another app, mostly advertisements, do nothing. */
        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest) = request.url.scheme?.lowercase() !in setOf("http", "https", "about", "data", "blob")
        override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest) = WebPictures.answer(request.url)
        override fun onPageStarted(view: WebView, url: String, icon: Bitmap?) { stopWork(); showAddress(); showButtons() }
        override fun doUpdateVisitedHistory(view: WebView, url: String, reload: Boolean) { showAddress(); showButtons(); Recent.add(url, view.title ?: "") }
        override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
            val url = view.url
            if (view === web) { dropBrowser(); showPage(); if (url != null) Toast.makeText(this@WebActivity, "The page used too much memory and was closed. It is listed under \"Go on reading\".", Toast.LENGTH_LONG).show() }
            return true
        }
    }

    // ---- Talking with the page ----

    private fun tellFrames(again: Boolean) = frames.toList().forEach { tell(it, JSONObject().put("on", on).put("again", again)) }
    private fun tell(frame: JavaScriptReplyProxy, message: JSONObject) { try { frame.postMessage(message.toString()) } catch (e: IllegalStateException) { frames.remove(frame) } }

    /** A page, or a frame in it, says hello or asks for an image. Anything in the message may be made up by the page. */
    private fun heard(text: String, origin: String, frame: JavaScriptReplyProxy) {
        val m = try { JSONObject(text) } catch (e: JSONException) { return }
        if (m.has("hello")) { frames.add(frame); if (frames.size > 60) frames.remove(frames.first()) // closed ones take messages without effect
            tell(frame, JSONObject().put("on", on)); return }
        val id = m.optInt("id")
        fun answer(state: String) = JSONObject().put("id", id).put("state", state)
        if (!on || m.has("lost") || jobs.size > 20) { tell(frame, answer("failed")); return }
        val url = m.optString("url"); val data = m.optString("data"); val cors = m.optBoolean("cors"); val chosen = m.optBoolean("chosen")
        val agent = web?.settings?.userAgentString ?: return
        // The address of the page, for its site. A frame of another site only says its origin.
        val page = web?.url?.takeIf { it.startsWith("$origin/") } ?: origin.takeIf { it.startsWith("http") }?.let { "$it/" }
        lateinit var job: Job
        fun status(s: String) { runOnUiThread { if (job in jobs) { jobs[job] = s; showWork() } } }
        job = lifecycleScope.launch(start = kotlinx.coroutines.CoroutineStart.LAZY) {
            try {
                val found = if (data.isNotEmpty()) WebPictures.Fetched(Base64.decode(data, Base64.DEFAULT), emptyMap())
                    else if (page != null && url.startsWith("http")) WebPictures.fetch(url, page, agent, cors) else null
                if (found == null) { tell(frame, answer("need")); return@launch }
                val token = WebPictures.translate(found.bytes, found.headers, chosen, ::status)
                if (token == null) { if (chosen) showWork("No text was found in this image."); tell(frame, answer("none")) }
                else tell(frame, answer("done").apply { if (url.isNotEmpty()) put("token", token) else put("data", Base64.encodeToString(WebPictures.read(token), Base64.NO_WRAP)) })
            } catch (e: CancellationException) { tell(frame, answer("failed")); throw e }
            catch (e: TranslationException) { showWork(e.message + if (e.limit) " Then tap Reload." else ""); tell(frame, answer("failed").put("stop", e.limit)) }
            catch (e: IOException) { tell(frame, answer("failed")) }
            catch (e: IllegalArgumentException) { tell(frame, answer("failed")) }
            finally { jobs.remove(job); showWork() }
        }
        jobs[job] = ""
        job.start()
    }
}

/** The last page of each site that was opened, newest first. */
object Recent {
    class Page(val url: String, val title: String) { val host get() = Address.host(url) }

    fun all(): List<Page> = Prefs.recentPages.lines().mapNotNull { l -> l.split('\t').takeIf { it.size == 2 }?.let { Page(it[0], it[1]) } }
    private fun save(pages: List<Page>) { Prefs.recentPages = pages.joinToString("\n") { it.url + "\t" + it.title } }
    fun remove(p: Page) = save(all().filter { it.host != p.host })
    fun add(url: String, title: String) {
        if (!url.startsWith("http")) return
        val p = Page(url, title.replace(Regex("\\s+"), " ").take(120))
        save((listOf(p) + all().filter { it.host != p.host }).take(12))
    }
}
