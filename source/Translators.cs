using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>A translation service to choose in Settings.</summary>
    public sealed class Service
    {
        /// <summary>The Id is what is saved, and the Name is what is shown.</summary>
        public readonly string Id, Name, About;
        /// <summary>The page where a key is made, or null when none is needed.</summary>
        public readonly string KeyPage;
        public Service(string id, string name, string about, string keyPage = null) { Id = id; Name = name; About = about; KeyPage = keyPage; }
        public override string ToString() => Name;
    }

    public static class Services
    {
        public static readonly Service[] All =
        {
            new Service("MyMemory", "MyMemory", "Free and needs no account: about 5,000 characters a day. With an e-mail address, which is sent to MyMemory with each text, it is about 50,000 a day."),
            new Service("DeepL", "DeepL", "Often the most natural translation. Needs your own API key from deepl.com.", "https://www.deepl.com/your-account/keys"),
            new Service("Google", "Google Translate", "Needs your own API key from Google Cloud, with the Cloud Translation API and billing switched on. The first 500,000 characters a month are free, and more costs money. On the page that opens, enable the API, and then make a key under Credentials.", "https://console.cloud.google.com/apis/library/translate.googleapis.com"),
            new Service("Microsoft", "Microsoft Translator", "Needs your own key for a Translator resource in Microsoft Azure. The free plan (F0) has 2 million characters a month. Leave the region empty if the resource is global.", "https://portal.azure.com/#create/Microsoft.CognitiveServicesTextTranslation"),
            new Service("LibreTranslate", "LibreTranslate", "Open source. MagTrad can install it on this PC: free, without limits and without sending text anywhere. Or use libretranslate.com with a paid key.", "https://portal.libretranslate.com"),
        };
        public static Service For(string id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];
    }

    /// <summary>A failure whose message is meant for the person.</summary>
    public sealed class TranslationException : Exception
    {
        /// <summary>True when the service will take nothing more for now, whatever the text.</summary>
        public readonly bool LimitReached;
        /// <summary>What LibreTranslate on this computer still needs, in its own language codes, or null.</summary>
        public readonly List<string> Missing;
        /// <summary>The service did not answer at all.</summary>
        public readonly bool Unreachable;
        public TranslationException(string message, bool limitReached = false, List<string> missing = null, bool unreachable = false) : base(message) { LimitReached = limitReached; Missing = missing; Unreachable = unreachable; }
    }

    public interface ITranslator
    {
        Task<List<string>> TranslateAsync(IList<string> paragraphs, string ocrLanguage, TargetLanguage target, CancellationToken cancel);
    }

    public static class Translators
    {
        /// <summary>The service that helps out, or null when there is none.</summary>
        public static Service Second(Settings s) => Services.All.FirstOrDefault(x => x.Id == s.SecondService && x.Id != Services.For(s.Service).Id);

        /// <summary>What a translation is saved under. One by the second service is only used again with the same two services.</summary>
        public static string SavedAs(Settings s, bool bySecond) => s.Reword ? Rewording.SavedAs(DraftSavedAs(s, bySecond), LocalAi.Reworder(s).Id) : DraftSavedAs(s, bySecond);

        static string DraftSavedAs(Settings s, bool bySecond) => s.Service + " " + s.Target + (bySecond ? ", by " + Second(s)?.Id : "");

        /// <summary>The service chosen in Settings, with the second service and the second language behind it.</summary>
        public static ITranslator For(Settings s)
        {
            string also = OtherLanguage.Of(s);
            return also == null ? From(s, s.OcrLanguage) : new OtherLanguage(From(s, s.OcrLanguage), From(s, also), s.OcrLanguage, also);
        }

        static ITranslator From(Settings s, string from)
        {
            var first = One(s, s.Service, from); var second = Second(s);
            return second == null ? first : new SecondService(first, One(s, second.Id, from), string.Join("|", s.Service, s.GetKey(s.Service), s.MicrosoftRegion, s.LibreAddress, s.Target));
        }

        static ITranslator One(Settings s, string service, string from)
        {
            switch (service)
            {
                case "DeepL": return new DeepLTranslator(s.GetKey("DeepL")) { From = from };
                case "Google": return new GoogleTranslator(s.GetKey("Google")) { From = from };
                case "Microsoft": return new MicrosoftTranslator(s.GetKey("Microsoft"), s.MicrosoftRegion) { From = from };
                case "LibreTranslate": return new LibreTranslator(s.LibreAddress, s.GetKey("LibreTranslate")) { From = from };
                default: return new MyMemoryTranslator(s.GetKey("MyMemory")) { From = from };
            }
        }
    }

    /// <summary>What all services have in common: leaves out what needs no translation, and sends the rest in parts of one language.</summary>
    public abstract class ServiceTranslator : ITranslator
    {
        /// <summary>The language that the person chose for the images, or null for automatic.</summary>
        public string From;
        protected abstract string Id { get; }
        protected virtual int MostTexts => 50;
        protected virtual int MostCharacters => 4500;
        protected string Name => Services.For(Id).Name;

        /// <param name="source">The service's code for the language of the texts, or null when it is not certain.</param>
        protected abstract Task<List<string>> SendAsync(IList<string> texts, string source, string target, CancellationToken cancel);

        public async Task<List<string>> TranslateAsync(IList<string> paragraphs, string ocrLanguage, TargetLanguage target, CancellationToken cancel)
        {
            string to = target.CodeFor(Id);
            if (to == null) throw new TranslationException(Name + " cannot translate to " + target.Name + ". Choose another language or service in Settings.", true);
            var result = paragraphs.ToArray();
            var work = new List<KeyValuePair<int, string>>(); // a place in the list, and the code of its language
            for (int i = 0; i < result.Length; i++)
            {
                if (!result[i].Any(char.IsLetter)) continue;
                string source = TextTools.GuessLanguage(result[i], ocrLanguage, From);
                if (source == target.Code) continue;
                work.Add(new KeyValuePair<int, string>(i, source == null ? null : SourceCode(source)));
            }
            foreach (var group in work.GroupBy(w => w.Value))
            {
                var places = group.Select(w => w.Key).ToList();
                for (int start = 0; start < places.Count;)
                {
                    int count = 1, length = result[places[start]].Length;
                    while (start + count < places.Count && count < MostTexts && length + result[places[start + count]].Length <= MostCharacters)
                        length += result[places[start + count++]].Length;
                    var batch = places.Skip(start).Take(count).ToList();
                    var translated = await SendAsync(batch.Select(p => result[p]).ToList(), group.Key, to, cancel).ConfigureAwait(false);
                    if (translated.Count != batch.Count) throw new TranslationException(Name + " sent an incomplete answer.");
                    for (int n = 0; n < batch.Count; n++) result[batch[n]] = translated[n];
                    start += count;
                }
            }
            return result.ToList();
        }

        protected virtual string SourceCode(string language) => TargetLanguage.Find(language)?.CodeFor(Id);

        protected void NeedKey(string key)
        {
            if (key.Length == 0) throw new TranslationException(Name + " needs an API key. Add it in Settings in the MagTrad app.", true);
        }

        protected static HttpRequestMessage Post(string url, object body)
        {
            try
            {
                return new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(body), Encoding.UTF8, "application/json")
                };
            }
            catch (UriFormatException) { throw new TranslationException("The address of the translation server in Settings is not valid.", true); }
        }

        protected TranslationException Unreadable() => new TranslationException(Name + " sent an answer that could not be read.");

        /// <summary>A value inside an answer, by names and positions, or null.</summary>
        protected static object Dig(object json, params object[] path)
        {
            foreach (object step in path)
            {
                object next = null;
                if (step is string name) (json as IDictionary<string, object>)?.TryGetValue(name, out next);
                else if (json is object[] list && (int)step < list.Length) next = list[(int)step];
                json = next;
            }
            return json;
        }
    }

    static class Web
    {
        public static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

        public static async Task<KeyValuePair<HttpStatusCode, object>> SendAsync(HttpRequestMessage request, string service, CancellationToken cancel)
        {
            HttpResponseMessage response;
            string body;
            try
            {
                response = await Client.SendAsync(request, cancel).ConfigureAwait(false);
                body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            catch (HttpRequestException e) { throw new TranslationException("Could not reach " + service + ": " + (e.InnerException ?? e).Message, unreachable: true); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new TranslationException(service + " did not answer in time.", unreachable: true); }
            object json = null;
            try { json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(body); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new KeyValuePair<HttpStatusCode, object>(response.StatusCode, json);
        }
    }

    /// <summary>MyMemory: free, no account, 500 bytes per request and 5,000 characters a day, or 50,000 with an e-mail address.</summary>
    public sealed class MyMemoryTranslator : ServiceTranslator
    {
        readonly string _email, _url;
        public MyMemoryTranslator(string email = null, string url = "https://api.mymemory.translated.net/get") { _email = (email ?? "").Trim(); _url = url; }
        protected override string Id => "MyMemory";
        protected override int MostTexts => 1;

        protected override async Task<List<string>> SendAsync(IList<string> texts, string source, string target, CancellationToken cancel)
        {
            var done = new List<string>();
            foreach (string part in TextTools.SplitByBytes(texts[0], 480))
                done.Add(await OneAsync(part, source ?? "Autodetect", target, cancel).ConfigureAwait(false));
            return new List<string> { string.Join(" ", done) };
        }

        async Task<string> OneAsync(string text, string source, string target, CancellationToken cancel)
        {
            string url = _url + "?q=" + Uri.EscapeDataString(text) + "&langpair=" + Uri.EscapeDataString(source + "|" + target)
                + (_email.Length > 0 ? "&de=" + Uri.EscapeDataString(_email) : "");
            var reply = await Web.SendAsync(new HttpRequestMessage(HttpMethod.Get, url), "MyMemory", cancel).ConfigureAwait(false);
            string status = Convert.ToString(Dig(reply.Value, "responseStatus")), details = Convert.ToString(Dig(reply.Value, "responseDetails"));
            string translated = Dig(reply.Value, "responseData", "translatedText") as string, all = details + " " + translated;
            if ((int)reply.Key == 429 || status == "429" || all.IndexOf("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new TranslationException("MyMemory's free limit for today is used up. It resets within 24 hours. In Settings you can " + (_email.Length > 0 ? "" : "add an e-mail address for a higher limit, or ") + "switch to another service.", true);
            // The text is already in the language asked for.
            if (all.IndexOf("TWO DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase) >= 0) return text;
            if (reply.Key != HttpStatusCode.OK || status != "200" || string.IsNullOrEmpty(translated))
                throw new TranslationException("MyMemory could not translate this (" + (details.Length > 0 ? details : "HTTP " + (int)reply.Key) + ").");
            return WebUtility.HtmlDecode(translated);
        }
    }

    /// <summary>DeepL, with the person's own API key. Keys that end in ":fx" belong to the free plan.</summary>
    public sealed class DeepLTranslator : ServiceTranslator
    {
        readonly string _key, _url;
        public DeepLTranslator(string key, string url = null)
        {
            _key = (key ?? "").Trim();
            _url = url ?? (_key.EndsWith(":fx") ? "https://api-free.deepl.com" : "https://api.deepl.com") + "/v2/translate";
        }
        protected override string Id => "DeepL";

        // As a source, DeepL only knows the language without its variant.
        protected override string SourceCode(string language) => base.SourceCode(language)?.Split('-')[0];

        protected override async Task<List<string>> SendAsync(IList<string> texts, string source, string target, CancellationToken cancel)
        {
            NeedKey(_key);
            var body = new Dictionary<string, object> { ["text"] = texts, ["target_lang"] = target };
            if (source != null) body["source_lang"] = source;
            var request = Post(_url, body);
            request.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + _key);
            var reply = await Web.SendAsync(request, "DeepL", cancel).ConfigureAwait(false);
            switch ((int)reply.Key)
            {
                case 200: break;
                case 403: throw new TranslationException("DeepL did not accept the API key.", true);
                case 456: throw new TranslationException("Your DeepL character limit is used up.", true);
                case 429: case 529: throw new TranslationException("DeepL is busy. Try again in a moment.");
                default: throw new TranslationException("DeepL returned an error (" + (Dig(reply.Value, "message") as string ?? "HTTP " + (int)reply.Key) + ").");
            }
            var list = Dig(reply.Value, "translations") as object[];
            if (list == null) throw Unreadable();
            return list.Select(t => Dig(t, "text") as string ?? throw Unreadable()).ToList();
        }
    }

    /// <summary>Google's Cloud Translation, Basic edition, with the person's own API key.</summary>
    public sealed class GoogleTranslator : ServiceTranslator
    {
        readonly string _key, _url;
        public GoogleTranslator(string key, string url = "https://translation.googleapis.com/language/translate/v2") { _key = (key ?? "").Trim(); _url = url; }
        protected override string Id => "Google";

        protected override async Task<List<string>> SendAsync(IList<string> texts, string source, string target, CancellationToken cancel)
        {
            NeedKey(_key);
            var body = new Dictionary<string, object> { ["q"] = texts, ["target"] = target, ["format"] = "text" };
            if (source != null) body["source"] = source;
            var request = Post(_url, body);
            request.Headers.TryAddWithoutValidation("X-goog-api-key", _key);
            var reply = await Web.SendAsync(request, Name, cancel).ConfigureAwait(false);
            if (reply.Key != HttpStatusCode.OK)
            {
                string message = Dig(reply.Value, "error", "message") as string ?? "HTTP " + (int)reply.Key;
                if ((int)reply.Key == 429) throw new TranslationException("Google Translate is busy, or a limit of your key is reached: " + message, true);
                bool refused = (int)reply.Key == 401 || (int)reply.Key == 403 || message.IndexOf("API key", StringComparison.OrdinalIgnoreCase) >= 0;
                throw new TranslationException(refused ? "Google Translate did not accept the API key: " + message : "Google Translate returned an error: " + message, refused);
            }
            var list = Dig(reply.Value, "data", "translations") as object[];
            if (list == null) throw Unreadable();
            return list.Select(t => Dig(t, "translatedText") as string ?? throw Unreadable()).ToList();
        }
    }

    /// <summary>Microsoft Translator, with the key of the person's own Azure resource.</summary>
    public sealed class MicrosoftTranslator : ServiceTranslator
    {
        readonly string _key, _region, _url;
        public MicrosoftTranslator(string key, string region, string url = "https://api.cognitive.microsofttranslator.com/translate")
        {
            // Azure shows a region as "West Europe" in some places and as "westeurope" in others.
            _key = (key ?? "").Trim(); _region = (region ?? "").Replace(" ", "").ToLowerInvariant(); _url = url;
        }
        protected override string Id => "Microsoft";

        protected override async Task<List<string>> SendAsync(IList<string> texts, string source, string target, CancellationToken cancel)
        {
            NeedKey(_key);
            var request = Post(_url + "?api-version=3.0&to=" + target + (source != null ? "&from=" + source : ""), texts.Select(t => new Dictionary<string, object> { ["Text"] = t }).ToArray());
            request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", _key);
            if (_region.Length > 0 && _region != "global") request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Region", _region);
            var reply = await Web.SendAsync(request, Name, cancel).ConfigureAwait(false);
            if (reply.Key != HttpStatusCode.OK)
            {
                string message = Dig(reply.Value, "error", "message") as string ?? "HTTP " + (int)reply.Key;
                switch ((int)reply.Key)
                {
                    case 401: throw new TranslationException("Microsoft Translator did not accept the key. Check the key and its region in Settings.", true);
                    case 403: throw new TranslationException("Microsoft Translator refused this, which usually means that the month's characters are used up: " + message, true);
                    case 429: throw new TranslationException("Microsoft Translator is busy. Try again in a moment.");
                    default: throw new TranslationException("Microsoft Translator returned an error: " + message);
                }
            }
            var list = reply.Value as object[];
            if (list == null) throw Unreadable();
            return list.Select(t => Dig(t, "translations", 0, "text") as string ?? throw Unreadable()).ToList();
        }
    }

    /// <summary>LibreTranslate, on its own website or on a server of the person's.</summary>
    public sealed class LibreTranslator : ServiceTranslator
    {
        public const string Website = "https://libretranslate.com";
        readonly string _key, _url;
        readonly bool _here;
        public LibreTranslator(string address, string key) { _here = address == LocalLibre.Address; _key = _here ? "" : (key ?? "").Trim(); _url = Complete(address) + "/translate"; }
        protected override string Id => "LibreTranslate";
        protected override int MostTexts => 20;
        protected override int MostCharacters => 1800; // libretranslate.com takes 2,000 at a time

        /// <summary>Lets the person type just "localhost:5000".</summary>
        public static string Complete(string address)
        {
            address = (address ?? "").Trim().TrimEnd('/');
            if (address.Length == 0) return Website;
            if (address.EndsWith("/translate", StringComparison.OrdinalIgnoreCase)) address = address.Substring(0, address.Length - 10);
            if (address.Contains("://")) return address;
            string host = address.Split(':', '/')[0];
            bool near = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || !host.Contains(".") || host.Split('.').All(p => p.All(char.IsDigit));
            return (near ? "http://" : "https://") + address;
        }

        protected override async Task<List<string>> SendAsync(IList<string> texts, string source, string target, CancellationToken cancel)
        {
            if (_url.StartsWith(Website)) NeedKey(_key);
            if (_here) await LocalLibre.ReadyAsync(source, target, cancel).ConfigureAwait(false);
            var body = new Dictionary<string, object> { ["q"] = texts, ["source"] = source ?? "auto", ["target"] = target, ["format"] = "text" };
            if (_key.Length > 0) body["api_key"] = _key;
            var reply = await Web.SendAsync(Post(_url, body), Name, cancel).ConfigureAwait(false);
            if (reply.Key != HttpStatusCode.OK)
            {
                string message = Dig(reply.Value, "error") as string ?? "HTTP " + (int)reply.Key;
                bool refused = (int)reply.Key == 401 || (int)reply.Key == 403 || message.IndexOf("API key", StringComparison.OrdinalIgnoreCase) >= 0;
                throw new TranslationException("LibreTranslate " + (refused ? "did not accept this: " : "returned an error: ") + message, refused);
            }
            var list = Dig(reply.Value, "translatedText") as object[];
            if (list == null) throw Unreadable();
            return list.Select(t => t as string ?? throw Unreadable()).ToList();
        }
    }
}
