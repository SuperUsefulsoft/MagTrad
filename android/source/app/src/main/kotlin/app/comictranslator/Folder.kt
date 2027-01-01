package app.comictranslator

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import core.Box
import core.Reading
import core.TextBlock
import core.TextLine
import core.TextTools
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException

/** A file or subfolder in a folder that the person chose. */
data class Entry(val uri: Uri, val id: String, val name: String, val size: Long, val modified: Long) {
    /** Changes when the image does. */
    val key get() = "$id|$size|$modified"
}

/** A folder that the person gave access to, or a subfolder of it. */
class Folder(private val context: Context, val tree: Uri, val id: String, val name: String, val parent: Folder? = null) {
    private val resolver = context.contentResolver
    private val uri = DocumentsContract.buildDocumentUriUsingTree(tree, id)
    var images = emptyList<Entry>(); private set
    var folders = emptyList<Entry>(); private set

    private var data: String? = null
    private var saved = HashMap<String, String>()
    /** Used when nothing can be written in the folder itself. */
    private val own = File(context.filesDir, "results/" + Integer.toHexString((tree.toString() + id).hashCode()))

    private fun children(of: String): List<Pair<Entry, String>> {
        val list = ArrayList<Pair<Entry, String>>()
        val columns = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED)
        resolver.query(DocumentsContract.buildChildDocumentsUriUsingTree(tree, of), columns, null, null, null)?.use { c ->
            while (c.moveToNext()) {
                val child = c.getString(0)
                list.add(Entry(DocumentsContract.buildDocumentUriUsingTree(tree, child), child, c.getString(1) ?: "", c.getLong(3), c.getLong(4)) to (c.getString(2) ?: ""))
            }
        }
        return list
    }

    /** Reads what is in the folder. Call it in the background. */
    fun load(): Folder {
        val all = children(id).filter { !it.first.name.startsWith(".") }.sortedWith(compareBy(TextTools.byName) { it.first.name })
        folders = all.filter { it.second == Document.MIME_TYPE_DIR && it.first.name != DATA }.map { it.first }
        images = all.filter { (e, type) -> type != Document.MIME_TYPE_DIR && e.name.substringAfterLast('.', "").lowercase() in TYPES }.map { it.first }
        data = all.firstOrNull { it.second == Document.MIME_TYPE_DIR && it.first.name == DATA }?.first?.id
        saved = HashMap(data?.let { d -> children(d).associate { it.first.name to it.first.id } } ?: emptyMap())
        return this
    }

    // ---- Saved results: one small file for each image, in a subfolder ----

    class Saved(val reading: Reading, val translations: Map<String, List<String>>)

    @Synchronized fun find(image: Entry, readWith: String): Saved? {
        val name = image.name + ".android.json"
        return try {
            val text = saved[name]?.let { id -> resolver.openInputStream(DocumentsContract.buildDocumentUriUsingTree(tree, id))?.use { it.readBytes().decodeToString() } }
                ?: File(own, name).takeIf { it.exists() }?.readText() ?: return null
            val all = JSONObject(text)
            // An image that has changed is read again.
            if (all.getInt("format") != FORMAT || all.getLong("size") != image.size || all.getLong("modified") != image.modified || all.getString("readWith") != readWith) return null
            val blocks = all.getJSONArray("blocks").items { getJSONObject(it) }.map { b ->
                TextBlock(b.getString("text"), b.getJSONArray("lines").items { getJSONObject(it) }.map { l ->
                    val x = l.getJSONArray("box")
                    TextLine(l.getString("text"), Box(x.getDouble(0).toFloat(), x.getDouble(1).toFloat(), x.getDouble(2).toFloat(), x.getDouble(3).toFloat()))
                })
            }
            if (blocks.any { it.lines.isEmpty() }) return null
            val t = all.getJSONObject("translations")
            val translations = t.keys().asSequence().associateWith { k -> t.getJSONArray(k).items { getString(it) } }.filterValues { it.size == blocks.size }
            Saved(Reading(all.getString("language"), blocks), translations)
        }
        // A damaged file is the same as none: the image is read again and the file replaced.
        catch (e: JSONException) { null } catch (e: IOException) { null } catch (e: SecurityException) { null } catch (e: IllegalArgumentException) { null }
    }

    /** Saves a reading and, when given, a translation of it. Translations by other services are kept while the text is the same. */
    @Synchronized fun save(image: Entry, readWith: String, reading: Reading, translatedWith: String?, translation: List<String>?) {
        val old = find(image, readWith)
        val translations = HashMap<String, List<String>>()
        if (old != null && old.reading.blocks.map { it.text } == reading.blocks.map { it.text }) translations.putAll(old.translations)
        if (translatedWith != null && translation != null) translations[translatedWith] = translation
        val text = JSONObject()
            .put("format", FORMAT).put("size", image.size).put("modified", image.modified).put("readWith", readWith).put("language", reading.language)
            .put("blocks", JSONArray(reading.blocks.map { b ->
                JSONObject().put("text", b.text).put("lines", JSONArray(b.lines.map { l ->
                    JSONObject().put("text", l.text).put("box", JSONArray(listOf(l.box.left.toDouble(), l.box.top.toDouble(), l.box.right.toDouble(), l.box.bottom.toDouble())))
                }))
            }))
            .put("translations", JSONObject(translations.mapValues { JSONArray(it.value) })).toString()
        val name = image.name + ".android.json"
        try {
            val folder = data ?: create(id, Document.MIME_TYPE_DIR, DATA).also { data = it }
            val file = saved[name] ?: create(folder, "application/octet-stream", name).also { saved[name] = it }
            (resolver.openOutputStream(DocumentsContract.buildDocumentUriUsingTree(tree, file), "wt") ?: throw IOException()).use { it.write(text.toByteArray()) }
        } catch (e: Exception) {
            if (e !is IOException && e !is SecurityException && e !is IllegalArgumentException && e !is UnsupportedOperationException && e !is IllegalStateException) throw e
            own.mkdirs()
            File(own, name).writeText(text)
        }
    }

    @Synchronized fun forget(image: Entry) {
        val name = image.name + ".android.json"
        saved.remove(name)?.let { id -> try { DocumentsContract.deleteDocument(resolver, DocumentsContract.buildDocumentUriUsingTree(tree, id)) } catch (e: Exception) { } }
        File(own, name).delete()
    }

    private fun create(parent: String, type: String, name: String): String {
        val made = DocumentsContract.createDocument(resolver, DocumentsContract.buildDocumentUriUsingTree(tree, parent), type, name) ?: throw FileNotFoundException(name)
        return DocumentsContract.getDocumentId(made)
    }

    companion object {
        const val DATA = "Image Translate data"
        private const val FORMAT = 1
        private val TYPES = setOf("jpg", "jpeg", "jpe", "jfif", "png", "bmp", "gif", "webp", "heic", "heif", "avif")

        fun root(context: Context, tree: Uri): Folder {
            val id = DocumentsContract.getTreeDocumentId(tree)
            return Folder(context, tree, id, id.substringAfterLast('/').substringAfterLast(':').ifEmpty { "Images" })
        }

        private fun <T> JSONArray.items(read: JSONArray.(Int) -> T): List<T> = List(length()) { read(it) }
    }
}
