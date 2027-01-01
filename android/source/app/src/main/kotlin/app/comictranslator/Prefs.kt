package app.comictranslator

import android.content.Context
import android.content.SharedPreferences
import kotlin.properties.ReadWriteProperty
import kotlin.reflect.KProperty

enum class Service(val title: String, val about: String) {
    DEVICE("On this device", "Free, without limits, and the text stays on the device. Each language is downloaded once, 35 to 50 MB. Translated by Google ML Kit."),
    MYMEMORY("MyMemory", "Free, without an account, about 5,000 characters a day. The text is sent to mymemory.translated.net."),
    DEEPL("DeepL", "Usually the best translations. Needs your own API key from deepl.com. The text is sent to DeepL."),
    GOOGLE("Google Translate", "Needs your own API key for Cloud Translation from console.cloud.google.com. The first 500,000 characters a month are free, and Google charges you for more. The text is sent to Google."),
    MICROSOFT("Microsoft Translator", "Needs your own key and region for Translator from portal.azure.com. The free plan (F0) has 2 million characters a month. The text is sent to Microsoft."),
    LIBRE("LibreTranslate", "Open and without a company account: use your own server, or libretranslate.com with an API key. The text is sent to the server that you enter.")
}

/** The settings. They are kept in the app's own storage, which other apps cannot read. */
object Prefs {
    lateinit var store: SharedPreferences
    fun open(context: Context) { store = context.getSharedPreferences("settings", Context.MODE_PRIVATE) }

    /** The code of a language, or empty for automatic. */
    var source by text("source", "")
    var targetCode by text("target", "en")
    private var serviceName by text("service", Service.DEVICE.name)
    var deepLKey by text("deepl", "")
    var googleKey by text("google", "")
    var microsoftKey by text("microsoft", "")
    var microsoftRegion by text("microsoftRegion", "")
    var libreServer by text("libreServer", "")
    var libreKey by text("libreKey", "")
    var wholeFolder by flag("wholeFolder", true)
    var capitals by flag("capitals", true)
    var fitWidth by flag("fitWidth", false)
    var wifiOnly by flag("wifiOnly", true)
    private var sideText by text("side", "1")
    var lastFolder by text("lastFolder", "")
    var recentPages by text("recentPages", "")

    var side: Int get() = sideText.toIntOrNull()?.coerceIn(1, 3) ?: 1; set(v) { sideText = v.toString() }
    var service: Service get() = Service.entries.firstOrNull { it.name == serviceName } ?: Service.DEVICE; set(v) { serviceName = v.name }
    val target get() = Language.targets(service).firstOrNull { it.code == targetCode } ?: Language.of("en")!!

    /** How text is read and translated now. Saved results of another way are not used. */
    val readWith get() = source.ifEmpty { "automatic" }
    val translatedWith get() = "${service.title} ${target.code}"

    /** All that changes how an image is translated. */
    val way get() = listOf(readWith, translatedWith, deepLKey, googleKey, microsoftKey, microsoftRegion, libreServer, libreKey, wifiOnly).joinToString("|")

    private fun text(key: String, default: String) = object : ReadWriteProperty<Any?, String> {
        override fun getValue(thisRef: Any?, property: KProperty<*>) = store.getString(key, default) ?: default
        override fun setValue(thisRef: Any?, property: KProperty<*>, value: String) { store.edit().putString(key, value).apply() }
    }
    private fun flag(key: String, default: Boolean) = object : ReadWriteProperty<Any?, Boolean> {
        override fun getValue(thisRef: Any?, property: KProperty<*>) = store.getBoolean(key, default)
        override fun setValue(thisRef: Any?, property: KProperty<*>, value: Boolean) { store.edit().putBoolean(key, value).apply() }
    }
}
