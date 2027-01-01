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
/// Checks of reading sound effects. Without arguments, nothing outside this program is needed.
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
        if (args.Length > 0) return Pages(args).GetAwaiter().GetResult();
        Words(); Merging(); Answers(); Translating().GetAwaiter().GetResult(); Saving().GetAwaiter().GetResult(); Offline().GetAwaiter().GetResult();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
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
