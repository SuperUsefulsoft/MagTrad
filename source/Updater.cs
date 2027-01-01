using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>A newer version that is published on GitHub.</summary>
    public sealed class Update { public Version Version; public string Url, Sha256; public long Size; }

    /// <summary>The message is meant for the person.</summary>
    public sealed class UpdateException : Exception { public UpdateException(string message) : base(message) { } }

    /// <summary>
    /// Looks for a newer version among the releases on GitHub, and puts it in place of this one. Windows lets files of a running
    /// program be renamed, though not replaced. So the old ones are set aside, and deleted at the next start.
    /// </summary>
    public sealed class Updater
    {
        const string Repository = "SuperUsefulsoft/MagTrad", Aside = ".magtrad-old";
        const long Largest = 400L << 20;
        /// <summary>The folders beside the program that belong to it.</summary>
        static readonly string[] Folders = { "", "fonts", "browser add-on", "browser add-on\\icons", "licences", "libretranslate" };

        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

        readonly string _api, _downloads, _folder, _work;

        public Updater() : this("https://api.github.com/repos/" + Repository, "https://github.com/" + Repository + "/releases/download/", AppDomain.CurrentDomain.BaseDirectory, Path.Combine(WebImages.DataFolder, "update")) { }

        /// <param name="downloads">What the address of a download has to start with.</param>
        /// <param name="folder">The folder of the program.</param>
        /// <param name="work">A folder for the download, which is emptied.</param>
        public Updater(string api, string downloads, string folder, string work) { _api = api; _downloads = downloads; _folder = folder; _work = work; }

        public static Version Current => Short(typeof(Updater).Assembly.GetName().Version);

        static Version Short(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        // ---- Looking ----

        /// <returns>The published version when it is newer than this one, or null.</returns>
        public async Task<Update> FindAsync(Version current, CancellationToken cancel)
        {
            try
            {
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(20));
                    using (var request = new HttpRequestMessage(HttpMethod.Get, _api + "/releases/latest"))
                    {
                        // GitHub refuses requests without a name. This tells it nothing about the person.
                        request.Headers.Add("User-Agent", "MagTrad");
                        request.Headers.Add("Accept", "application/vnd.github+json");
                        using (var response = await Client.SendAsync(request, limit.Token).ConfigureAwait(false))
                        {
                            if ((int)response.StatusCode == 404) throw new UpdateException("No version is published on GitHub yet.");
                            if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429) throw new UpdateException("GitHub was asked too often. Try again in an hour.");
                            if (!response.IsSuccessStatusCode) throw new UpdateException("GitHub answered with error " + (int)response.StatusCode + ".");
                            return Read(await response.Content.ReadAsStringAsync().ConfigureAwait(false), current);
                        }
                    }
                }
            }
            catch (HttpRequestException) { throw new UpdateException("GitHub could not be reached."); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new UpdateException("GitHub did not answer in time."); }
        }

        Update Read(string json, Version current)
        {
            object found;
            try { found = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { throw new UpdateException("GitHub gave an answer that could not be read."); }
            Func<object, string, object> get = (o, name) => { object value = null; (o as IDictionary<string, object>)?.TryGetValue(name, out value); return value; };
            var tag = Regex.Match(get(found, "tag_name") as string ?? "", @"^v(\d{1,5}\.\d{1,5}\.\d{1,5})$");
            if (!tag.Success) return null; // such as a release of the Android app
            var version = new Version(tag.Groups[1].Value);
            if (version <= current) return null;
            string wanted = "MagTrad-" + version + ".zip";
            var file = (get(found, "assets") as object[] ?? new object[0]).FirstOrDefault(a => get(a, "name") as string == wanted);
            string url = get(file, "browser_download_url") as string ?? "", digest = get(file, "digest") as string ?? "";
            if (!url.StartsWith(_downloads, StringComparison.Ordinal) || !Regex.IsMatch(digest, "^sha256:[0-9a-fA-F]{64}$")) return null; // still being uploaded
            return new Update { Version = version, Url = url, Sha256 = digest.Substring(7), Size = Convert.ToInt64(get(file, "size") ?? 0) };
        }

        // ---- Installing ----

        /// <summary>Downloads and checks it, and puts it in place. This program goes on with its old files until it is started again.</summary>
        /// <param name="progress">Gets the part that was downloaded, from 0 to 1.</param>
        /// <exception cref="UpdateException">Nothing has changed then.</exception>
        public async Task InstallAsync(Update update, Action<double> progress, CancellationToken cancel)
        {
            try
            {
                Empty(_work);
                Directory.CreateDirectory(_work);
                // Before the download, as it may be a folder that only an administrator can change.
                string probe = Path.Combine(_folder, Guid.NewGuid().ToString("N") + Aside);
                File.WriteAllText(probe, ""); File.Delete(probe);

                string zip = Path.Combine(_work, "new.zip"), unpacked = Path.Combine(_work, "new");
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    limit.CancelAfter(TimeSpan.FromMinutes(20));
                    await DownloadAsync(update, zip, progress, limit.Token).ConfigureAwait(false);
                }
                ZipFile.ExtractToDirectory(zip, unpacked); // refuses names that lead out of the folder
                string root = Path.Combine(unpacked, "MagTrad"), program = Path.Combine(root, "MagTrad.exe");
                Version inside;
                if (!File.Exists(program) || !Version.TryParse(FileVersionInfo.GetVersionInfo(program).FileVersion, out inside) || Short(inside) != update.Version)
                    throw new UpdateException("The download is not MagTrad " + update.Version + ".");
                cancel.ThrowIfCancellationRequested();
                Replace(root);
                Empty(_work);
            }
            catch (HttpRequestException) { throw new UpdateException("The download from GitHub failed."); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new UpdateException("The download took too long."); }
            catch (UnauthorizedAccessException) { throw new UpdateException("MagTrad may not change its own folder, " + _folder + ". Move it to a folder of your own, or download the new version yourself."); }
            catch (InvalidDataException) { throw new UpdateException("The download is damaged."); }
            catch (IOException e) { throw new UpdateException(e.Message); }
        }

        async Task DownloadAsync(Update update, string to, Action<double> progress, CancellationToken cancel)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, update.Url))
            {
                request.Headers.Add("User-Agent", "MagTrad");
                using (var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
                using (var sha = SHA256.Create())
                {
                    response.EnsureSuccessStatusCode();
                    using (var from = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var file = File.Create(to))
                    {
                        var part = new byte[1 << 16]; long total = 0;
                        for (int n; (n = await from.ReadAsync(part, 0, part.Length, cancel).ConfigureAwait(false)) > 0;)
                        {
                            if ((total += n) > Largest) throw new UpdateException("The download is larger than it should be.");
                            sha.TransformBlock(part, 0, n, null, 0);
                            file.Write(part, 0, n);
                            if (update.Size > 0) progress?.Invoke(Math.Min(1, total / (double)update.Size));
                        }
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    if (!string.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), update.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new UpdateException("The download is damaged or was changed. Nothing was installed.");
                }
            }
        }

        /// <summary>Replaces the files that differ. When one fails, all go back to how they were.</summary>
        void Replace(string root)
        {
            // In a copy of the source code, Git looks after everything but the programs.
            bool source = Directory.Exists(Path.Combine(_folder, ".git"));
            var done = new List<Tuple<string, string>>(); // the file, and where the old one is, or null
            try
            {
                foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string name = file.Substring(root.Length + 1), target = Path.Combine(_folder, name);
                    if (!Folders.Contains(Path.GetDirectoryName(name), StringComparer.OrdinalIgnoreCase)) continue;
                    if (source && !new[] { ".exe", ".dll", ".config" }.Contains(Path.GetExtension(name).ToLowerInvariant())) continue;
                    if (File.Exists(target) && Same(file, target)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    string old = null;
                    if (File.Exists(target)) { old = target + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + Aside; File.Move(target, old); }
                    done.Add(Tuple.Create(target, old));
                    File.Copy(file, target);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                foreach (var one in Enumerable.Reverse(done))
                    try { File.Delete(one.Item1); if (one.Item2 != null) File.Move(one.Item2, one.Item1); }
                    catch (Exception again) when (again is IOException || again is UnauthorizedAccessException) { }
                throw;
            }
        }

        static bool Same(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));

        static void Empty(string folder) { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        /// <summary>Deletes the files that an update set aside. One that a browser still uses goes the next time.</summary>
        public void Clean()
        {
            foreach (string folder in Folders.Select(f => Path.Combine(_folder, f)).Where(Directory.Exists))
                try
                {
                    foreach (string old in Directory.GetFiles(folder, "*" + Aside))
                        try { File.Delete(old); }
                        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        // ---- Starting again ----

        const string Argument = "--updated";

        /// <summary>Starts the new version, which waits until this one has closed.</summary>
        public void StartAgain() => Process.Start(new ProcessStartInfo(Path.Combine(_folder, "MagTrad.exe"), Argument + " " + Process.GetCurrentProcess().Id) { UseShellExecute = false })?.Dispose();

        /// <summary>At the start, after an update: waits for the old version to close.</summary>
        /// <returns>The other arguments.</returns>
        public static string[] AfterUpdate(string[] args)
        {
            int at = Array.IndexOf(args, Argument), id;
            if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out id)) return args;
            try { using (var old = Process.GetProcessById(id)) if (old.ProcessName == Process.GetCurrentProcess().ProcessName) old.WaitForExit(20000); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { } // it has closed already
            return args.Where((a, i) => i != at && i != at + 1).ToArray();
        }
    }
}
