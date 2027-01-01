using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ImageTranslate;

/// <summary>
/// Checks of sound effects, their style, and LibreTranslate on this computer. Without arguments, nothing outside this program is needed.
/// With --libre and the folder of an installed LibreTranslate, it is started and translates.
/// With the paths of images, each is read, translated and drawn with Windows, LM Studio and the graphics card; the result goes beside it.
/// </summary>
static class Tests
{
    static int _failed, _passed;
    static void Check(string name, bool good) { if (good) _passed++; else { _failed++; Console.WriteLine("FAILED  " + name); } }
    static void Same(string name, object got, object wanted) { Check(name + ": got \"" + got + "\", wanted \"" + wanted + "\"", Equals(got, wanted)); }

    /// <summary>Stands in for a translation service, and remembers what was sent.</summary>
    sealed class Service : ITranslator
    {
        public readonly List<string> Sent = new List<string>();
        public Task<List<string>> TranslateAsync(IList<string> texts, string language, TargetLanguage target, CancellationToken cancel) { Sent.AddRange(texts); return Task.FromResult(texts.Select(t => "Spoken words").ToList()); }
    }

    sealed class Reader : IEffectReader
    {
        public bool Down, NoTranslations; public int Looked; public List<string> Asked = new List<string>();
        public string Id => "test";
        public Task<List<TextBlock>> FindAsync(byte[] image, CancellationToken cancel)
        {
            Looked++;
            if (Down) throw new EffectsException("LM Studio is not running.");
            return Task.FromResult(new List<TextBlock> { SoundEffects.Block("ズズズ", new Rectangle(200, 200, 100, 60)) });
        }
        public Task<KeyValuePair<string, bool>> ReadAreaAsync(byte[] image, Rectangle area, CancellationToken cancel) => Task.FromResult(new KeyValuePair<string, bool>("バン", true));
        public Task<List<string>> TranslateAsync(IList<string> effects, TargetLanguage target, CancellationToken cancel)
        {
            if (NoTranslations) throw new EffectsException("no");
            Asked.AddRange(effects); return Task.FromResult(effects.Select(e => "SLURP").ToList());
        }
    }

    sealed class Ocr : IOcr
    {
        public int Read;
        public List<OcrLanguage> Languages() => new List<OcrLanguage>();
        public Task<byte[]> LoadAsync(byte[] image, CancellationToken cancel) => Task.FromResult(image);
        public Task<byte[]> ThumbnailAsync(byte[] image, int size, CancellationToken cancel) => Task.FromResult(image);
        public Task<OcrOutput> ReadAsync(byte[] image, string language, Action<byte[]> loaded, CancellationToken cancel)
        {
            Read++; loaded(image);
            return Task.FromResult(new OcrOutput { Image = image, Language = "ja", Blocks = new List<TextBlock> { Spoken("こんにちは、元気ですか", new Rectangle(10, 10, 180, 30)) } });
        }
        public Task<OcrOutput> ReadAreaAsync(byte[] image, Rectangle area, string language, string expected, CancellationToken cancel) => ReadAsync(image, language, i => { }, cancel);
    }

