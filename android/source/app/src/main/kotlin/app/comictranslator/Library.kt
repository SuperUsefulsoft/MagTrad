package app.comictranslator

import android.app.Application
import android.content.Context
import android.net.Uri
import core.AreaReader
import core.PageReader
import core.Reading
import core.Rect
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.IOException

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        Prefs.open(this); Pictures.open(this); Library.context = this
    }
}

/** What was read and translated in one image. */
class Result(val reading: Reading, val translated: List<String>)

/** The work on one image. */
class Work(val status: MutableStateFlow<String>, val result: Deferred<Result>)

/** What the browser shows about the folder. */
data class Progress(val text: String = "", val part: Float = 0f, val problem: String? = null)

/** The open folder and all work on it. It goes on while the person moves between screens. Used from the main thread. */
object Library {
    lateinit var context: Context
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    /** The open folder, or null. */
    val folder = MutableStateFlow<Folder?>(null)
    val progress = MutableStateFlow(Progress())
    /** Images that are translated. */
    val done = MutableStateFlow<Set<String>>(emptySet())
    /** The id of an image whose result changed by hand. */
    val changed = MutableSharedFlow<String>(extraBufferCapacity = 16)
    /** The image that the person is at, where the work on the folder goes on. */
    var index = 0

    private val works = LinkedHashMap<String, Work>()
    private val reading = Mutex() // one image at a time, to spare memory
    private var folderWork: Job? = null
    private var opening: Job? = null
    private var mayWork = false
    @Volatile private var lastLanguage: String? = null // of the image read before

    fun openTree(tree: Uri, missing: () -> Unit = {}) = open(Folder.root(context, tree), true) { Prefs.lastFolder = tree.toString(); if (!it) { Prefs.lastFolder = ""; missing() } }

    /** @param work whether the folder is translated at once. A folder that is only passed through waits until an image is opened. */
    fun open(next: Folder, work: Boolean, opened: (Boolean) -> Unit = {}) {
        opening?.cancel()
        opening = scope.launch {
            val ok = try { withContext(Dispatchers.IO) { next.load() }; true } catch (e: SecurityException) { false } catch (e: IllegalArgumentException) { false } catch (e: IllegalStateException) { false }
            if (ok) {
                folderWork?.cancel()
                works.values.forEach { it.result.cancel() }
                works.clear()
                mayWork = work; index = 0; lastLanguage = null
                done.value = emptySet()
                folder.value = next
                workThroughFolder()
            }
            opened(ok)
        }
    }

    fun imageOpened() { if (!mayWork) { mayWork = true; workThroughFolder() } }

    fun settingsChanged() {
        works.values.forEach { it.result.cancel() }
        works.clear()
        workThroughFolder()
    }

    /** Tries once more after a problem, such as a missing connection. */
    fun resume() { if (progress.value.problem != null) workThroughFolder() }

    fun translator(): Translates = when (Prefs.service) {
        Service.DEVICE -> DeviceTranslator(context)
        Service.MYMEMORY -> MyMemory()
        Service.DEEPL -> DeepL(Prefs.deepLKey)
        Service.GOOGLE -> GoogleCloud(Prefs.googleKey)
        Service.MICROSOFT -> Microsoft(Prefs.microsoftKey, Prefs.microsoftRegion)
        Service.LIBRE -> LibreTranslate(Prefs.libreServer, Prefs.libreKey)
    }

    /** Reads an image that is not in the folder, in turn with the work on the folder. */
    suspend fun readPicture(image: android.graphics.Bitmap): Reading {
        val languages = TextReader.languages()
        return reading.withLock { TextReader.named(PageReader.read(Pictures.pixels(image), languages, lastLanguage, TextReader::known, TextReader::read))!!.also { if (it.blocks.isNotEmpty()) lastLanguage = Language.reader(it.language) } }
    }

    private fun key(image: Entry) = "${image.key}|${Prefs.readWith}|${Prefs.translatedWith}"

    /** The work on an image, started if needed. */
    fun work(image: Entry): Work {
        works[key(image)]?.let { w -> if (!w.result.isCompleted || w.result.getCompletionExceptionOrNull() == null) return w }
        val place = folder.value!!
        val readWith = Prefs.readWith; val translatedWith = Prefs.translatedWith; val target = Prefs.target
        val languages = TextReader.languages()
        val translator = translator()
        val status = MutableStateFlow("Reading the text...")
        val result = scope.async(Dispatchers.Default) {
            try {
                val saved = withContext(Dispatchers.IO) { place.find(image, readWith) }
                saved?.translations?.get(translatedWith)?.let { return@async Result(saved.reading, it) }
                val read = saved?.reading ?: reading.withLock {
                    TextReader.named(PageReader.read(Pictures.pixels(Pictures.decode(context, image)), languages, lastLanguage, TextReader::known, TextReader::read))!!
                }.also { if (it.blocks.isNotEmpty()) lastLanguage = Language.reader(it.language); place.save(image, readWith, it, null, null) }
                if (read.blocks.isNotEmpty()) status.value = "Translating..."
                val translated = translator.translate(read.blocks.map { it.text }, read.language, target) { status.value = it }
                place.save(image, readWith, read, translatedWith, translated)
                Result(read, translated)
            } catch (e: OutOfMemoryError) { throw IOException("This image is too large for the memory of this device.") }
        }
        return Work(status, result).also { works[key(image)] = it; while (works.size > 40) works.remove(works.keys.first()) }
    }

    /** Reads an image again, without its saved result, corrections or retried parts. */
    fun again(image: Entry) {
        val place = folder.value ?: return
        works.remove(key(image))?.result?.cancel()
        scope.launch { withContext(Dispatchers.IO) { place.forget(image) }; changed.emit(image.id) }
    }

