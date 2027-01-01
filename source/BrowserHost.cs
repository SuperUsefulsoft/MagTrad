using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>
    /// Answers the add-on in Chrome or Edge. The browser starts the program and talks to it over its standard input and
    /// output, so nothing listens on the network. Each message is its length in 4 bytes, followed by JSON.
    /// </summary>
    public sealed class BrowserHost
    {
        const int PartSize = 700000; // the browser takes at most 1 MB a message
        const int Largest = 64 * 1024 * 1024;
        readonly Stream _in, _out;
        readonly WebImages _images;
        readonly Func<Settings> _settings;
        readonly Action<string> _seen;
        readonly object _writing = new object();
        readonly ConcurrentDictionary<int, CancellationTokenSource> _working = new ConcurrentDictionary<int, CancellationTokenSource>();
        readonly SemaphoreSlim _turns = new SemaphoreSlim(2);

        /// <param name="seen">Called with the name of the browser when the add-on reports itself.</param>
        public BrowserHost(Stream input, Stream output, WebImages images, Func<Settings> settings, Action<string> seen)
        {
            _in = input; _out = output; _images = images; _settings = settings; _seen = seen;
        }

        /// <summary>Returns when the browser closes the connection.</summary>
        public void Run()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            while (true)
            {
                var head = Read(4);
                if (head == null) break;
                int length = BitConverter.ToInt32(head, 0);
                if (length <= 0 || length > Largest) break;
                var body = Read(length);
                if (body == null) break;
                IDictionary<string, object> message;
                try { message = json.DeserializeObject(Encoding.UTF8.GetString(body)) as IDictionary<string, object>; }
                catch (ArgumentException) { continue; }
                if (message == null || !message.TryGetValue("id", out object id) || !(id is int number)) continue;
                string type = Text(message, "type");
                if (type == "hello") { _seen(Text(message, "browser")); Write(new { id = number, ok = true }); }
                else if (type == "cancel") { if (_working.TryGetValue(number, out var work)) work.Cancel(); }
                else if (type == "translate") { var job = TranslateAsync(number, Text(message, "data"), message.TryGetValue("always", out object always) && true.Equals(always)); }
                else Write(new { id = number, error = "This add-on and the installed MagTrad do not match. Update both." });
            }
            foreach (var work in _working.Values) work.Cancel();
        }

        static string Text(IDictionary<string, object> message, string name) => message.TryGetValue(name, out object value) ? value as string ?? "" : "";

        async Task TranslateAsync(int id, string data, bool always)
        {
            var cancel = new CancellationTokenSource();
            _working[id] = cancel;
            try
            {
                await _turns.WaitAsync(cancel.Token).ConfigureAwait(false);
                byte[] result;
                try { result = await Task.Run(() => _images.TranslateAsync(Convert.FromBase64String(data), _settings(), always, cancel.Token)).ConfigureAwait(false); }
                finally { _turns.Release(); }
                if (result == null) { Write(new { id, none = true }); return; }
                string text = Convert.ToBase64String(result);
                int parts = (text.Length + PartSize - 1) / PartSize;
                for (int i = 0; i < parts; i++) Write(new { id, part = i, parts, data = text.Substring(i * PartSize, Math.Min(PartSize, text.Length - i * PartSize)) });
            }
            catch (OperationCanceledException) { Write(new { id, error = "Stopped." }); }
            catch (TranslationException e) { Write(new { id, error = e.Message, stop = true, limit = e.LimitReached }); }
            catch (Exception e) { Write(new { id, error = e.Message }); }
            finally { _working.TryRemove(id, out _); }
        }

        byte[] Read(int count)
        {
            var bytes = new byte[count];
            for (int got = 0; got < count;)
            {
                int n;
                try { n = _in.Read(bytes, got, count - got); } catch (IOException) { return null; }
                if (n <= 0) return null;
                got += n;
            }
            return bytes;
        }

        void Write(object message)
        {
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(message));
            lock (_writing)
                try { _out.Write(BitConverter.GetBytes(bytes.Length), 0, 4); _out.Write(bytes, 0, bytes.Length); _out.Flush(); }
                catch (IOException) { } // the browser has closed
        }
    }
}
