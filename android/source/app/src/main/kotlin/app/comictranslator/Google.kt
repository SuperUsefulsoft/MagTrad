package app.comictranslator

import android.content.Context
import android.net.ConnectivityManager
import android.os.Build
import com.google.android.gms.tasks.Task
import com.google.mlkit.common.model.DownloadConditions
import com.google.mlkit.common.model.RemoteModelManager
import com.google.mlkit.nl.languageid.LanguageIdentification
import com.google.mlkit.nl.translate.TranslateLanguage
import com.google.mlkit.nl.translate.TranslateRemoteModel
import com.google.mlkit.nl.translate.Translation
import com.google.mlkit.nl.translate.Translator
import com.google.mlkit.nl.translate.TranslatorOptions
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.TextRecognizer
import com.google.mlkit.vision.text.chinese.ChineseTextRecognizerOptions
import com.google.mlkit.vision.text.devanagari.DevanagariTextRecognizerOptions
import com.google.mlkit.vision.text.japanese.JapaneseTextRecognizerOptions
import com.google.mlkit.vision.text.korean.KoreanTextRecognizerOptions
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import core.Reading
import core.Box
import core.Picture
import core.TextLine
import core.TextTools
import kotlinx.coroutines.suspendCancellableCoroutine
import java.util.concurrent.ConcurrentHashMap
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

suspend fun <T> Task<T>.result(): T = suspendCancellableCoroutine { c ->
    addOnCompleteListener { t ->
        val e = t.exception
        if (e != null) c.resumeWithException(e) else if (t.isCanceled) c.cancel() else @Suppress("UNCHECKED_CAST") c.resume(t.result as T)
    }
}

/** Google's text recognition. It is part of the app and runs on the device; the image is never uploaded. */
object TextReader {
    private val readers = ConcurrentHashMap<String, TextRecognizer>()
    private val identifier by lazy { LanguageIdentification.getClient() }

    /** The readers to try: the one for the language that was chosen, or all. */
    fun languages() = if (Prefs.source.isEmpty()) listOf("ja", "zh", "ko", TextTools.LATIN, "hi") else listOf(Language.reader(Prefs.source))

    /** Which language a text is in, or null when that is not clear. */
    private suspend fun identify(text: String): String? = identifier.identifyLanguage(TextTools.calm(text.replace('\n', ' '), null)).result().let { if (it == "fil") "tl" else it }
        .takeIf { c -> Language.all.any { it.code.substringBefore('-') == c } }

    suspend fun known(text: String) = identify(text) != null

    /** Several languages share the Latin letters. This finds out which one it is. */
    suspend fun named(reading: Reading?): Reading? {
        if (reading == null || reading.blocks.isEmpty() || reading.language !in listOf(TextTools.LATIN, "hi")) return reading
        val language = Prefs.source.ifEmpty { identify(reading.blocks.joinToString(" ") { it.text }) ?: reading.language }
        return Reading(if (Language.reader(language) == reading.language) language else reading.language, reading.blocks)
    }

    suspend fun read(picture: Picture, language: String): List<TextLine> {
        val reader = readers.getOrPut(language) {
            TextRecognition.getClient(when (language) {
                "ja" -> JapaneseTextRecognizerOptions.Builder().build()
                TextTools.LATIN -> TextRecognizerOptions.DEFAULT_OPTIONS
                "hi" -> DevanagariTextRecognizerOptions.Builder().build()
                "ko" -> KoreanTextRecognizerOptions.Builder().build()
                else -> ChineseTextRecognizerOptions.Builder().build()
            })
        }
        if (picture.width < 32 || picture.height < 32) return emptyList()
        return reader.process(InputImage.fromBitmap(Pictures.bitmap(picture), 0)).result().textBlocks.flatMap { it.lines }.mapNotNull { l ->
            l.boundingBox?.let { TextLine(l.text, Box(it.left.toFloat(), it.top.toFloat(), it.right.toFloat(), it.bottom.toFloat())) }
        }
    }
}

/** Google's translation on the device. Each language is downloaded once. */
class DeviceTranslator(private val context: Context) : Translates {
    override suspend fun translate(texts: List<String>, read: String, target: Language, tell: (String) -> Unit): List<String> = texts.map { text ->
        val guess = TextTools.guessLanguage(text, read)
        // Text in Latin letters in a Japanese page, such as a name or a sound, stays as it is.
        if (guess == null || Language.same(guess, target.code)) return@map text
        val source = Language.of(guess)?.device ?: throw TranslationException("${Language.of(guess)?.name ?: guess} cannot be translated on this device. Choose another service in Settings.", true)
        val to = target.device ?: throw TranslationException("${target.name} is not available on this device. Choose another service in Settings.", true)
        val made = if (source == to) text else translator(source, to, tell).translate(TextTools.calm(text, guess)).result()
        // Google's Chinese on the device is Simplified.
        if (target.code == "zh-TW" && Build.VERSION.SDK_INT >= 29) traditional.transliterate(made) else made
    }

    private suspend fun translator(from: String, to: String, tell: (String) -> Unit): Translator {
        ready["$from $to"]?.let { return it }
        val missing = listOf(from, to).filter { it != "en" && !RemoteModelManager.getInstance().isModelDownloaded(TranslateRemoteModel.Builder(code(it)).build()).result() }
        if (missing.isNotEmpty()) {
            val network = context.getSystemService(ConnectivityManager::class.java)
            val size = "about ${missing.size * 50} MB"
            if (network.activeNetwork == null) throw TranslationException("Connect to the internet once to download the language ($size).", true)
            if (Prefs.wifiOnly && network.isActiveNetworkMetered)
                throw TranslationException("The language ($size) is only downloaded over Wi-Fi. Connect to Wi-Fi, or allow mobile data in Settings.", true)
            tell("Downloading the language, $size, only this once...")
        }
        val made = Translation.getClient(TranslatorOptions.Builder().setSourceLanguage(code(from)).setTargetLanguage(code(to)).build())
        try { made.downloadModelIfNeeded(DownloadConditions.Builder().build()).result() }
        catch (e: com.google.mlkit.common.MlKitException) { made.close(); throw TranslationException("The language could not be downloaded. ${e.message}", true) }
        tell("Translating...")
        ready["$from $to"] = made
        return made
    }

    private fun code(language: String) = TranslateLanguage.fromLanguageTag(language) ?: throw TranslationException("$language cannot be translated on this device. Choose another service in Settings.", true)

    private companion object {
        val ready = ConcurrentHashMap<String, Translator>()
        val traditional by lazy { android.icu.text.Transliterator.getInstance("Hans-Hant") }
    }
}
