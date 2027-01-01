using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>Everything that is set once and then left alone.</summary>
    public sealed class SettingsDialog : Form
    {
        readonly TableLayoutPanel _rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(Theme.S(20), Theme.S(14), Theme.S(20), 0) };
        readonly ComboBox _from = Combo(), _to = Combo(), _service = Combo(), _sideBySide = Combo(), _effectsModel = Combo(), _where = Combo();
        readonly TextBox _key = Input(), _region = Input(), _address = Input();
        readonly Label _keyName = Caption(), _regionName = Caption(), _addressName = Caption(), _whereName = Caption();
        readonly Label _about = new Label { ForeColor = Theme.Dim, AutoSize = true, MaximumSize = new Size(Theme.S(425), 0), MinimumSize = new Size(0, Theme.S(52)), Margin = new Padding(3, Theme.S(4), 3, Theme.S(10)) };
        /// <summary>What was typed for each service, so that looking at another one loses nothing.</summary>
        readonly Dictionary<string, string> _keys = new Dictionary<string, string>();
        string _shown;
        readonly CheckBox _whole = Check("Translate the whole folder in the background"), _capitals = Check("Lettering in capitals"), _match = Check("Match the style of the original lettering"), _fill = Check("Fill in the drawing behind text outside bubbles (graphics card)"), _effects = Check("Read sound effects drawn in the picture (local AI in LM Studio)"), _top = Check("Keep the window on top");

        static ComboBox Combo() => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text };
        static TextBox Input() => new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        static Label Caption() => new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, Theme.S(3), 3, 0) };
        static CheckBox Check(string text) => new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3, Theme.S(6), 3, Theme.S(2)) };

        public SettingsDialog(Settings settings, List<OcrLanguage> languages)
        {
            Text = "Settings";
            Font = Theme.Normal;
            BackColor = Theme.Bar; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(470), Theme.S(683));
            Theme.DarkTitle(this);

            _from.Items.Add(new OcrLanguage { Tag = null, Name = "Automatic" });
            // Those that Windows can read already come first. Choosing another one offers to install it.
            var known = SourceLanguage.All.Select(l => new { l.Name, l.InstallTag, Tag = languages.Select(i => i.Tag).Where(t => SourceLanguage.Same(t, l.InstallTag)).OrderBy(t => t == settings.OcrLanguage ? 0 : 1).FirstOrDefault() }).ToList();
            _from.Items.AddRange(known.Where(l => l.Tag != null).Select(l => new OcrLanguage { Tag = l.Tag, Name = l.Name }).ToArray());
            _from.Items.AddRange(languages.Where(i => !SourceLanguage.All.Any(l => SourceLanguage.Same(l.InstallTag, i.Tag))).ToArray());
            _from.Items.AddRange(known.Where(l => l.Tag == null).Select(l => new OcrLanguage { Tag = l.InstallTag, Name = l.Name + "  (to be installed)" }).ToArray());
            _from.SelectedItem = _from.Items.Cast<OcrLanguage>().FirstOrDefault(l => l.Tag == settings.OcrLanguage)
                ?? _from.Items.Cast<OcrLanguage>().FirstOrDefault(l => l.Tag != null && settings.OcrLanguage != null && SourceLanguage.Same(l.Tag, settings.OcrLanguage)) ?? _from.Items[0];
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
            Row("Translate to", _to);
            Row("Translation service", _service);
            Row(_whereName, _where);
            Row(_addressName, _address);
            Row(_keyName, _key);
            Row(_regionName, _region);
            _whereName.Text = "Runs on"; _addressName.Text = "Server address"; _regionName.Text = "Region";
            Wide(_about);
            Wide(_whole);
            Wide(_match);
            Wide(_fill);
            Wide(_effects);
            Row("Model for these", _effectsModel);
            Wide(_capitals);
            Wide(_top);
            _effects.Checked = _effectsModel.Enabled = settings.Effects;
            _effects.CheckedChanged += (x, e) => _effectsModel.Enabled = _effects.Checked;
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
            _service.SelectedIndexChanged += (x, e) => ShowService(((TargetLanguage)_to.SelectedItem).Code);
            _where.SelectedIndexChanged += (x, e) => ShowService(((TargetLanguage)_to.SelectedItem).Code);
            ShowService(settings.Target);

            var ok = new FlatButton(Glyph.None, "Save") { Primary = true };
            var cancel = new FlatButton(Glyph.None, "Cancel");
            ok.Click += (s, e) =>
            {
                settings.OcrLanguage = ((OcrLanguage)_from.SelectedItem).Tag;
                settings.SideBySide = _sideBySide.SelectedIndex + 1;
                settings.Target = ((TargetLanguage)_to.SelectedItem).Code;
                settings.Service = _shown;
                _keys[_shown] = _key.Text;
                foreach (var key in _keys) if (key.Value.Trim() != settings.GetKey(key.Key)) settings.SetKey(key.Key, key.Value);
                settings.MicrosoftRegion = _region.Text.Trim(); settings.LibreAddress = _where.SelectedIndex == Here ? LocalLibre.Address : _where.SelectedIndex == Website ? LibreTranslator.Website : _address.Text.Trim();
                settings.WholeFolder = _whole.Checked; settings.Capitals = _capitals.Checked; settings.MatchStyle = _match.Checked; if (_fill.Enabled) settings.FillArt = _fill.Checked; settings.KeepOnTop = _top.Checked;
                settings.Effects = _effects.Checked; settings.EffectsModel = _effectsModel.SelectedIndex <= 0 ? null : (string)_effectsModel.SelectedItem;
                DialogResult = DialogResult.OK;
            };
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = Theme.S(56), Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), 0), BackColor = Theme.Bar };
            buttons.Controls.AddRange(new Control[] { ok, cancel });
            Controls.Add(_rows);
            Controls.Add(buttons);
            _save = ok;
        }

        readonly FlatButton _save;
        /// <summary>The places where LibreTranslate can run, in the order of the list.</summary>
        const int Here = 0, Website = 1, Elsewhere = 2;

        /// <summary>Shows what the chosen service needs, and the languages it has.</summary>
        void ShowService(string target)
        {
            if (_shown != null) _keys[_shown] = _key.Text;
            var service = (Service)_service.SelectedItem;
            _shown = service.Id;
            SuspendLayout(); _rows.SuspendLayout();
            bool mail = _shown == "MyMemory", libre = _shown == "LibreTranslate";
            _keyName.Text = mail ? "E-mail (optional)" : libre ? "API key (if needed)" : "API key";
            _key.UseSystemPasswordChar = !mail;
            _key.Text = _keys[_shown];
            _region.Visible = _regionName.Visible = _shown == "Microsoft";
            _where.Visible = _whereName.Visible = libre;
            _address.Visible = _addressName.Visible = libre && _where.SelectedIndex == Elsewhere;
            bool here = libre && _where.SelectedIndex == Here;
            _key.Visible = _keyName.Visible = !here;
            _to.Items.Clear();
            _to.Items.AddRange(TargetLanguage.OfService(_shown).ToArray());
            _to.SelectedItem = TargetLanguage.For(target);
            bool missing = _to.SelectedItem == null;
            if (missing) _to.SelectedItem = TargetLanguage.For("en");
            _about.Text = (missing ? service.Name + " does not have " + TargetLanguage.For(target).Name + ", so English is chosen. " : "") + (!here ? service.About
                : "Free, without limits, and no text leaves this PC. Good for Chinese, but often wrong for Japanese and Korean." + (LocalLibre.Installed ? "" : " After Save, MagTrad offers to install it."));
            _rows.ResumeLayout(); ResumeLayout(true);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            if (key == Keys.Enter && !new[] { _from, _to, _service, _sideBySide, _effectsModel, _where }.Any(c => c.DroppedDown)) { _save.PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }

        void Row(string label, Control control) { var caption = Caption(); caption.Text = label; Row(caption, control); }

        void Row(Label caption, Control control)
        {
            control.Margin = new Padding(3, Theme.S(6), 3, Theme.S(6));
            _rows.Controls.Add(caption);
            _rows.Controls.Add(control);
        }

        void Wide(Control control) { _rows.Controls.Add(control); _rows.SetColumnSpan(control, 2); }
    }
}
