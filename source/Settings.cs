using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ImageTranslate
{
    public sealed class Settings
    {
        public string Target { get; set; } = "en";
        public string OcrLanguage { get; set; }          // null means automatic
        /// <summary>A second language in the images, such as that of the sound effects, or null for none.</summary>
        public string AlsoLanguage { get; set; }
        public string Service { get; set; } = "MyMemory";
        /// <summary>The service to use when the first one fails, or null for none.</summary>
        public string SecondService { get; set; }
        public string ProtectedDeepLKey { get; set; }    // encrypted for this Windows account
        /// <summary>The same for the other services. For MyMemory it is an e-mail address.</summary>
        public Dictionary<string, string> ProtectedKeys { get; set; } = new Dictionary<string, string>();
        public string MicrosoftRegion { get; set; }
        public string LibreAddress { get; set; }
        public bool KeepOnTop { get; set; }
        /// <summary>Ask GitHub once a day whether there is a newer version.</summary>
        public bool CheckUpdates { get; set; } = true;
        /// <summary>When that was done last, in ticks of universal time.</summary>
        public long LastUpdateCheck { get; set; }
        public bool Maximized { get; set; }
        public string LastPath { get; set; }
        public bool WholeFolder { get; set; } = true;
        public bool Capitals { get; set; } = true;
        /// <summary>Fill in the drawing behind text outside bubbles, where the model for it is installed.</summary>
        public bool FillArt { get; set; } = true;
        /// <summary>Read sound effects with a model in LM Studio on this computer.</summary>
        public bool Effects { get; set; }
        /// <summary>Let the same model improve the wording of the translation.</summary>
        public bool Reword { get; set; }
        /// <summary>Have sound effects painted by the image model in ComfyUI.</summary>
        public bool Paint { get; set; }
        public string EffectsModel { get; set; }         // null means automatic
        public string EffectsAddress { get; set; } = LocalAi.DefaultAddress;
        /// <summary>Letter the translation in the style of the original text.</summary>
        public bool MatchStyle { get; set; } = true;
        /// <summary>How many images are shown next to each other: 1, 2 or 3.</summary>
        public int SideBySide { get; set; } = 1;
        public bool ShowTree { get; set; } = true;
        public int TreeWidth { get; set; }
        public bool ShowText { get; set; }
        public bool FitWidth { get; set; }
        public int[] Window { get; set; }

        // Named as the app was before it was called MagTrad, so that nothing set earlier is lost.
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ImageTranslate", "settings.json");

        public static Settings Load()
        {
            try { return new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException) { return new Settings(); }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        public string GetKey(string service)
        {
            string hidden = service == "DeepL" ? ProtectedDeepLKey : null;
            if (service != "DeepL") ProtectedKeys?.TryGetValue(service, out hidden);
            if (string.IsNullOrEmpty(hidden)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(hidden), null, DataProtectionScope.CurrentUser)); }
            catch (Exception e) when (e is CryptographicException || e is FormatException) { return ""; }
        }

        public void SetKey(string service, string key)
        {
            string hidden = string.IsNullOrWhiteSpace(key) ? null
                : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
            if (service == "DeepL") { ProtectedDeepLKey = hidden; return; }
            if (ProtectedKeys == null) ProtectedKeys = new Dictionary<string, string>();
            if (hidden == null) ProtectedKeys.Remove(service); else ProtectedKeys[service] = hidden;
        }
    }
}
