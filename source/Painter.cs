using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>
    /// Paints translated sound effects with the Ideogram model in the ComfyUI that is installed on this computer. It runs a copy
    /// of its engine for itself, with its own folders, so nothing in ComfyUI changes. Nothing is sent anywhere else.
    /// </summary>
    public sealed class Painter
    {
        const string Model = "ideogram_4.6_int8_convrot.safetensors", Encoder = "qwen3vl_8b_int8_convrot.safetensors", Vae = "flux2-vae.safetensors";
        const int Tries = 2, MemoryNeeded = 8;

        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        static Process _engine;
        static IntPtr _job;
        static string _address;
        static DateTime _used;

        readonly string _readerAddress;
        public Painter(Settings settings) { _readerAddress = settings.EffectsAddress; }

        static string Folder => Path.Combine(WebImages.DataFolder, "paint");
        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // ---- Finding ComfyUI ----

        sealed class Install { public string Python, Main; public List<string> Models = new List<string>(); }

        static Install Find()
        {
            string records = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Comfy Desktop");
            string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Comfy-Desktop");
            var places = new List<string>(); var models = new List<string>();
            foreach (var one in Read(Path.Combine(records, "installations.json")) as object[] ?? new object[0]) places.Add(Dig(one, "installPath") as string);
            foreach (var one in Dig(Read(Path.Combine(records, "settings.json")), "modelsDirs") as object[] ?? new object[0]) models.Add(one as string);
            if (places.Count == 0) places.Add(Path.Combine(home, "ComfyUI-Installs", "ComfyUI"));
            models.Add(Path.Combine(home, "ComfyUI-Shared", "models"));
            foreach (string place in places.Where(p => !string.IsNullOrEmpty(p)))
            {
                string app = Path.Combine(place, "ComfyUI"), python = Path.Combine(app, ".venv", "Scripts", "python.exe"), main = Path.Combine(app, "main.py");
                if (!File.Exists(python) || !File.Exists(main)) continue;
                models.Add(Path.Combine(app, "models"));
                return new Install { Python = python, Main = main, Models = models.Where(m => !string.IsNullOrEmpty(m) && Directory.Exists(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() };
            }
            return null;
        }

        static object Read(string file)
        {
            try { return Json().DeserializeObject(File.ReadAllText(file)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException) { return null; }
        }

        static object Dig(object json, params string[] path)
        {
            foreach (string name in path)
            {
                object next = null;
                (json as IDictionary<string, object>)?.TryGetValue(name, out next);
                json = next;
            }
            return json;
        }

        /// <summary>What is missing on this computer, for the person, or null when it can paint.</summary>
        public static string Missing()
        {
            var install = Find();
            if (install == null) return "ComfyUI Desktop is not installed.";
            var files = new[] { Tuple.Create("diffusion_models", Model), Tuple.Create("text_encoders", Encoder), Tuple.Create("vae", Vae) }
                .Where(f => !install.Models.Any(m => File.Exists(Path.Combine(m, f.Item1, f.Item2)))).Select(f => f.Item1 + "\\" + f.Item2).ToList();
            return files.Count == 0 ? null : "ComfyUI does not have " + string.Join(", ", files) + ".";
        }

        // ---- Starting and stopping ----

        async Task StartAsync(CancellationToken cancel)
        {
            if (_engine != null && !_engine.HasExited) return;
            Stop();
            string missing = Missing();
            if (missing != null) throw new EffectsException(missing);
            var install = Find();
            // Both models do not fit on the graphics card together.
            await LocalAi.UnloadAsync(_readerAddress, cancel).ConfigureAwait(false);
            double free = 0;
            for (int i = 0; i < 20 && (free = FreeMemory()) < MemoryNeeded; i++) await Task.Delay(500, cancel).ConfigureAwait(false);
            if (free < MemoryNeeded) throw new EffectsException("Painting needs about " + MemoryNeeded + " GB of free memory, and there is " + free.ToString("0.0") + " GB. Close other programs, or unload the model in LM Studio.");

            foreach (string name in new[] { "in", "out", "temp", "user" }) Directory.CreateDirectory(Path.Combine(Folder, name));
            string models = Path.Combine(Folder, "models.yaml");
            // A JSON text is also YAML.
            File.WriteAllText(models, Json().Serialize(install.Models.Select((m, i) => new { m, i }).ToDictionary(m => "models" + m.i, m => new Dictionary<string, string>
                { { "base_path", m.m }, { "diffusion_models", "diffusion_models" }, { "text_encoders", "text_encoders" }, { "vae", "vae" } })));
            int port = FreePort();
            string arguments = string.Join(" ", new[]
            {
                "-s", Quoted(install.Main), "--listen 127.0.0.1 --port " + port, "--input-directory " + Quoted(Path.Combine(Folder, "in")), "--output-directory " + Quoted(Path.Combine(Folder, "out")),
                "--temp-directory " + Quoted(Path.Combine(Folder, "temp")), "--user-directory " + Quoted(Path.Combine(Folder, "user")), "--extra-model-paths-config " + Quoted(models),
                "--database-url " + Quoted("sqlite:///" + Path.Combine(Folder, "user", "magtrad.db").Replace('\\', '/')), "--disable-all-custom-nodes --offline --disable-auto-launch"
            });
            var start = new ProcessStartInfo(install.Python, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Folder };
            start.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"] = "1";
            try { _engine = Process.Start(start); }
            catch (System.ComponentModel.Win32Exception e) { throw new EffectsException("ComfyUI could not be started: " + e.Message); }
            EndWithThis(_engine);
            _address = "http://127.0.0.1:" + port;
            try
            {
                for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < 120 && !_engine.HasExited;)
                {
                    if (await AnswersAsync(cancel).ConfigureAwait(false)) return;
                    await Task.Delay(300, cancel).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { Stop(); throw; }
            Stop();
            throw new EffectsException("ComfyUI could not be started. The reason can be in " + Path.Combine(Folder, "user", "comfyui.log") + ".");
        }

        static async Task<bool> AnswersAsync(CancellationToken cancel)
        {
            try { using (var response = await Client.GetAsync(_address + "/system_stats", cancel).ConfigureAwait(false)) return response.IsSuccessStatusCode; }
            catch (HttpRequestException) { return false; }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return false; }
        }

        /// <summary>Ends the engine, which gives all its memory back.</summary>
        public static void Stop()
        {
            var job = Interlocked.Exchange(ref _job, IntPtr.Zero);
            if (job != IntPtr.Zero) CloseHandle(job); // also ends what the engine started
            var engine = Interlocked.Exchange(ref _engine, null);
            if (engine == null) return;
            try { if (!engine.WaitForExit(3000)) engine.Kill(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { }
            engine.Dispose();
        }

        /// <summary>Ends the engine when it has not painted for a while.</summary>
        public static async void StopLater()
        {
            await Task.Delay(TimeSpan.FromSeconds(61)).ConfigureAwait(false);
            if (_engine != null && DateTime.UtcNow - _used > TimeSpan.FromSeconds(60)) await LocalAi.AloneAsync(() => { if (DateTime.UtcNow - _used > TimeSpan.FromSeconds(60)) Stop(); return Task.FromResult(0); }, CancellationToken.None).ConfigureAwait(false);
        }

        static string Quoted(string path) => "\"" + path + "\"";

        static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        // ---- Painting ----

        /// <summary>The most effects to paint at once. Another question to a local model waits for all of them.</summary>
        public const int AtOnce = 4;

        sealed class Work { public int Number; public TextBlock Block; public string Text, Close; public bool Wider; public PaintedEffect Painted; }

        /// <summary>Paints some sound effects of a page, and has the results read to see that they are spelled right.</summary>
        /// <param name="numbers">Which of the blocks to paint.</param>
        /// <param name="texts">What to write, for every block.</param>
        /// <returns>One for each number, or null where no try was good enough.</returns>
        /// <exception cref="EffectsException">It cannot paint at all now.</exception>
        public Task<List<PaintedEffect>> PaintAsync(Image page, IList<TextBlock> blocks, IList<string> texts, IList<int> numbers, CancellationToken cancel) =>
            // Not while the other model answers, as they would fight over the graphics card.
            LocalAi.AloneAsync(async () =>
            {
                LocalAi.MakeRoom = Stop;
                var all = numbers.Select(n => new Work { Number = n, Block = blocks[n], Text = texts[n] }).ToList();
                var left = all.ToList(); var made = new List<string>();
                try
                {
                    await StartAsync(cancel).ConfigureAwait(false);
                    for (int seed = 1; seed <= Tries && left.Count > 0; seed++)
                    {
                        // First all are painted and then all are read, as the two models take turns in the memory of the graphics card.
                        foreach (var work in left)
                        {
                            bool cutOff = await PaintOneAsync(page, work, blocks, seed, made, cancel).ConfigureAwait(false);
                            if (cutOff && !work.Wider) { work.Wider = true; await PaintOneAsync(page, work, blocks, seed, made, cancel).ConfigureAwait(false); }
                        }
                        foreach (var work in left.Where(w => w.Painted != null))
                        {
                            string read = (Dig(await RunAsync(ReadGraph(work.Close), cancel).ConfigureAwait(false), "read", "text") as object[])?.FirstOrDefault() as string;
                            if (PaintedEffect.IsSpelled(read, work.Text)) continue;
                            work.Painted.Dispose(); work.Painted = null;
                        }
                        left.RemoveAll(w => w.Painted != null);
                    }
                    return all.Select(w => w.Painted).ToList();
                }
                catch (Exception e)
                {
                    foreach (var work in all) work.Painted?.Dispose();
                    if (e is IOException || e is UnauthorizedAccessException || e is ExternalException || e is ArgumentException) throw new EffectsException("The painting could not be read or written: " + e.Message);
                    throw;
                }
                finally
                {
                    _used = DateTime.UtcNow;
                    foreach (string file in made)
                        try { File.Delete(file); }
                        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                }
            }, cancel);

        /// <returns>Whether letters were cut off at the edge, so that a larger part is needed.</returns>
        static async Task<bool> PaintOneAsync(Image page, Work work, IList<TextBlock> blocks, int seed, List<string> made, CancellationToken cancel)
        {
            var place = PaintedEffect.Around(work.Block, page.Size, work.Wider); var size = PaintedEffect.PaintSize(place.Size);
            string name = Guid.NewGuid().ToString("N"), input = Path.Combine(Folder, "in", name + ".png");
            made.Add(input);
            using (var before = PaintedEffect.Scaled(page, place, size))
            {
                before.Save(input, ImageFormat.Png);
                var output = await RunAsync(PaintGraph(name, size, work.Block.Text, work.Text, seed), cancel).ConfigureAwait(false);
                string file = Dig((Dig(output, "save", "images") as object[])?.FirstOrDefault(), "filename") as string;
                if (file == null) throw new EffectsException("ComfyUI gave no picture.");
                file = Path.Combine(Folder, "out", Path.GetFileName(file)); made.Add(file);
                using (var stream = new MemoryStream(File.ReadAllBytes(file)))
                using (var after = new Bitmap(stream))
                {
                    if (after.Size != before.Size) return false;
                    Rectangle letters; bool cutOff;
                    var others = blocks.Where(b => b != work.Block).Select(SoundEffects.Box);
                    work.Painted = PaintedEffect.Cut(page, before, after, place, SoundEffects.Box(work.Block), others, out letters, out cutOff);
                    if (work.Painted == null) return cutOff;
                    letters.Inflate(12, 12); letters.Intersect(new Rectangle(Point.Empty, size));
                    work.Close = name + "-close.png"; made.Add(Path.Combine(Folder, "in", work.Close));
                    using (var part = PaintedEffect.Scaled(after, letters, letters.Size)) part.Save(Path.Combine(Folder, "in", work.Close), ImageFormat.Png);
                    return false;
                }
            }
        }

        static object Node(string type, params object[] inputs)
        {
            var all = new Dictionary<string, object>();
            for (int i = 0; i < inputs.Length; i += 2) all[(string)inputs[i]] = inputs[i + 1];
            return new Dictionary<string, object> { { "class_type", type }, { "inputs", all } };
        }

        static object From(string node, int output = 0) => new object[] { node, output };

        static object EncoderNode => Node("CLIPLoader", "clip_name", Encoder, "type", "ideogram4", "device", "default");

        static Dictionary<string, object> PaintGraph(string name, Size size, string old, string text, int seed)
        {
            Func<string, string, object> entry = (type, desc) => new Dictionary<string, object> { { "type", type }, { "desc", desc } };
            // The model was trained on this form, in this order.
            var caption = new Dictionary<string, object> { { "instruction_caption", new Dictionary<string, object>
            {
                { "high_level_instruction", "Replace the hand-drawn comic sound effect \"" + old + "\" with the sound effect \"" + text + "\", lettered in the same hand-drawn style." },
                { "content_change_instructions", new[] { entry("text", "The large sound effect \"" + old + "\" is completely removed and in its place the word \"" + text + "\" is drawn, filling the same area with the same slant and direction.") } },
                { "content_that_stay_the_same", new[] { entry("obj", "The drawing behind and around the sound effect, including all lines, panel borders, other text and colors.") } },
                { "style_change_instructions", new object[0] },
                { "style_that_stay_the_same", new[] { entry("text", "The fill color, outline color, outline thickness, brush texture and heavy weight of the lettering.") } }
            } } };
            return new Dictionary<string, object>
            {
                { "image", Node("LoadImage", "image", name + ".png") },
                { "model", Node("UNETLoader", "unet_name", Model, "weight_dtype", "default") }, { "encoder", EncoderNode }, { "vae", Node("VAELoader", "vae_name", Vae) },
                { "text", Node("CLIPTextEncode", "text", Json().Serialize(caption), "clip", From("encoder")) },
                { "reference", Node("ReferenceMultiLatent", "positive", From("text"), "vae", From("vae"), "resolution", "keep resolution", "images.image0", From("image")) },
                { "noise", Node("RandomNoise", "noise_seed", seed) }, { "guider", Node("BasicGuider", "model", From("model"), "conditioning", From("reference")) },
                { "sampler", Node("KSamplerSelect", "sampler_name", "euler") }, { "steps", Node("Ideogram4Scheduler", "steps", 12, "width", size.Width, "height", size.Height, "mu", 1.25, "std", 2.25, "alpha", 0.25) },
                { "run", Node("SamplerCustomAdvanced", "noise", From("noise"), "guider", From("guider"), "sampler", From("sampler"), "sigmas", From("steps"), "latent_image", From("reference", 2)) },
                { "picture", Node("VAEDecode", "samples", From("run"), "vae", From("vae")) },
                { "kept", Node("Ideogram46Snapback", "image", From("picture"), "reference", From("image"), "change_threshold", 15.0, "blur", 8.0, "feather", 60.0, "shade_match", true) },
                { "save", Node("SaveImage", "images", From("kept"), "filename_prefix", name) }
            };
        }

        static Dictionary<string, object> ReadGraph(string file) => new Dictionary<string, object>
        {
            { "image", Node("LoadImage", "image", file) }, { "encoder", EncoderNode },
            { "answer", Node("TextGenerateV2", "clip", From("encoder"), "images.image1", From("image"), "max_length", 60, "sampling_mode", "off", "thinking", false, "use_default_template", true,
                "prompt", "Spell out the large lettering in this picture letter by letter, exactly as drawn, including any letter that is doubled, missing or malformed. Write a question mark for a shape that is not a clean letter. Answer with only the characters, separated by spaces.") },
            { "read", Node("PreviewAny", "source", From("answer")) }
        };

        static async Task<object> RunAsync(Dictionary<string, object> graph, CancellationToken cancel)
        {
            try
            {
                string id;
                using (var body = new StringContent(Json().Serialize(new { prompt = graph }), Encoding.UTF8, "application/json"))
                using (var response = await Client.PostAsync(_address + "/prompt", body, cancel).ConfigureAwait(false))
                {
                    var answer = Json().DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    id = Dig(answer, "prompt_id") as string;
                    if (id == null) throw new EffectsException("This version of ComfyUI cannot do it: " + (Dig(answer, "error", "message") as string ?? "error " + (int)response.StatusCode));
                }
                for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < 240;)
                {
                    var done = Dig(Json().DeserializeObject(await Client.GetStringAsync(_address + "/history/" + id).ConfigureAwait(false)), id);
                    if (done != null)
                    {
                        if (Dig(done, "status", "status_str") as string == "success") return Dig(done, "outputs");
                        string why = (Dig(done, "status", "messages") as object[] ?? new object[0]).OfType<object[]>().Where(m => m.Length > 1).Select(m => Dig(m[1], "exception_message") as string).FirstOrDefault(m => m != null);
                        Stop();
                        throw new EffectsException("ComfyUI could not paint: " + (why ?? "unknown reason").Trim().Split('\n')[0]);
                    }
                    await Task.Delay(150, cancel).ConfigureAwait(false);
                }
                Stop();
                throw new EffectsException("ComfyUI did not finish in time.");
            }
            catch (HttpRequestException) { Stop(); throw new EffectsException("ComfyUI stopped."); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { Stop(); throw new EffectsException("ComfyUI gave an answer that could not be read."); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { Stop(); throw new EffectsException("ComfyUI did not answer in time."); }
        }

        // ---- Windows ----

        /// <summary>Has Windows end the engine together with this program, also after a crash. It holds many gigabytes.</summary>
        static void EndWithThis(Process process)
        {
            _job = CreateJobObject(IntPtr.Zero, null);
            var limits = new ExtendedLimits(); limits.Basic.Flags = 0x2000; // ends all when the last handle closes
            int size = Marshal.SizeOf(limits); var memory = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(limits, memory, false);
                SetInformationJobObject(_job, 9, memory, (uint)size);
                AssignProcessToJobObject(_job, process.Handle);
            }
            finally { Marshal.FreeHGlobal(memory); }
        }

        static double FreeMemory()
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            return GlobalMemoryStatusEx(ref status) ? status.Available / 1073741824.0 : double.MaxValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits { public long ProcessTime, JobTime; public uint Flags; public UIntPtr SmallestSet, LargestSet; public uint Processes; public UIntPtr Affinity; public uint Priority, Scheduling; }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits { public BasicLimits Basic; public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes; public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob; }
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus { public uint Length, Load; public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, AvailableExtended; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, IntPtr information, uint size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    }
}
