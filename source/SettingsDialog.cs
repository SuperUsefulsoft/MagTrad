using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>Everything that is set once and then left alone.</summary>
    public sealed class SettingsDialog : Form
    {
        readonly TableLayoutPanel _rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(Theme.S(20), Theme.S(14), Theme.S(20), 0) };
        readonly ComboBox _from = Combo(), _to = Combo(), _service = Combo(), _sideBySide = Combo(), _effectsModel = Combo(), _where = Combo(), _second = Combo(), _also = Combo();
        readonly TextBox _key = Input(), _region = Input(), _address = Input(), _secondKey = Input();
        readonly Label _keyName = Caption(), _regionName = Caption(), _addressName = Caption(), _whereName = Caption(), _secondKeyName = Caption();
        readonly LinkLabel _keyLink = Link(), _secondLink = Link();
        readonly Label _about = new Label { ForeColor = Theme.Dim, AutoSize = true, MaximumSize = new Size(Theme.S(425), 0), MinimumSize = new Size(0, Theme.S(52)), Margin = new Padding(3, Theme.S(4), 3, Theme.S(10)) };
        /// <summary>What was typed for each service, so that looking at another one loses nothing.</summary>
        readonly Dictionary<string, string> _keys = new Dictionary<string, string>();
        string _shown, _secondShown;
        const string NoSecond = "Nothing, show the message";
        readonly CheckBox _whole = Check("Translate the whole folder in the background"), _capitals = Check("Lettering in capitals"), _match = Check("Match the style of the original lettering"), _fill = Check("Fill in the drawing behind text outside bubbles (graphics card)"), _effects = Check("Read sound effects drawn in the picture (local AI in LM Studio)"), _paint = Check("Paint sound effects with Ideogram (ComfyUI, slow)"), _top = Check("Keep the window on top"), _updates = Check("Look for a new version once a day"), _reword = Check("Improve the wording to suit the picture (local AI in LM Studio)");

        static ComboBox Combo() => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text };
        static TextBox Input() => new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        static Label Caption() => new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, Theme.S(3), 3, 0) };
        static LinkLabel Link() => new LinkLabel { AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Text, VisitedLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline, Margin = new Padding(0, 0, 3, Theme.S(4)) };
        static CheckBox Check(string text) => new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3, Theme.S(6), 3, Theme.S(2)) };

        public SettingsDialog(Settings settings, List<OcrLanguage> languages)
        {
            Text = "Settings";
            Font = Theme.Normal;
            BackColor = Theme.Bar; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(470), Theme.S(878));
            Theme.DarkTitle(this);

            _from.Items.Add(new OcrLanguage { Tag = null, Name = "Automatic" });
            // Those that Windows can read already come first. Choosing another one offers to install it.
            var known = SourceLanguage.All.Select(l => new { l.Name, l.InstallTag, Tag = languages.Select(i => i.Tag).Where(t => SourceLanguage.Same(t, l.InstallTag)).OrderBy(t => t == settings.OcrLanguage ? 0 : 1).FirstOrDefault() }).ToList();
            _from.Items.AddRange(known.Where(l => l.Tag != null).Select(l => new OcrLanguage { Tag = l.Tag, Name = l.Name }).ToArray());
            _from.Items.AddRange(languages.Where(i => !SourceLanguage.All.Any(l => SourceLanguage.Same(l.InstallTag, i.Tag))).ToArray());
            _from.Items.AddRange(known.Where(l => l.Tag == null).Select(l => new OcrLanguage { Tag = l.InstallTag, Name = l.Name + "  (to be installed)" }).ToArray());
            _from.SelectedItem = _from.Items.Cast<OcrLanguage>().FirstOrDefault(l => l.Tag == settings.OcrLanguage)
                ?? _from.Items.Cast<OcrLanguage>().FirstOrDefault(l => l.Tag != null && settings.OcrLanguage != null && SourceLanguage.Same(l.Tag, settings.OcrLanguage)) ?? _from.Items[0];
            _also.Items.Add(new OcrLanguage { Tag = null, Name = "Nothing else" });
            _also.Items.AddRange(_from.Items.Cast<OcrLanguage>().Skip(1).ToArray());
            _also.SelectedItem = _also.Items.Cast<OcrLanguage>().FirstOrDefault(l => l.Tag != null && settings.AlsoLanguage != null && SourceLanguage.Same(l.Tag, settings.AlsoLanguage)) ?? _also.Items[0];
            _service.Items.AddRange(Services.All);
            _service.SelectedItem = Services.For(settings.Service);
            foreach (var service in Services.All) _keys[service.Id] = settings.GetKey(service.Id);
            _region.Text = settings.MicrosoftRegion ?? "";
            _where.Items.AddRange(new object[] { "This PC", "libretranslate.com", "Another server" });
            string server = settings.LibreAddress ?? "";
            bool website = server.Length == 0 || LibreTranslator.Complete(server) == LibreTranslator.Website;
            // The website does nothing without a key, so this PC is the better suggestion then.
            _where.SelectedIndex = server == LocalLibre.Address || website && _keys["LibreTranslate"].Length == 0 ? Here : website ? Website : Elsewhere;
            _address.Text = _where.SelectedIndex == Elsewhere ? server : "localhost:5000";
            _whole.Checked = settings.WholeFolder; _capitals.Checked = settings.Capitals; _match.Checked = settings.MatchStyle; _fill.Checked = settings.FillArt && GraphicsCard.Installed; _fill.Enabled = GraphicsCard.Installed; _top.Checked = settings.KeepOnTop;

            _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(140)));
            _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _sideBySide.Items.AddRange(new object[] { "One at a time", "2, from left to right", "3, from left to right" });
            _sideBySide.SelectedIndex = System.Math.Max(1, System.Math.Min(3, settings.SideBySide)) - 1;
            Row("Images on screen", _sideBySide);
            Row("Language in images", _from);
            Row("Also in images", _also);
            Row("Translate to", _to);
            Row("Translation service", _service);
            Row(_keyName, _key);
            Under(_keyLink);
            Row("If it fails, use", _second);
            Row(_secondKeyName, _secondKey);
            Under(_secondLink);
            Row(_whereName, _where);
            Row(_addressName, _address);
            Row(_regionName, _region);
            _whereName.Text = "LibreTranslate on"; _addressName.Text = "Server address"; _regionName.Text = "Microsoft region";
            Wide(_about);
            Wide(_whole);
            Wide(_match);
            Wide(_fill);
            Wide(_effects);
            Wide(_paint);
            Wide(_reword);
            Row("Model for these", _effectsModel);
            Wide(_capitals);
            Wide(_top);
            Wide(_updates);
            _updates.Checked = settings.CheckUpdates;
            _effects.Checked = settings.Effects; _reword.Checked = settings.Reword;
            string cannot = Painter.Missing();
            if (cannot != null) _paint.Text = "Paint sound effects with Ideogram: " + (cannot.StartsWith("ComfyUI Desktop") ? "needs ComfyUI Desktop" : "a model is missing in ComfyUI");
            // It only has something to do with effects that were read.
            Action allow = () => { _paint.Enabled = cannot == null && _effects.Checked; };
            _paint.Checked = settings.Paint; allow();
            _effects.CheckedChanged += (x, e) => allow();
            _effectsModel.Enabled = settings.Effects || settings.Reword;
            foreach (var box in new[] { _effects, _reword }) box.CheckedChanged += (x, e) => _effectsModel.Enabled = _effects.Checked || _reword.Checked;
            _effectsModel.Items.Add("Automatic");
            if (!string.IsNullOrEmpty(settings.EffectsModel)) _effectsModel.Items.Add(settings.EffectsModel);
            _effectsModel.SelectedIndex = _effectsModel.Items.Count - 1;
            Shown += async (x, e) =>
            {
                // The list is only there while LM Studio runs. Without it, the choice stays as it is.
                try
                {
                    LocalAi.TryAgain();
                    var models = await new LocalAi(settings.EffectsAddress, null).ModelsAsync(System.Threading.CancellationToken.None);
                    if (!IsDisposed) _effectsModel.Items.AddRange(models.Where(m => !_effectsModel.Items.Contains(m)).ToArray());
                }
                catch (EffectsException) { }
                finally { LocalAi.TryAgain(); }
            };
            _to.SelectionChangeCommitted += (x, e) => ShowService(((TargetLanguage)_to.SelectedItem).Code);
            _service.SelectedIndexChanged += (x, e) => ShowService(((TargetLanguage)_to.SelectedItem).Code);
            foreach (var link in new[] { _keyLink, _secondLink }) link.LinkClicked += (x, e) => OpenPage(link);
            _second.SelectedIndexChanged += (x, e) => { if (!_filling) ShowService(((TargetLanguage)_to.SelectedItem).Code); };
            _where.SelectedIndexChanged += (x, e) => ShowService(((TargetLanguage)_to.SelectedItem).Code);
            _second.Items.Add(NoSecond); _second.Items.AddRange(Services.All);
            _filling = true; _second.SelectedItem = (object)Translators.Second(settings) ?? NoSecond; _filling = false;
            ShowService(settings.Target);

            var ok = new FlatButton(Glyph.None, "Save") { Primary = true };
            var cancel = new FlatButton(Glyph.None, "Cancel");
            ok.Click += (s, e) =>
            {
                settings.OcrLanguage = ((OcrLanguage)_from.SelectedItem).Tag;
                settings.AlsoLanguage = ((OcrLanguage)_also.SelectedItem).Tag;
                settings.SideBySide = _sideBySide.SelectedIndex + 1;
                settings.Target = ((TargetLanguage)_to.SelectedItem).Code;
                settings.Service = _shown;
                _keys[_shown] = _key.Text; if (_secondShown != null) _keys[_secondShown] = _secondKey.Text;
                settings.SecondService = _secondShown;
                foreach (var key in _keys) if (key.Value.Trim() != settings.GetKey(key.Key)) settings.SetKey(key.Key, key.Value);
                settings.MicrosoftRegion = _region.Text.Trim(); settings.LibreAddress = _where.SelectedIndex == Here ? LocalLibre.Address : _where.SelectedIndex == Website ? LibreTranslator.Website : _address.Text.Trim();
                settings.WholeFolder = _whole.Checked; settings.Capitals = _capitals.Checked; settings.MatchStyle = _match.Checked; if (_fill.Enabled) settings.FillArt = _fill.Checked; settings.KeepOnTop = _top.Checked;
                settings.CheckUpdates = _updates.Checked; settings.Effects = _effects.Checked; settings.Reword = _reword.Checked; settings.Paint = _paint.Checked; settings.EffectsModel = _effectsModel.SelectedIndex <= 0 ? null : (string)_effectsModel.SelectedItem;
                DialogResult = DialogResult.OK;
            };
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = Theme.S(56), Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), 0), BackColor = Theme.Bar };
            buttons.Controls.AddRange(new Control[] { ok, cancel });
            _version.Text = "Version " + Updater.Current + ". Check for updates";
            _version.LinkArea = new LinkArea(_version.Text.IndexOf("Check"), 100);
            _version.LinkClicked += (x, e) => LookForUpdate();
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = buttons.Height, BackColor = Theme.Bar };
            buttons.Dock = DockStyle.Right; buttons.AutoSize = true; buttons.WrapContents = false;
            _version.AutoSize = false; _version.Dock = DockStyle.Fill; _version.TextAlign = ContentAlignment.MiddleLeft; _version.Padding = new Padding(Theme.S(14), 0, 0, 0); _version.ForeColor = Theme.Dim;
            bottom.Controls.AddRange(new Control[] { _version, buttons });
            Controls.Add(_rows);
            Controls.Add(bottom);
            _save = ok;
        }

        // ---- New versions ----

        readonly LinkLabel _version = Link();
        /// <summary>A newer version that the person wants to install now.</summary>
        public Update Wanted { get; private set; }

        async void LookForUpdate()
        {
            if (Wanted != null) { _save.PerformClick(); return; } // the window does the rest
            Action<string, string> say = (text, link) => { _version.Text = text + link; _version.LinkArea = new LinkArea(text.Length, link.Length); };
            say("Looking on GitHub...", "");
            try
            {
                var found = await new Updater().FindAsync(Updater.Current, System.Threading.CancellationToken.None);
                if (IsDisposed) return;
                Wanted = found;
                if (found == null) say("Version " + Updater.Current + " is the newest.", ""); else say("", "Save, and update to " + found.Version);
            }
            catch (UpdateException e) { if (!IsDisposed) say(e.Message + " ", "Try again"); }
        }

        readonly FlatButton _save;
        /// <summary>The places where LibreTranslate can run, in the order of the list.</summary>
        const int Here = 0, Website = 1, Elsewhere = 2;

        bool _filling;

        static string KeyName(string service) => service == "MyMemory" ? "E-mail (optional)" : service == "LibreTranslate" ? "API key (if needed)" : "API key";

        /// <summary>Shows what the chosen services need, and the languages that the first one has.</summary>
        void ShowService(string target)
        {
            if (_shown != null) _keys[_shown] = _key.Text;
            if (_secondShown != null) _keys[_secondShown] = _secondKey.Text;
            var service = (Service)_service.SelectedItem;
            _shown = service.Id;
            // The first service cannot also be the second.
            var second = _second.SelectedItem as Service;
            if (second == service) second = null;
            _filling = true;
            _second.Items.Clear(); _second.Items.Add(NoSecond); _second.Items.AddRange(Services.All.Where(s => s != service).ToArray());
            _second.SelectedItem = (object)second ?? NoSecond;
            _filling = false;
            _secondShown = second?.Id;
            SuspendLayout(); _rows.SuspendLayout();
            bool libre = _shown == "LibreTranslate" || _secondShown == "LibreTranslate";
            _keyName.Text = KeyName(_shown);
            _key.UseSystemPasswordChar = _shown != "MyMemory";
            _key.Text = _keys[_shown];
            _secondKeyName.Text = KeyName(_secondShown);
            _secondKey.UseSystemPasswordChar = _secondShown != "MyMemory";
            _secondKey.Text = _secondShown == null ? "" : _keys[_secondShown];
            _region.Visible = _regionName.Visible = _shown == "Microsoft" || _secondShown == "Microsoft";
            _where.Visible = _whereName.Visible = libre;
            _address.Visible = _addressName.Visible = libre && _where.SelectedIndex == Elsewhere;
            bool here = libre && _where.SelectedIndex == Here;
            _key.Visible = _keyName.Visible = !(here && _shown == "LibreTranslate");
            _secondKey.Visible = _secondKeyName.Visible = _secondShown != null && !(here && _secondShown == "LibreTranslate");
            // Somebody else's server has its own keys.
            bool elsewhere = _where.SelectedIndex == Elsewhere;
            ShowLink(_keyLink, here && _shown == "LibreTranslate" ? null : service, elsewhere);
            ShowLink(_secondLink, here && _secondShown == "LibreTranslate" ? null : second, elsewhere);
            _to.Items.Clear();
            _to.Items.AddRange(TargetLanguage.OfService(_shown).ToArray());
            _to.SelectedItem = TargetLanguage.For(target);
            bool missing = _to.SelectedItem == null;
            if (missing) _to.SelectedItem = TargetLanguage.For("en");
            _about.Text = (missing ? service.Name + " does not have " + TargetLanguage.For(target).Name + ", so English is chosen. " : "") + (!(here && _shown == "LibreTranslate") ? service.About
                : "Free, without limits, and no text leaves this PC. Good for Chinese, but often wrong for Japanese and Korean." + (LocalLibre.Installed ? "" : " After Save, MagTrad offers to install it."))
                + (second == null ? "" : ((TargetLanguage)_to.SelectedItem).CodeFor(_secondShown) == null ? " " + second.Name + " does not have " + _to.SelectedItem + ", so it cannot help out." : " When it fails, the text goes to " + second.Name + (here && _secondShown == "LibreTranslate" ? " on this PC." : "."));
            _rows.ResumeLayout(); ResumeLayout(true);
        }

        static void ShowLink(LinkLabel link, Service service, bool elsewhere)
        {
            link.Tag = service?.KeyPage;
            link.Visible = service?.KeyPage != null && !(elsewhere && service.Id == "LibreTranslate");
            link.Text = "Get an API key for " + service?.Name;
        }

        void OpenPage(LinkLabel link)
        {
            try { Process.Start(new ProcessStartInfo((string)link.Tag) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { MessageBox.Show(this, "The browser could not be opened. The page is:\n" + link.Tag, MainForm.AppName); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            if (key == Keys.Enter && !(ActiveControl is LinkLabel) && !new[] { _from, _to, _service, _sideBySide, _effectsModel, _where, _second, _also }.Any(c => c.DroppedDown)) { _save.PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }

        void Row(string label, Control control) { var caption = Caption(); caption.Text = label; Row(caption, control); }

        void Row(Label caption, Control control)
        {
            control.Margin = new Padding(3, Theme.S(6), 3, Theme.S(6));
            _rows.Controls.Add(caption, 0, _count);
            _rows.Controls.Add(control, 1, _count++);
        }

        void Under(Control control) { _rows.Controls.Add(control, 1, _count++); }

        // In fixed rows, as hidden ones would otherwise change the order.
        int _count;

        void Wide(Control control) { _rows.Controls.Add(control, 0, _count++); _rows.SetColumnSpan(control, 2); }
    }
}
