using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>The normal Windows "open" window, set to choose a folder. .NET Framework only offers the old tree.</summary>
    public static class FolderPicker
    {
        public static string Choose(IWin32Window owner, string start)
        {
            try { return ChooseModern(owner, start); }
            catch (Exception e) when (e is COMException || e is InvalidCastException || e is NotImplementedException || e is DllNotFoundException || e is EntryPointNotFoundException || e is TypeLoadException || e is PlatformNotSupportedException)
            {
                using (var dialog = new FolderBrowserDialog { Description = "Choose a folder of images", ShowNewFolderButton = false, SelectedPath = start ?? "" })
                    return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        static string ChooseModern(IWin32Window owner, string start)
        {
            const uint PickFolders = 0x20, FileSystemOnly = 0x40, FileSystemPath = 0x80058000;
            var dialog = (IFileDialog)new FileOpenDialog();
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | PickFolders | FileSystemOnly);
                dialog.SetTitle("Choose a folder of images");
                if (start != null && Directory.Exists(start))
                {
                    var id = typeof(IShellItem).GUID;
                    IShellItem item;
                    if (SHCreateItemFromParsingName(start, IntPtr.Zero, ref id, out item) == 0) dialog.SetFolder(item);
                }
                if (dialog.Show(owner.Handle) != 0) return null; // cancelled
                IShellItem chosen;
                dialog.GetResult(out chosen);
                string path;
                chosen.GetDisplayName(FileSystemPath, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialog { }

        // The order of the methods is the interface. Unused ones only hold their place.
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr types);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid id, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
    }
}
