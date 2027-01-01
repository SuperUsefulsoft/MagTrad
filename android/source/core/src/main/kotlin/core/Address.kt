package core

import java.net.URLEncoder

/** What a person types or shares, as the address of a web page. */
object Address {
    private val web = Regex("https?://[^\\s<>\"]+", RegexOption.IGNORE_CASE)
    private val site = Regex("(localhost|[^\\s/:?#@]+\\.[^\\s/:?#@.]{2,}|\\d{1,3}(\\.\\d{1,3}){3})(:\\d+)?([/?#]\\S*)?")

    /** The address to open for typed text. What is not an address is searched for. Null for nothing. */
    fun typed(text: String): String? {
        val t = text.trim()
        return when {
            t.isEmpty() -> null
            web.matches(t) -> t
            site.matches(t) -> "https://$t"
            else -> "https://www.google.com/search?q=" + URLEncoder.encode(t, "UTF-8")
        }
    }

    private val near = Regex("localhost|127\\..*|10\\..*|192\\.168\\..*|172\\.(1[6-9]|2\\d|3[01])\\..*|[^.]+|.*\\.local")

    /** The address of a server as typed, or empty. It always uses https, except in the person's own network. */
    fun server(text: String): String {
        val t = text.trim().trimEnd('/').removeSuffix("/translate")
        return if (t.isEmpty() || t.endsWith(":")) "" else if (t.startsWith("http://", true) && near.matches(host(t).substringBefore(':'))) t else "https://" + t.substringAfter("://")
    }

    /** The first address in a shared text, such as "Title https://...", or null. */
    fun shared(text: String): String? = web.find(text)?.value?.trimEnd('.', ',', ')', '!', ';')

    /** "https://www.example.com/a" as "example.com". */
    fun host(url: String) = url.substringAfter("://").substringBefore('/').substringBefore('?').substringBefore('#').removePrefix("www.")

    /** Whether two hosts belong to the same site, so that an image may be asked for with the site's cookies. */
    fun sameSite(a: String, b: String): Boolean {
        if (a.equals(b, true)) return true
        fun site(h: String): String? { val p = h.lowercase().split('.'); val n = if (p.size > 2 && p[p.size - 2].length <= 3) 3 else 2; return if (p.size < n || p.all { it.toIntOrNull() != null }) null else p.takeLast(n).joinToString(".") }
        return site(a).let { it != null && it == site(b) }
    }
}
