package app.comictranslator

import android.net.Uri
import android.text.Html
import core.TextTools
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** A failure whose message is meant for the person. With limit, the service will take nothing more for now, whatever the text. */
class TranslationException(message: String, val limit: Boolean = false) : Exception(message)

interface Translates {
    /** @param read the language that the text was read as
     *  @param tell shows what is going on */
    suspend fun translate(texts: List<String>, read: String, target: Language, tell: (String) -> Unit): List<String>
}

private suspend fun send(url: String, service: String, prepare: HttpURLConnection.() -> Unit = {}): Pair<Int, JSONObject?> = withContext(Dispatchers.IO) {
    try {
        val c = URL(url).openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 15000; c.readTimeout = 25000
            c.prepare()
            val code = c.responseCode
            val body = (if (code < 400) c.inputStream else c.errorStream)?.use { it.readBytes().decodeToString() } ?: ""
            code to try { if (body.startsWith("[")) JSONObject().put("all", JSONArray(body)) else JSONObject(body) } catch (e: JSONException) { null }
        } finally { c.disconnect() }
    } catch (e: IOException) { throw TranslationException("Could not reach $service. Check the internet connection.") }
}

/** MyMemory: free, no account, 500 bytes in each request and about 5,000 characters a day. */
class MyMemory : Translates {
    override suspend fun translate(texts: List<String>, read: String, target: Language, tell: (String) -> Unit) = texts.map { text ->
        val source = TextTools.guessLanguage(text, read)?.let { Language.of(it)!!.code } ?: "Autodetect"
        if (Language.same(source, target.code) || text.none(Char::isLetter)) text
        else TextTools.splitByBytes(TextTools.calm(text, source.takeIf { it != "Autodetect" }), 480).map { one(it, source, target) }.joinToString(" ")
    }

    private suspend fun one(text: String, source: String, target: Language): String {
        val (code, json) = send("https://api.mymemory.translated.net/get?q=" + Uri.encode(text) + "&langpair=" + Uri.encode("${Language.of(source)?.on(Service.MYMEMORY) ?: source}|${target.on(Service.MYMEMORY)}"), "MyMemory")
        val status = json?.optString("responseStatus") ?: ""
        val details = json?.optString("responseDetails") ?: ""
        val translated = json?.optJSONObject("responseData")?.optString("translatedText") ?: ""
        val all = "$details $translated".uppercase()
        if (code == 429 || status == "429" || "MYMEMORY WARNING" in all)
            throw TranslationException("MyMemory's free limit for today is used up. It starts again within 24 hours, or choose another service in Settings.", true)
        if ("TWO DISTINCT LANGUAGES" in all) return text // already in the language asked for
        if (code != 200 || status != "200" || translated.isEmpty()) throw TranslationException("MyMemory could not translate this (${details.ifEmpty { "HTTP $code" }}).")
        return Html.fromHtml(translated.replace("<", "&lt;"), Html.FROM_HTML_MODE_LEGACY).toString().trim()
    }
}

/** A service that takes several texts at once, with the same language to translate from. */
abstract class Batches(private val service: Service, private val most: Int, private val letters: Int) : Translates {
    protected class Answer(val code: Int, val json: JSONObject?)

    /** @param from null when the service has to find out */
    protected abstract suspend fun ask(texts: List<String>, from: Language?, to: String): List<String>

    override suspend fun translate(texts: List<String>, read: String, target: Language, tell: (String) -> Unit): List<String> {
        val to = target.on(service) ?: throw TranslationException("${service.title} does not have ${target.name}. Choose another language or service in Settings.", true)
        val result = texts.toMutableList()
        val sources = texts.map { TextTools.guessLanguage(it, read)?.let(Language::of) }
        val open = texts.indices.filter { i -> texts[i].any(Char::isLetter) && sources[i]?.let { Language.same(it.code, target.code) } != true }
        for ((source, own) in open.groupBy { sources[it] }) {
            val rest = own.toMutableList()
            while (rest.isNotEmpty()) {
                val batch = ArrayList<Int>(); var size = 0
                while (rest.isNotEmpty() && batch.size < most && (batch.isEmpty() || size + texts[rest[0]].length <= letters)) { size += texts[rest[0]].length; batch.add(rest.removeAt(0)) }
                val answer = ask(batch.map { TextTools.calm(texts[it], source?.code) }, source, to)
                if (answer.size != batch.size) throw TranslationException("${service.title} sent an incomplete answer.")
                batch.forEachIndexed { n, i -> if (answer[n].isNotBlank()) result[i] = answer[n].trim() }
            }
        }
        return result
    }

    protected suspend fun post(url: String, body: Any, vararg headers: Pair<String, String>): Answer {
        val (code, json) = send(url, service.title) {
            requestMethod = "POST"; doOutput = true
            setRequestProperty("Content-Type", "application/json; charset=UTF-8")
            headers.forEach { (k, v) -> setRequestProperty(k, v) }
            outputStream.use { it.write(body.toString().toByteArray()) }
        }
        return Answer(code, json)
    }

