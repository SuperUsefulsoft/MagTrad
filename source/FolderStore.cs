using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    /// <summary>
    /// Keeps what was read and translated in a subfolder beside the images, one small file per image,
    /// so that nothing has to be read or sent twice.
    /// </summary>
    public static class FolderStore
    {
        public const string FolderName = "MagTrad data";
        /// <summary>The name from before the app was called MagTrad. Folders that have it keep it.</summary>
        public const string OldFolderName = "Image Translate data";
        const int Format = 1;
        static readonly object Gate = new object();

        public sealed class SavedLine { public string Text { get; set; } public double[] Box { get; set; } }
        public sealed class SavedBlock { public string Text { get; set; } public List<SavedLine> Lines { get; set; } public bool Effect { get; set; } }
        public sealed class SavedImage
        {
            public int Format { get; set; }
            public long Size { get; set; }
            public long Modified { get; set; }
            /// <summary>How the text was read: the language chosen, or all the ones that were installed.</summary>
            public string ReadWith { get; set; }
            public string Language { get; set; }
            public List<SavedBlock> Blocks { get; set; }
            /// <summary>One list per service and language, such as "DeepL en".</summary>
            public Dictionary<string, List<string>> Translations { get; set; }
        }

        public static string FileFor(string image)
        {
            string folder = Path.GetDirectoryName(image), old = Path.Combine(folder, OldFolderName);
            return Path.Combine(Directory.Exists(old) ? old : Path.Combine(folder, FolderName), Path.GetFileName(image) + ".json");
        }

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        /// <summary>What was saved, or null when there is nothing or the image has changed since.</summary>
        public static SavedImage Load(string image, string readWith)
        {
            try
            {
                string file = FileFor(image);
                if (!File.Exists(file)) return null;
                SavedImage saved;
                lock (Gate) saved = Json().Deserialize<SavedImage>(File.ReadAllText(file));
                var info = new FileInfo(image);
                bool usable = IsWhole(saved) && saved.ReadWith == readWith
                    && saved.Size == info.Length && saved.Modified == info.LastWriteTimeUtc.Ticks;
                return usable ? saved : null;
            }
            // A damaged file is the same as none: the image is read again and the file replaced.
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException) { return null; }
        }

        /// <summary>Whether nothing that is needed is missing, as in a damaged file.</summary>
        public static bool IsWhole(SavedImage saved) => saved != null && saved.Format == Format && saved.Blocks != null && saved.Translations != null
            && saved.Blocks.All(b => b.Text != null && b.Lines != null && b.Lines.Count > 0 && b.Lines.All(l => l.Box != null && l.Box.Length == 4));

        public static List<SavedBlock> ToSaved(IEnumerable<TextBlock> blocks) => blocks.Select(b => new SavedBlock
        {
            Text = b.Text, Effect = b.Effect,
            Lines = b.Lines.Select(l => new SavedLine { Text = l.Text, Box = new[] { l.Left, l.Top, l.Right, l.Bottom } }).ToList()
        }).ToList();

        public static List<string> Translation(SavedImage saved, string translatedWith)
        {
            if (saved == null) return null;
            if (saved.Blocks.Count == 0) return new List<string>();
            List<string> found;
            return saved.Translations.TryGetValue(translatedWith, out found) && found != null && found.Count == saved.Blocks.Count ? found : null;
        }

        /// <summary>The same, or else the one by the second service.</summary>
        public static List<string> Translation(SavedImage saved, string translatedWith, string secondWith, out bool bySecond)
        {
            var found = Translation(saved, translatedWith);
            bySecond = found == null && secondWith != null && (found = Translation(saved, secondWith)) != null;
            return found;
        }

        public static List<TextBlock> Blocks(SavedImage saved) => saved.Blocks.Select(b =>
        {
            var block = new TextBlock { Text = b.Text, Effect = b.Effect };
            block.Lines.AddRange(b.Lines.Select(l => new TextLine { Text = l.Text, Left = l.Box[0], Top = l.Box[1], Right = l.Box[2], Bottom = l.Box[3] }));
            return block;
        }).ToList();

        /// <summary>Saves a reading and, when given, a translation of it. Translations by other services are kept.</summary>
        /// <returns>Null, or why it could not be saved.</returns>
        public static string Save(string image, string readWith, OcrOutput reading, string translatedWith, List<string> translation)
        {
            try
            {
                lock (Gate)
                {
                    var info = new FileInfo(image);
                    var old = Load(image, readWith);
                    var saved = new SavedImage
                    {
                        Format = Format, Size = info.Length, Modified = info.LastWriteTimeUtc.Ticks, ReadWith = readWith, Language = reading.Language,
                        Blocks = ToSaved(reading.Blocks),
                        Translations = new Dictionary<string, List<string>>()
                    };
                    // Other translations still belong to this text only if the text is the same.
                    if (old != null && old.Blocks.Select(b => b.Text).SequenceEqual(saved.Blocks.Select(b => b.Text))) saved.Translations = old.Translations;
                    if (translation != null) saved.Translations[translatedWith] = translation;

                    string file = FileFor(image), temporary = file + ".tmp";
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllText(temporary, Json().Serialize(saved));
                    if (File.Exists(file)) File.Delete(file);
                    File.Move(temporary, file);
                }
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return e.Message; }
        }

        public static void Forget(string image)
        {
            try { lock (Gate) if (File.Exists(FileFor(image))) File.Delete(FileFor(image)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
