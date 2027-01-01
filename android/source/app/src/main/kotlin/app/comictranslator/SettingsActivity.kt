package app.comictranslator

import android.os.Bundle
import android.text.InputType
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.core.view.WindowCompat
import core.Address

class SettingsActivity : ComponentActivity() {
    private lateinit var list: LinearLayout
    private lateinit var before: String
    private val now get() = "${Prefs.way}|${Prefs.wholeFolder}"

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        before = state?.getString("before") ?: now
        WindowCompat.setDecorFitsSystemWindows(window, false)
        list = column().apply { pad(16, 8) }
        val top = row(iconButton(R.drawable.ic_back, "Back") { finish() }, label("Settings", 18f).pad(8, 0)).apply { setBackgroundColor(Theme.bar); pad(8, 4); avoidBars(top = true) }
        val scroll = ScrollView(this).apply { clipToPadding = false; addView(list); avoidBars(bottom = true, keyboard = true) }
        setContentView(column(top, scroll.size(MATCH_PARENT, 0, 1f)).apply { setBackgroundColor(Theme.back) })
        fill()
    }

    override fun onSaveInstanceState(out: Bundle) { super.onSaveInstanceState(out); out.putString("before", before) }
    override fun onStop() { super.onStop(); if (!isChangingConfigurations && now != before) { before = now; Library.settingsChanged() } }

    private fun fill() {
        list.removeAllViews()
        heading("Translation")
        val sources = listOf("" to "Automatic") + Language.sources(Prefs.service)
        choice("Language in the images", sources.map { it.second }, sources.indexOfFirst { it.first == Prefs.source }) { Prefs.source = sources[it].first }
        val targets = Language.targets(Prefs.service)
        choice("Translate to", targets.map { it.name }, targets.indexOf(Prefs.target)) { Prefs.targetCode = targets[it].code }
        choice("Translation service", Service.entries.map { it.title }, Prefs.service.ordinal) { choose(Service.entries[it]) }
        note(Prefs.service.about)
        when (Prefs.service) {
            Service.DEEPL -> secret("DeepL API key", "Get a key from your account on deepl.com.", Prefs.deepLKey) { Prefs.deepLKey = it }
            Service.GOOGLE -> secret("Google API key", "In Google Cloud, turn on the Cloud Translation API and make an API key under Credentials. Limit the key to that API.", Prefs.googleKey) { Prefs.googleKey = it }
            Service.MICROSOFT -> {
                secret("Microsoft key", "In the Azure portal, make a Translator resource. The key is under Keys and Endpoint.", Prefs.microsoftKey) { Prefs.microsoftKey = it }
                line("Region of the key", Prefs.microsoftRegion.ifEmpty { "Global. Tap to change it" }) { ask("Region of the key", "It is shown next to the key, such as westeurope. Leave it empty for Global.", Prefs.microsoftRegion) { Prefs.microsoftRegion = it.lowercase().replace(" ", "") } }
            }
            Service.LIBRE -> {
                line("LibreTranslate server", Prefs.libreServer.ifEmpty { "Tap to add it" }) { ask("LibreTranslate server", "Such as https://libretranslate.com, or the address of your own server.", Prefs.libreServer.ifEmpty { "https://" }) { Prefs.libreServer = Address.server(it) } }
                secret("LibreTranslate API key", "Only needed when the server asks for one.", Prefs.libreKey) { Prefs.libreKey = it }
            }
            else -> {}
        }
        if (Prefs.service == Service.DEVICE) switch("Download languages over Wi-Fi only", Prefs.wifiOnly) { Prefs.wifiOnly = it }
        switch("Translate the whole folder ahead", Prefs.wholeFolder) { Prefs.wholeFolder = it }
        note("Images can be read in Japanese, Chinese, Korean, Hindi, Marathi, Nepali, and languages in Latin letters such as English, French or Vietnamese. Russian, Greek, Arabic, Hebrew and Thai can be translated to, but not read.")
        heading("Display")
        choice("Images side by side", listOf("1", "2", "3"), Prefs.side - 1) { Prefs.side = it + 1 }
        switch("Capital letters in the translation, as in comics", Prefs.capitals) { Prefs.capitals = it }
        heading("Websites")
        line("Clear website data", "Visited sites, cookies and translated images") {
            dialog().setTitle("Clear website data?").setMessage("This also signs you out of websites in this app. Your folders are not touched.")
                .setPositiveButton("Clear") { _, _ ->
                    Prefs.recentPages = ""; WebPictures.clear()
                    android.webkit.CookieManager.getInstance().removeAllCookies(null); android.webkit.WebStorage.getInstance().deleteAllData()
                    android.webkit.WebView(this).apply { clearCache(true); destroy() }
                    android.widget.Toast.makeText(this, "Website data was cleared.", android.widget.Toast.LENGTH_SHORT).show()
                }.setNegativeButton("Cancel", null).show()
        }
        heading("About")
        note("${getString(R.string.app_name)} ${packageManager.getPackageInfo(packageName, 0).versionName}\n\nText is read on this device, and your images are never uploaded or changed. What is read and translated is saved in a subfolder called \"${Folder.DATA}\" in the folder that you open. You can delete it at any time. Translated images of websites are kept in this app only.\n\nGoogle ML Kit, which reads the text, sends Google technical usage figures, such as the device model and how long it took. Reading itself happens on this device.\n\nThe comic lettering is Comic Neue, used under the SIL Open Font License.")
        line("Privacy policy", "What stays on this device and what is sent") { privacy() }
        note("THIS SERVICE MAY CONTAIN TRANSLATIONS POWERED BY GOOGLE. GOOGLE DISCLAIMS ALL WARRANTIES RELATED TO THE TRANSLATIONS, EXPRESS OR IMPLIED, INCLUDING ANY WARRANTIES OF ACCURACY, RELIABILITY, AND ANY IMPLIED WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.")
    }

    private fun heading(text: String) = list.addView(label(text, 13f, Theme.accent).apply { setPadding(0, dp(18), 0, dp(6)) })
    private fun note(text: String) = list.addView(label(text, 13f, Theme.dim).apply { setPadding(dp(4), dp(4), dp(4), dp(8)) })
    private fun add(view: View) = list.addView(view, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(0, 0, 0, dp(6)) })

    private fun line(name: String, value: String, click: () -> Unit) = add(column(label(name, 15f), label(value, 13f, Theme.dim)).apply { background = pressable(Theme.card); pad(14, 11); isFocusable = true; setOnClickListener { click() } })

    private fun choice(name: String, values: List<String>, chosen: Int, pick: (Int) -> Unit) = line(name, values.getOrElse(chosen) { values[0] }) {
        dialog().setTitle(name).setSingleChoiceItems(values.toTypedArray(), chosen) { d, i -> pick(i); d.dismiss(); fill() }.show()
    }

    @Suppress("UseSwitchCompatOrMaterialCode")
    private fun switch(name: String, on: Boolean, change: (Boolean) -> Unit) = add(Switch(this).apply {
        text = name; setTextColor(Theme.text); textSize = 15f; isChecked = on; background = pressable(Theme.card); pad(14, 13)
        setOnCheckedChangeListener { _, v -> change(v) }
    })

    private fun privacy() {
        val text = assets.open("privacy.txt").use { it.readBytes().decodeToString() }.replace("{app}", getString(R.string.app_name))
            .replace("{developer}", getString(R.string.developer).ifEmpty { "the developer named on its Google Play page" }).replace("{contact}", getString(R.string.contact).ifEmpty { "the e-mail address on that page" })
        dialog().setTitle("Privacy policy").setMessage(text).setPositiveButton("Close", null).show()
    }

    /** Another service may lack the languages that are chosen now. */
    private fun choose(service: Service) {
        val target = Prefs.target; val source = Prefs.source
        Prefs.service = service
        val lost = ArrayList<String>()
        if (target.on(service) == null) { lost.add("${service.title} does not have ${target.name}. English is used now."); Prefs.targetCode = "en" }
        if (source.isNotEmpty() && Language.sources(service).none { it.first == source }) { lost.add("${service.title} does not have ${Language.of(source)?.name}. The language in the images is automatic now."); Prefs.source = "" }
        if (lost.isNotEmpty()) dialog().setMessage(lost.joinToString("\n\n")).setPositiveButton("OK", null).show()
    }

    private fun secret(name: String, help: String, value: String, save: (String) -> Unit) =
        line(name, if (value.isEmpty()) "Tap to add it" else "Ends in " + value.takeLast(4)) { ask(name, "$help It is kept in this app only.", value, save) }

    private fun ask(name: String, help: String, value: String, save: (String) -> Unit) {
        val field = EditText(this).apply { setText(value); inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD; isSingleLine = true; hint = name }
        dialog().setTitle(name).setMessage(help)
            .setView(FrameLayout(this).apply { pad(20, 4); addView(field) })
            .setPositiveButton("Save") { _, _ -> save(field.text.toString().trim()); fill() }.setNegativeButton("Cancel", null).show()
    }
}