    protected fun refused() = TranslationException("${service.title} did not accept the key. Check it in Settings.", true)
    protected fun usedUp() = TranslationException("Your limit at ${service.title} is used up.", true)
    protected fun busy() = TranslationException("${service.title} is busy. Try again in a moment.")
    protected fun failed(a: Answer, why: String?) = TranslationException("${service.title} returned an error (${why?.ifBlank { null }?.take(160) ?: "HTTP ${a.code}"}).")
    protected fun <T> JSONArray?.all(read: (JSONObject) -> T): List<T> = if (this == null) emptyList() else List(length()) { read(getJSONObject(it)) }
}

/** DeepL, with the person's own API key. Keys that end in ":fx" belong to the free plan. */
class DeepL(private val key: String) : Batches(Service.DEEPL, 50, 30_000) {
    override suspend fun ask(texts: List<String>, from: Language?, to: String): List<String> {
        if (key.isEmpty()) throw TranslationException("DeepL needs an API key. Add it in Settings.", true)
        val body = JSONObject().put("text", JSONArray(texts)).put("target_lang", to)
        from?.deepL?.let { body.put("source_lang", it.substringBefore('-')) }
        val a = post("https://api" + (if (key.endsWith(":fx")) "-free" else "") + ".deepl.com/v2/translate", body, "Authorization" to "DeepL-Auth-Key $key")
        return when (a.code) {
            200 -> a.json?.optJSONArray("translations").all { it.getString("text") }
            401, 403 -> throw refused()
            456 -> throw usedUp()
            429, 529 -> throw busy()
            else -> throw failed(a, a.json?.optString("message"))
        }
    }
}

/** Google Cloud Translation, Basic, with the person's own API key. */
class GoogleCloud(private val key: String) : Batches(Service.GOOGLE, 100, 5_000) {
    override suspend fun ask(texts: List<String>, from: Language?, to: String): List<String> {
        if (key.isEmpty()) throw TranslationException("Google Translate needs an API key. Add it in Settings.", true)
        val body = JSONObject().put("q", JSONArray(texts)).put("target", to).put("format", "text")
        from?.let { body.put("source", it.on(Service.GOOGLE)) }
        val a = post("https://translation.googleapis.com/language/translate/v2", body, "X-goog-api-key" to key)
        if (a.code == 200) return a.json?.optJSONObject("data")?.optJSONArray("translations").all { it.getString("translatedText") }
        val why = a.json?.optJSONObject("error")?.optString("message") ?: ""
        throw when {
            "API key" in why || a.code == 401 -> refused()
            a.code == 429 || "limit" in why.lowercase() || "quota" in why.lowercase() -> if ("daily" in why.lowercase()) usedUp() else busy()
            a.code == 403 -> TranslationException("Google did not allow this: ${why.take(160)}", true)
            else -> failed(a, why)
        }
    }
}

/** Microsoft Translator (Azure), with the person's own key and the region that the key is for. */
class Microsoft(private val key: String, private val region: String) : Batches(Service.MICROSOFT, 100, 30_000) {
    override suspend fun ask(texts: List<String>, from: Language?, to: String): List<String> {
        if (key.isEmpty()) throw TranslationException("Microsoft Translator needs a key. Add it in Settings.", true)
        val body = JSONArray().apply { texts.forEach { put(JSONObject().put("Text", it)) } }
        val url = "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to=" + Uri.encode(to) + (from?.microsoft?.let { "&from=" + Uri.encode(it) } ?: "")
        val headers = arrayListOf("Ocp-Apim-Subscription-Key" to key)
        if (region.isNotEmpty() && region != "global") headers.add("Ocp-Apim-Subscription-Region" to region)
        val a = post(url, body, *headers.toTypedArray())
        if (a.code == 200) return a.json?.optJSONArray("all").all { it.getJSONArray("translations").getJSONObject(0).getString("text") }
        val error = a.json?.optJSONObject("error")
        throw when {
            a.code == 401 -> TranslationException("Microsoft Translator did not accept the key. Check the key and its region in Settings.", true)
            error?.optInt("code") == 403001 -> usedUp()
            a.code == 403 -> refused()
            a.code == 429 -> busy()
            else -> failed(a, error?.optString("message"))
        }
    }
}

/** LibreTranslate, on the person's own server or a public one. */
class LibreTranslate(private val server: String, private val key: String) : Batches(Service.LIBRE, 1, 5_000) {
    override suspend fun ask(texts: List<String>, from: Language?, to: String): List<String> {
        if (server.isEmpty()) throw TranslationException("LibreTranslate needs the address of a server. Add it in Settings.", true)
        // One text at a time, because servers may limit or forbid several at once.
        val body = JSONObject().put("q", texts[0]).put("source", from?.libre ?: "auto").put("target", to).put("format", "text")
        if (key.isNotEmpty()) body.put("api_key", key)
        val a = post(server.trimEnd('/') + "/translate", body)
        if (a.code == 200 && a.json?.has("translatedText") == true) return listOf(a.json.getString("translatedText"))
        val why = a.json?.optString("error") ?: ""
        throw when {
            a.code == 429 -> busy()
            a.code == 403 || "api key" in why.lowercase() -> TranslationException("LibreTranslate refused this. ${why.take(160)} Check the server and the key in Settings.", true)
            a.json == null -> TranslationException("There is no LibreTranslate at $server. Check the address in Settings.", true)
            else -> failed(a, why)
        }
    }
}
