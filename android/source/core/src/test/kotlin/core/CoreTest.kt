package core

import java.awt.Color
import java.awt.Font
import java.awt.RenderingHints
import java.awt.font.FontRenderContext
import java.awt.geom.Ellipse2D
import java.awt.image.BufferedImage
import java.io.File
import javax.imageio.ImageIO
import kotlin.coroutines.Continuation
import kotlin.coroutines.EmptyCoroutineContext
import kotlin.coroutines.startCoroutine
import kotlin.test.*

class CoreTest {
    private val cjk = Font("Noto Sans CJK JP", Font.BOLD, 34)
    private val comic = Font.createFont(Font.TRUETYPE_FONT, File("../app/src/main/res/font/comic_neue_bold.ttf"))
    private val context = FontRenderContext(null, true, true)
    private val out = File("build/pictures").apply { mkdirs() }

    private fun <T> run(f: suspend () -> T): T {
        var r: Result<T>? = null
        f.startCoroutine(Continuation(EmptyCoroutineContext) { r = it })
        return r!!.getOrThrow()
    }

    private fun page(w: Int, h: Int, draw: java.awt.Graphics2D.() -> Unit): BufferedImage {
        val b = BufferedImage(w, h, BufferedImage.TYPE_INT_RGB)
        b.createGraphics().apply {
            setRenderingHint(RenderingHints.KEY_ANTIALIASING, RenderingHints.VALUE_ANTIALIAS_ON)
            setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING, RenderingHints.VALUE_TEXT_ANTIALIAS_ON)
            color = Color.WHITE; fillRect(0, 0, w, h); draw()
        }
        return b
    }
    private fun picture(b: BufferedImage) = Picture(b.width, b.height, b.getRGB(0, 0, b.width, b.height, null, 0, b.width))

    /** Draws columns from right to left and returns where they are. */
    private fun java.awt.Graphics2D.columns(right: Int, top: Int, vararg texts: String): List<TextLine> {
        font = cjk; color = Color.BLACK
        return texts.mapIndexed { n, t ->
            val x = right - (n + 1) * 44
            t.forEachIndexed { i, c -> drawString(c.toString(), x, top + 31 + i * 36) }
            TextLine(t, Box(x.toFloat(), top.toFloat(), x + 34f, top + t.length * 36f))
        }
    }
    private fun java.awt.Graphics2D.bubble(x: Double, y: Double, w: Double, h: Double) {
        val s = Ellipse2D.Double(x, y, w, h); color = Color.WHITE; fill(s); color = Color.BLACK; stroke = java.awt.BasicStroke(4f); draw(s)
    }

    private fun face(text: String) = if (text.any { TextTools.isCjk(it) || TextTools.isHangul(it) }) cjk else comic

    private fun render(b: BufferedImage, blocks: List<TextBlock>, texts: List<String>, name: String): Overlay.Result {
        val r = Overlay.plan(picture(b), blocks, texts, java.util.Locale.ENGLISH) { text -> val face = face(text); { s -> face.deriveFont(100f).getStringBounds(s, context).width.toFloat() / 100 } }
        val o = BufferedImage(b.width, b.height, BufferedImage.TYPE_INT_RGB)
        o.setRGB(0, 0, b.width, b.height, r.pixels, 0, b.width)
        o.createGraphics().apply {
            setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING, RenderingHints.VALUE_TEXT_ANTIALIAS_ON)
            for (p in r.patches) { color = Color(p.color); fill(java.awt.geom.RoundRectangle2D.Float(p.box.left, p.box.top, p.box.width, p.box.height, p.round * 2, p.round * 2)) }
            for (w in r.words) {
                font = face(w.lettering.lines.joinToString("") { it.text }).deriveFont(w.lettering.size); color = Color(w.color)
                val m = font.getLineMetrics("X", context)
                fun put(text: String, x: Float, y: Float, turned: Boolean) {
                    val before = transform
                    if (turned) rotate(Math.PI / 2, x.toDouble(), y.toDouble())
                    drawString(text, x - font.getStringBounds(text, context).width.toFloat() / 2, y + (m.ascent - m.descent) / 2); transform = before
                }
                for (l in w.lettering.lines) {
                    if (w.lettering.stand != Stand.STACKED) { put(l.text, l.x, l.y, w.lettering.stand == Stand.TURNED); continue }
                    val cells = Lettering.cells(l.text).map { it to Lettering.length(it) { s -> font.getStringBounds(s, context).width.toFloat() / font.size2D } * font.size2D }
                    var y = l.y - cells.map { it.second }.sum() / 2
                    for ((c, n) in cells) { val move = if (Lettering.stops(c)) font.size2D * 0.55f else 0f; put(c, l.x + move, y + n / 2 - move, Lettering.turns(c)); y += n }
                }
            }
        }
        ImageIO.write(o, "png", File(out, "$name.png"))
        return r
    }

    @Test fun bubbleKeepsItsShapeAndHoldsTheText() {
        var lines = emptyList<TextLine>()
        var gray = emptyList<TextLine>()
        val b = page(700, 900) {
            paint = java.awt.GradientPaint(0f, 0f, Color(90, 120, 170), 700f, 900f, Color(150, 200, 110)); fillRect(0, 0, 700, 900)
            bubble(380.0, 60.0, 260.0, 380.0); lines = columns(590, 130, "今日はとても", "天気がいい", "ですね")
            gray = columns(200, 600, "突然の", "雨だ")
        }
        ImageIO.write(b, "png", File(out, "bubble-before.png"))
        val blocks = TextTools.toBlocks(lines + gray)
        assertEquals(listOf("今日はとても天気がいいですね", "突然の雨だ"), blocks.map { it.text })
        val r = render(b, blocks, listOf("The weather is really nice today, isn't it?", "Sudden rain!"), "bubble-after")
        assertEquals(2, r.words.size)
        assertEquals("THE WEATHER IS REALLY NICE TODAY, ISN'T IT?", r.words[0].lettering.lines.joinToString(" ") { it.text })
        // The old letters are gone and the outline is still there.
        val inside = Box(440f, 130f, 590f, 350f).round()
        for (y in inside.top until inside.bottom) for (x in inside.left until inside.right) assertTrue(light(r.pixels[y * 700 + x]) > 240, "$x,$y")
        assertTrue(light(r.pixels[250 * 700 + 380]) < 60)
        for (l in r.words[0].lettering.lines) assertTrue(l.y > 60 && l.y < 440)
    }

    @Test fun columnsStayColumns() {
        val found = ArrayList<TextLine>()
        val b = page(900, 1000) {
            paint = java.awt.GradientPaint(0f, 0f, Color(90, 120, 170), 900f, 1000f, Color(150, 200, 110)); fillRect(0, 0, 900, 1000)
            color = Color(60, 70, 90); for (i in 0..40) drawLine(0, i * 25, 900, i * 25 - 140)
            color = Color.WHITE; fillRect(0, 0, 200, 1000)
            bubble(300.0, 40.0, 280.0, 300.0); found += columns(510, 110, "\u4eca\u65e5\u306f\u3068", "\u5929\u6c17\u304c", "\u3044\u3044\u306d")
            bubble(640.0, 40.0, 110.0, 620.0); found += columns(717, 140, "\u6614\u3005\u3042\u308b\u6240\u306b\u304a\u3058\u3044\u3055\u3093")
            found += columns(130, 120, "\u305d\u306e\u591c\u306f\u3068\u3066\u3082\u9759\u304b\u3060\u3063\u305f\u3068\u3044\u3046")
            found += columns(850, 150, "\u8ab0\u3082\u77e5\u3089\u306a\u3044\u79d8\u5bc6\u306e\u8a71")
            found += columns(520, 500, "\u9060\u3044\u6751\u306e\u7269\u8a9e", "\u306f\u3058\u307e\u308a\u307e\u3059")
        }
        ImageIO.write(b, "png", File(out, "columns-before.png"))
        val blocks = TextTools.toBlocks(found)
        assertEquals(5, blocks.size, blocks.joinToString { it.text })
        fun of(part: String) = blocks.indexOfFirst { part in it.text }
        val order = listOf("\u5929\u6c17", "\u6614", "\u9759", "\u79d8\u5bc6", "\u6751").map(::of)
        fun texts(vararg t: String) = blocks.indices.map { t[order.indexOf(it)] }
        val en = render(b, blocks, texts("Nice weather today, isn't it?", "Once upon a time there was an old man", "That night was said to be very quiet", "A secret that nobody knows", "The story of a faraway village begins"), "columns-en")
        assertEquals(listOf(Stand.LEVEL, Stand.TURNED, Stand.TURNED, Stand.TURNED, Stand.TURNED), order.map { en.words[it].lettering.stand })
        for (i in order.drop(1)) for (l in en.words[i].lettering.lines) assertTrue(l.x > blocks[i].box.left - 20 && l.x < blocks[i].box.right + 20)
        val zh = render(b, blocks, texts("\u4eca\u5929\u5929\u6c14\u771f\u597d\uff0c\u5bf9\u5427\uff1f", "\u5f88\u4e45\u4ee5\u524d\uff0c\u6709\u4e00\u4f4d\u8001\u4eba\u3002", "\u636e\u8bf4\u90a3\u4e2a\u591c\u665a\u2026\u2026\u975e\u5e38\u5b89\u9759", "\u65e0\u4eba\u77e5\u6653\u7684\u300c\u79d8\u5bc6\u300d", "\u8fdc\u65b9 DVD \u6751\u5e84\u7684\u6545\u4e8b\u5f00\u59cb\u4e86"), "columns-zh")
        assertTrue(zh.words.all { it.lettering.stand == Stand.STACKED })
        assertEquals(listOf("\u4f60", "\uff01", "DVD", "\u597d"), Lettering.cells("\u4f60\uff01DVD\u597d"))
    }

    @Test fun twoTextsInOneBubbleStayApart() {
        var a = emptyList<TextLine>(); var c = emptyList<TextLine>()
        val b = page(700, 500) { color = Color.GRAY; fillRect(0, 0, 700, 500); bubble(60.0, 40.0, 580.0, 420.0); a = columns(540, 130, "そうだね", "本当に"); c = columns(260, 200, "はい", "元気") }
        val r = render(b, TextTools.toBlocks(a + c), listOf("Yes, that is true", "I am fine"), "two-after")
        val right = r.words[0].lettering.lines; val left = r.words[1].lettering.lines
        assertTrue(left.maxOf { it.x } < right.minOf { it.x })
    }

    /** Stands in for the reader on the phone, which does not run here. */
    private fun tesseract(p: Picture, language: String): List<TextLine> {
        val f = File.createTempFile("ocr", ".png")
        val b = BufferedImage(p.width, p.height, BufferedImage.TYPE_INT_RGB).also { it.setRGB(0, 0, p.width, p.height, p.data, 0, p.width) }
        ImageIO.write(b, "png", f)
        val code = mapOf("ja" to "jpn", "ko" to "kor", "zh" to "chi_sim")[language]
        val t = ProcessBuilder("tesseract", f.path, "-", "-l", code, "--psm", "6", "tsv").redirectError(ProcessBuilder.Redirect.DISCARD).start().inputStream.bufferedReader().readLines()
        f.delete()
        return t.drop(1).map { it.split("\t") }.filter { it.size == 12 && it[0] == "5" && it[11].isNotBlank() }.groupBy { it.subList(1, 5) }.values.map { words ->
            TextLine(words.joinToString(" ") { it[11] }, Box(words.minOf { it[6].toFloat() }, words.minOf { it[7].toFloat() }, words.maxOf { it[6].toFloat() + it[8].toFloat() }, words.maxOf { it[7].toFloat() + it[9].toFloat() }))
        }
    }

    @Test fun areaWithColumnsIsReadAsLines() {
        val b = page(700, 500) { bubble(380.0, 20.0, 260.0, 440.0); columns(590, 100, "今日はとても", "天気がいい", "ですね") }
        val r = run { AreaReader.read(picture(b), Rect(400, 60, 620, 400), listOf("ja"), "ja") { p, l -> tesseract(p, l) } }
        println("read: " + r?.blocks?.map { it.text })
        assertTrue(AreaReader.alike(r!!.blocks.joinToString("") { it.text }, "今日はとても天気がいいですね") > 0.7)
        assertTrue(r.blocks.single().box.left > 440 && r.blocks.single().box.right < 600)
    }

    @Test fun singleCharactersBecomeAColumnAndLongStripsAreReadInParts() {
        val asked = ArrayList<Int>()
        val r = run { PageReader.read(Picture(500, 4000).also { it.data.fill(WHITE) }, listOf("zh")) { p, _ -> asked.add(p.height); if (asked.size == 1) "你好吗".mapIndexed { i, c -> TextLine(c.toString(), Box(100f, 100f + 40 * i, 136f, 136f + 40 * i)) } else emptyList() } }
        assertTrue(asked.size > 4 && asked.all { it <= 800 || it < 4000 })
        assertEquals("你好吗", r.blocks.single().text)
    }

    @Test fun languages() {
        assertEquals(1, TextTools.pickBest(listOf("zh" to "今日天気", "ja" to "今日はとても天気がいい", "ko" to "")))
        assertEquals(0, TextTools.pickBest(listOf("zh" to "你好吗我很好", "ja" to "你好我很好", "ko" to "")))
        assertEquals(2, TextTools.pickBest(listOf("zh" to "오", "ja" to "ロ스", "ko" to "오늘은 날씨가 정말 좋네요")))
        assertEquals("zh-TW", TextTools.guessLanguage("這個", "zh"))
        assertNull(TextTools.guessLanguage("Hello", "ja"))
        assertEquals(listOf("p1", "p2", "p10"), listOf("p10", "p2", "p1").sortedWith(TextTools.byName))
        assertTrue(TextTools.splitByBytes("今日は。".repeat(100), 480).all { it.toByteArray().size <= 480 })
    }

    @Test fun retriedPartReplacesWhatWasThere() {
        fun b(t: String, y: Float) = TextBlock(t, listOf(TextLine(t, Box(0f, y, 100f, y + 20)))) to t
        val m = PageReader.merge(listOf(b("a", 0f), b("b", 100f), b("c", 200f)), listOf(b("B", 102f)), Rect(0, 90, 120, 130))
        assertEquals(listOf("a", "B", "c"), m.map { it.second })
    }

    @Test fun otherLanguages() {
        assertEquals("Hello, I am here! Who are you?", TextTools.calm("HELLO, I AM HERE! WHO ARE YOU?", "en"))
        assertEquals("Ok Bob", TextTools.calm("Ok Bob", "en"))
        assertEquals("Il \u00e9tait l\u00e0.", TextTools.calm("IL \u00c9TAIT L\u00c0.", "fr"))
        assertEquals("fr", TextTools.guessLanguage("Bonjour", "fr")); assertEquals(null, TextTools.guessLanguage("Bonjour", "ja")); assertEquals(null, TextTools.guessLanguage("Bonjour", TextTools.LATIN))
        assertEquals("mr", TextTools.guessLanguage("\u0928\u092e\u0938\u094d\u0915\u093e\u0930", "mr")); assertEquals("ja", TextTools.guessLanguage("\u3053\u3093\u306b\u3061\u306f", "fr"))
        assertEquals("TRANSLATION", TextTools.join("TRANS-", "LATION"))

        // Which readers are used: the Latin one only when the eastern ones find nothing of their own.
        fun pageOf(texts: Map<String, String>, likely: String? = null): Pair<Reading, List<String>> {
            val asked = ArrayList<String>()
            val r = run { PageReader.read(Picture(200, 200), listOf("ja", "zh", "ko", TextTools.LATIN, "hi"), likely, { "bonjour" in it }) { _, l -> asked.add(l); listOfNotNull(texts[l]?.let { TextLine(it, Box(10f, 10f, 190f, 30f)) }) } }
            return r to asked
        }
        val french = mapOf("ja" to "bonjour tout Ie", "zh" to "bonjour tout", "ko" to "bonjour", TextTools.LATIN to "bonjour tout le monde ici", "hi" to "bonjour")
        assertEquals(TextTools.LATIN, pageOf(french).first.language)
        assertEquals(listOf(TextTools.LATIN), pageOf(french, TextTools.LATIN).second)
        val japanese = mapOf("ja" to "\u3053\u3093\u306b\u3061\u306f", "zh" to "\u4e8c\u4e00", TextTools.LATIN to "ZhIc lt")
        assertEquals("ja" to listOf("ja", "zh", "ko"), pageOf(japanese).let { it.first.language to it.second })
        assertEquals("ja", pageOf(japanese, TextTools.LATIN).first.language)
        val hindi = mapOf("ja" to "faI", "zh" to "fHT", TextTools.LATIN to "fat Hr", "hi" to "\u0928\u092e\u0938\u094d\u0924\u0947 \u0926\u094b\u0938\u094d\u0924")
        assertEquals("hi", pageOf(hindi).first.language)
        // A few characters that the Chinese reader sees in Hindi do not decide it.
        assertEquals("hi", pageOf(hindi + ("zh" to "\u53ef\u5bf9\u8a08?")).first.language)
        assertEquals("zh", pageOf(mapOf("zh" to "\u4f60\u597d\u5417", TextTools.LATIN to "fRF OG iPG xE")).first.language)

        // Thai has no spaces, and is still put on several lines.
        val thai = Lettering.fit(Box(0f, 0f, 120f, 120f), "\u0e27\u0e31\u0e19\u0e19\u0e35\u0e49\u0e2d\u0e32\u0e01\u0e32\u0e28\u0e14\u0e35\u0e21\u0e32\u0e01", 30f, 8f) { it.length * 0.6f }!!
        assertTrue(thai.lines.size > 1 && thai.size > 15f)
    }

    @Test fun webAddresses() {
        assertEquals("https://example.com/a?b=1", Address.typed(" example.com/a?b=1 "))
        assertEquals("http://x.org", Address.typed("http://x.org"))
        assertEquals("https://10.0.2.2:80/a", Address.typed("10.0.2.2:80/a"))
        assertEquals("https://www.google.com/search?q=one+piece+ch.+5", Address.typed("one piece ch. 5"))
        assertEquals(null, Address.typed(" "))
        assertEquals("https://a.com/x", Address.shared("Title\nhttps://a.com/x."))
        assertEquals(null, Address.shared("no link"))
        assertEquals(listOf("", "https://a.com", "http://10.0.0.5:5000", "https://a.com"), listOf("https://", "a.com/", "http://10.0.0.5:5000/translate", "http://a.com").map(Address::server))
        assertEquals("example.com", Address.host("https://www.example.com/a"))
        assertTrue(Address.sameSite("img.comics.com", "www.comics.com"))
        assertFalse(Address.sameSite("a.co.uk", "b.co.uk"))
        assertFalse(Address.sameSite("comics.com", "comics.net"))
    }

    @Test fun aPageIsDrawnQuickly() {
        val lines = ArrayList<TextLine>()
        val b = page(1000, 1400) {
            paint = java.awt.GradientPaint(0f, 0f, Color(150, 170, 210), 0f, 1400f, Color(210, 170, 130)); fillRect(0, 0, 1000, 1400)
            bubble(640.0, 60.0, 300.0, 420.0); lines += columns(870, 140, "今日はとても", "天気がいい", "ですね")
            bubble(80.0, 120.0, 250.0, 350.0); lines += columns(262, 190, "一緒に散歩", "しませんか")
            bubble(560.0, 880.0, 370.0, 420.0); lines += columns(835, 960, "早く逃げろ！", "あいつが来る")
            lines += columns(300, 950, "静かな夜だった")
        }
        val blocks = TextTools.toBlocks(lines)
        repeat(4) {
            val start = System.nanoTime()
            render(b, blocks, blocks.map { "Run away quickly, he is coming" }, "page-after")
            println("drawn in ${(System.nanoTime() - start) / 1000000} ms")
        }
    }
}
