using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>Reads sound effects with a model that can see images, run by LM Studio on this computer. Nothing is sent anywhere else.</summary>
    public sealed class LocalAi : IEffectReader, IReworder
    {
        public const string DefaultAddress = "http://127.0.0.1:1234";
        const int LongestSide = 1400, LongestPart = 700, IdleSeconds = 600;

        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) }; // the first question also loads the model
        static readonly SemaphoreSlim Turn = new SemaphoreSlim(1);
        static DateTime _quietUntil; // after a failure, so that not every image waits for a program that is not there
        static string _quietWhy;

        readonly string _address, _model;
        string _chosen;

        /// <param name="model">LM Studio's name of the model, or null to choose one that can see images.</param>
        public LocalAi(string address, string model) { _address = Local(address); _model = string.IsNullOrWhiteSpace(model) ? null : model; }

        /// <summary>What the person chose in Settings, or null when sound effects are not read.</summary>
        public static IEffectReader For(Settings s) => s.Effects ? new LocalAi(s.EffectsAddress, s.EffectsModel) : null;

        /// <summary>The same, for the wording of translations.</summary>
        public static IReworder Reworder(Settings s) => s.Reword ? new LocalAi(s.EffectsAddress, s.EffectsModel) : null;

        public string Id => _model ?? "automatic";

        /// <summary>Only an address on this computer is used, as images are sent to it.</summary>
        static string Local(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == "http" && uri.IsLoopback ? uri.GetLeftPart(UriPartial.Authority) : DefaultAddress;
        }

        // ---- Starting LM Studio ----

        static string Starter => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lmstudio", "bin", "lms.exe");
        public static bool CanStart => File.Exists(Starter);

        /// <summary>Starts LM Studio's server without its window.</summary>
        public static async Task<bool> StartAsync(string address)
        {
            try
            {
                int port = new Uri(Local(address)).Port;
                using (var start = Process.Start(new ProcessStartInfo(Starter, "server start --port " + port) { UseShellExecute = false, CreateNoWindow = true }))
                    return await Task.Run(() => start.WaitForExit(60000) && start.ExitCode == 0).ConfigureAwait(false);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { return false; }
            finally { TryAgain(); }
        }

        public static void TryAgain() { _quietWhy = null; }

        // ---- Sharing the graphics card with the model that paints ----

        /// <summary>Called before a question, to end another model of this program that is in the way. Null when there is none.</summary>
        public static volatile Action MakeRoom;

        /// <summary>Does something while no question is asked.</summary>
        public static async Task<T> AloneAsync<T>(Func<Task<T>> work, CancellationToken cancel)
        {
            await Turn.WaitAsync(cancel).ConfigureAwait(false);
            try { return await work().ConfigureAwait(false); }
            finally { Turn.Release(); }
        }

        /// <summary>Has LM Studio free the memory of models that it loaded for a question. One that the person loaded stays.</summary>
        public static async Task UnloadAsync(string address, CancellationToken cancel)
        {
            address = Local(address);
            try
            {
                string answer;
                using (var response = await Client.GetAsync(address + "/api/v1/models", cancel).ConfigureAwait(false)) answer = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                foreach (var loaded in (Dig(json.DeserializeObject(answer), "models") as object[] ?? new object[0]).SelectMany(m => Dig(m, "loaded_instances") as object[] ?? new object[0]))
                {
                    if (Dig(loaded, "remaining_ttl_seconds") == null) continue;
                    using (var body = new StringContent(json.Serialize(new { instance_id = Dig(loaded, "id") }), Encoding.UTF8, "application/json"))
                    using (await Client.PostAsync(address + "/api/v1/models/unload", body, cancel).ConfigureAwait(false)) { }
                }
            }
            catch (HttpRequestException) { } // not running, so nothing is loaded
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
        }

        // ---- Models ----

        /// <summary>The models that can see images: their names in LM Studio, best choice first.</summary>
        public async Task<List<string>> ModelsAsync(CancellationToken cancel)
        {
            var all = Dig(await SendAsync(new HttpRequestMessage(HttpMethod.Get, _address + "/api/v1/models"), cancel).ConfigureAwait(false), "models") as object[];
            if (all == null) throw new EffectsException("LM Studio did not list its models. Update LM Studio.");
            // One that is loaded already costs no extra memory. Otherwise the smallest one is the most likely to fit.
            return all.Where(m => true.Equals(Dig(m, "capabilities", "vision")))
                .OrderByDescending(m => (Dig(m, "loaded_instances") as object[])?.Length > 0)
                .ThenBy(m => Convert.ToDouble(Dig(m, "size_bytes") ?? 0)).Select(m => Dig(m, "key") as string).Where(k => k != null).ToList();
        }

        public async Task<string> ModelAsync(CancellationToken cancel)
        {
            if (_model != null) return _model;
            if (_chosen == null) _chosen = (await ModelsAsync(cancel).ConfigureAwait(false)).FirstOrDefault();
            return _chosen ?? throw Quiet("LM Studio has no model that can see images. Download one in LM Studio, such as Qwen3-VL 8B.");
        }

        // ---- Reading ----

        const string FindQuestion = "Find every sound effect in this comic page: words for noises or actions, drawn as large expressive lettering on the artwork, in any language. "
            + "Leave out speech bubbles, captions and signs. For each, give the exact original letters and its box as [x1,y1,x2,y2] from 0 to 1000, tight around all its letters and punctuation. "
            + "Answer with only this JSON, with an empty list when there are none: {\"effects\":[{\"text\":\"\",\"box\":[0,0,0,0]}]}";
        const string ReadQuestion = "The picture shows one sound effect from a comic, in Japanese, Chinese, Korean or Latin letters that are distorted and slanted. Write only its exact letters, nothing else.";
        const string AreaQuestion = "This is a part of a comic page. Read its text exactly, in its original language. Also say whether it is a sound effect (a word for a noise or action, drawn as expressive lettering on the artwork) "
            + "or ordinary text such as speech, thoughts, a caption or a sign. Answer with only this JSON: {\"text\":\"\",\"effect\":true}";

        public async Task<List<TextBlock>> FindAsync(byte[] image, CancellationToken cancel)
        {
            var found = new List<TextBlock>();
            using (var stream = new MemoryStream(image))
            using (var page = Image.FromStream(stream))
            {
                foreach (var tile in Tiles(page.Width, page.Height))
                {
                    string answer = await AskAsync(Part(page, tile, LongestSide), FindQuestion, 1000, cancel).ConfigureAwait(false);
                    foreach (var effect in Objects(answer))
                    {
                        string text = (Dig(effect, "text") as string ?? "").Trim();
                        var box = Place(Dig(effect, "box") as object[], tile);
                        if (!text.Any(char.IsLetter) || text.Length > 40 || box.Width < 12 || box.Height < 12 || box.Width * (double)box.Height > tile.Width * (double)tile.Height * 0.6) continue;
                        if (found.Any(f => Overlap(SoundEffects.Box(f), box) > 0.4)) continue; // seen in the part above too, or given twice
                        found.Add(SoundEffects.Block(text, box));
                    }
                }
                // Up close, letters are read better than on a whole page.
                foreach (var effect in found)
                {
                    var box = SoundEffects.Box(effect);
                    box.Inflate(box.Width / 10 + 8, box.Height / 10 + 8);
                    string close = (await AskAsync(Part(page, Rectangle.Intersect(box, new Rectangle(0, 0, page.Width, page.Height)), LongestPart), ReadQuestion, 60, cancel).ConfigureAwait(false)).Trim();
                    if (SoundEffects.IsBetter(close, effect.Text)) effect.Text = effect.Lines[0].Text = close;
                }
            }
            return found;
        }

        public async Task<KeyValuePair<string, bool>> ReadAreaAsync(byte[] image, Rectangle area, CancellationToken cancel)
        {
            using (var stream = new MemoryStream(image))
            using (var page = Image.FromStream(stream))
            {
                area.Intersect(new Rectangle(0, 0, page.Width, page.Height));
                if (area.Width < 4 || area.Height < 4) return new KeyValuePair<string, bool>("", false);
                var read = Objects(await AskAsync(Part(page, area, LongestPart), AreaQuestion, 300, cancel).ConfigureAwait(false)).FirstOrDefault();
                string text = (Dig(read, "text") as string ?? "").Trim();
                return new KeyValuePair<string, bool>(text.Any(char.IsLetterOrDigit) ? text : "", true.Equals(Dig(read, "effect")) && SoundEffects.IsShort(text));
            }
        }

        public async Task<List<string>> TranslateAsync(IList<string> effects, TargetLanguage target, CancellationToken cancel)
        {
            var json = new JavaScriptSerializer();
            string answer = await AskAsync(null, "These are sound effects from a comic, some with their meaning in English: " + json.Serialize(effects)
                + ". For each, give the sound effect that a professionally translated comic in " + target.Name + " prints in its place. Choose by what it sounds like or means. "
                + "Never spell out the original sounds in other letters, and keep it to one or two words without explanation. In English, for example, ドキドキ becomes BA-DUMP, ザーッ becomes FSSSH and 咚 becomes THUD. "
                + "Answer with only a JSON array of strings, in the same order.", 60 + effects.Count * 30, cancel).ConfigureAwait(false);
            int from = answer.IndexOf('['), to = answer.LastIndexOf(']');
            object[] list = null;
            if (from >= 0 && to > from)
                try { list = json.DeserializeObject(answer.Substring(from, to - from + 1)) as object[]; }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { }
            if (list == null || list.Length != effects.Count) throw new EffectsException("The local AI model gave an answer that could not be read.");
            // Some models add an explanation all the same.
            return list.Select(t => Regex.Replace(t as string ?? "", @"\s*[\(（].*$", "").Trim()).ToList();
        }

        // ---- Rewording ----

        /// <summary>One line at a time. Asked for a whole page at once, the model sometimes gives a line the text of another one.</summary>
        public async Task<List<string>> RewordAsync(byte[] image, IList<TextBlock> blocks, IList<string> drafts, TargetLanguage target, CancellationToken cancel)
        {
            var result = new List<string>();
            var json = new JavaScriptSerializer();
            using (var stream = new MemoryStream(image))
            using (var page = Image.FromStream(stream))
                for (int i = 0; i < blocks.Count; i++)
                {
                    // With enough around it to see who speaks, and how.
                    var box = SoundEffects.Box(blocks[i]);
                    int around = Math.Max(Math.Min(page.Width, page.Height) / 8, Math.Min(box.Width, box.Height));
                    box.Inflate(around, around);
                    // A long strip has more text than belongs to one scene.
                    string others = json.Serialize(Enumerable.Range(0, blocks.Count).Where(n => n != i).OrderBy(n => Math.Abs(blocks[n].Top - blocks[i].Top)).Take(8).OrderBy(n => n).Select(n => blocks[n].Text));
                    string question = RewordQuestion.Replace("LANGUAGE", target.Name) + "Other lines on the page, only to understand the scene: " + others
                        + "\nThe line: " + json.Serialize(blocks[i].Text) + "\nDraft: " + json.Serialize(drafts[i]) + "\nAt most " + Rewording.Longest(drafts[i], blocks[i].Text) + " characters.";
                    string answer = await AskAsync(Part(page, Rectangle.Intersect(box, new Rectangle(0, 0, page.Width, page.Height)), LongestPart), question, 60 + Rewording.Longest(drafts[i], blocks[i].Text), cancel).ConfigureAwait(false);
                    result.Add(Objects(answer).Select(o => Dig(o, "text") as string).FirstOrDefault(t => t != null));
                }
            return result;
        }

        const string RewordQuestion = "The picture is a part of a comic page. Below is one line of its text, with a machine translation into LANGUAGE as a draft. "
            + "Write that line as a professionally translated comic in LANGUAGE would print it: natural, and in the tone of whoever speaks and of the scene. "
            + "The draft can be completely wrong, so go by the original. A computer read the original, so a character can be wrong: the picture shows the right ones. "
            + "Translate only this line. Add nothing that it does not say, and keep names and numbers. When the draft is right and sounds natural, keep it. "
            + "Answer with only this JSON: {\"text\":\"\"}\n";

        // ---- Pictures ----

        /// <summary>Long strips are looked at in parts that overlap, as the letters would be too small otherwise.</summary>
        public static List<Rectangle> Tiles(int width, int height)
        {
            if (height <= width * 2.2) return new List<Rectangle> { new Rectangle(0, 0, width, height) };
            int tall = (int)(width * 1.5), step = (int)(width * 1.2), count = (int)Math.Ceiling((height - tall) / (double)step) + 1;
            return Enumerable.Range(0, count).Select(n => new Rectangle(0, n == count - 1 ? height - tall : n * step, width, tall)).ToList();
        }

        static string Part(Image page, Rectangle part, int longest)
        {
            double scale = Math.Min(1, longest / (double)Math.Max(part.Width, part.Height));
            using (var small = new Bitmap(Math.Max(1, (int)(part.Width * scale)), Math.Max(1, (int)(part.Height * scale)), PixelFormat.Format24bppRgb))
            using (var stream = new MemoryStream())
            {
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(page, new Rectangle(0, 0, small.Width, small.Height), part, GraphicsUnit.Pixel);
                }
                small.Save(stream, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
            }
        }

        static Rectangle Place(object[] box, Rectangle tile)
        {
            if (box == null || box.Length != 4) return Rectangle.Empty;
            double[] at;
            try { at = box.Select(v => Math.Max(0, Math.Min(1000, Convert.ToDouble(v)))).ToArray(); }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException) { return Rectangle.Empty; }
            if (at[2] <= at[0] || at[3] <= at[1]) return Rectangle.Empty;
            return Rectangle.FromLTRB(tile.X + (int)(at[0] * tile.Width / 1000), tile.Y + (int)(at[1] * tile.Height / 1000), tile.X + (int)(at[2] * tile.Width / 1000), tile.Y + (int)(at[3] * tile.Height / 1000));
        }

        /// <summary>The share of the smaller of two boxes that the other one covers.</summary>
        static double Overlap(Rectangle a, Rectangle b)
        {
            var both = Rectangle.Intersect(a, b);
            return both.Width * (double)both.Height / Math.Max(1, Math.Min(a.Width * (double)a.Height, b.Width * (double)b.Height));
        }

        // ---- Talking to LM Studio ----

        /// <summary>The innermost objects in an answer, also when there is other text around them or the end is missing.</summary>
        public static List<IDictionary<string, object>> Objects(string answer)
        {
            var json = new JavaScriptSerializer();
            var found = new List<IDictionary<string, object>>();
            foreach (Match match in Regex.Matches(answer, @"\{[^{}]*\}"))
                try { if (json.DeserializeObject(match.Value) is IDictionary<string, object> one) found.Add(one); }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { }
            return found;
        }

        async Task<string> AskAsync(string picture, string question, int longest, CancellationToken cancel)
        {
            string model = await ModelAsync(cancel).ConfigureAwait(false);
            var content = new List<object>();
            if (picture != null) content.Add(new { type = "image_url", image_url = new { url = picture } });
            content.Add(new { type = "text", text = question });
            var body = new
            {
                model, temperature = 0, max_tokens = longest, ttl = IdleSeconds, // after this time without use, LM Studio frees the memory
                // An empty thought keeps models from thinking aloud first, which takes many times longer.
                messages = new object[] { new { role = "user", content }, new { role = "assistant", content = "<think>\n\n</think>\n\n" } }
            };
            var request = new HttpRequestMessage(HttpMethod.Post, _address + "/v1/chat/completions")
            {
                Content = new StringContent(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(body), Encoding.UTF8, "application/json")
            };
            object json;
            await Turn.WaitAsync(cancel).ConfigureAwait(false);
            try { MakeRoom?.Invoke(); json = await SendAsync(request, cancel).ConfigureAwait(false); }
            finally { Turn.Release(); }
            var choices = Dig(json, "choices") as object[];
            string answer = choices?.Length > 0 ? Dig(choices[0], "message", "content") as string : null;
            if (answer == null) throw new EffectsException("The local AI model gave no answer.");
            return Regex.Replace(answer, @"^.*</think>", "", RegexOptions.Singleline);
        }

        static EffectsException Quiet(string why)
        {
            _quietUntil = DateTime.UtcNow.AddSeconds(20); _quietWhy = why;
            return new EffectsException(why);
        }

        static async Task<object> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            string quiet = _quietWhy;
            if (quiet != null && DateTime.UtcNow < _quietUntil) throw new EffectsException(quiet);
            try
            {
                using (var response = await Client.SendAsync(request, cancel).ConfigureAwait(false))
                {
                    string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    object json = null;
                    try { json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(text); }
                    catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { }
                    if (response.IsSuccessStatusCode) return json;
                    string why = Dig(json, "error", "message") as string ?? Dig(json, "error") as string ?? "error " + (int)response.StatusCode;
                    throw Quiet("LM Studio could not do it: " + (why.Length > 200 ? why.Substring(0, 200) + "..." : why));
                }
            }
            catch (HttpRequestException) { throw Quiet("LM Studio is not running."); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw Quiet("LM Studio did not answer in time."); }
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
    }
}
