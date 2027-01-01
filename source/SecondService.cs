using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>A translator that can turn to the second service.</summary>
    public interface IHelped
    {
        /// <summary>Whether the last translation, or a part of it, came from the second service.</summary>
        bool Used { get; }
        /// <summary>Why the first service was not used, or null.</summary>
        string Problem { get; }
    }

    /// <summary>Translates with the chosen service, and with a second one when that fails. Made anew for each piece of work.</summary>
    public sealed class SecondService : ITranslator, IHelped
    {
        /// <summary>A service that has refused is left alone for a while, so that the next images do not wait for it.</summary>
        sealed class Trouble { public int InARow; public DateTime Until; public TranslationException Last; }

        static readonly Dictionary<string, Trouble> Troubles = new Dictionary<string, Trouble>();
        static readonly TimeSpan AfterLimit = TimeSpan.FromMinutes(30), AfterFailures = TimeSpan.FromMinutes(5);
        const int Failures = 3;

        readonly ITranslator _first, _second;
        readonly string _key;

        public bool Used { get; private set; }
        public string Problem { get; private set; }

        /// <param name="key">What the first service is remembered by. Another key or address is another service.</param>
        public SecondService(ITranslator first, ITranslator second, string key) { _first = first; _second = second; _key = key; }

        /// <summary>Gives every service another chance, such as after a change in Settings.</summary>
        public static void TryAgain() { lock (Troubles) Troubles.Clear(); }

        public static bool IsUsed(ITranslator translator) => (translator as IHelped)?.Used == true;
        public static string ProblemOf(ITranslator translator) => (translator as IHelped)?.Problem;

        public async Task<List<string>> TranslateAsync(IList<string> paragraphs, string ocrLanguage, TargetLanguage target, CancellationToken cancel)
        {
            Used = false; Problem = null;
            var problem = Resting();
            if (problem == null)
                try
                {
                    var translated = await _first.TranslateAsync(paragraphs, ocrLanguage, target, cancel).ConfigureAwait(false);
                    lock (Troubles) Troubles.Remove(_key);
                    return translated;
                }
                catch (TranslationException e) { problem = e; Remember(e); }
            Problem = problem.Message;
            try
            {
                // All of it, so that one image is not in two styles.
                var translated = await _second.TranslateAsync(paragraphs, ocrLanguage, target, cancel).ConfigureAwait(false);
                Used = true;
                return translated;
            }
            catch (TranslationException e)
            {
                throw new TranslationException(problem.Message + " The second service failed too: " + e.Message, problem.LimitReached && e.LimitReached, e.Missing ?? problem.Missing, problem.Unreachable || e.Unreachable);
            }
        }

        /// <summary>Why the first service is left alone now, or null.</summary>
        TranslationException Resting()
        {
            lock (Troubles) { Trouble t; return Troubles.TryGetValue(_key, out t) && t.Until > DateTime.UtcNow ? t.Last : null; }
        }

        void Remember(TranslationException e)
        {
            // A missing language says nothing about images in other languages.
            if (e.Missing != null && e.Missing.Count > 0) return;
            lock (Troubles)
            {
                Trouble t;
                if (!Troubles.TryGetValue(_key, out t)) Troubles[_key] = t = new Trouble();
                t.InARow++; t.Last = e;
                if (e.LimitReached) t.Until = DateTime.UtcNow + AfterLimit;
                else if (t.InARow >= Failures) t.Until = DateTime.UtcNow + AfterFailures;
            }
        }
    }
}
