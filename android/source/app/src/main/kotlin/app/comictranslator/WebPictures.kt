package app.comictranslator

import android.graphics.Bitmap
import android.os.Build
import android.webkit.CookieManager
import android.webkit.WebResourceResponse
import core.Address
import core.PageReader
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap

/** Images of web pages: fetches, translates and keeps them in the app's cache, and hands them to the page. */
object WebPictures {
    /** Marks the address of a translated image: the address of the original one with this added. It is answered by the app, never sent to the site. */
    const val MARK = "comic-translator"
    private const val LARGEST = 40 shl 20
    private const val KEPT = 200L shl 20
    private val drawing = Mutex() // one at a time, to spare memory
    private val folder by lazy { File(Library.context.cacheDir, "web").apply { mkdirs() } }
    private val name = Regex("[0-9a-f]{64}")
    /** What a site allows other sites to do with an image also counts for its translation. */
    private val allowed = ConcurrentHashMap<String, Map<String, String>>()

    class Fetched(val bytes: ByteArray, val headers: Map<String, String>)

    private fun file(token: String) = File(folder, token)
    fun size() = folder.listFiles()?.sumOf { it.length() } ?: 0
    fun clear() { folder.listFiles()?.forEach { it.delete() } }
    fun read(token: String): ByteArray = file(token).readBytes()

    /** An image as the page would load it itself. Null if the site refuses. */
    suspend fun fetch(url: String, page: String, agent: String, cors: Boolean): Fetched? = withContext(Dispatchers.IO) {
        fetch(url, page, agent, cors, true) ?: fetch(url, page, agent, cors, false)
    }

    private fun fetch(url: String, page: String, agent: String, cors: Boolean, referer: Boolean): Fetched? {
        var at = URL(url)
        val from = URL(page)
        val origin = "${from.protocol}://${from.authority}"
        try {
            repeat(6) {
                if (at.protocol != "https" && at.protocol != "http") return null
                val c = at.openConnection() as HttpURLConnection
                try {
                    c.instanceFollowRedirects = false; c.connectTimeout = 15000; c.readTimeout = 30000
                    c.setRequestProperty("User-Agent", agent)
                    c.setRequestProperty("Accept", (if (Build.VERSION.SDK_INT >= 31) "image/avif," else "") + "image/webp,image/png,image/jpeg,image/*,*/*;q=0.8")
                    if (referer && !(from.protocol == "https" && at.protocol == "http")) c.setRequestProperty("Referer", if (at.protocol == from.protocol && at.authority == from.authority) page.substringBefore('#') else "$origin/")
                    if (cors) c.setRequestProperty("Origin", origin)
                    if (Address.sameSite(at.host, from.host)) CookieManager.getInstance().getCookie(at.toString())?.let { c.setRequestProperty("Cookie", it) }
                    val code = c.responseCode
                    if (code in 300..399) { at = URL(at, c.getHeaderField("Location") ?: return null); return@repeat }
                    if (code != 200 || c.contentType?.startsWith("text/") == true) return null
                    val headers = listOf("Access-Control-Allow-Origin", "Access-Control-Allow-Credentials", "Cross-Origin-Resource-Policy", "Timing-Allow-Origin").mapNotNull { h -> c.getHeaderField(h)?.let { h to it } }.toMap()
                    return Fetched(c.inputStream.use(::limited), headers)
                } finally { c.disconnect() }
            }
        } catch (e: IOException) { }
        return null
    }

    private fun limited(stream: InputStream): ByteArray {
        val all = ByteArrayOutputStream(); val part = ByteArray(1 shl 16)
        while (true) { val n = stream.read(part); if (n < 0) return all.toByteArray(); all.write(part, 0, n); if (all.size() > LARGEST) throw IOException("too large") }
    }

    /** Translates an image and returns the name of the result, or null when there is no text to translate in it. */
    suspend fun translate(bytes: ByteArray, headers: Map<String, String>, again: Boolean, tell: (String) -> Unit): String? = withContext(Dispatchers.Default) {
        val way = "${Prefs.readWith}|${Prefs.translatedWith}|${Prefs.capitals}|columns"; val capitals = Prefs.capitals
        val token = MessageDigest.getInstance("SHA-256").run { update(bytes); digest(way.toByteArray()) }.joinToString("") { "%02x".format(it) }
        val kept = file(token)
        if (!kept.exists() || (again && kept.length() == 0L)) {
            try {
                // Moving pictures and damaged files are left as they are.
                val image = Pictures.decode(bytes) ?: return@withContext null
                tell("Reading the text...")
                val read = Library.readPicture(image)
                val made = if (read.blocks.isEmpty()) ByteArray(0) else {
                    tell("Translating...")
                    val translated = Library.translator().translate(read.blocks.map { it.text }, read.language, Prefs.target, tell)
                    tell("Drawing the translation...")
                    if (translated == read.blocks.map { it.text }) ByteArray(0) // nothing to replace
                    else drawing.withLock {
                        val result = Pictures.render(image, read.blocks, translated, capitals)
                        ByteArrayOutputStream().also { result.compress(Bitmap.CompressFormat.JPEG, 92, it); result.recycle() }.toByteArray()
                    }
                }
                val part = File.createTempFile("part", null, folder)
                part.writeBytes(made); part.renameTo(kept)
                trim()
            } catch (e: OutOfMemoryError) { throw IOException("This image is too large for the memory of this device.") }
        } else kept.setLastModified(System.currentTimeMillis())
        if (kept.length() == 0L) return@withContext null
        allowed[token] = headers
        token
    }

    private fun trim() {
        val files = folder.listFiles()?.sortedByDescending { it.lastModified() } ?: return
        var sum = 0L
        for (f in files) { sum += f.length(); if (sum > KEPT) f.delete() }
    }

    /** The answer to a request of a page for a translated image, or null for all other requests. */
    fun answer(url: android.net.Uri): WebResourceResponse? {
        if (!url.isHierarchical) return null
        val token = url.getQueryParameter(MARK)?.takeIf(name::matches) ?: return null
        val f = file(token)
        if (!f.exists() || f.length() == 0L) return WebResourceResponse("text/plain", null, 404, "Not Found", emptyMap(), ByteArray(0).inputStream())
        return WebResourceResponse("image/jpeg", null, 200, "OK", (allowed[token] ?: emptyMap()) + ("Cache-Control" to "no-store"), f.inputStream())
    }
}