    static TextBlock Spoken(string text, Rectangle box) { var b = SoundEffects.Block(text, box); b.Effect = false; return b; }

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 2 && args[0] == "--libre") { LocalLibre.Folder = args[1]; RealLibre().GetAwaiter().GetResult(); Console.WriteLine(_passed + " passed, " + _failed + " failed"); return _failed == 0 ? 0 : 1; }
        if (args.Length > 0) return Pages(args).GetAwaiter().GetResult();
        Words(); Merging(); Answers(); Looks(); Translating().GetAwaiter().GetResult(); Saving().GetAwaiter().GetResult(); Offline().GetAwaiter().GetResult(); Libre().GetAwaiter().GetResult();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    static async Task<TranslationException> Refused(Func<Task> work)
    {
        try { await work(); return null; } catch (TranslationException e) { return e; }
    }

    static async Task Libre()
    {
        string before = LocalLibre.Folder, folder = Path.Combine(Path.GetTempPath(), "MagTrad test " + Guid.NewGuid());
        var english = TargetLanguage.For("en");
        try
        {
            LocalLibre.Folder = folder;
            Same("nothing installed", string.Join(",", LocalLibre.Missing(LocalLibre.Usual, "en")), "ja,zh,zt,ko");
            Check("not installed", !LocalLibre.Installed);
            var e = await Refused(() => new LibreTranslator(LocalLibre.Address, "").TranslateAsync(new[] { "こんにちは" }, "ja", english, CancellationToken.None));
            Check("says that it is not installed, and stops", e != null && e.LimitReached && e.Message.Contains("not installed") && e.Missing.Single() == "ja");

            Directory.CreateDirectory(Path.Combine(folder, "env", "Scripts"));
            File.WriteAllText(Path.Combine(folder, "languages.txt"), "ja en\nzh en");
            Same("languages without the program", LocalLibre.Missing(new[] { "ja" }, "en").Count, 1);
            File.WriteAllText(Path.Combine(folder, "env", "Scripts", "pythonw.exe"), "not a program");
            Check("installed", LocalLibre.Installed);
            Same("nothing missing", LocalLibre.Missing(new[] { "ja", "zh", "en", null }, "en").Count, 0);
            Same("one missing", string.Join(",", LocalLibre.Missing(LocalLibre.Usual, "en")), "zt,ko");
            Same("the other way needs its own files", string.Join(",", LocalLibre.Missing(new[] { "ja" }, "fr")), "fr");
            Same("to the same language", string.Join(",", LocalLibre.Missing(new[] { "ja" }, "ja")), "ja");
            Same("names", LocalLibre.Names(new[] { "zt", "ko" }), "Chinese (Traditional), Korean");
            e = await Refused(() => new LibreTranslator(LocalLibre.Address, "").TranslateAsync(new[] { "안녕하세요" }, "ko", english, CancellationToken.None));
            Check("says which language it lacks", e != null && e.Message.Contains("Korean") && e.Missing.Single() == "ko");
            e = await Refused(() => new LibreTranslator(LocalLibre.Address, "").TranslateAsync(new[] { "こんにちは" }, "ja", english, CancellationToken.None));
            Check("a program that does not start", e != null && e.LimitReached && e.Missing == null && e.Message.Contains("could not be started"));
        }
        finally { LocalLibre.Folder = before; if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        Check("chosen", LocalLibre.Chosen(new Settings { Service = "LibreTranslate", LibreAddress = LocalLibre.Address }));
        Check("another server", !LocalLibre.Chosen(new Settings { Service = "LibreTranslate", LibreAddress = "localhost:5000" }));
        Check("another service", !LocalLibre.Chosen(new Settings { Service = "DeepL", LibreAddress = LocalLibre.Address }));
    }

    static async Task RealLibre()
    {
        var english = TargetLanguage.For("en");
        Func<string[], string, Task<List<string>>> translate = (texts, tag) => new LibreTranslator(LocalLibre.Address, "").TranslateAsync(texts, tag, english, CancellationToken.None);
        var time = Stopwatch.StartNew();
        // Two at once, as two images would be: only one server may be started.
        var both = await Task.WhenAll(translate(new[] { "何だと？！", "早く逃げろ！" }, "ja"), translate(new[] { "快跑！敌人来了！", "我绝对不会放弃。" }, "zh-Hans"));
        Console.WriteLine("  started and translated in " + time.ElapsedMilliseconds + " ms");
        foreach (var text in both.SelectMany(t => t)) Console.WriteLine("  " + text);
        Check("punctuation stays", both[0][0].EndsWith("?") && both[1][1].EndsWith("."));
        Check("the right order", both[1][0].Contains("enemy") && both[1][1].Contains("give up"));
        time.Restart();
        var many = await translate(Enumerable.Range(0, 60).Select(n => "你到底是谁？" + n).ToArray(), "zh-Hans");
        Console.WriteLine("  60 texts in " + time.ElapsedMilliseconds + " ms");
        Same("all texts", many.Count, 60);
        string log; using (var file = new StreamReader(new FileStream(Path.Combine(LocalLibre.Folder, "log.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) log = file.ReadToEnd();
        Check("no text in the log", !log.Contains("敌人") && !log.Contains("enemy"));
        // It is left running, to see that it does not keep this program's output open. It ends when the list of languages changes.
    }

    static void Words()
    {
        foreach (var w in new Dictionary<string, string> { { "ドドド", "RUMBLE" }, { "ゴゴゴゴ", "RUMBLE" }, { "どきどき", "BA-DUMP" }, { "バーン！", "BAM!" }, { "シーーン", "SILENCE" }, { "ガシャーン", "CRASH" }, { "砰！", "BANG!" }, { "쾅!", "BOOM!" }, { "두근두근", "BA-DUMP" }, { "ざわ…ざわ…", "MURMUR" } })
            Same(w.Key, SoundEffects.English(w.Key), w.Value);
        Same("unknown", SoundEffects.English("ズズズ"), null);
        Same("no letters", SoundEffects.English("！！"), null);
        Check("the same script", SoundEffects.IsBetter("ガシャーン", "ガシャン"));
        Check("another script", !SoundEffects.IsBetter("KRAK!", "쿵！"));
        Check("an explanation", !SoundEffects.IsBetter("バンという音がこのコマに描かれています", "バン"));
        Check("nothing", !SoundEffects.IsBetter("", "バン"));
    }

    static void Merging()
    {
        Func<TextBlock[], OcrOutput> reading = b => new OcrOutput { Blocks = b.ToList(), Language = "ja" };
        var effect = new[] { SoundEffects.Block("ドン", new Rectangle(100, 100, 200, 100)) };
        var r = reading(new[] { Spoken("卜ソ", new Rectangle(110, 110, 150, 80)) }); SoundEffects.Merge(r, effect);
        Check("a misread effect is replaced", r.Blocks.Count == 1 && r.Blocks[0].Effect);
        r = reading(new[] { Spoken("今日はとても静かな夜ですね", new Rectangle(110, 110, 150, 80)) }); SoundEffects.Merge(r, effect);
        Check("speech stays", r.Blocks.Count == 1 && !r.Blocks[0].Effect);
        r = reading(new[] { Spoken("はい", new Rectangle(500, 500, 50, 30)) }); SoundEffects.Merge(r, effect);
        Check("text elsewhere stays", r.Blocks.Count == 2);
        r = new OcrOutput(); SoundEffects.Merge(r, new[] { SoundEffects.Block("쾅", new Rectangle(0, 0, 50, 50)) });
        Same("language of a page with only effects", r.Language, "ko");
        r = reading(new[] { Spoken("はい", new Rectangle(0, 0, 50, 30)) }); SoundEffects.Choose(r, new Rectangle(0, 0, 90, 90), new KeyValuePair<string, bool>("バン", true));
        Check("a chosen area with an effect", r.Blocks.Single().Effect && r.Blocks[0].Right == 90);
        r = reading(new[] { Spoken("はい", new Rectangle(0, 0, 50, 30)) }); SoundEffects.Choose(r, new Rectangle(0, 0, 90, 90), new KeyValuePair<string, bool>("はい。", false));
        Check("a chosen area with speech", r.Blocks.Single().Text == "はい" && !r.Blocks[0].Effect);
    }

    static void Answers()
    {
        Same("in a wrapper", LocalAi.Objects("```json\n{\"effects\":[{\"text\":\"バン\",\"box\":[1,2,3,4]},{\"text\":\"ドン\",\"box\":[1,2,3,4]}]}\n```").Count, 2);
        Same("cut off", LocalAi.Objects("[{\"text\":\"バン\",\"box\":[1,2,3,4]},{\"text\":\"ド").Count, 1);
        Same("only words", LocalAi.Objects("There are no sound effects.").Count, 0);
        Same("a normal page", LocalAi.Tiles(1000, 1400).Count, 1);
        var tiles = LocalAi.Tiles(800, 12000);
        Check("a long strip is covered", tiles[0].Top == 0 && tiles.Last().Bottom == 12000 && Enumerable.Range(1, tiles.Count - 1).All(i => tiles[i].Top < tiles[i - 1].Bottom));
    }

    static async Task Translating()
    {
        var texts = new[] { "こんにちは", "ドドド", "ズズズ", "BOOM!" }; var effects = new[] { false, true, true, true };
        var service = new Service(); var reader = new Reader();
        var all = await SoundEffects.TranslateAsync(texts, effects, "ja", TargetLanguage.For("en"), service, reader, null, CancellationToken.None);
        Same("each by its own way", string.Join("|", all), "Spoken words|RUMBLE|SLURP|BOOM!");
        Same("only speech is sent", string.Join("|", service.Sent), "こんにちは");
        service = new Service(); reader = new Reader { NoTranslations = true };
        all = await SoundEffects.TranslateAsync(texts, effects, "ja", TargetLanguage.For("en"), service, reader, null, CancellationToken.None);
        Same("the service steps in", all[2], "Spoken words");
        service = new Service(); reader = new Reader();
        await SoundEffects.TranslateAsync(texts, effects, "ja", TargetLanguage.For("fr"), service, reader, null, CancellationToken.None);
        Same("the meaning goes along for other languages", string.Join("|", reader.Asked), "ドドド (RUMBLE)|ズズズ|BOOM!");
    }

    static async Task Saving()
    {
        string folder = Path.Combine(Path.GetTempPath(), "MagTrad test " + Guid.NewGuid().ToString("N")), file = Path.Combine(folder, "1.png");
        Directory.CreateDirectory(folder);
        try
        {
            using (var b = new Bitmap(400, 400)) b.Save(file, ImageFormat.Png);
            var en = TargetLanguage.For("en"); var ocr = new Ocr(); var service = new Service();
            Func<string, IEffectReader, PageJob> job = (readWith, reader) => new PageJob("", file, null, readWith, en, "Test en", ocr, service, TimeSpan.Zero, reader, "plain");
            await job("plain", null).Translation;
            Same("first read", ocr.Read + "," + service.Sent.Count, "1,1");
            var down = job("with", new Reader { Down = true });
            Same("without LM Studio the rest works", (await down.Translation).Count, 1);
            Check("and says why", (await down.Reading).EffectsProblem != null);
            Same("nothing is read or sent twice", ocr.Read + "," + service.Sent.Count, "1,1");
            var up = job("with", new Reader());
            Same("effects are added later", string.Join("|", await up.Translation), "Spoken words|SLURP");
            Same("still nothing sent twice", ocr.Read + "," + service.Sent.Count, "1,1");
            var again = new Reader(); var saved = job("with", again); await saved.Translation;
            Check("saved with the effects", saved.WasSaved && again.Looked == 0 && (await saved.Reading).Blocks[1].Effect);
        }
        finally { Directory.Delete(folder, true); }
    }

    static async Task Offline()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        var ai = new LocalAi("http://127.0.0.1:" + port, null);
        string why = null;
        try { await ai.ModelsAsync(CancellationToken.None); } catch (EffectsException e) { why = e.Message; }
        Same("not running", why, "LM Studio is not running.");
        var clock = Stopwatch.StartNew();
        try { await ai.ModelsAsync(CancellationToken.None); } catch (EffectsException) { }
        Check("the next image does not wait", clock.ElapsedMilliseconds < 100);
        LocalAi.TryAgain();
    }

    // ---- The look of sound effects ----

    /// <summary>Draws a word on a striped background, and measures it.</summary>
    static EffectLook Drawn(Action<Graphics> draw, Rectangle box, int letters)
    {
        using (var page = new Bitmap(700, 400, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(page))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Color.White);
                for (int y = 10; y < 400; y += 23) g.DrawLine(Pens.Gray, 0, y, 700, y + 9);
                draw(g);
            }
            return EffectLook.Take(new Pixels(page), box, false, letters);
        }
    }

    /// <summary>A row of bars, each with its own top and bottom, with outlines from the outside to the inside.</summary>
    static void Bars(Graphics g, Func<int, float> top, Func<int, float> bottom, Color high, Color low, params KeyValuePair<Color, float>[] outlines)
    {
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        {
            for (int i = 0; i < 6; i++) { float x = 100 + i * 80; path.AddPolygon(new[] { new PointF(x, top(i)), new PointF(x + 45, top(i)), new PointF(x + 45, bottom(i)), new PointF(x, bottom(i)) }); }
            foreach (var o in outlines) using (var pen = new Pen(o.Key, o.Value * 2) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) g.DrawPath(pen, path);
            using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 90, 700, 220), high, low, 90f)) g.FillPath(fill, path);
        }
    }

    static bool Alike(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 70;

    static void Looks()
    {
        Func<Color, float, KeyValuePair<Color, float>> line = (c, w) => new KeyValuePair<Color, float>(c, w);
        var box = new Rectangle(85, 85, 480, 230);

        var look = Drawn(g => Bars(g, i => 100, i => 300, Color.Crimson, Color.Crimson, line(Color.Black, 7)), box, 6);
        Check("the colour", look != null && Alike(look.Top, Color.Crimson) && look.Top == look.Bottom);
        Check("the outline", look != null && look.Outlines.Count == 1 && Alike(look.Outlines[0].Color, Color.Black) && Math.Abs(look.Outlines[0].Width - 7) <= 2);
        look = Drawn(g => Bars(g, i => 100, i => 300, Color.Crimson, Color.Crimson, line(Color.Black, 7)), new Rectangle(105, 110, 440, 180), 6);
        Check("a box that is too small", look != null && Alike(look.Top, Color.Crimson) && look.Outlines.Count == 1 && Alike(look.Outlines[0].Color, Color.Black));
        Check("smooth edges", look != null && !look.Rough);

        look = Drawn(g => Bars(g, i => 100, i => 300, Color.White, Color.White, line(Color.Black, 6)), box, 6);
        Check("white letters on white paper", look != null && Alike(look.Top, Color.White) && look.Outlines.Count == 1 && Alike(look.Outlines[0].Color, Color.Black));

        look = Drawn(g => Bars(g, i => 100, i => 300, Color.Yellow, Color.OrangeRed, line(Color.RoyalBlue, 14), line(Color.Black, 7)), box, 6);
        Check("two outlines", look != null && look.Outlines.Count == 2 && Alike(look.Outlines[0].Color, Color.RoyalBlue) && Alike(look.Outlines[1].Color, Color.Black));
        Check("a change of colour", look != null && look.Top.G > look.Bottom.G + 60);

        look = Drawn(g => Bars(g, i => 220 - i * 24, i => 300, Color.Black, Color.Black), box, 6);
        Check("letters that grow", look != null && EffectLook.At(look.Lower, 1) - EffectLook.At(look.Upper, 1) > 1.6 * (EffectLook.At(look.Lower, 0) - EffectLook.At(look.Upper, 0)));
        using (var shape = look.Shape("CRASH", "en", 10, new Rectangle(0, 0, 700, 400)))
        {
            var b = shape.GetBounds();
            Check("the translation takes its place", Rectangle.Inflate(box, 25, 25).Contains(Rectangle.Round(b)) && b.Width > 250);
        }
        using (var shape = look.Shape("CRASH", "en", 10, new Rectangle(0, 0, 300, 400))) Check("it stays on the page", shape == null || shape.GetBounds().Right <= 300 || shape.GetBounds().Width > 294);

        look = Drawn(g => Bars(g, i => 100 + i * 20, i => 200 + i * 20, Color.Black, Color.Black), box, 6);
        Check("a slope", look != null && EffectLook.At(look.Upper, 1) - EffectLook.At(look.Upper, 0) > 70);

        Check("nothing there", Drawn(g => { }, box, 3) == null);
        Check("too small", Drawn(g => { }, new Rectangle(10, 10, 9, 9), 1) == null);
        Check("outside the page", Drawn(g => { }, new Rectangle(900, 900, 100, 100), 1) == null);
    }

    static async Task<int> Pages(string[] files)
    {
        var ocr = new WindowsOcr(); var ai = new LocalAi(null, null); var none = CancellationToken.None;
        foreach (string file in files)
        {
            var clock = Stopwatch.StartNew();
            var reading = await ocr.ReadAsync(File.ReadAllBytes(file), null, i => { }, none);
            long read = clock.ElapsedMilliseconds;
            Console.WriteLine("== " + Path.GetFileName(file) + "  Windows read: " + string.Join(" / ", reading.Blocks.Select(b => b.Text)));
            await SoundEffects.AddAsync(reading, ai, none);
            long found = clock.ElapsedMilliseconds;
            var translated = await SoundEffects.TranslateAsync(reading.Blocks.Select(b => b.Text).ToList(), reading.Blocks.Select(b => b.Effect).ToList(), reading.Language, TargetLanguage.For("en"), new Service(), ai, null, none);
            long done = clock.ElapsedMilliseconds;
            using (var drawn = Overlay.Render(reading.Image, reading.Blocks, translated, true, "en", true, GraphicsCard.Shared())) drawn.Save(Path.ChangeExtension(file, ".out.png"), ImageFormat.Png);
            for (int i = 0; i < translated.Count; i++) Console.WriteLine((reading.Blocks[i].Effect ? "  effect " : "  speech ") + reading.Blocks[i].Text + " -> " + translated[i] + "  " + SoundEffects.Box(reading.Blocks[i]));
            Console.WriteLine("  Windows " + read + " ms, effects " + (found - read) + " ms, translating " + (done - found) + " ms, drawing " + (clock.ElapsedMilliseconds - done) + " ms on " + GraphicsCard.Device + ". " + reading.EffectsProblem + GraphicsCard.Problem);
        }
        return 0;
    }
}
