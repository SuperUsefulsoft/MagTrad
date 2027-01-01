using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>The folders of the computer. Subfolders are looked up when a folder is opened, so a slow drive does not hold up the window.</summary>
    public sealed class FolderTree : TreeView
    {
        sealed class Folder
        {
            public string Path;
            public Task Loading; // null until the subfolders are asked for
        }

        bool _revealing;
        int _reveal;

        /// <summary>The person chose a folder. Not raised by Reveal.</summary>
        public event Action<string> FolderOpened;

        public FolderTree()
        {
            BackColor = Theme.Bar; ForeColor = Theme.Text; LineColor = Theme.Line;
            Font = Theme.Normal;
            BorderStyle = BorderStyle.None;
            HideSelection = false; FullRowSelect = true; ShowLines = false; ShowRootLines = true;
            ItemHeight = Theme.S(26);
            Indent = Theme.S(18);
            ImageList = Pictures();
            DrawMode = TreeViewDrawMode.OwnerDrawAll; // the system's own selection colour does not go with a dark window
            Theme.DarkScrollBar(this);
        }

        static ImageList Pictures()
        {
            var list = new ImageList { ImageSize = new Size(Theme.S(18), Theme.S(18)), ColorDepth = ColorDepth.Depth32Bit };
            foreach (var color in new[] { Theme.Dim, Theme.Yellow })
            {
                var picture = new Bitmap(list.ImageSize.Width, list.ImageSize.Height);
                using (var g = Graphics.FromImage(picture))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    Icons.Draw(g, Glyph.Folder, new RectangleF(0, 0, picture.Width, picture.Height), color);
                }
                list.Images.Add(picture);
            }
            return list;
        }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            const int SetExtendedStyle = 0x112C, DoubleBuffer = 4;
            try { SendMessage(Handle, SetExtendedStyle, (IntPtr)DoubleBuffer, (IntPtr)DoubleBuffer); } // no flicker
            catch (Exception x) when (x is DllNotFoundException || x is EntryPointNotFoundException) { }
        }

        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            var text = e.Node.Bounds;
            if (text.Height == 0) return; // Windows also asks for nodes that are not visible yet
            var g = e.Graphics;
            var row = new Rectangle(0, text.Y, ClientSize.Width, ItemHeight);
            bool selected = e.Node == SelectedNode;
            using (var brush = new SolidBrush(BackColor)) g.FillRectangle(brush, row);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (selected)
                using (var path = Theme.Rounded(new RectangleF(Theme.S(1), row.Y + 1, row.Width - Theme.S(4), row.Height - 2), Theme.S(5)))
                using (var brush = new SolidBrush(Theme.Hover)) g.FillPath(brush, path);
            int size = ImageList.ImageSize.Width, icon = text.X - size - Theme.S(3);
            if (e.Node.Nodes.Count > 0)
            {
                // An arrow, where Windows expects the click that opens a node.
                float x = icon - Indent / 2f, y = row.Y + row.Height / 2f, a = Theme.S(3);
                using (var pen = new Pen(Theme.Dim, Theme.S(2)))
                    g.DrawLines(pen, e.Node.IsExpanded
                        ? new[] { new PointF(x - a, y - a / 2), new PointF(x, y + a / 2), new PointF(x + a, y - a / 2) }
                        : new[] { new PointF(x - a / 2, y - a), new PointF(x + a / 2, y), new PointF(x - a / 2, y + a) });
            }
            Icons.Draw(g, Glyph.Folder, new RectangleF(icon, row.Y + (row.Height - size) / 2f, size, size), selected ? Theme.Yellow : Theme.Dim);
            TextRenderer.DrawText(g, e.Node.Text, Font, new Rectangle(text.X, row.Y, Math.Max(1, row.Width - text.X), row.Height), selected ? Color.White : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        /// <summary>Pictures, Desktop, Downloads and the drives.</summary>
        public static List<KeyValuePair<string, string>> UsualRoots()
        {
            var roots = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (name, path) => { if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && roots.All(r => r.Value != path)) roots.Add(new KeyValuePair<string, string>(name, path)); };
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            add("Downloads", home.Length == 0 ? null : Path.Combine(home, "Downloads"));
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    string label = drive.VolumeLabel;
                    add(string.IsNullOrEmpty(label) || label == drive.Name ? drive.Name : drive.Name.TrimEnd('\\') + " " + label, drive.RootDirectory.FullName);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            return roots;
        }

        /// <summary>Fills the top level. Checking the drives can take a while, so it is done aside.</summary>
        public Task FillAsync(Func<List<KeyValuePair<string, string>>> roots)
        {
            return _filled = Fill(roots);
        }

        Task _filled = Task.FromResult(true);

        async Task Fill(Func<List<KeyValuePair<string, string>>> roots)
        {
            var found = await Task.Run(roots);
            if (IsDisposed) return;
            foreach (var root in found) Nodes.Add(NewNode(root.Key, root.Value, true));
        }

        static string PathOf(TreeNode node) => ((Folder)node.Tag).Path;

        static TreeNode NewNode(string name, string path, bool hasSubfolders)
        {
            var node = new TreeNode(name) { Tag = new Folder { Path = path }, ImageIndex = 0, SelectedImageIndex = 1 };
            if (hasSubfolders) node.Nodes.Add(new TreeNode("...")); // gives the node its arrow until it is opened
            return node;
        }

        Task LoadAsync(TreeNode node)
        {
            var folder = (Folder)node.Tag;
            return folder.Loading ?? (folder.Loading = LoadSubfolders(node, folder.Path));
        }

        async Task LoadSubfolders(TreeNode node, string path)
        {
            var found = await Task.Run(() =>
            {
                try { return ImageFolder.Subfolders(path).Select(p => new KeyValuePair<string, bool>(p, HasSubfolders(p))).ToList(); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new List<KeyValuePair<string, bool>>(); }
            });
            if (IsDisposed) return;
            BeginUpdate();
            node.Nodes.Clear();
            node.Nodes.AddRange(found.Select(f => NewNode(Path.GetFileName(f.Key), f.Key, f.Value)).ToArray());
            EndUpdate();
        }

        static bool HasSubfolders(string path)
        {
            try { return new DirectoryInfo(path).EnumerateDirectories().Any(d => ImageFolder.IsShown(d)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        protected override void OnBeforeExpand(TreeViewCancelEventArgs e)
        {
            var loading = LoadAsync(e.Node);
            // Not known yet: look first, and open the folder when its subfolders are there.
            if (!loading.IsCompleted) { e.Cancel = true; ExpandWhenLoaded(e.Node, loading); }
            base.OnBeforeExpand(e);
        }

        async void ExpandWhenLoaded(TreeNode node, Task loading)
        {
            await loading;
            if (!IsDisposed && node.TreeView == this) node.Expand();
        }

        protected override void OnAfterSelect(TreeViewEventArgs e)
        {
            base.OnAfterSelect(e);
            if (!_revealing && e.Node?.Tag is Folder folder) FolderOpened?.Invoke(folder.Path);
        }

        /// <summary>Opens the tree down to a folder and selects it.</summary>
        public async Task RevealAsync(string path)
        {
            int reveal = ++_reveal;
            await _filled;
            if (IsDisposed || reveal != _reveal) return;
            // Stay in the part of the tree that is in use, and otherwise take the nearest top folder.
            TreeNode node = SelectedNode;
            while (node != null && !IsInside(path, PathOf(node))) node = node.Parent;
            if (node == null) node = Nodes.Cast<TreeNode>().Where(n => IsInside(path, PathOf(n))).OrderByDescending(n => PathOf(n).Length).FirstOrDefault();
            if (node == null)
            {
                // A network folder has no drive.
                node = NewNode(path, path, true);
                Nodes.Add(node);
            }
            while (!Same(PathOf(node), path))
            {
                await LoadAsync(node);
                if (IsDisposed || reveal != _reveal) return;
                var next = node.Nodes.Cast<TreeNode>().FirstOrDefault(n => n.Tag != null && IsInside(path, PathOf(n)));
                if (next == null) break; // hidden, or made after the tree was filled
                node.Expand();
                node = next;
            }
            _revealing = true;
            try { SelectedNode = node; node.EnsureVisible(); }
            finally { _revealing = false; }
        }

        static string Trim(string path) => path.TrimEnd(Path.DirectorySeparatorChar);
        static bool Same(string a, string b) => string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);
        static bool IsInside(string path, string folder) => Same(path, folder) || path.StartsWith(Trim(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        public string SelectedPath => SelectedNode?.Tag is Folder folder ? folder.Path : null;
    }
}
