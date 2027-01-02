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
/// Checks of sound effects, their style, the second service, and LibreTranslate on this computer. Without arguments, nothing outside this program is needed.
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
        public Task<OcrOutput> ReadAsync(byte[] image, string language, string also, Action<byte[]> loaded, CancellationToken cancel)
        {
            Read++; loaded(image);
            return Task.FromResult(new OcrOutput { Image = image, Language = "ja", Blocks = new List<TextBlock> { Spoken("こんにちは、元気ですか", new Rectangle(10, 10, 180, 30)) } });
        }
        public Task<OcrOutput> ReadAreaAsync(byte[] image, Rectangle area, string language, string also, string expected, CancellationToken cancel) => ReadAsync(image, language, also, i => { }, cancel);
    }

    static TextBlock Spoken(string text, Rectangle box) { var b = SoundEffects.Block(text, box); b.Effect = false; return b; }

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 2 && args[0] == "--libre") { LocalLibre.Folder = args[1]; RealLibre().GetAwaiter().GetResult(); Console.WriteLine(_passed + " passed, " + _failed + " failed"); return _failed == 0 ? 0 : 1; }
        if (args.Length > 0) return Pages(args).GetAwaiter().GetResult();
        Words(); Merging(); Answers(); Looks(); Clearing(); Translating().GetAwaiter().GetResult(); Saving().GetAwaiter().GetResult(); Offline().GetAwaiter().GetResult(); Libre().GetAwaiter().GetResult(); Second().GetAwaiter().GetResult(); Also().GetAwaiter().GetResult(); Reworded().GetAwaiter().GetResult(); PaintedParts(); Updating().GetAwaiter().GetResult();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    static async Task<TranslationException> Refused(Func<Task> work)
    {
        try { await work(); return null; } catch (TranslationException e) { return e; }
    }

    static async Task<bool> Answers(int port)
    {
        using (var c = new TcpClient()) try { await c.ConnectAsync(IPAddress.Loopback, port); return true; } catch (SocketException) { return false; }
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
            // One that runs already, such as for MagTrad itself, answers instead.
            if (!await Answers(new Uri(LocalLibre.Address).Port))
            {
                e = await Refused(() => new LibreTranslator(LocalLibre.Address, "").TranslateAsync(new[] { "こんにちは" }, "ja", english, CancellationToken.None));
                Check("a program that does not start", e != null && e.LimitReached && e.Missing == null && e.Message.Contains("could not be started"));
            }
            else Console.WriteLine("SKIPPED  a program that does not start: LibreTranslate is running");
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

    // ---- New versions ----

    static async Task<string> Problem(Func<Task> work) { try { await work(); return null; } catch (UpdateException e) { return e.Message; } }

    static async Task Updating()
    {
        string home = Path.Combine(Path.GetTempPath(), "MagTrad update " + Guid.NewGuid().ToString("N")), app = Path.Combine(home, "app"), pack = Path.Combine(home, "pack", "MagTrad");
        string own = typeof(Updater).Assembly.Location; var version = Updater.Current; // this file has that version
        var port = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); port.Start(); string at = "http://localhost:" + ((System.Net.IPEndPoint)port.LocalEndpoint).Port; port.Stop();
        string json = ""; byte[] zip = null; int code = 200;
        try
        {
            Directory.CreateDirectory(Path.Combine(app, "fonts")); Directory.CreateDirectory(Path.Combine(app, "model")); Directory.CreateDirectory(Path.Combine(pack, "fonts")); Directory.CreateDirectory(Path.Combine(pack, "model"));
            File.WriteAllText(Path.Combine(app, "MagTrad.exe"), "old"); File.WriteAllText(Path.Combine(app, "README.txt"), "old"); File.WriteAllText(Path.Combine(app, "mine.txt"), "mine"); File.WriteAllText(Path.Combine(app, "model", "a.txt"), "model"); File.WriteAllText(Path.Combine(app, "fonts", "same.ttf"), "same");
            File.Copy(own, Path.Combine(pack, "MagTrad.exe")); File.WriteAllText(Path.Combine(pack, "README.txt"), "new"); File.WriteAllText(Path.Combine(pack, "fonts", "new.ttf"), "new"); File.WriteAllText(Path.Combine(pack, "fonts", "same.ttf"), "same"); File.WriteAllText(Path.Combine(pack, "model", "a.txt"), "other");
            string file = Path.Combine(home, "a.zip"); System.IO.Compression.ZipFile.CreateFromDirectory(pack, file, System.IO.Compression.CompressionLevel.Fastest, true); zip = File.ReadAllBytes(file);
            string hash; using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
            Func<string, string, string, string> release = (tag, url, digest) => "{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"other.zip\"},{\"name\":\"MagTrad-" + tag.TrimStart((char)118) + ".zip\",\"size\":" + zip.Length + ",\"digest\":" + digest + ",\"browser_download_url\":\"" + url + "\"}]}";
            string good = "\"sha256:" + hash + "\"", link = at + "/files/a.zip", v = "v" + version;
            using (var server = new System.Net.HttpListener())
            {
                server.Prefixes.Add(at + "/"); server.Start();
                var serving = Task.Run(() =>
                {
                    try
                    {
                        while (true)
                        {
                            var c = server.GetContext(); bool named = c.Request.UserAgent == "MagTrad";
                            var data = c.Request.Url.AbsolutePath.StartsWith("/files/") ? zip : System.Text.Encoding.UTF8.GetBytes(json);
                            c.Response.StatusCode = named ? code : 400; c.Response.OutputStream.Write(data, 0, data.Length); c.Response.Close();
                        }
                    }
                    catch (Exception e) when (e is System.Net.HttpListenerException || e is ObjectDisposedException || e is InvalidOperationException) { }
                });
                var updater = new Updater(at + "/api", at + "/files/", app, Path.Combine(home, "work")); var none = CancellationToken.None; var older = new Version(0, 9, 0);
                json = release(v, link, good);
                var found = await updater.FindAsync(older, none);
                Check("a newer version is found", found != null && found.Version == version && found.Sha256 == hash);
                Check("the same and an older one are not", await updater.FindAsync(version, none) == null && await updater.FindAsync(new Version(99, 0, 0), none) == null);
                json = release(v, "https://example.com/a.zip", good); Check("not from another place", await updater.FindAsync(older, none) == null);
                json = release(v, link, "null"); Check("not without a checksum", await updater.FindAsync(older, none) == null);
                json = release("android-1.3", link, good); Check("not another app", await updater.FindAsync(older, none) == null);
                json = "<html>"; Check("an odd answer", (await Problem(() => updater.FindAsync(older, none)))?.Contains("could not be read") == true);
                code = 404; Check("nothing published", (await Problem(() => updater.FindAsync(older, none)))?.Contains("published") == true); code = 200;

                Func<bool> old = () => File.ReadAllText(Path.Combine(app, "MagTrad.exe")) == "old" && File.ReadAllText(Path.Combine(app, "README.txt")) == "old" && !File.Exists(Path.Combine(app, "fonts", "new.ttf")) && Directory.GetFiles(app).Length == 3;
                found.Sha256 = new string((char)48, 64); Check("a changed download is refused", (await Problem(() => updater.InstallAsync(found, null, none)))?.Contains("damaged") == true && old()); found.Sha256 = hash;
                found.Version = new Version(99, 0, 0); Check("another program is refused", (await Problem(() => updater.InstallAsync(found, null, none)))?.Contains("is not MagTrad") == true && old()); found.Version = version;
                using (File.Open(Path.Combine(app, "README.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) Check("all goes back when a file is locked", await Problem(() => updater.InstallAsync(found, null, none)) != null);
                Check("as it was", old());
                double last = 0; Same("installed", await Problem(() => updater.InstallAsync(found, p => last = p, none)), null);
                Check("new files are there", last == 1 && File.ReadAllBytes(Path.Combine(app, "MagTrad.exe")).SequenceEqual(File.ReadAllBytes(own)) && File.ReadAllText(Path.Combine(app, "README.txt")) == "new" && File.Exists(Path.Combine(app, "fonts", "new.ttf")));
                Check("other files are left alone", File.ReadAllText(Path.Combine(app, "mine.txt")) == "mine" && File.ReadAllText(Path.Combine(app, "model", "a.txt")) == "model" && !Directory.Exists(Path.Combine(home, "work")));
                updater.Clean(); Check("the old ones are gone", Directory.GetFiles(app, "*", SearchOption.AllDirectories).All(f => !f.EndsWith("old")));
                Directory.CreateDirectory(Path.Combine(app, ".git")); File.WriteAllText(Path.Combine(app, "MagTrad.exe"), "old"); File.WriteAllText(Path.Combine(app, "README.txt"), "edited");
                await updater.InstallAsync(found, null, none); Check("the source code is left to Git", File.ReadAllText(Path.Combine(app, "README.txt")) == "edited" && new FileInfo(Path.Combine(app, "MagTrad.exe")).Length > 1000);
                server.Stop(); await serving;
                Check("not reachable", (await Problem(() => updater.FindAsync(older, none)))?.Contains("reached") == true);
            }
        }
        finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
        Same("other arguments stay", string.Join(" ", Updater.AfterUpdate(new[] { "--updated", "999999", "C:\\a b" })), "C:\\a b");
    }

    // ---- Painted sound effects ----

    static Bitmap Flat(int w, int h, Color back, Rectangle box, Color fill)
    {
        var b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(b)) using (var brush = new SolidBrush(fill)) { g.Clear(back); g.FillRectangle(brush, box); }
        return b;
    }

    static void PaintedParts()
    {
        var wide = SoundEffects.Block("ドドド", new Rectangle(100, 100, 200, 100));
        Check("a short word is painted", PaintedEffect.IsWanted(wide, "RUMBLE") && PaintedEffect.IsWanted(wide, "BA-DUMP"));
        Check("not speech, long, vertical, unchanged or in other letters", !PaintedEffect.IsWanted(Spoken("ドドド", new Rectangle(100, 100, 200, 100)), "RUMBLE") && !PaintedEffect.IsWanted(wide, "A very long sound effect") && !PaintedEffect.IsWanted(SoundEffects.Block("ゴゴゴ", new Rectangle(0, 0, 80, 300)), "RUMBLE")
            && !PaintedEffect.IsWanted(SoundEffects.Block("BOOM", new Rectangle(0, 0, 200, 100)), "BOOM") && !PaintedEffect.IsWanted(wide, "БУМ"));
        Same("the part around it stays in the image", PaintedEffect.Around(wide, new Size(320, 400)), Rectangle.FromLTRB(60, 60, 320, 240));
        var size = PaintedEffect.PaintSize(new Size(280, 180)); Check("painted in steps of 32", size.Width % 32 == 0 && size.Height % 32 == 0 && Math.Abs(size.Width * size.Height - 832 * 832) < 60000);
        Check("spelled right", PaintedEffect.IsSpelled("B A - D U M P", "BA-DUMP!") && PaintedEffect.IsSpelled("BAM", "Bam!") && !PaintedEffect.IsSpelled("R U M M B L E", "RUMBLE") && !PaintedEffect.IsSpelled("", "RUMBLE") && !PaintedEffect.IsSpelled(null, "RUMBLE"));

        var place = new Rectangle(50, 50, 200, 100); var effect = new Rectangle(100, 70, 100, 60); Rectangle changed; bool off;
        using (var page0 = Flat(400, 300, Color.White, new Rectangle(0, 0, 0, 0), Color.Black))
        using (var before = Flat(400, 200, Color.White, new Rectangle(0, 0, 0, 0), Color.Black))
        using (var after = Flat(400, 200, Color.White, new Rectangle(120, 60, 160, 80), Color.Red))
        {
            using (var cut = PaintedEffect.Cut(page0, before, after, place, effect, new Rectangle[0], out changed, out off))
            {
                Same("where the letters are", changed, new Rectangle(120, 60, 160, 80));
                Check("only what changed is kept", cut.Picture.Size == place.Size && cut.Picture.GetPixel(100, 50).ToArgb() == Color.Red.ToArgb() && cut.Picture.GetPixel(10, 10).A == 0);
                string folder = Path.Combine(Path.GetTempPath(), "MagTrad paint " + Guid.NewGuid().ToString("N")), file = Path.Combine(folder, "page.png");
                Directory.CreateDirectory(folder);
                try
                {
                    using (var page = Flat(400, 300, Color.White, new Rectangle(0, 0, 0, 0), Color.Black)) page.Save(file, ImageFormat.Png);
                    var block = SoundEffects.Block("ドド", new Rectangle(100, 90, 100, 60)); var blocks = new List<TextBlock> { block }; var texts = new[] { "BAM" }; var whole = new Size(400, 300);
                    cut.Place = PaintedEffect.Around(block, whole, true); cut.Picture = new Bitmap(cut.Picture, cut.Place.Size);
                    Check("not tried yet", !PaintedEffect.IsTried(file, block, "BAM") && PaintedEffect.Load(file, blocks, texts, whole).Count == 0);
                    Same("saved", PaintedEffect.Save(file, block, "BAM", cut), null);
                    var found = PaintedEffect.Load(file, blocks, texts, whole);
                    Check("and found again", found.Count == 1 && found[0].Place == cut.Place && PaintedEffect.IsTried(file, block, "BAM") && !PaintedEffect.IsTried(file, block, "BOOM"));
                    using (var drawn = Overlay.Render(File.ReadAllBytes(file), blocks, texts, true, "en", true, null, found))
                        Check("drawn in place of lettering", drawn.GetPixel(cut.Place.X + cut.Place.Width / 2, cut.Place.Y + cut.Place.Height / 2).R > 200 && drawn.GetPixel(cut.Place.X + cut.Place.Width / 2, cut.Place.Y + cut.Place.Height / 2).G < 60 && drawn.GetPixel(5, 5).ToArgb() == Color.White.ToArgb());
                    PaintedEffect.Save(file, block, "BOOM", null);
                    Check("one that did not work out is not tried again", PaintedEffect.IsTried(file, block, "BOOM") && PaintedEffect.Load(file, blocks, new[] { "BOOM" }, whole).Count == 0);
                    PaintedEffect.Forget(file); Check("forgotten", !PaintedEffect.IsTried(file, block, "BAM") && !PaintedEffect.IsTried(file, block, "BOOM"));
                }
                finally { Directory.Delete(folder, true); }
            }
            Check("not over other text", PaintedEffect.Cut(page0, before, after, place, new Rectangle(140, 70, 60, 60), new[] { new Rectangle(100, 70, 40, 60) }, out changed, out off) == null && !off);
            using (var long1 = Flat(400, 200, Color.White, new Rectangle(120, 60, 160, 140), Color.Red))
            {
                Check("letters that go on past the edge", PaintedEffect.Cut(page0, before, long1, place, effect, new Rectangle[0], out changed, out off) == null && off);
                using (var end = PaintedEffect.Cut(page0, before, long1, new Rectangle(50, 200, 200, 100), new Rectangle(100, 220, 100, 60), new Rectangle[0], out changed, out off)) Check("but not at the edge of the image", end != null && !off);
            }
            Check("nothing painted", PaintedEffect.Cut(page0, before, before, place, effect, new Rectangle[0], out changed, out off) == null);
        }
        Same("letters as drawn", Overlay.AsDrawn(" Bam! ", true, "en") + Overlay.AsDrawn("Bam", false, "en"), "BAM!Bam");
    }

    // ---- Rewording ----

    sealed class Writer : IReworder
    {
        public Func<string, string, string> Answer; public int Asked; public bool Gone;
        public string Id => "writer";
        public Task<List<string>> RewordAsync(byte[] image, IList<TextBlock> blocks, IList<string> drafts, TargetLanguage target, CancellationToken cancel)
        {
            if (Gone) throw new EffectsException("LM Studio is not running.");
            Asked += blocks.Count;
            return Task.FromResult(blocks.Select((b, i) => Answer(b.Text, drafts[i])).ToList());
        }
    }

    static async Task Reworded()
    {
        var en = TargetLanguage.For("en"); var none = CancellationToken.None;
        Check("a better wording", Rewording.IsUsable("Let's get out of here.", "Contact Us", "ここから出よう。", en) && Rewording.IsUsable("The weather is wonderful today.", "Good luck.", "今天的天气真好啊。", en));
        Check("not an empty, long or untranslated one", !Rewording.IsUsable("...", "Hello", "你好", en) && !Rewording.IsUsable(null, "Hello", "你好", en) && !Rewording.IsUsable(new string('a', 80), "Hello", "你好", en) && !Rewording.IsUsable("你好", "Hello", "你好。", en) && !Rewording.IsUsable("Bonjour", "Hello", "Bonjour", en));
        Check("in the script that was asked for", !Rewording.IsUsable("Hello", "Привет", "你好", TargetLanguage.For("ru")) && Rewording.IsUsable("Здравствуй", "Привет", "你好", TargetLanguage.For("ru")));
        Check("numbers stay", !Rewording.IsUsable("Meet me at four.", "See you at 3.", "3時に会おう", en) && Rewording.IsUsable("See you at three.", "See you at 3.", "3時に会おう", en) && !Rewording.IsUsable("I have 12 left.", "I have 15 left.", "あと15個", en) && Rewording.IsUsable("Meet me at 3.", "See you at 3.", "３時に会おう", en));
        Same("the name of the draft", Rewording.Draft(Rewording.SavedAs("DeepL en", "a model")) + Rewording.Draft("DeepL en") + Rewording.Draft(null), "DeepL enDeepL en");
        Same("what it is saved under", Translators.SavedAs(new Settings { Reword = true }, false) + "|" + Translators.SavedAs(new Settings(), false), "MyMemory en, reworded by automatic|MyMemory en");

        var writer = new Writer { Answer = (o, d) => d.ToUpperInvariant() };
        var blocks = new List<TextBlock> { Spoken("你好", new Rectangle(0, 0, 50, 20)), SoundEffects.Block("砰", new Rectangle(0, 50, 50, 20)), Spoken("OK", new Rectangle(0, 90, 50, 20)) };
        Same("only speech is reworded", string.Join("|", await Rewording.ApplyAsync(writer, null, blocks, new[] { "Hello", "Bang", "OK" }, en, none)) + writer.Asked, "HELLO|Bang|OK1");

        string folder = Path.Combine(Path.GetTempPath(), "MagTrad words " + Guid.NewGuid().ToString("N")), file = Path.Combine(folder, "page.png");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(file, new byte[] { 1 });
            var service = new Only { From = "ja", Answer = "hello" };
            Func<IReworder, PageJob> job = w => new PageJob("", file, null, "plain", en, w == null ? "T en" : "T en, reworded by writer", new Ocr(), service, TimeSpan.Zero, null, null, null, null, w);
            writer.Gone = true;
            var first = job(writer); var shown = await first.Translation;
            Check("without the model the draft is shown", shown.All(t => t == "hello") && first.RewordProblem == "LM Studio is not running.");
            int sent = service.Sent.Count; writer.Gone = false;
            var later = job(writer); shown = await later.Translation;
            Check("later it is reworded, and nothing is sent again", shown.Any(t => t == "HELLO") && service.Sent.Count == sent && !later.WasSaved && later.RewordProblem == null);
            int asked = writer.Asked; var again = job(writer); shown = await again.Translation;
            Check("and then it is saved", shown.Any(t => t == "HELLO") && again.WasSaved && writer.Asked == asked);
            var off = job(null); shown = await off.Translation;
            Check("switched off, the draft is still there", off.WasSaved && shown.All(t => t == "hello") && service.Sent.Count == sent);
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- A second language in the images ----

    /// <summary>Translates only from one language, and gives everything else back as it was.</summary>
    sealed class Only : ITranslator
    {
        public string From, Answer; public TranslationException Fails; public List<string> Sent = new List<string>();
        public Task<List<string>> TranslateAsync(IList<string> texts, string language, TargetLanguage target, CancellationToken cancel)
        {
            Sent.AddRange(texts);
            if (Fails != null && texts.Contains("爆発")) throw Fails;
            return Task.FromResult(texts.Select(t => t == "爆発" && From == "zh" ? t : Answer).ToList());
        }
    }

    static async Task Also()
    {
        Check("kana in a Chinese page", OtherLanguage.IsClearly("ガシャーン", "ja", "zh-Hans-CN") && OtherLanguage.IsClearly("絶対に諦めない", "ja", "zh-Hans-CN"));
        Check("Chinese that was read as Japanese", !OtherLanguage.IsClearly("姉父,清收我カ徒", "ja", "zh-Hans-CN") && !OtherLanguage.IsClearly("速把釗的力量太強大了", "ja", "zh-Hans-CN"));
        Check("Korean, and a smudge read as it", OtherLanguage.IsClearly("쾅쾅", "ko", "zh-Hans-CN") && !OtherLanguage.IsClearly("뚗¥년卜", "ko", "zh-Hans-CN"));

        var speech = Spoken("我绝对不会放弃的。", new Rectangle(100, 100, 300, 40));
        var page = new OcrOutput { Language = "zh-Hans-CN", Blocks = new List<TextBlock> { speech, Spoken("下牛下", new Rectangle(100, 300, 290, 80)) } };
        var missed = OtherLanguage.Add(page, new[] { Spoken("我絶対不会放弃的。", new Rectangle(100, 100, 300, 40)), Spoken("ドドドド", new Rectangle(100, 300, 300, 80)), Spoken("伽到底是准?", new Rectangle(600, 100, 200, 40)) }, "ja");
        Same("added in the place of what was misread", string.Join("|", page.Blocks.Select(b => b.Text + b.Effect)), "我绝对不会放弃的。False|ドドドドTrue");
        Same("the image stays Chinese", page.Language, "zh-Hans-CN");
        Same("and a missed bubble is told", missed.Single(), new Rectangle(600, 100, 200, 40));
        page = new OcrOutput { Language = "zh-Hans-CN", Blocks = new List<TextBlock> { Spoken("乙乙力、犭出弓", new Rectangle(0, 0, 200, 40)) } };
        OtherLanguage.Add(page, new[] { Spoken("ここから出よう。", new Rectangle(0, 0, 200, 40)) }, "ja");
        Same("a page that is Japanese after all", page.Language + page.Blocks.Single().Text, "jaここから出よう。");

        page = new OcrOutput { Language = "zh-Hans-CN", Blocks = new List<TextBlock> { SoundEffects.Block("ザワザワ", new Rectangle(860, 760, 80, 310)) } };
        SoundEffects.Merge(page, new[] { SoundEffects.Block("ザワザワ", new Rectangle(780, 700, 60, 300)), SoundEffects.Block("ザワザワ", new Rectangle(100, 100, 60, 300)) });
        Same("an effect that both found is there once", string.Join(",", page.Blocks.Select(b => (int)b.Left)), "860,100");

        var en = TargetLanguage.For("en"); var none = CancellationToken.None;
        Check("still Chinese", OtherLanguage.Untranslated("爆発", "爆発", en) && OtherLanguage.Untranslated("何だ？", "?", en));
        Check("translated", !OtherLanguage.Untranslated("爆発", "Explosion", en) && !OtherLanguage.Untranslated("BOOM", "BOOM", en) && !OtherLanguage.Untranslated("爆発", "爆発", TargetLanguage.For("zh-CN")));
        Only zh = new Only { From = "zh", Answer = "from Chinese" }, ja = new Only { From = "ja", Answer = "from Japanese" };
        Func<Task<string>> ask = async () => string.Join("|", await new OtherLanguage(zh, ja, "zh-CN", "ja").TranslateAsync(new[] { "你好", "爆発" }, "zh-Hans-CN", en, none));
        Same("what stays as it was is sent as Japanese", await ask() + ja.Sent.Count, "from Chinese|from Japanese1");
        zh.Fails = new TranslationException("Cannot."); ja.Sent.Clear();
        Same("so is what fails", await ask() + string.Join(",", ja.Sent), "from Chinese|from Japanese爆発");
        zh.Fails = new TranslationException("Full.", true); ja.Sent.Clear();
        Check("but not after a limit", (await Refused(() => ask()))?.Message == "Full." && ja.Sent.Count == 0);
        zh.Fails = new TranslationException("Gone.", unreachable: true);
        Check("and not when nobody answers", (await Refused(() => ask()))?.Message == "Gone." && ja.Sent.Count == 0);
        SecondService.TryAgain(); zh.Fails = new TranslationException("Full.", true);
        var helped = new OtherLanguage(new SecondService(zh, ja, "also"), ja, "zh-CN", "ja"); await helped.TranslateAsync(new[] { "爆発" }, "zh-Hans-CN", en, none);
        Check("the second service is still told", SecondService.IsUsed(helped) && SecondService.ProblemOf(helped) == "Full."); SecondService.TryAgain();

        Check("no second language by default", OtherLanguage.Of(new Settings()) == null && !(Translators.For(new Settings()) is OtherLanguage));
        Check("not the same one twice", OtherLanguage.Of(new Settings { OcrLanguage = "ja", AlsoLanguage = "ja-JP" }) == null);
        Check("with two languages", Translators.For(new Settings { OcrLanguage = "zh-Hans-CN", AlsoLanguage = "ja" }) is OtherLanguage);
    }

    // ---- The second service ----

    /// <summary>A service that refuses, or that answers with its own name.</summary>
    sealed class Named : ITranslator
    {
        public string Name; public TranslationException Fails; public int Asked;
        public Task<List<string>> TranslateAsync(IList<string> texts, string language, TargetLanguage target, CancellationToken cancel)
        {
            Asked++;
            if (Fails != null) throw Fails;
            return Task.FromResult(texts.Select(t => Name).ToList());
        }
    }

    static async Task Second()
    {
        var en = TargetLanguage.For("en"); var none = CancellationToken.None;
        Named a = new Named { Name = "first" }, b = new Named { Name = "second" };
        Func<SecondService> both = () => new SecondService(a, b, "test");
        Func<SecondService, Task<string>> ask = async s => (await s.TranslateAsync(new[] { "はい", "いいえ" }, "ja", en, none))[1];
        SecondService.TryAgain();

        var work = both();
        Same("the first one is used", await ask(work) + b.Asked + work.Used + work.Problem, "first0False");
        a.Fails = new TranslationException("Busy.");
        work = both();
        Same("the second one helps out", await ask(work) + work.Used + work.Problem, "secondTrueBusy.");
        a.Fails = null; work = both();
        Same("one failure is no reason to leave it", await ask(work) + work.Used, "firstFalse");

        a.Fails = new TranslationException("Used up.", true); a.Asked = 0;
        await ask(both()); work = both();
        Same("after a limit it is left alone", await ask(work) + a.Asked + work.Problem, "second1Used up.");
        Same("but not with another key", await ask(new SecondService(a, b, "other key")) + a.Asked, "second2");
        a.Fails = null; SecondService.TryAgain();
        Same("until Settings are saved", await ask(both()), "first");

        a.Fails = new TranslationException("Busy."); a.Asked = 0;
        for (int i = 0; i < 5; i++) await ask(both());
        Same("several failures in a row", a.Asked, 3);
        SecondService.TryAgain(); a.Asked = 0;
        a.Fails = new TranslationException("No Korean.", true, new List<string> { "ko" });
        for (int i = 0; i < 3; i++) await ask(both());
        Same("a missing language only counts for that image", a.Asked, 3);

        b.Fails = new TranslationException("Down.");
        var e = await Refused(() => ask(both()));
        Check("both reasons", e != null && e.Message.Contains("No Korean.") && e.Message.Contains("Down.") && !e.LimitReached && e.Missing.Single() == "ko");
        b.Fails = new TranslationException("Full.", true);
        Check("the folder stops when neither takes more", (await Refused(() => ask(both()))).LimitReached);
        var stop = new CancellationTokenSource(); stop.Cancel(); b.Fails = null; b.Asked = 0;
        bool stopped = false;
        try { await new SecondService(new Stopped(), b, "stopped").TranslateAsync(new[] { "はい" }, "ja", en, stop.Token); } catch (OperationCanceledException) { stopped = true; }
        Check("stopping is no failure", stopped && b.Asked == 0);

        Check("none by default", Translators.Second(new Settings()) == null && !(Translators.For(new Settings()) is SecondService));
        Check("not the same one twice", Translators.Second(new Settings { Service = "DeepL", SecondService = "DeepL" }) == null);
        var s1 = new Settings { Service = "DeepL", SecondService = "MyMemory" };
        Check("two", Translators.For(s1) is SecondService);
        Same("saved as before", Translators.SavedAs(s1, false), "DeepL en");
        Check("the second one's are kept apart", Translators.SavedAs(s1, true) != "MyMemory en" && Translators.SavedAs(s1, true) != "DeepL en");
        Check("LibreTranslate on this PC as the second", LocalLibre.Chosen(new Settings { SecondService = "LibreTranslate", LibreAddress = LocalLibre.Address }));

        string folder = Path.Combine(Path.GetTempPath(), "MagTrad test " + Guid.NewGuid().ToString("N")), file = Path.Combine(folder, "1.png");
        Directory.CreateDirectory(folder);
        try
        {
            using (var p = new Bitmap(400, 400)) p.Save(file, ImageFormat.Png);
            SecondService.TryAgain(); a.Fails = new TranslationException("Used up.", true); a.Asked = b.Asked = 0;
            Func<string, PageJob> job = second => new PageJob("", file, null, "plain", en, "First en", new Ocr(), second == null ? (ITranslator)a : both(), TimeSpan.Zero, null, null, second);
            var page = job("First en, by Second"); Same("a page", (await page.Translation)[0] + page.BySecond + page.ServiceProblem, "secondTrueUsed up.");
            page = job("First en, by Second"); Same("a page opened again", (await page.Translation)[0] + page.BySecond + page.WasSaved + a.Asked + b.Asked, "secondTrueTrue11");
            a.Fails = null;
            page = job(null); Same("without the second service, the first does it again", (await page.Translation)[0] + page.BySecond, "firstFalse");
            page = job("First en, by Second"); Same("the first one's goes before", (await page.Translation)[0] + page.BySecond + page.WasSaved, "firstFalseTrue");
        }
        finally { Directory.Delete(folder, true); SecondService.TryAgain(); }
    }

    sealed class Stopped : ITranslator
    {
        public Task<List<string>> TranslateAsync(IList<string> texts, string language, TargetLanguage target, CancellationToken cancel) { cancel.ThrowIfCancellationRequested(); return null; }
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
        Check("smooth inside two outlines", look != null && !look.Rough);
        Func<int, KeyValuePair<Color, float>[], EffectLook> torn = (notch, outlines) => Drawn(g =>
        {
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                for (int i = 0; i < 6; i++)
                {
                    var points = new List<PointF>(); float x = 100 + i * 80;
                    for (int y = 100; y <= 300; y += 8) points.Add(new PointF(x + (y / 8 % 2) * notch, y));
                    for (int y = 300; y >= 100; y -= 8) points.Add(new PointF(x + 50 - (y / 8 % 2) * notch, y));
                    path.AddPolygon(points.ToArray());
                }
                foreach (var o in outlines) using (var pen = new Pen(o.Key, o.Value * 2) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) g.DrawPath(pen, path);
                g.FillPath(Brushes.Crimson, path);
            }
        }, box, 6);
        foreach (var outlines in new[] { new KeyValuePair<Color, float>[0], new[] { line(Color.Black, 6) }, new[] { line(Color.Black, 12), line(Color.White, 6) } })
        {
            var rough = torn(12, outlines); var even = torn(0, outlines);
            Check("jagged letters with " + outlines.Length + " outlines: " + rough?.Torn, rough != null && rough.Rough);
            Check("even letters with " + outlines.Length + " outlines: " + even?.Torn, even != null && !even.Rough);
        }
        look = Drawn(g => Bars(g, i => 100, i => 300, Color.Yellow, Color.OrangeRed, line(Color.RoyalBlue, 14), line(Color.Black, 7)), box, 6);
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

    /// <summary>Takes an effect off a page, with a box as a model gives it, and sees what is left and what was spared.</summary>
    static void Clearing()
    {
        foreach (bool outlined in new[] { false, true })
            foreach (var box in new[] { new Rectangle(85, 85, 480, 230), new Rectangle(115, 130, 420, 130), new Rectangle(90, 20, 470, 200) })
                using (var page = new Bitmap(760, 560, PixelFormat.Format32bppRgb))
                {
                    var face = new Rectangle(560, 200, 130, 130); // next to the letters, and partly in the box
                    using (var g = Graphics.FromImage(page))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Color.White);
                        for (int y = 10; y < 560; y += 23) g.DrawLine(Pens.Gray, 0, y, 760, y + 9);
                        using (var pen = new Pen(Color.Black, 5)) { g.DrawRectangle(pen, 12, 12, 736, 536); g.FillEllipse(Brushes.Bisque, face); g.DrawEllipse(pen, face); }
                        if (outlined) Bars(g, i => 100, i => 300, Color.White, Color.White, new KeyValuePair<Color, float>(Color.Black, 6)); else Bars(g, i => 100, i => 300, Color.Crimson, Color.Crimson);
                    }
                    string name = (outlined ? "outlined" : "plain") + " letters, box " + box + ": ";
                    var pixels = new Pixels(page); var found = EffectLook.Find(pixels, box, false);
                    Check(name + "found", found != null);
                    if (found == null) continue;
                    bool all = true; for (int i = 0; i < 6; i++) for (int x = 100 + i * 80; x < 145 + i * 80; x++) for (int y = 100; y < 300; y++) all &= found.Has(x, y);
                    Check(name + "all of the letters", all);
                    bool touched = false; for (int x = 575; x < 700; x++) for (int y = 190; y < 340; y++) touched |= found.Has(x, y);
                    Check(name + "not what is next to them", !touched && !found.Has(300, 12) && !found.Has(12, 300));
                    Check(name + "little around them", !found.Has(300, 60) && !found.Has(300, 340));

                    using (var stream = new MemoryStream())
                    {
                        page.Save(stream, ImageFormat.Png);
                        using (var result = Overlay.Render(stream.ToArray(), new[] { SoundEffects.Block("BAM", box) }, new[] { "I" }, false, "en", true))
                        {
                            bool same = true; for (int x = 575; x < 700; x++) for (int y = 190; y < 340; y++) same &= result.GetPixel(x, y).ToArgb() == page.GetPixel(x, y).ToArgb();
                            Check(name + "the drawing stays as it was", same);
                            int left = 0; for (int y = 100; y < 300; y++) for (int i = 0; i < 6; i += 5) if (!outlined && Alike(result.GetPixel(105 + i * 80, y), Color.Crimson)) left++;
                            Check(name + "nothing of the letters is left", left == 0);
                        }
                    }
                }
        using (var empty = new Bitmap(300, 200, PixelFormat.Format32bppRgb))
        {
            Check("no letters to find", EffectLook.Find(new Pixels(empty), new Rectangle(50, 50, 200, 100), false) == null);
            Check("no letters past the page", EffectLook.Find(new Pixels(empty), new Rectangle(900, 900, 50, 50), false) == null);
        }
        // Without a model, colours from around fill the gap evenly.
        var picture = new float[3 * 512 * 512]; var where = new bool[512 * 512];
        for (int i = 0; i < picture.Length; i++) picture[i] = i % 512 / 511f;
        for (int y = 200; y < 260; y++) for (int x = 200; x < 260; x++) { where[y * 512 + x] = true; picture[y * 512 + x] = 1; }
        var filled = new SoftFill().Fill(picture, where);
        Check("a soft filling", Math.Abs(filled[230 * 512 + 230] - 0.45f) < 0.06f && filled[10] == picture[10] && Enumerable.Range(0, where.Length).All(i => where[i] || filled[i] == picture[i]));
        Check("nothing known", new SoftFill().Fill(new float[3 * 512 * 512], Enumerable.Repeat(true, 512 * 512).ToArray()).All(v => v == 0));
    }

    static async Task<int> Pages(string[] files)
    {
        var ocr = new WindowsOcr(); var ai = new LocalAi(null, null); var none = CancellationToken.None;
        foreach (string file in files)
        {
            var clock = Stopwatch.StartNew();
            var reading = await ocr.ReadAsync(File.ReadAllBytes(file), null, null, i => { }, none);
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
