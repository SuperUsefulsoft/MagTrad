using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ImageTranslate
{
    /// <summary>Connects the app to Chrome and Edge, and shows how to add the add-on.</summary>
    public sealed class WebsitesDialog : Form
    {
        readonly TableLayoutPanel _rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true, Padding = new Padding(Theme.S(22), Theme.S(16), Theme.S(22), 0) };
        readonly Label _state = Line("", Theme.Dim);
        readonly Timer _timer = new Timer { Interval = 1000 };
        readonly DateTime _opened = DateTime.UtcNow;
        readonly string _problem;

        static Label Line(string text, Color color) => new Label { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(Theme.S(490), 0), ForeColor = color, Margin = new Padding(3, Theme.S(3), 3, Theme.S(3)) };

        public WebsitesDialog(string problem)
        {
            _problem = problem;
            Text = "Translate websites";
            Font = Theme.Normal;
            BackColor = Theme.Bar; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(545), Theme.S(510));
            Theme.DarkTitle(this);

            _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Add(Line("An add-on for Chrome and Edge translates the comics on any website, right on the page. Add it once:", Theme.Text));
            Step("1", "Open the page for add-ons. Its address is copied: paste it in the address bar and press Enter.",
                Button("Open Chrome", () => OpenBrowser("chrome.exe", "chrome://extensions", "Chrome")), Button("Open Edge", () => OpenBrowser("msedge.exe", "edge://extensions", "Edge")));
            Step("2", "Turn on \"Developer mode\" on that page, and leave it on. The add-on is not in the browser's store, so it only works with this on.");
            Step("3", "Click \"Load unpacked\", and choose the folder \"browser add-on\" in the program's folder. You can also drag the folder onto the page.",
                Button("Show the folder", ShowFolder), Button("Copy its path", () => Copy(BrowserSetup.AddOnFolder, "The path is copied.")));
            Step("4", "Open a website with comics and click the MagTrad icon at the top right of the browser. It can be behind the puzzle piece, where you can pin it.");
            _rows.Controls.Add(_state);
            _state.Margin = new Padding(3, Theme.S(14), 3, 0);

            var close = new FlatButton(Glyph.None, "Close") { Primary = true };
            close.Click += (s, e) => Close();
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = Theme.S(56), Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), 0), BackColor = Theme.Bar };
            buttons.Controls.Add(close);
            Controls.Add(_rows);
            Controls.Add(buttons);
            _timer.Tick += (s, e) => ShowState();
            _timer.Start();
            ShowState();
        }

        void Add(Control control) => _rows.Controls.Add(control);

        void Step(string number, string text, params Control[] buttons)
        {
            var step = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, Theme.S(8), 0, 0) };
            step.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(28)));
            step.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            step.Controls.Add(new Label { Text = number, AutoSize = true, Font = Theme.Medium, ForeColor = Theme.Yellow });
            var line = Line(text, Theme.Text);
            line.MaximumSize = new Size(Theme.S(455), 0);
            step.Controls.Add(line);
            if (buttons.Length > 0)
            {
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Theme.S(2), 0, 0) };
                row.Controls.AddRange(buttons);
                step.Controls.Add(row, 1, 1);
            }
            Add(step);
        }

        static FlatButton Button(string text, Action run)
        {
            var button = new FlatButton(Glyph.None, text) { Checked = true };
            button.Click += (s, e) => run();
            return button;
        }

        void OpenBrowser(string program, string address, string name)
        {
            Copy(address, address + " is copied. Paste it in the address bar.");
            // Browsers do not open this page when another program asks for it.
            try { Process.Start(new ProcessStartInfo(program, "about:blank") { UseShellExecute = true }); }
            catch (Exception e) when (e is Win32Exception || e is FileNotFoundException) { Say(name + " could not be started. Open it yourself and go to " + address, Theme.Yellow); }
        }

        void ShowFolder()
        {
            try { Process.Start("explorer.exe", "/select,\"" + BrowserSetup.AddOnFolder + "\""); }
            catch (Exception e) when (e is Win32Exception || e is FileNotFoundException) { Say(BrowserSetup.AddOnFolder, Theme.Yellow); }
        }

        void Copy(string text, string done)
        {
            try { Clipboard.SetText(text); Say(done, Theme.Text); }
            catch (ExternalException) { Say("The clipboard is in use by another program. Try again.", Theme.Yellow); }
        }

        DateTime _said;
        void Say(string text, Color color) { _state.Text = text; _state.ForeColor = color; _said = DateTime.UtcNow; }

        void ShowState()
        {
            var seen = BrowserSetup.Seen;
            bool now = seen != null && seen.Item2 > _opened;
            if (!now && DateTime.UtcNow - _said < TimeSpan.FromSeconds(12)) return;
            if (_problem != null) { _state.Text = "The app could not be connected to the browsers. " + _problem; _state.ForeColor = Theme.Yellow; }
            else if (now) { _state.Text = "Done: the add-on works in " + seen.Item1 + "."; _state.ForeColor = Theme.Yellow; }
            else { _state.Text = seen != null ? "The add-on has already worked in " + seen.Item1 + "." : "This line changes when the add-on is added."; _state.ForeColor = Theme.Dim; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }

        protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
    }
}
