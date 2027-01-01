using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>LibreTranslate on this computer: installed by MagTrad in a folder of its own, and started when a translation needs it.</summary>
    public static class LocalLibre
    {
        /// <summary>Saved as the server's address when the person chooses "On this PC". Not the usual port 5000, where somebody's own server may be.</summary>
        public const string Address = "http://127.0.0.1:5017";
        /// <summary>Installed the first time when the language in the images is automatic.</summary>
        public static readonly string[] Usual = { "ja", "zh", "zt", "ko" };

        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagTradLibreTranslate");
        static string Python => Path.Combine(Folder, "env", "Scripts", "pythonw.exe");

        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        static readonly SemaphoreSlim Turn = new SemaphoreSlim(1);
        static Process _server;

        public static bool Chosen(Settings s) => (s.Service == "LibreTranslate" || s.SecondService == "LibreTranslate") && s.LibreAddress == Address;
        public static bool Installed => File.Exists(Python) && Pairs().Count > 0;
        public static bool Installing { get; private set; }

        /// <summary>The pairs that are there, such as "ja en". The installer writes this list last, when everything is complete.</summary>
        static HashSet<string> Pairs()
        {
            try { return new HashSet<string>(File.ReadAllLines(Path.Combine(Folder, "languages.txt")).Where(l => l.Length > 0)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new HashSet<string>(); }
        }

        /// <summary>The languages that are still to be installed, in LibreTranslate's codes. Everything goes by way of English.</summary>
        public static List<string> Missing(IEnumerable<string> from, string to)
        {
            var there = File.Exists(Python) ? Pairs() : new HashSet<string>();
            var missing = from.Where(f => f != null && f != "en" && f != to && !there.Contains(f + " en")).Distinct().ToList();
            if (to != "en" && !there.Contains("en " + to)) missing.Add(to);
            return missing;
        }

        /// <summary>About how much an installation downloads, in MB.</summary>
        public static int Size(int languages) => (Installed ? 0 : 175) + 95 * languages;

        /// <summary>Installs LibreTranslate, or adds languages to it, in a window that shows the progress. False when it did not work.</summary>
        public static async Task<bool> InstallAsync(IEnumerable<string> languages, string to)
        {
            string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libretranslate", "install.ps1");
            if (Installing || !File.Exists(script)) return false;
            string from = string.Join(",", languages.Where(l => l != to).DefaultIfEmpty("en"));
            string shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            Installing = true;
            try
            {
                using (var run = Process.Start(new ProcessStartInfo(shell, "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Folder \"" + Folder + "\" -From " + from + " -To " + to) { UseShellExecute = true }))
                    return await Task.Run(() => { run.WaitForExit(); return run.ExitCode == 0; }).ConfigureAwait(false);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { return false; }
            finally { Installing = false; }
        }

        /// <summary>Makes sure that the server runs and has the languages.</summary>
        public static async Task ReadyAsync(string source, string target, CancellationToken cancel)
        {
            var missing = Missing(new[] { source }, target);
            if (!Installed) throw new TranslationException("LibreTranslate is not installed on this PC yet. Install it in the MagTrad app.", true, missing);
            if (missing.Count > 0) throw new TranslationException("LibreTranslate on this PC does not have " + Names(missing) + " yet. Add it in the MagTrad app.", true, missing);
            await Turn.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (await AnswersAsync(cancel).ConfigureAwait(false)) return;
                Process server;
                // Started by Windows itself and not as a child that shares this program's connections: a browser would wait for it to end.
                try { server = Process.Start(new ProcessStartInfo(Python, "-I \"" + Path.Combine(Folder, "serve.py") + "\" " + new Uri(Address).Port) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Folder }); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { throw new TranslationException("LibreTranslate could not be started: " + e.Message, true); }
                _server?.Dispose(); _server = server;
                for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < 90;)
                {
                    bool ended = server == null || server.HasExited; // also when another program of MagTrad was a moment earlier
                    if (await AnswersAsync(cancel).ConfigureAwait(false)) return;
                    if (ended) break;
                    await Task.Delay(200, cancel).ConfigureAwait(false);
                }
                throw new TranslationException("LibreTranslate could not be started. The reason is in " + Path.Combine(Folder, "log.txt") + ".", true);
            }
            finally { Turn.Release(); }
        }

        static async Task<bool> AnswersAsync(CancellationToken cancel)
        {
            try { using (var response = await Client.GetAsync(Address + "/languages", cancel).ConfigureAwait(false)) return response.IsSuccessStatusCode; }
            catch (HttpRequestException) { return false; }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return false; }
        }

        /// <summary>Ends the server if this program started it. Otherwise it ends by itself after 15 minutes without use.</summary>
        public static void Stop()
        {
            try { if (_server != null && !_server.HasExited) _server.Kill(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { }
            _server = null;
        }

        public static string Names(IEnumerable<string> codes) => string.Join(", ", codes.Select(c => TargetLanguage.All.FirstOrDefault(l => l.CodeFor("LibreTranslate") == c)?.Name ?? c));
    }
}
