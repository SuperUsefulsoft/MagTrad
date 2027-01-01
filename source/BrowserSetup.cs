using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ImageTranslate
{
    /// <summary>Tells Chrome and Edge which program belongs to the add-on. For this Windows account only, so without administrator rights.</summary>
    public static class BrowserSetup
    {
        // From before the app was called MagTrad. An add-on that is already set up looks for this name.
        public const string HostName = "app.comictranslator.host";
        /// <summary>Follows from the "key" in the add-on's manifest.json. Only that add-on may start the program.</summary>
        public const string AddOnId = "dfbaalpcigcgdjcbpjfaibbfheedjcno";
        static readonly string[] Keys = { @"Software\Google\Chrome\NativeMessagingHosts\", @"Software\Microsoft\Edge\NativeMessagingHosts\" };

        static string Here => AppDomain.CurrentDomain.BaseDirectory;
        public static string AddOnFolder => Path.Combine(Here, "browser add-on");
        static string Host => Path.Combine(Here, "BrowserHost.exe");
        static string ManifestFile => Path.Combine(WebImages.DataFolder, "browser-host.json");
        static string SeenFile => Path.Combine(WebImages.DataFolder, "add-on.txt");

        /// <returns>Null, or why it did not work.</returns>
        public static string Connect()
        {
            if (!File.Exists(Host) || !Directory.Exists(AddOnFolder)) return "BrowserHost.exe or the folder \"browser add-on\" is missing from the program's folder.";
            try
            {
                Directory.CreateDirectory(WebImages.DataFolder);
                File.WriteAllText(ManifestFile, new JavaScriptSerializer().Serialize(new Dictionary<string, object>
                {
                    ["name"] = HostName, ["description"] = "MagTrad", ["path"] = Host, ["type"] = "stdio",
                    ["allowed_origins"] = new[] { "chrome-extension://" + AddOnId + "/" }
                }));
                foreach (string key in Keys)
                    using (var made = Registry.CurrentUser.CreateSubKey(key + HostName)) made.SetValue("", ManifestFile);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException) { return e.Message; }
        }

        public static bool IsConnected
        {
            get
            {
                try { return Keys.Any(k => { using (var key = Registry.CurrentUser.OpenSubKey(k + HostName)) return key != null; }); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException) { return false; }
            }
        }

        /// <summary>Called by the host when the add-on reports itself.</summary>
        public static void MarkSeen(string browser)
        {
            try { Directory.CreateDirectory(WebImages.DataFolder); File.WriteAllText(SeenFile, browser == "Edge" ? "Edge" : "Chrome"); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>The browser whose add-on last reported itself and when, or null.</summary>
        public static Tuple<string, DateTime> Seen
        {
            get
            {
                try { return File.Exists(SeenFile) ? Tuple.Create(File.ReadAllText(SeenFile), File.GetLastWriteTimeUtc(SeenFile)) : null; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
            }
        }
    }
}
