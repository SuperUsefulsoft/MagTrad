using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>Loads, reads and translates one image, using what was saved earlier where it can. Each stage can be awaited on its own.</summary>
    public sealed class PageJob
    {
        readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        readonly TaskCompletionSource<byte[]> _image = new TaskCompletionSource<byte[]>();

        public readonly string Key, Path;
        /// <summary>Part of the work on the whole folder, which goes on when another image is shown.</summary>
        public bool Background;
        /// <summary>True when everything was saved earlier. Known once Image is there.</summary>
        public bool WasSaved { get; private set; }
        /// <summary>Why the result could not be saved, or null.</summary>
        public string SaveError { get; private set; }
        /// <summary>The picture, available before its text has been read.</summary>
        public Task<byte[]> Image => _image.Task;
        public readonly Task<OcrOutput> Reading;
        public readonly Task<List<string>> Translation;

        /// <param name="effects">Reads sound effects, or null to leave them out.</param>
        /// <param name="plainReadWith">What a reading without sound effects is saved under. It is used where the one with them is not there yet.</param>
        /// <param name="pause">Time to wait before anything is sent, so that images only passed by are not translated.</param>
        public PageJob(string key, string path, string language, string readWith, TargetLanguage target, string translatedWith, IOcr ocr, ITranslator translator, TimeSpan pause, IEffectReader effects = null, string plainReadWith = null)
        {
            Key = key; Path = path;
            var cancel = _cancel.Token;
            var clock = Stopwatch.StartNew();
            List<string> savedTranslation = null;
            Dictionary<string, string> known = null;
            string saveAs = readWith;
            Reading = Task.Run(async () =>
            {
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    var saved = FolderStore.Load(path, readWith);
                    if (saved != null)
                    {
                        savedTranslation = FolderStore.Translation(saved, translatedWith);
                        WasSaved = savedTranslation != null;
                        var picture = await ocr.LoadAsync(bytes, cancel).ConfigureAwait(false);
                        _image.TrySetResult(picture);
                        return new OcrOutput { Image = picture, Language = saved.Language, Blocks = FolderStore.Blocks(saved) };
                    }
                    OcrOutput reading;
                    var plain = effects == null ? null : FolderStore.Load(path, plainReadWith);
                    if (plain != null)
                    {
                        // Only the sound effects are still missing. The rest need not be read or sent again.
                        var translated = FolderStore.Translation(plain, translatedWith);
                        if (translated != null) known = plain.Blocks.Zip(translated, (b, t) => new { b.Text, Translation = t }).GroupBy(b => b.Text).ToDictionary(g => g.Key, g => g.First().Translation);
                        var picture = await ocr.LoadAsync(bytes, cancel).ConfigureAwait(false);
                        _image.TrySetResult(picture);
                        reading = new OcrOutput { Image = picture, Language = plain.Language, Blocks = FolderStore.Blocks(plain) };
                    }
                    else reading = await ocr.ReadAsync(bytes, language, image => _image.TrySetResult(image), cancel).ConfigureAwait(false);
                    if (effects != null) await SoundEffects.AddAsync(reading, effects, cancel).ConfigureAwait(false);
                    // Without the sound effects it is saved as such, so that they are added later.
                    if (reading.EffectsProblem != null) saveAs = plainReadWith;
                    SaveError = FolderStore.Save(path, saveAs, reading, null, null);
                    return reading;
                }
                catch (OperationCanceledException) { _image.TrySetCanceled(); throw; }
                catch (Exception e) { _image.TrySetException(e); throw; }
            });
            Translation = Task.Run(async () =>
            {
                var reading = await Reading.ConfigureAwait(false);
                if (reading.Blocks.Count == 0) return new List<string>();
                if (savedTranslation != null) return savedTranslation;
                var left = pause - clock.Elapsed;
                if (left > TimeSpan.Zero) await Task.Delay(left, cancel).ConfigureAwait(false);
                var translated = await SoundEffects.TranslateAsync(reading.Blocks.Select(b => b.Text).ToList(), reading.Blocks.Select(b => b.Effect).ToList(), reading.Language, target, translator, effects, known, cancel).ConfigureAwait(false);
                SaveError = FolderStore.Save(path, saveAs, reading, translatedWith, translated);
                return translated;
            });
            // Failures of a page nobody waits for any more need no attention.
            foreach (var task in new Task[] { Image, Reading, Translation })
                task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        public bool Done => Translation.IsCompleted;
        public bool Failed => Translation.IsFaulted || Translation.IsCanceled;
        public void Cancel() => _cancel.Cancel();
    }
}
