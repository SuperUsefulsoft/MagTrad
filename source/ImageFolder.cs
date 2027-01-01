using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ImageTranslate
{
    public static class ImageFolder
    {
        static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".jxr", ".wdp"
        };

        public static bool IsImage(string path) => Extensions.Contains(Path.GetExtension(path));

        /// <summary>The images directly in a folder, in the order Windows Explorer shows them by name.</summary>
        public static List<string> List(string folder) =>
            new DirectoryInfo(folder).GetFiles()
                .Where(f => IsImage(f.Name) && (f.Attributes & FileAttributes.Hidden) == 0)
                .Select(f => f.FullName).OrderBy(Path.GetFileName, Comparer<string>.Create(Compare)).ToList();

        public static List<string> Subfolders(string folder) =>
            new DirectoryInfo(folder).GetDirectories()
                .Where(IsShown)
                .Select(d => d.FullName).OrderBy(Path.GetFileName, Comparer<string>.Create(Compare)).ToList();

        /// <summary>Leaves out hidden folders and the one with saved results.</summary>
        public static bool IsShown(DirectoryInfo folder) =>
            (folder.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && folder.Name != FolderStore.FolderName && folder.Name != FolderStore.OldFolderName;

        /// <summary>Compares names so that "page 2" comes before "page 10".</summary>
        public static int Compare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (IsDigit(a[i]) && IsDigit(b[j]))
                {
                    string x = Digits(a, ref i), y = Digits(b, ref j);
                    int byNumber = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
                    if (byNumber != 0) return byNumber;
                }
                else
                {
                    int byLetter = string.Compare(a, i, b, j, 1, StringComparison.CurrentCultureIgnoreCase);
                    if (byLetter != 0) return byLetter;
                    i++; j++;
                }
            }
            int byLength = (a.Length - i).CompareTo(b.Length - j);
            return byLength != 0 ? byLength : string.CompareOrdinal(a, b);
        }

        static bool IsDigit(char c) => c >= '0' && c <= '9';

        static string Digits(string s, ref int at)
        {
            int start = at;
            while (at < s.Length && IsDigit(s[at])) at++;
            return s.Substring(start, at - start).TrimStart('0');
        }
    }
}
