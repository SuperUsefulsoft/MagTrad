using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>The window: a browser of thumbnails, a view of one image, and that view at full screen.</summary>
    public sealed class MainForm : Form, IMessageFilter
    {
        public const string AppName = "MagTrad";
        const int WheelNotch = 120, KeptPages = 30;
        static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

        readonly IOcr _ocr;
        readonly Settings _settings;
        readonly Func<Settings, ITranslator> _makeTranslator;
        List<OcrLanguage> _languages = new List<OcrLanguage>();

        readonly FlatButton _open = new FlatButton(Glyph.Folder, "Open folder"), _up = new FlatButton(Glyph.Up, "Up"), _showTree = new FlatButton(Glyph.Tree, "Folders"), _browse = new FlatButton(Glyph.Grid, "Browse"),
            _previous = new FlatButton(Glyph.Left, ""), _next = new FlatButton(Glyph.Right, ""),
            _showOriginal = new FlatButton(Glyph.Original, "Original"), _fitWidth = new FlatButton(Glyph.Width, "Fit width"), _showText = new FlatButton(Glyph.Text, "Text"),
            _retry = new FlatButton(Glyph.Area, "Retry area"), _saveImage = new FlatButton(Glyph.Save, "Save"), _fullScreen = new FlatButton(Glyph.Full, "Full screen"), _websites = new FlatButton(Glyph.Web, "Websites"), _options = new FlatButton(Glyph.Settings, "Settings");
        readonly TableLayoutPanel _bar = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(50), BackColor = Theme.Bar, ColumnCount = 3, RowCount = 1, Padding = new Padding(Theme.S(6)) };
        readonly Label _title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true, UseMnemonic = false, Font = Theme.Normal, ForeColor = Theme.Text };
        readonly Panel _banner = new Panel { Dock = DockStyle.Top, Height = Theme.S(48), BackColor = Theme.Warn, Visible = false, Padding = new Padding(Theme.S(14), Theme.S(5), Theme.S(8), Theme.S(5)) };
        readonly Label _bannerText = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        FlatButton _bannerAction;
        readonly ToolTip _tips = new ToolTip();

        readonly Panel _body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back };
        readonly Panel _welcome = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back };
        readonly Panel _browserArea = new Panel { Dock = DockStyle.Fill, Visible = false };
        readonly FolderTree _tree = new FolderTree { Dock = DockStyle.Fill };
        readonly Panel _treePanel = new Panel { Dock = DockStyle.Left, BackColor = Theme.Bar, Padding = new Padding(Theme.S(6), Theme.S(8), 0, Theme.S(4)) };
        readonly Splitter _treeEdge = new Splitter { Dock = DockStyle.Left, Width = Theme.S(5), BackColor = Theme.Back, MinSize = Theme.S(140), MinExtra = Theme.S(260) };
        readonly ThumbnailGrid _grid;
        readonly Panel _viewArea = new Panel { Dock = DockStyle.Fill, Visible = false };
        readonly ImageCanvas _canvas = new ImageCanvas { Dock = DockStyle.Fill };
        readonly Panel _textPanel = new Panel { Dock = DockStyle.Right, Width = Theme.S(340), BackColor = Theme.Bar, Visible = false };
        readonly TextBox _original = NewBox(), _translation = NewBox();
        readonly FlatButton _again = new FlatButton(Glyph.None, "Translate edited text"), _copy = new FlatButton(Glyph.None, "Copy translation");

        readonly TableLayoutPanel _statusBar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(28), BackColor = Theme.Bar, ColumnCount = 2, RowCount = 1 };
        readonly Label _status = StatusLabel(ContentAlignment.MiddleLeft), _progress = StatusLabel(ContentAlignment.MiddleRight);
        readonly Panel _progressLine = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(3), BackColor = Theme.Bar };
        double _progressPart;

        string _folder;
        List<string> _files = new List<string>();
        int _index = -1;
        readonly List<PageJob> _jobs = new List<PageJob>(); // oldest first
        CancellationTokenSource _showing = new CancellationTokenSource(), _folderWork = new CancellationTokenSource();
        readonly CancellationTokenSource _closing = new CancellationTokenSource();
        /// <summary>The images asked for, and the ones on screen. They differ until every new one has something to show.</summary>
        List<Page> _pages = new List<Page>(), _shown = new List<Page>();
        int _active;
        bool _picked;
        string _installed = "";
        bool _startAtBottom, _full, _cursorHidden;
        /// <summary>False while only looking around in folders, so that text is not sent from every folder passed through.</summary>
        bool _mayWork;
        int _wheel;
        FormWindowState _stateBefore;
        Rectangle _boundsBefore;
        readonly System.Windows.Forms.Timer _idle = new System.Windows.Forms.Timer { Interval = 500 };
        Point _lastMouse;
        int _stillFor;

        static TextBox NewBox() => new TextBox
        {
            Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = Theme.Medium, AcceptsReturn = true,
            BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None
        };

        static Label StatusLabel(ContentAlignment align) => new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, TextAlign = align, ForeColor = Theme.Dim, Padding = new Padding(Theme.S(8), 0, Theme.S(8), 0) };

        public MainForm(IOcr ocr, Settings settings, Func<Settings, ITranslator> makeTranslator)
        {
            _ocr = ocr; _settings = settings; _makeTranslator = makeTranslator;
            _grid = new ThumbnailGrid(LoadThumbnailAsync) { Dock = DockStyle.Fill };
            Text = AppName;
            Font = Theme.Normal;
            BackColor = Theme.Back; ForeColor = Theme.Text;
            using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("window.ico")) Icon = new System.Drawing.Icon(icon);
            MinimumSize = new Size(Theme.S(640), Theme.S(460));
            Size = new Size(Theme.S(1150), Theme.S(800));
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            KeyPreview = true;
            Theme.DarkTitle(this);
            BuildLayout();
            ApplySettings();
            Wire();
            UpdateMode();
            SetStatus("");
            OfferLibre(null);
            WarnAboutLanguages();
        }

        // What the tests look at.
        public ImageCanvas Canvas => _canvas;
        public FolderTree Tree => _tree;
        public ThumbnailGrid Grid => _grid;
        public string StatusText => _status.Text;
        public string ProgressText => _progress.Text;
        public string BannerText => _banner.Visible ? _bannerText.Text : "";
        public bool IsFullScreen => _full;
        public bool IsBrowsing => _browserArea.Visible;

        int SideBySide => Math.Max(1, Math.Min(3, _settings.SideBySide));
        /// <summary>The page that the text panel, Save and the browser refer to.</summary>
        Page Active => _active < _pages.Count ? _pages[_active] : null;

        string CurrentPath => _index >= 0 && _index < _files.Count ? _files[_index] : null;

        // ---- Layout ----

        static FlowLayoutPanel Group(params Control[] controls)
        {
            var group = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Theme.Bar };
            group.Controls.AddRange(controls);
            return group;
        }

        void BuildLayout()
        {
            _bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _bar.Controls.Add(Group(_open, _showTree, _up, _browse, _previous, _next), 0, 0);
            _bar.Controls.Add(_title, 1, 0);
            _bar.Controls.Add(Group(_showOriginal, _fitWidth, _showText, _retry, _saveImage, _websites, _fullScreen, _options), 2, 0);
            Tip(_open, "Open a folder of images (Ctrl+O)"); Tip(_showTree, "Show or hide the folder tree (F4)"); Tip(_up, "Go to the folder above (Backspace)"); Tip(_browse, "Back to the thumbnails (Esc)");
            Tip(_previous, "Previous image (left arrow)"); Tip(_next, "Next image (right arrow)");
            Tip(_showOriginal, "Switch between the original and the translation (O)"); Tip(_fitWidth, "Fill the width and scroll down, for tall pages (W)"); Tip(_showText, "Show the text beside the image (T)");
            Tip(_retry, "Draw a rectangle around text that was missed or misread, to read it again (R)");
            Tip(_websites, "Translate comics on websites, in Chrome or Edge");
            Tip(_saveImage, "Save a translated copy (Ctrl+S)"); Tip(_fullScreen, "Full screen (F11)"); Tip(_options, "Languages, translation service and more");

            var close = new FlatButton(Glyph.Close, "") { Dock = DockStyle.Right };
            close.Click += (s, e) => _banner.Visible = false;
            _banner.Controls.Add(_bannerText);
            _banner.Controls.Add(close);

            // Text beside the image
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(Theme.S(12)) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _translation.ReadOnly = true;
            foreach (var box in new[] { _original, _translation }) Theme.DarkScrollBar(box);
            foreach (var button in new[] { _copy, _again }) button.Checked = true; // gives them a visible shape
            grid.Controls.Add(Heading("Translation"), 0, 0);
            grid.Controls.Add(_translation, 0, 1);
            grid.Controls.Add(_copy, 0, 2);
            grid.Controls.Add(Heading("Original text (you can correct it)"), 0, 3);
            grid.Controls.Add(_original, 0, 4);
            grid.Controls.Add(_again, 0, 5);
            _textPanel.Controls.Add(grid);
            _viewArea.Controls.Add(_canvas);
            _viewArea.Controls.Add(_textPanel);

            // First screen
            Image logo;
            using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("logo.png")) using (var read = Image.FromStream(stream)) logo = new Bitmap(read);
            var card = new Panel { Size = new Size(Theme.S(430), Theme.S(385)), BackColor = Theme.Back };
            card.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                using (var path = Theme.Rounded(new RectangleF(0, 0, card.Width - 1, card.Height - 1), Theme.S(22))) using (var picture = new TextureBrush(logo))
                {
                    picture.ScaleTransform((float)card.Width / logo.Width, (float)card.Height / logo.Height);
                    e.Graphics.FillPath(picture, path);
                }
            };
            var start = new FlatButton(Glyph.Folder, "Open a folder of images") { Primary = true };
            start.Click += (s, e) => ChooseFolder();
            var or = new Label { Text = "or drop a folder or an image here", AutoSize = true, ForeColor = Theme.Dim, Font = Theme.Normal };
            _welcome.Controls.AddRange(new Control[] { card, start, or });
            _welcome.Resize += (s, e) =>
            {
                int gap = Theme.S(18), top = Math.Max(Theme.S(8), (_welcome.Height - card.Height - gap - start.Height - gap / 2 - or.Height) / 2);
                card.Location = new Point((_welcome.Width - card.Width) / 2, top);
                start.Location = new Point((_welcome.Width - start.Width) / 2, card.Bottom + gap);
                or.Location = new Point((_welcome.Width - or.Width) / 2, start.Bottom + gap / 2);
            };

            _treePanel.Width = _settings.TreeWidth > 0 ? Math.Max(Theme.S(140), Math.Min(Theme.S(700), _settings.TreeWidth)) : Theme.S(240);
            _treePanel.Controls.Add(_tree);
            _browserArea.Controls.AddRange(new Control[] { _grid, _treeEdge, _treePanel });
            _body.Controls.AddRange(new Control[] { _welcome, _browserArea, _viewArea });
            _statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            _statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            _statusBar.Controls.Add(_status, 0, 0);
            _statusBar.Controls.Add(_progress, 1, 0);
            _progressLine.Paint += (s, e) => { using (var brush = new SolidBrush(Theme.Yellow)) e.Graphics.FillRectangle(brush, 0, 0, (int)(_progressLine.Width * _progressPart), _progressLine.Height); };

            Controls.Add(_body);
            Controls.Add(_banner);
            Controls.Add(_bar);
            Controls.Add(_progressLine);
            Controls.Add(_statusBar);

            if (_settings.Window != null && _settings.Window.Length == 4)
            {
                var b = new Rectangle(_settings.Window[0], _settings.Window[1], _settings.Window[2], _settings.Window[3]);
                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(b))) { StartPosition = FormStartPosition.Manual; Bounds = b; }
            }
            if (_settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        static Label Heading(string text) => new Label { Text = text, AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, Theme.S(6), 0, Theme.S(6)) };

        void Tip(Control control, string text) => _tips.SetToolTip(control, text);

        /// <summary>Drops labels of buttons, as many as needed, when the window is too narrow for them.</summary>
        void FitBar()
        {
            var buttons = _bar.Controls.OfType<FlowLayoutPanel>().SelectMany(p => p.Controls.OfType<FlatButton>()).Where(b => b.Tag as string != "hidden").ToList();
            int width = buttons.Sum(b => b.FullWidth + b.Margin.Horizontal) + Theme.S(200); // with room for the title
            // The buttons with the clearest icons go first.
            var first = new List<FlatButton> { _options, _fullScreen, _open, _browse, _saveImage };
            foreach (var b in first.Where(buttons.Contains).Concat(buttons.Except(first)))
            {
                b.Compact = width > _bar.Width;
                if (b.Compact) width -= b.FullWidth - b.CompactWidth;
            }
        }

        static void Show(Control control, bool visible) { control.Visible = visible; control.Tag = visible ? null : "hidden"; }

        void UpdateMode()
        {
            bool view = _viewArea.Visible, browse = _browserArea.Visible;
            Show(_up, browse); Show(_showTree, browse); Show(_browse, view); Show(_previous, view); Show(_next, view);
            Show(_showOriginal, view); Show(_fitWidth, view); Show(_showText, view); Show(_retry, view); Show(_websites, !view); Show(_saveImage, view); Show(_fullScreen, view || browse);
            _up.Enabled = browse && _folder != null && Path.GetDirectoryName(_folder) != null;
            _bar.Visible = _statusBar.Visible = _progressLine.Visible = !_full;
            _textPanel.Visible = _settings.ShowText && !_full;
            _treePanel.Visible = _treeEdge.Visible = _settings.ShowTree;
            MarkActive();
            FitBar();
        }

        // ---- Settings ----

        void ApplySettings()
        {
            try { _languages = _ocr.Languages(); }
            catch (Exception e) { ShowBanner("Windows text recognition could not start. Windows 10 or 11 is needed. " + e.Message, null, null); }
            _installed = string.Join(",", _languages.Select(l => l.Tag).OrderBy(t => t));
            TopMost = _settings.KeepOnTop;
            _canvas.FitWidth = _fitWidth.Checked = _settings.FitWidth;
            _showText.Checked = _settings.ShowText;
            _showTree.Checked = _settings.ShowTree;
        }

        void WarnAboutLanguages()
        {
            if (_banner.Visible) return;
            string chosen = _settings.OcrLanguage, tags = "";
            string[] missing;
            if (chosen != null)
            {
                missing = SourceLanguage.Choose(_languages.Select(l => l.Tag), chosen).Count > 0 ? new string[0] : new[] { SourceLanguage.NameOf(chosen) ?? chosen };
                tags = SourceLanguage.All.FirstOrDefault(l => SourceLanguage.Same(l.InstallTag, chosen))?.InstallTag ?? "";
            }
            else missing = new[] { Tuple.Create("ja", "Japanese"), Tuple.Create("zh", "Chinese"), Tuple.Create("ko", "Korean") }
                .Where(l => !_languages.Any(t => t.Tag.StartsWith(l.Item1, StringComparison.OrdinalIgnoreCase))).Select(l => l.Item2).ToArray();
            string also = OtherLanguage.Of(_settings);
            if (missing.Length == 0 && also != null && SourceLanguage.Choose(_languages.Select(l => l.Tag), also).Count == 0)
            {
                missing = new[] { SourceLanguage.NameOf(also) ?? also };
                tags = SourceLanguage.All.FirstOrDefault(l => SourceLanguage.Same(l.InstallTag, also))?.InstallTag ?? "";
            }
            if (missing.Length == 0) return;
            ShowBanner("Windows cannot read " + string.Join(" or ", missing) + " yet.", "Install", () =>
            {
                string installer = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Add languages.cmd");
                try { Process.Start(new ProcessStartInfo(installer, tags) { UseShellExecute = true }); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is FileNotFoundException) { ShowBanner("Could not start \"Add languages.cmd\" in the program's folder.", null, null); return; }
                ShowBanner("When the installation has finished, close " + AppName + " and start it again.", null, null);
            });
        }

        /// <summary>Offers to install LibreTranslate on this PC, or languages that it lacks.</summary>
        /// <param name="found">Languages that turned out to be missing, or null to look at what is chosen in Settings.</param>
        bool OfferLibre(List<string> found)
        {
            if (!LocalLibre.Chosen(_settings)) return false;
            if (LocalLibre.Installing) { ShowBanner("LibreTranslate is being installed in the other window.", null, null); return true; }
            string to = TargetLanguage.For(_settings.Target).CodeFor("LibreTranslate") ?? "en", chosen = _settings.OcrLanguage;
            var from = chosen != null ? new[] { TargetLanguage.Find(chosen)?.CodeFor("LibreTranslate") } : LocalLibre.Installed ? new string[0] : LocalLibre.Usual;
            string also = OtherLanguage.Of(_settings);
            if (also != null) from = from.Concat(new[] { TargetLanguage.Find(also)?.CodeFor("LibreTranslate") }).Where(l => l != to).ToArray();
            var missing = LocalLibre.Missing(from.Concat((found ?? new List<string>()).Where(l => l != to)), to);
            if (missing.Count == 0 && LocalLibre.Installed) return false;
            string what = LocalLibre.Installed ? "LibreTranslate on this PC does not have " + LocalLibre.Names(missing) + " yet." : "LibreTranslate is not on this PC yet.";
            ShowBanner(what + " This downloads about " + LocalLibre.Size(missing.Count) + " MB.", "Install", () => InstallLibre(missing, to));
            return true;
        }

        async void InstallLibre(List<string> missing, string to)
        {
            ShowBanner("Installing in the other window. The translation starts when it has finished.", null, null);
            bool good = await LocalLibre.InstallAsync(missing, to);
            if (IsDisposed) return;
            if (good) SettingsChanged();
            else ShowBanner("LibreTranslate was not installed completely.", "Try again", () => InstallLibre(missing, to));
        }

        void OpenSettings()
        {
            using (var dialog = new SettingsDialog(_settings, _languages) { TopMost = TopMost })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    SettingsChanged();
                    if (dialog.Wanted != null) { _update = dialog.Wanted; InstallUpdate(); }
                }
        }

        // ---- New versions ----

        Update _update;
        bool _updating;

        /// <summary>Once a day, and without a message when it does not work.</summary>
        public async void LookForUpdate()
        {
            if (!_settings.CheckUpdates || Math.Abs(DateTime.UtcNow.Ticks - _settings.LastUpdateCheck) < TimeSpan.FromHours(20).Ticks) return;
            try { _update = await new Updater().FindAsync(Updater.Current, _closing.Token); }
            catch (UpdateException) { return; }
            catch (OperationCanceledException) { return; }
            if (IsDisposed) return;
            // One that could not be shown is looked for again at the next start.
            if (_update == null || OfferUpdate()) { _settings.LastUpdateCheck = DateTime.UtcNow.Ticks; _settings.Save(); }
        }

        bool OfferUpdate()
        {
            if (_update == null || _updating || _full || _banner.Visible) return false;
            ShowBanner("MagTrad " + _update.Version + " is available. You have " + Updater.Current + ".", "Update", InstallUpdate);
            return true;
        }

        async void InstallUpdate()
        {
            if (_updating) return;
            _updating = true;
            var updater = new Updater();
            try
            {
                ShowBanner("Downloading MagTrad " + _update.Version + "...", null, null);
                int shown = -1;
                var progress = new Progress<double>(part =>
                {
                    int now = (int)(part * 100);
                    if (!_updating || IsDisposed || now == shown) return;
                    shown = now; _bannerText.Text = "Downloading MagTrad " + _update.Version + "... " + now + "%";
                });
                await Task.Run(() => updater.InstallAsync(_update, ((IProgress<double>)progress).Report, _closing.Token));
                if (IsDisposed) return;
                updater.StartAgain();
                Close();
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is UpdateException || e is System.ComponentModel.Win32Exception)
            {
                _updating = false;
                if (!IsDisposed) ShowBanner(e is UpdateException ? "MagTrad was not updated. " + e.Message : "MagTrad was updated. Close it and start it again.", e is UpdateException ? "Try again" : null, InstallUpdate);
            }
        }

        public void SettingsChanged()
        {
            _settings.Save();
            if (GraphicsCard.Problem != null) { GraphicsCard.TryAgain(); _toldAboutCard = false; }
            LocalAi.TryAgain(); _toldAboutEffects = false; _cannotPaint = false;
            SecondService.TryAgain();
            _jobs.RemoveAll(j => j.Reading.Status == TaskStatus.RanToCompletion && (j.Reading.Result.EffectsProblem != null || j.RewordProblem != null));
            ApplySettings();
            UpdateMode();
            _banner.Visible = false;
            OfferLibre(null);
            WarnAboutLanguages();
            OfferUpdate();
            if (_viewArea.Visible) ShowPage();
            WorkThroughFolder();
        }

        void ShowBanner(string text, string action, Action run)
        {
            if (_bannerAction != null) { _banner.Controls.Remove(_bannerAction); _bannerAction.Dispose(); _bannerAction = null; }
            _bannerText.Text = text;
            Tip(_bannerText, text);
            if (action != null)
            {
                _bannerAction = new FlatButton(Glyph.None, action) { Dock = DockStyle.Right, Primary = true };
                _bannerAction.Click += (s, e) => run();
                _banner.Controls.Add(_bannerAction);
                _bannerAction.BringToFront();
                _bannerText.BringToFront();
            }
            _banner.Visible = !_full;
        }

        // ---- Input ----

        void Wire()
        {
            _open.Click += (s, e) => ChooseFolder();
            _up.Click += (s, e) => GoUp();
            _browse.Click += (s, e) => Browse();
            _previous.Click += (s, e) => Step(-1);
            _next.Click += (s, e) => Step(1);
            _showOriginal.Click += (s, e) => ToggleOriginal();
            _fitWidth.Click += (s, e) => ToggleFitWidth();
            _showText.Click += (s, e) => ToggleText();
            _retry.Click += (s, e) => ChooseArea(!_canvas.Choosing);
            _canvas.AreaChosen += async (index, area) => { ChooseArea(false); if (_shown == _pages && index < _pages.Count) await RetryAreaAsync(_pages[index], area); };
            _saveImage.Click += (s, e) => SaveImage();
            _fullScreen.Click += (s, e) => ToggleFullScreen();
            _websites.Click += (s, e) => { using (var dialog = new WebsitesDialog(BrowserSetup.Connect()) { TopMost = TopMost }) dialog.ShowDialog(this); };
            _options.Click += (s, e) => OpenSettings();
            _showTree.Click += (s, e) => ToggleTree();
            _tree.FolderOpened += path => { if (_browserArea.Visible) LoadFolder(path, false, null); };
            _grid.MouseDown += (s, e) => ActiveControl = null;
            _grid.FolderOpened += path => LoadFolder(path, false, null);
            _grid.ImageOpened += path => OpenImage(path);
            _canvas.MouseDown += (s, e) =>
            {
                ActiveControl = null; // gives the keys back to the images
                int clicked = _canvas.IndexAt(e.Location);
                if (e.Button == MouseButtons.Left && clicked >= 0 && _shown == _pages && _pages.Count > 1) Pick(clicked);
            };
            _canvas.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left && !_canvas.Choosing) ToggleFullScreen(); };
            _bar.Resize += (s, e) => FitBar();
            _progressLine.Resize += (s, e) => _progressLine.Invalidate();
            _copy.Click += (s, e) =>
            {
                if (_translation.TextLength == 0) return;
                try { Clipboard.SetText(_translation.Text); SetStatus("Copied."); }
                catch (ExternalException) { SetStatus("The clipboard is in use by another program. Try again."); }
            };
            _again.Click += async (s, e) => await TranslateBoxAsync();
            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped && dropped.Length > 0) OpenPath(dropped[0]); };
            _idle.Tick += (s, e) => HideIdleCursor();
            Application.AddMessageFilter(this);
            FormClosing += (s, e) =>
            {
                var b = _full ? _boundsBefore : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                _settings.Window = new[] { b.X, b.Y, b.Width, b.Height };
                _settings.Maximized = (_full ? _stateBefore : WindowState) == FormWindowState.Maximized;
                _settings.TreeWidth = _treePanel.Width;
                _settings.Save();
            };
            FormClosed += (s, e) =>
            {
                _closing.Cancel();
                Painter.Stop();
                LocalLibre.Stop();
                Application.RemoveMessageFilter(this);
                _idle.Stop();
                ShowCursor();
                _showing.Cancel();
                _folderWork.Cancel();
                _closing.Cancel();
                foreach (var job in _jobs) job.Cancel();
                ClearPages();
            };
        }

        bool IMessageFilter.PreFilterMessage(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x020A;
            // CanFocus is false while a dialog is open over the window.
            if (m.Msg != WM_MOUSEWHEEL || !CanFocus) return false;
            Control under = _viewArea.Visible ? (Control)_canvas : _grid; // the tree scrolls by itself
            if (!under.Visible || !under.RectangleToScreen(under.ClientRectangle).Contains(Cursor.Position)) return false;
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            if (under == _canvas) Wheel(delta); else _grid.Wheel(delta);
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key) => HandleKey(key) || base.ProcessCmdKey(ref msg, key);

        public bool HandleKey(Keys key)
        {
            switch (key)
            {
                case Keys.Control | Keys.O: ChooseFolder(); return true;
                case Keys.F5: Reload(); return true;
                case Keys.F11: ToggleFullScreen(); return true;
            }
            if (_browserArea.Visible)
            {
                if (key == Keys.F4) { ToggleTree(); return true; }
                if (key == Keys.Back) { GoUp(); return true; }
                return !_tree.Focused && _grid.HandleKey(key);
            }
            if (!_viewArea.Visible) return false;
            if (key == (Keys.Control | Keys.S)) { SaveImage(); return true; }
            if (_original.Focused || _translation.Focused)
            {
                if (key != Keys.Escape) return false;
                ActiveControl = null;
                return true;
            }
            switch (key)
            {
                case Keys.R: ChooseArea(!_canvas.Choosing); return true;
                case Keys.Escape: if (_canvas.Choosing) ChooseArea(false); else if (_full) ToggleFullScreen(); else Browse(); return true;
                case Keys.Back: if (_full) ToggleFullScreen(); Browse(); return true;
                case Keys.Right: case Keys.PageDown: case Keys.Space: Step(1); return true;
                case Keys.Left: case Keys.PageUp: Step(-1); return true;
                case Keys.Down: Wheel(-WheelNotch); return true;
                case Keys.Up: Wheel(WheelNotch); return true;
                case Keys.Home: GoTo(0); return true;
                case Keys.End: GoTo(Math.Max(0, _files.Count - SideBySide)); return true;
                case Keys.D1: case Keys.NumPad1: SetSideBySide(1); return true;
                case Keys.D2: case Keys.NumPad2: SetSideBySide(2); return true;
                case Keys.D3: case Keys.NumPad3: SetSideBySide(3); return true;
                case Keys.O: ToggleOriginal(); return true;
                case Keys.W: ToggleFitWidth(); return true;
                case Keys.T: ToggleText(); return true;
            }
            return false;
        }

        public void ToggleOriginal() { _showOriginal.Checked = !_showOriginal.Checked; ShowPictures(); if (_full) _canvas.Toast(_showOriginal.Checked ? "Original" : "Translation"); }

        /// <summary>Starts or stops drawing a rectangle around text to read again.</summary>
        void ChooseArea(bool choosing)
        {
            _canvas.Choosing = _retry.Checked = choosing;
            _canvas.Toast(choosing ? "Draw a rectangle around the text. Esc cancels" : null);
        }

        void SetSideBySide(int count)
        {
            _settings.SideBySide = count;
            _settings.Save();
            _startAtBottom = false;
            ShowPage();
        }

        public void ToggleFitWidth() { _canvas.FitWidth = _fitWidth.Checked = _settings.FitWidth = !_settings.FitWidth; _settings.Save(); }

        void ToggleTree()
        {
            _settings.ShowTree = _showTree.Checked = !_settings.ShowTree;
            _settings.Save();
            if (!_settings.ShowTree) ActiveControl = null;
            UpdateMode();
        }

        void ToggleText()
        {
            if (_full) return;
            _settings.ShowText = _showText.Checked = !_settings.ShowText;
            _settings.Save();
            UpdateMode();
        }

        public void ToggleFullScreen()
        {
            if (!_full && _browserArea.Visible)
            {
                // From the browser, full screen means the selected image.
                if (_grid.Selected == null || !File.Exists(_grid.Selected)) return;
                OpenImage(_grid.Selected);
            }
            if (!_viewArea.Visible) return;
            _full = !_full;
            SuspendLayout();
            if (_full)
            {
                _stateBefore = WindowState;
                _boundsBefore = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var screen = Screen.FromControl(this).Bounds;
                _banner.Visible = false;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = screen;
                _canvas.BackColor = Color.Black;
                _canvas.Toast("Press Esc to leave full screen");
                _idle.Start();
            }
            else
            {
                _idle.Stop();
                ShowCursor();
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = _boundsBefore;
                WindowState = _stateBefore;
                _canvas.BackColor = Theme.Back;
                _canvas.Toast(null);
            }
            UpdateMode();
            ResumeLayout();
        }

        void HideIdleCursor()
        {
            if (Cursor.Position != _lastMouse) { _lastMouse = Cursor.Position; _stillFor = 0; ShowCursor(); }
            else if (++_stillFor == 4 && !_cursorHidden && Form.ActiveForm == this) { _cursorHidden = true; Cursor.Hide(); }
        }

        void ShowCursor() { if (_cursorHidden) { _cursorHidden = false; Cursor.Show(); } }

        // ---- Folders and images ----

        void ChooseFolder()
        {
            if (_full) ToggleFullScreen();
            string chosen = FolderPicker.Choose(this, _folder);
            if (chosen != null) OpenPath(chosen);
        }

        /// <summary>Opens a folder as thumbnails, or an image together with the rest of its folder.</summary>
        /// <param name="mayWork">Whether a folder is translated at once, or only when an image in it is opened.</param>
        public void OpenPath(string path, bool mayWork = true)
        {
            if (File.Exists(path)) { if (LoadFolder(Path.GetDirectoryName(path), true, path)) OpenImage(path); }
            else LoadFolder(path, mayWork, null);
        }

        void GoUp()
        {
            string above = _folder == null ? null : Path.GetDirectoryName(_folder);
            if (above != null) LoadFolder(above, false, null);
        }

        /// <param name="mayWork">Whether to translate the folder now, or only once an image in it is opened.</param>
        bool LoadFolder(string folder, bool mayWork, string selected)
        {
            List<string> files, folders;
            try
            {
                files = ImageFolder.List(folder);
                folders = ImageFolder.Subfolders(folder);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                SetStatus("Could not open that folder. " + e.Message);
                return false;
            }
            if (selected != null && !files.Contains(selected)) files.Insert(0, selected);
            if (_full) ToggleFullScreen();
            _showing.Cancel();
            foreach (var job in _jobs) job.Cancel();
            _jobs.Clear();
            _folder = folder; _files = files; _index = -1; _mayWork = mayWork;
            _grid.Show(folders, files, selected);
            SetStatus("");
            Browse();
            WorkThroughFolder();
            RevealInTree(folder);
            return true;
        }

        public void Browse()
        {
            if (_folder == null) return;
            if (_canvas.Choosing) ChooseArea(false);
            if (_full) ToggleFullScreen();
            _grid.Select(_viewArea.Visible && Active != null ? Active.Path : CurrentPath);
            _welcome.Visible = _viewArea.Visible = false;
            _browserArea.Visible = true;
            string name = Path.GetFileName(_folder);
            Text = (name.Length > 0 ? name : _folder) + " - " + AppName;
            _title.Text = _folder;
            _settings.LastPath = _folder;
            SetStatus(_files.Count == 1 ? "1 image" : _files.Count + " images");
            UpdateMode();
        }

        async void RevealInTree(string folder)
        {
            if (!_treeFilled) { _treeFilled = true; var filling = _tree.FillAsync(FolderTree.UsualRoots); }
            await _tree.RevealAsync(folder);
        }

        bool _treeFilled;

        void OpenImage(string path)
        {
            _index = _files.IndexOf(path);
            if (_index < 0) return;
            _startAtBottom = false;
            ClearPages(); // rather than the last image for a moment
            _welcome.Visible = _browserArea.Visible = false;
            _viewArea.Visible = true;
            UpdateMode();
            ShowPage();
            if (!_mayWork) { _mayWork = true; WorkThroughFolder(); }
        }

        void Reload()
        {
            if (_folder == null) return;
            string path = _viewArea.Visible ? CurrentPath : null;
            bool full = _full;
            if (path != null) foreach (var page in _pages) { FolderStore.Forget(page.Path); PaintedEffect.Forget(page.Path); }
            if (path != null && File.Exists(path)) { OpenPath(path); if (full) ToggleFullScreen(); }
            else LoadFolder(_folder, _mayWork, _grid.Selected != null && File.Exists(_grid.Selected) ? _grid.Selected : null);
        }

        async Task<Bitmap> LoadThumbnailAsync(string path)
        {
            var data = await Task.Run(() => _ocr.ThumbnailAsync(File.ReadAllBytes(path), Theme.S(200), CancellationToken.None));
            using (var stream = new MemoryStream(data)) using (var read = Image.FromStream(stream)) return new Bitmap(read);
        }

        /// <summary>Moves by as many images as are on screen, so that none is shown twice or left out.</summary>
        void Step(int steps)
        {
            int count = SideBySide, index = _index + steps * count;
            if (steps > 0) while (index >= _files.Count && index > _index) index -= count;
            GoTo(index);
        }

        void GoTo(int index)
        {
            if (_files.Count == 0) return;
            index = Math.Max(0, Math.Min(_files.Count - 1, index));
            if (index == _index) { _canvas.Toast(index == 0 && _files.Count > SideBySide ? "This is the first image" : "This is the last image"); return; }
            _startAtBottom = index == Math.Max(0, _index - SideBySide) && _settings.FitWidth;
            _index = index;
            ShowPage();
        }

        /// <summary>One notch of the wheel is one image. An image taller than the window is scrolled to its end first.</summary>
        public void Wheel(int delta)
        {
            if (Math.Sign(delta) != Math.Sign(_wheel)) _wheel = 0;
            _wheel += delta; // touchpads send many small steps
            if (delta < 0 ? _canvas.ScrollTop < _canvas.ScrollRoom : _canvas.ScrollTop > 0)
            {
                _canvas.ScrollTo(_canvas.ScrollTop - Theme.S(delta));
                _wheel = 0;
                return;
            }
            int notches = _wheel / WheelNotch;
            if (notches == 0) return;
            _wheel -= notches * WheelNotch;
            Step(-notches);
        }

        // ---- Reading and translating ----

        // What a saved result depends on. A language installed later can change what Automatic finds.
        string PlainReadWith => (_settings.OcrLanguage ?? "Automatic: " + _installed) + (OtherLanguage.Of(_settings) == null ? "" : " and " + OtherLanguage.Of(_settings));
        string ReadWith => PlainReadWith + (_settings.Effects ? ", effects: " + LocalAi.For(_settings).Id : "");
        /// <summary>What a page is saved under. Where sound effects could not be read, they are still to be added.</summary>
        string SavedAs(Page page) => page.Reading?.EffectsProblem != null ? PlainReadWith : ReadWith;
        /// <summary>What a translation is saved under. Where the wording is still to be improved, that is the name of the draft.</summary>
        static string SavedAs(Page page, string translatedWith, string secondWith)
        {
            string name = page.BySecond ? secondWith : translatedWith;
            return page.RewordProblem == null ? name : Rewording.Draft(name);
        }
        string TranslatedWith => Translators.SavedAs(_settings, false);
        /// <summary>The same for what the second service did, or null without one.</summary>
        string SecondWith => Translators.Second(_settings) == null ? null : Translators.SavedAs(_settings, true);

        PageJob JobFor(string path, TimeSpan pause)
        {
            long changed = File.GetLastWriteTimeUtc(path).Ticks;
            string key = string.Join("|", path, changed, ReadWith, TranslatedWith, SecondWith);
            var job = _jobs.FirstOrDefault(j => j.Key == key);
            if (job != null && !job.Failed) return job;
            _jobs.Remove(job);
            job = new PageJob(key, path, _settings.OcrLanguage, ReadWith, TargetLanguage.For(_settings.Target), TranslatedWith, _ocr, _makeTranslator(_settings), pause, LocalAi.For(_settings), PlainReadWith, SecondWith, OtherLanguage.Of(_settings), LocalAi.Reworder(_settings));
            _jobs.Add(job);
            return job;
        }

        async void ShowPage()
        {
            if (CurrentPath == null) return;
            _showing.Cancel();
            _showing = new CancellationTokenSource();
            var cancel = _showing.Token;

            if (_pages != _shown) foreach (var page in _pages) page.Dispose(); // passed by before they were on screen
            var pages = _pages = _files.Skip(_index).Take(SideBySide).Select(f => new Page(f)).ToList();
            _active = 0;
            _picked = false;
            if (_canvas.Choosing) ChooseArea(false);
            string first = Path.GetFileName(pages[0].Path), last = Path.GetFileName(pages[pages.Count - 1].Path);
            string names = pages.Count == 1 ? first : first + " - " + last;
            string numbers = (pages.Count == 1 ? "" : (_index + 1) + "-") + (_index + pages.Count) + " of " + _files.Count;
            Text = names + " - " + AppName;
            _title.Text = names + "   " + numbers;
            _previous.Enabled = _index > 0;
            _next.Enabled = _index + pages.Count < _files.Count;
            if (_full) _canvas.Toast(numbers);
            _original.Text = _translation.Text = "";
            _settings.LastPath = pages[0].Path;
            MarkActive();

            foreach (var page in pages) page.Job = JobFor(page.Path, Pause);
            // Stop work on images that were passed by, and forget the oldest finished ones.
            foreach (var other in _jobs.Where(j => !OnScreen(j) && !j.Done && !j.Background).ToList()) { other.Cancel(); _jobs.Remove(other); }
            while (_jobs.Count > KeptPages) _jobs.RemoveAt(0);

            await Task.WhenAll(pages.Select(p => LoadPageAsync(p, cancel)).ToArray());
            // Prepare the next images, so that they are ready when the wheel turns.
            if (!cancel.IsCancellationRequested)
                foreach (string next in _files.Skip(_index + pages.Count).Take(SideBySide)) JobFor(next, Pause);
        }

        bool OnScreen(PageJob job) => _pages.Any(p => p.Job == job);

        async Task LoadPageAsync(Page page, CancellationToken cancel)
        {
            var job = page.Job;
            try
            {
                if (!job.Done)
                {
                    SetStatus(page, "Reading the text...", true);
                    var early = await job.Image;
                    if (cancel.IsCancellationRequested) return;
                    if (!job.WasSaved)
                    {
                        var plain = await Task.Run(() => Overlay.Render(early, null, null));
                        if (cancel.IsCancellationRequested) { plain.Dispose(); return; }
                        page.Plain = plain;
                        Present(page);
                    }
                }
                var reading = await job.Reading;
                if (cancel.IsCancellationRequested) return;
                if (page.Plain == null)
                {
                    var plain = await Task.Run(() => Overlay.Render(reading.Image, null, null));
                    if (cancel.IsCancellationRequested) { plain.Dispose(); return; }
                    page.Plain = plain;
                    // Already translated: it goes up together with the translation below, without a flash of the original.
                    if (job.Failed || reading.Blocks.Count == 0) Present(page);
                }
                page.Reading = reading;
                if (reading.EffectsProblem != null) TellAboutEffects(reading.EffectsProblem);
                if (page == Active) ShowOriginalText(page);
                if (reading.Blocks.Count == 0) { SetStatus(page, "No text found in this image."); return; }
                if (!job.Done && !job.WasSaved) SetStatus(page, "Translating to " + TargetLanguage.For(_settings.Target).Name + "...", true);
                var translated = await job.Translation;
                if (cancel.IsCancellationRequested) return;
                page.BySecond = job.BySecond; page.ServiceProblem = job.ServiceProblem; page.RewordProblem = job.RewordProblem;
                if (job.RewordProblem != null) TellAboutEffects(job.RewordProblem, NotReworded);
                await DrawTranslationAsync(page, translated, cancel);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (cancel.IsCancellationRequested) return;
                if (page.Plain == null) page.Error = Path.GetFileName(page.Path) + " could not be shown.\n" + e.Message;
                Present(page);
                SetStatus(page, e.Message);
                if ((e as TranslationException)?.Missing != null) OfferLibre(((TranslationException)e).Missing);
                page.Failed = true;
                ShowStatus();
                if (_full) _canvas.Toast(e.Message);
            }
        }

        /// <summary>Reads, translates and saves every image of the folder, one at a time, from the one on screen onward.</summary>
        async void WorkThroughFolder()
        {
            _looked.Clear();
            _translating++;
            try { await TranslateFolderAsync(); }
            finally { _translating--; }
            PaintEffects();
        }

        async Task TranslateFolderAsync()
        {
            _folderWork.Cancel();
            _folderWork = new CancellationTokenSource();
            var cancel = _folderWork.Token;
            foreach (var old in _jobs.Where(j => !OnScreen(j) && j.Background && !j.Done).ToList()) { old.Cancel(); _jobs.Remove(old); }
            SetProgress("", 0);
            _grid.Ready = new HashSet<string>();
            if (_files.Count == 0) return;

            var files = _files;
            string readWith = ReadWith, translatedWith = TranslatedWith, secondWith = SecondWith;
            SetProgress("Looking for saved translations...", 0);
            var done = await Task.Run(() => new HashSet<string>(files.Where(f => !cancel.IsCancellationRequested
                && FolderStore.Translation(FolderStore.Load(f, readWith), translatedWith, secondWith, out _) != null)));
            if (cancel.IsCancellationRequested) return;
            _grid.Ready = done;
            _grid.Invalidate();
            if (!_settings.WholeFolder || !_mayWork)
            {
                SetProgress(done.Count + " of " + files.Count + " images translated" + (_settings.WholeFolder && done.Count < files.Count ? ". Open one to translate the rest" : ""), (double)done.Count / files.Count);
                return;
            }
            var skipped = new HashSet<string>();
            int failuresInARow = 0;
            while (!cancel.IsCancellationRequested)
            {
                string counts = done.Count + " of " + files.Count + " images translated"
                    + (skipped.Count > 0 ? ", " + skipped.Count + " could not be done" : "");
                double part = (double)(done.Count + skipped.Count) / files.Count;
                string path = Enumerable.Range(0, files.Count).Select(i => files[(Math.Max(0, _index) + i) % files.Count])
                    .FirstOrDefault(f => !done.Contains(f) && !skipped.Contains(f));
                if (path == null) { SetProgress(counts, 1); return; }
                SetProgress(counts + "...", part);

                // The images on screen go first.
                foreach (var page in _pages.ToList()) if (page.Job != null && !page.Job.Done) await Task.WhenAny(page.Job.Translation);
                if (cancel.IsCancellationRequested) return;
                var job = JobFor(path, TimeSpan.Zero);
                job.Background = true;
                await Task.WhenAny(job.Translation);
                if (cancel.IsCancellationRequested) return;
                while (_jobs.Count > KeptPages) _jobs.RemoveAt(0);

                if (job.Translation.Status == TaskStatus.RanToCompletion)
                {
                    done.Add(path);
                    _grid.Invalidate();
                    failuresInARow = 0;
                    if (job.SaveError == null) continue;
                    SetProgress(counts + ", stopped", part);
                    ShowBanner("The rest of the folder is not translated ahead, because results cannot be saved here. " + job.SaveError, null, null);
                    return;
                }
                if (job.Translation.IsCanceled) { await Task.Delay(50); continue; }
                var problem = job.Translation.Exception.GetBaseException();
                skipped.Add(path);
                if (!(problem is TranslationException service)) continue;
                failuresInARow++;
                if (service.LimitReached || failuresInARow >= 3)
                {
                    SetProgress(counts + ", stopped", part);
                    if (service.Missing != null && OfferLibre(service.Missing)) return;
                    ShowBanner(service.Message + " What is done is saved. Open the folder again to continue.", "Settings", OpenSettings);
                    return;
                }
                await Task.Delay(2000);
            }
        }

        // ---- Painting sound effects ----

        int _translating; bool _painting, _cannotPaint;
        readonly HashSet<string> _looked = new HashSet<string>(); // images of this folder that have nothing left to paint

        bool CanPaint => _settings.Paint && _settings.Effects;

        static Size SizeOf(byte[] image)
        {
            using (var stream = new MemoryStream(image))
            using (var picture = Image.FromStream(stream, false, false)) return picture.Size;
        }

        /// <summary>A page whose sound effects can be painted.</summary>
        sealed class ToPaint { public string Path; public byte[] Image; public List<TextBlock> Blocks; public List<string> Texts; public List<int> Left; }

        /// <summary>Paints the sound effects of the images on screen, and then those of the folder. Each page shows drawn letters until then.</summary>
        async void PaintEffects()
        {
            if (_painting || !CanPaint || _cannotPaint) return;
            _painting = true;
            var cancel = _closing.Token;
            try
            {
                var painter = new Painter(_settings);
                bool any = false;
                while (CanPaint && !cancel.IsCancellationRequested)
                {
                    // Reading goes first. Changing between the two models takes many seconds.
                    if (_translating > 0 || _jobs.Any(j => !j.Done) || _pages.Any(p => p.Busy)) { await Task.Delay(300, cancel); continue; }
                    var page = await NextToPaintAsync();
                    if (page == null) break;
                    any = true;
                    string name = Path.GetFileName(page.Path);
                    // A few at a time. Somebody who goes on reading does not have to wait for the rest of this page.
                    var some = page.Left.Take(Painter.AtOnce).ToList();
                    SetProgress("Painting " + string.Join(", ", some.Select(i => page.Texts[i])) + " in " + name + "...", 0);
                    var painted = await Task.Run(async () =>
                    {
                        using (var stream = new MemoryStream(page.Image))
                        using (var whole = Image.FromStream(stream)) return await painter.PaintAsync(whole, page.Blocks, page.Texts, some, cancel);
                    });
                    string error = null;
                    for (int n = 0; n < some.Count; n++)
                        using (painted[n]) error = PaintedEffect.Save(page.Path, page.Blocks[some[n]], page.Texts[some[n]], painted[n]) ?? error;
                    if (error != null) throw new EffectsException("Results cannot be saved here. " + error);
                    var shown = _pages.FirstOrDefault(p => p.Path == page.Path && p.Translation != null && !p.Busy && p.Translated != null);
                    try { if (shown != null) await DrawTranslationAsync(shown, shown.Translated, _showing.Token); }
                    catch (OperationCanceledException) { } // another page is on screen now
                }
                if (any && !IsDisposed) SetProgress("Sound effects painted", 1);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is EffectsException || e is IOException || e is ArgumentException)
            {
                _cannotPaint = true; // until the settings are saved again
                if (!IsDisposed) { SetProgress("", 0); TellAboutEffects(e.Message, "Sound effects are not painted. "); }
            }
            finally { _painting = false; Painter.StopLater(); }
        }

        async Task<ToPaint> NextToPaintAsync()
        {
            bool capitals = _settings.Capitals; string target = _settings.Target;
            Func<string, byte[], List<TextBlock>, List<string>, ToPaint> look = (path, image, blocks, translated) =>
            {
                if (blocks.Count != translated.Count) return null;
                var texts = translated.Select(t => Overlay.AsDrawn(t, capitals, target)).ToList();
                var left = Enumerable.Range(0, blocks.Count).Where(i => PaintedEffect.IsWanted(blocks[i], texts[i]) && !PaintedEffect.IsTried(path, blocks[i], texts[i])).ToList();
                return left.Count == 0 ? null : new ToPaint { Path = path, Image = image, Blocks = blocks, Texts = texts, Left = left };
            };
            foreach (var page in _pages.Where(p => p.Reading != null && p.Translated != null).ToList())
            {
                var found = look(page.Path, page.Reading.Image, page.Reading.Blocks.ToList(), page.Translated);
                if (found != null) return found;
            }
            if (!_settings.WholeFolder || !_mayWork) return null;
            var files = _files; int start = Math.Max(0, _index);
            string readWith = ReadWith, translatedWith = TranslatedWith, secondWith = SecondWith;
            foreach (string path in Enumerable.Range(0, files.Count).Select(i => files[(start + i) % files.Count]).Where(f => !_looked.Contains(f)).ToList())
            {
                var found = await Task.Run(() =>
                {
                    bool second;
                    var saved = FolderStore.Load(path, readWith);
                    var translated = FolderStore.Translation(saved, translatedWith, secondWith, out second);
                    return translated == null ? null : look(path, null, FolderStore.Blocks(saved), translated);
                });
                if (_files != files) return await NextToPaintAsync();
                if (found == null) { _looked.Add(path); continue; }
                found.Image = (await _ocr.LoadAsync(File.ReadAllBytes(path), _closing.Token)) ;
                return found;
            }
            return null;
        }

        bool _toldAboutCard, _toldAboutEffects;

        const string NotReworded = "The wording is not improved. ";

        void TellAboutEffects(string problem, string what = "Sound effects are not translated. ")
        {
            if (_toldAboutEffects || _full || _banner.Visible) return;
            _toldAboutEffects = true;
            string text = what + problem;
            if (LocalAi.CanStart && problem.Contains("not running"))
                ShowBanner(text, "Start it", async () =>
                {
                    ShowBanner("Starting LM Studio...", null, null);
                    bool started = await LocalAi.StartAsync(_settings.EffectsAddress);
                    if (IsDisposed) return;
                    if (started) SettingsChanged();
                    else ShowBanner("LM Studio could not be started. Open it, and start the server on its Developer page.", null, null);
                });
            else ShowBanner(text, "Settings", OpenSettings);
        }

        async Task DrawTranslationAsync(Page page, List<string> translated, CancellationToken cancel)
        {
            var reading = page.Reading;
            page.Translated = translated;
            if (page == Active) ShowTranslatedText(page);
            // After an edit that adds or removes a paragraph, there is no telling which place each one belongs to.
            bool placed = reading.Blocks.Count == translated.Count;
            if (placed)
            {
                bool capitals = _settings.Capitals, match = _settings.MatchStyle, fill = _settings.FillArt; string target = _settings.Target;
                bool paint = CanPaint;
                var picture = await Task.Run(() =>
                {
                    Dictionary<int, PaintedEffect> painted = null;
                    try
                    {
                        if (paint) painted = PaintedEffect.Load(page.Path, reading.Blocks, translated.Select(t => Overlay.AsDrawn(t, capitals, target)).ToList(), SizeOf(reading.Image));
                        return Overlay.Render(reading.Image, reading.Blocks, translated, capitals, target, match, fill ? GraphicsCard.Shared() : null, painted);
                    }
                    finally { if (painted != null) foreach (var one in painted.Values) one.Dispose(); }
                });
                if (cancel.IsCancellationRequested) { picture.Dispose(); return; }
                if (GraphicsCard.Problem != null && !_toldAboutCard && !_full && !_banner.Visible) { _toldAboutCard = true; ShowBanner(GraphicsCard.Problem, null, null); }
                var old = page.Translation;
                page.Translation = picture;
                Present(page);
                old?.Dispose();
                PaintEffects();
            }
            SetStatus(page, "Read as " + (_languages.FirstOrDefault(l => l.Tag == reading.Language)?.Name ?? "unknown") + ", translated to " + TargetLanguage.For(_settings.Target).Name + " with " + ((page.BySecond ? Translators.Second(_settings) : null) ?? Services.For(_settings.Service)).Name + "."
                + (page.BySecond && page.ServiceProblem != null ? " " + page.ServiceProblem : "")
                + (placed ? "" : " The image was not updated, because the number of paragraphs changed."));
        }

        async Task TranslateBoxAsync()
        {
            var page = Active;
            var paragraphs = _original.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (paragraphs.Count == 0 || page?.Reading == null) return;
            var cancel = _showing.Token;
            SetStatus(page, "Translating...", true);
            try
            {
                bool same = paragraphs.Count == page.Reading.Blocks.Count;
                var translator = _makeTranslator(_settings);
                var translated = await SoundEffects.TranslateAsync(paragraphs, paragraphs.Select((p, i) => same && page.Reading.Blocks[i].Effect).ToList(), page.Reading.Language, TargetLanguage.For(_settings.Target), translator, LocalAi.For(_settings), null, cancel);
                if (cancel.IsCancellationRequested) return;
                page.BySecond = SecondService.IsUsed(translator); page.ServiceProblem = SecondService.ProblemOf(translator);
                if (same)
                {
                    string problem = null;
                    var typed = page.Reading.Blocks.Select((b, i) => { var block = new TextBlock { Text = paragraphs[i], Effect = b.Effect }; block.Lines.AddRange(b.Lines); return block; }).ToList();
                    translated = await RewordAsync(page.Reading.Image, typed, translated, p => problem = p, cancel);
                    if (cancel.IsCancellationRequested) return;
                    page.RewordProblem = problem;
                }
                if (translated.Count == page.Reading.Blocks.Count)
                {
                    // Keep the correction, also for the next time this image is opened.
                    for (int i = 0; i < paragraphs.Count; i++) page.Reading.Blocks[i].Text = paragraphs[i];
                    FolderStore.Save(page.Path, SavedAs(page), page.Reading, SavedAs(page, TranslatedWith, SecondWith), translated);
                    if (page.Job.Done) _jobs.Remove(page.Job);
                }
                await DrawTranslationAsync(page, translated, cancel);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { if (!cancel.IsCancellationRequested) SetStatus(page, e.Message); }
        }

        /// <summary>Lets the local model improve the wording, when that is switched on. When it cannot, the translation stays as it was.</summary>
        async Task<List<string>> RewordAsync(byte[] image, List<TextBlock> blocks, List<string> translated, Action<string> failed, CancellationToken cancel)
        {
            var reworder = LocalAi.Reworder(_settings);
            if (reworder == null) return translated;
            var target = TargetLanguage.For(_settings.Target);
            try { return await Task.Run(() => Rewording.ApplyAsync(reworder, image, blocks, translated, target, cancel)); }
            catch (EffectsException e) { failed(e.Message); TellAboutEffects(e.Message, NotReworded); return translated; }
        }

        /// <summary>Reads and translates a part of an image again, and adds the result to what is known of the image.</summary>
        async Task RetryAreaAsync(Page page, Rectangle area)
        {
            Action<string> tell = text => { if (_pages.Contains(page)) SetStatus(page, text); _canvas.Toast(text); };
            if (page.Reading == null || page.Busy || page.Reading.Blocks.Count > 0 && page.Translated?.Count != page.Reading.Blocks.Count)
            {
                tell(page.Busy || page.Reading == null ? "This image is still being translated. Try again in a moment." : "The rest of this image is not translated yet. Press F5 to try that first.");
                return;
            }
            // Goes on when another image is shown, since the result is saved.
            var cancel = _closing.Token;
            string readWith = ReadWith, translatedWith = TranslatedWith, secondWith = SecondWith;
            var target = TargetLanguage.For(_settings.Target);
            var translator = _makeTranslator(_settings);
            var effects = LocalAi.For(_settings);
            SetStatus(page, "Reading that part again...", true);
            try
            {
                string language = _settings.OcrLanguage, also = OtherLanguage.Of(_settings), expected = page.Reading.Blocks.Count > 0 ? page.Reading.Language : null;
                var image = page.Reading.Image;
                var found = await Task.Run(() => _ocr.ReadAreaAsync(image, area, language, also, expected, cancel));
                if (effects != null)
                    try { SoundEffects.Choose(found, area, await Task.Run(() => effects.ReadAreaAsync(image, area, cancel))); }
                    catch (EffectsException e) { TellAboutEffects(e.Message); }
                if (cancel.IsCancellationRequested) return;
                if (found.Blocks.Count == 0) { tell("No text could be read there. Try a rectangle that fits closely around one piece of text."); return; }
                if (_pages.Contains(page)) SetStatus(page, "Translating that part...", true);
                var translated = await SoundEffects.TranslateAsync(found.Blocks.Select(b => b.Text).ToList(), found.Blocks.Select(b => b.Effect).ToList(), found.Language, target, translator, effects, null, cancel);
                translated = await RewordAsync(image, found.Blocks, translated, p => { }, cancel);
                if (cancel.IsCancellationRequested) return;
                if (readWith != ReadWith || translatedWith != TranslatedWith || secondWith != SecondWith) { tell("The settings changed. Draw the rectangle again."); return; }

                // The image can have been left and opened again in the meantime.
                var now = _pages.FirstOrDefault(p => p.Path == page.Path && p.Reading != null && (p.Translated != null || p.Reading.Blocks.Count == 0)) ?? page;
                var blocks = now.Reading.Blocks.ToList();
                var texts = (now.Translated ?? new List<string>()).ToList();
                int at = blocks.Count;
                // What was read there before is replaced.
                for (int i = blocks.Count - 1; i >= 0; i--)
                    if (Covered(blocks[i], area) || found.Blocks.Any(b => Covered(blocks[i], Box(b)))) { blocks.RemoveAt(i); texts.RemoveAt(i); at = i; }
                blocks.InsertRange(at, found.Blocks);
                texts.InsertRange(at, translated);
                now.Reading = new OcrOutput { Image = image, Language = now.Reading.Blocks.Count > 0 ? now.Reading.Language : found.Language, Blocks = blocks, EffectsProblem = now.Reading.EffectsProblem };
                now.Translated = texts;
                // The rest of the image can still be from the first service.
                if (SecondService.IsUsed(translator)) { now.BySecond = true; now.ServiceProblem = SecondService.ProblemOf(translator); }
                string error = FolderStore.Save(now.Path, SavedAs(now), now.Reading, SavedAs(now, translatedWith, secondWith), texts);
                if (error == null) _jobs.RemoveAll(j => j.Done && j.Path == now.Path); // it still has the old result
                if (!_pages.Contains(now)) return;
                if (now == Active) ShowOriginalText(now);
                _showOriginal.Checked = false;
                await DrawTranslationAsync(now, texts, _showing.Token);
                if (_pages.Contains(now)) SetStatus(now, "Added: " + string.Join(" / ", translated) + (error == null ? "" : " It could not be saved. " + error));
            }
            catch (OperationCanceledException) { if (_pages.Contains(page)) SetStatus(page, ""); }
            catch (Exception e) { if (!cancel.IsCancellationRequested) tell(e.Message); }
        }

        static Rectangle Box(TextBlock b) => Rectangle.FromLTRB((int)b.Left, (int)b.Top, (int)Math.Ceiling(b.Right), (int)Math.Ceiling(b.Bottom));

        /// <summary>Whether most of a piece of text is inside an area.</summary>
        static bool Covered(TextBlock block, Rectangle area)
        {
            var box = Box(block);
            var both = Rectangle.Intersect(box, area);
            return both.Width * (double)both.Height > box.Width * (double)box.Height * 0.5;
        }

        // ---- The images on screen ----

        /// <summary>Puts a page on screen. New pages replace the old ones together, once each has something to show.</summary>
        void Present(Page page)
        {
            page.Ready = true;
            if (_shown != _pages)
            {
                if (!_pages.All(p => p.Ready)) return;
                var old = _shown;
                _shown = _pages;
                ShowPictures();
                foreach (var gone in old) gone.Dispose();
                _canvas.ScrollTo(_startAtBottom ? int.MaxValue : 0);
            }
            else ShowPictures();
        }

        void ShowPictures()
        {
            _canvas.SetImages(_shown.Select(p => p.Picture(_showOriginal.Checked)).ToList(), _shown.Select(p => p.Error).ToList());
            MarkActive();
        }

        void ClearPages()
        {
            _canvas.SetImages(new List<Bitmap>(), new List<string>());
            foreach (var page in _pages.Union(_shown)) page.Dispose();
            _pages = _shown = new List<Page>();
        }

        /// <summary>Chooses which of the images side by side the text panel and Save are about.</summary>
        void Pick(int index)
        {
            _picked = true;
            if (index != _active)
            {
                _active = index;
                ShowOriginalText(Active);
                ShowTranslatedText(Active);
                ShowStatus();
            }
            MarkActive();
        }

        void MarkActive()
        {
            _saveImage.Enabled = Active?.Translation != null;
            _canvas.Marked = !_full && _pages.Count > 1 && (_picked || _settings.ShowText) ? _active : -1;
        }

        void ShowOriginalText(Page page) => _original.Text = page.Reading == null ? "" : string.Join("\r\n\r\n", page.Reading.Blocks.Select(b => b.Text));
        void ShowTranslatedText(Page page) => _translation.Text = page.Translated == null ? "" : string.Join("\r\n\r\n", page.Translated);

        void SetStatus(Page page, string text, bool busy = false)
        {
            page.Status = text;
            page.Busy = busy;
            page.Failed = false;
            ShowStatus();
        }

        /// <summary>What is still going on comes first, then what went wrong, and then the result of the active image.</summary>
        void ShowStatus()
        {
            if (Active == null || !_viewArea.Visible) return;
            var page = _pages.FirstOrDefault(p => p.Busy) ?? (_picked ? null : _pages.FirstOrDefault(p => p.Failed)) ?? Active;
            SetStatus(page.Status, page.Busy);
        }

        void SaveImage()
        {
            if (Active?.Translation == null) return;
            string path = Active.Path;
            if (_full) ToggleFullScreen();
            // A copy, because the picture on screen can change while the dialog is open.
            using (var picture = new Bitmap(Active.Translation))
            using (var dialog = new SaveFileDialog
            {
                Filter = "PNG image|*.png|JPEG image|*.jpg", OverwritePrompt = true,
                InitialDirectory = Path.GetDirectoryName(path),
                FileName = Path.GetFileNameWithoutExtension(path) + "." + _settings.Target + ".png"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus("Choose another name, so that the original image is kept.");
                    return;
                }
                try
                {
                    bool jpeg = dialog.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
                    picture.Save(dialog.FileName, jpeg ? System.Drawing.Imaging.ImageFormat.Jpeg : System.Drawing.Imaging.ImageFormat.Png);
                    SetStatus("Saved " + dialog.FileName);
                }
                catch (Exception e) when (e is ExternalException || e is IOException || e is UnauthorizedAccessException)
                {
                    SetStatus("Could not save the image there. " + e.Message);
                }
            }
        }

        void SetStatus(string text, bool busy = false)
        {
            _status.Text = text;
            Tip(_status, text);
            _canvas.Busy = busy ? text : null;
        }

        void SetProgress(string text, double part)
        {
            _progress.Text = text;
            Tip(_progress, text);
            _progressPart = part < 1 ? part : 0; // no line once everything is done
            _progressLine.Invalidate();
        }
    }
}