    private suspend fun put(image: Entry, place: Folder, result: Result) {
        val key = key(image); val readWith = Prefs.readWith; val translatedWith = Prefs.translatedWith
        works[key] = Work(MutableStateFlow(""), CompletableDeferred(result))
        withContext(Dispatchers.IO) { place.save(image, readWith, result.reading, translatedWith, result.translated) }
        changed.emit(image.id)
    }

    /** Translates text that the person corrected. */
    fun correct(image: Entry, old: Result, texts: List<String>, tell: (String) -> Unit) {
        val place = folder.value ?: return
        val now = key(image)
        scope.launch {
            try {
                val which = texts.indices.filter { texts[it] != old.reading.blocks[it].text && texts[it].isNotBlank() }
                val new = translator().translate(which.map { texts[it] }, old.reading.language, Prefs.target, tell)
                if (now != key(image)) return@launch tell("The settings changed. Try again.")
                val blocks = old.reading.blocks.toMutableList(); val translated = old.translated.toMutableList()
                which.forEachIndexed { n, i -> blocks[i] = blocks[i].withText(texts[i]); translated[i] = new[n] }
                put(image, place, Result(Reading(old.reading.language, blocks), translated))
                tell("Translated again")
            } catch (e: Exception) { if (e is CancellationException) throw e; tell(message(e)) }
        }
    }

    /** Reads and translates a part of an image again, and adds the result to what is known of the image. */
    fun retry(image: Entry, area: Rect, tell: (String) -> Unit) {
        val place = folder.value ?: return
        val work = work(image)
        if (!work.result.isCompleted) return tell("This image is still being translated. Try again in a moment.")
        if (work.result.getCompletionExceptionOrNull() != null) return tell("The rest of this image is not translated yet.")
        val now = key(image)
        scope.launch {
            try {
                tell("Reading that part again...")
                val before = work.result.await().reading
                val languages = TextReader.languages()
                val found = withContext(Dispatchers.Default) {
                    val picture = Pictures.pixels(Pictures.decode(context, image))
                    TextReader.named(AreaReader.read(picture, area, languages, Language.reader(before.language).takeIf { before.blocks.isNotEmpty() }, TextReader::read))
                }
                if (found == null || found.blocks.isEmpty()) return@launch tell("No text could be read there. Draw closely around one piece of text.")
                val translated = translator().translate(found.blocks.map { it.text }, found.language, Prefs.target, tell)
                if (now != key(image)) return@launch tell("The settings changed. Draw the rectangle again.")
                val current = work(image).result.await()
                val all = PageReader.merge(current.reading.blocks.zip(current.translated), found.blocks.zip(translated), area)
                put(image, place, Result(Reading(if (before.blocks.isEmpty()) found.language else before.language, all.map { it.first }), all.map { it.second }))
                tell("Added: " + translated.joinToString(" / "))
            } catch (e: Exception) { if (e is CancellationException) throw e; tell(message(e)) }
        }
    }

    fun message(e: Throwable) = when (e) {
        is TranslationException -> e.message!!
        is IOException -> e.message?.takeIf { it.startsWith("This image") } ?: "This image could not be opened."
        else -> "Something went wrong: ${e.message ?: e.javaClass.simpleName}"
    }

    /** Translates the whole folder ahead, from where the person is. */
    private fun workThroughFolder() {
        folderWork?.cancel()
        val place = folder.value ?: return
        val images = place.images
        if (images.isEmpty()) { progress.value = Progress(); return }
        folderWork = scope.launch {
            progress.value = Progress("Looking for saved translations...")
            val readWith = Prefs.readWith; val translatedWith = Prefs.translatedWith
            val ready = withContext(Dispatchers.IO) { images.filter { place.find(it, readWith)?.translations?.containsKey(translatedWith) == true }.map { it.id }.toSet() }
            done.value = ready
            val skipped = HashSet<String>()
            fun counts() = "${done.value.size} of ${images.size} translated" + if (skipped.isEmpty()) "" else ", ${skipped.size} could not be done"
            fun part() = (done.value.size + skipped.size).toFloat() / images.size
            if (!Prefs.wholeFolder || !mayWork) { progress.value = Progress(counts(), part()); watchOpened(images); return@launch }
            var failures = 0
            while (true) {
                val image = images.indices.map { images[(index + it) % images.size] }.firstOrNull { it.id !in done.value && it.id !in skipped }
                if (image == null) { progress.value = Progress(counts(), 1f); return@launch }
                val work = work(image)
                val show = launch { work.status.collect { s -> progress.value = Progress(counts() + if (s.startsWith("Downloading")) ". $s" else "...", part()) } }
                try {
                    work.result.await()
                    done.value += image.id
                    failures = 0
                } catch (e: Exception) {
                    if (e is CancellationException) { if (folderWork?.isCancelled == true) throw e; delay(50); continue }
                    val limit = e is TranslationException && e.limit
                    if (!limit) skipped.add(image.id)
                    if (e is TranslationException) {
                        failures++
                        if (e.limit || failures >= 3) { progress.value = Progress(counts() + ", stopped", part(), e.message); return@launch }
                        delay(2000)
                    }
                } finally { show.cancel() }
            }
        }
    }

    /** Without work ahead, an image counts as translated once it was opened. */
    private suspend fun watchOpened(images: List<Entry>) {
        opened.collect { id ->
            done.value += id
            progress.value = Progress("${done.value.size} of ${images.size} translated", done.value.size.toFloat() / images.size)
        }
    }
    private val opened = MutableSharedFlow<String>(extraBufferCapacity = 16)
    fun shown(image: Entry) { opened.tryEmit(image.id) }
}
