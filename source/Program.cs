using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageTranslate
{
    static class Program
    {
        static readonly string PipeName = "MagTrad-" + Process.GetCurrentProcess().SessionId + "-" + Environment.UserName;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Contains("--check")) { ShowCheck(); return; }
            args = Updater.AfterUpdate(args);

            string path = args.Where(Exists).Select(Path.GetFullPath).FirstOrDefault()
                // An unquoted path with spaces arrives in pieces.
                ?? (args.Length > 1 && Exists(string.Join(" ", args)) ? Path.GetFullPath(string.Join(" ", args)) : null);

            bool first;
            using (new Mutex(true, "Local\\" + PipeName, out first))
            {
                if (!first) { SendToRunning(path); return; }
                var settings = Settings.Load();
                if (BrowserSetup.IsConnected) BrowserSetup.Connect(); // the program's folder can have moved
                var form = new MainForm(new WindowsOcr(), settings, Translators.For);
                form.Shown += (s, e) =>
                {
                    Task.Run(() => Listen(form));
                    Task.Run(() => new Updater().Clean());
                    form.LookForUpdate();
                    if (path != null) form.OpenPath(path);
                    // Carry on where the last session stopped, which may be a folder that was only passed through.
                    else if (settings.LastPath != null && Exists(settings.LastPath)) form.OpenPath(settings.LastPath, false);
                };
                Application.Run(form);
            }
        }

        static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        static void SendToRunning(string path)
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    pipe.Connect(3000);
                    var bytes = Encoding.UTF8.GetBytes(path ?? "");
                    pipe.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException) { }
        }

        static void Listen(MainForm form)
        {
            while (!form.IsDisposed)
            {
                try
                {
                    using (var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                    {
                        pipe.WaitForConnection();
                        string path = new StreamReader(pipe, Encoding.UTF8).ReadToEnd();
                        form.BeginInvoke(new Action(() =>
                        {
                            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
                            form.Activate();
                            if (Exists(path)) form.OpenPath(path);
                        }));
                    }
                }
                catch (IOException) { Thread.Sleep(200); }
                catch (InvalidOperationException) { return; } // the window has closed
            }
        }

        /// <summary>MagTrad.exe --check: tries each part on its own and shows what works.</summary>
        static void ShowCheck()
        {
            var box = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 10f) };
            var form = new Form { Text = MainForm.AppName + " check", Size = new Size(700, 420) };
            form.Controls.Add(box);
            form.Shown += async (s, e) =>
            {
                Func<string, Func<Task<string>>, Task> step = async (name, run) =>
                {
                    string result;
                    try { result = await Task.Run(run); }
                    catch (Exception error) { result = "FAILED: " + error.GetType().Name + ": " + error.Message; }
                    box.AppendText(name + "\r\n    " + result + "\r\n\r\n");
                };
                var none = CancellationToken.None;
                var ocr = new WindowsOcr();
                await step("OCR languages installed", () => Task.FromResult(string.Join(", ", ocr.Languages().Select(l => l.Name + " [" + l.Tag + "]"))));
                await step("Reading a test image that says \"Hello world 123\"", async () =>
                {
                    using (var bitmap = new Bitmap(600, 120))
                    using (var stream = new MemoryStream())
                    {
                        using (var g = Graphics.FromImage(bitmap))
                        using (var font = new Font("Arial", 36f))
                        {
                            g.Clear(Color.White);
                            g.DrawString("Hello world 123", font, Brushes.Black, 20, 20);
                        }
                        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                        return string.Join(" / ", (await ocr.ReadAsync(stream.ToArray(), null, null, image => { }, none)).Blocks.Select(b => b.Text));
                    }
                });
                await step("Translating \"Bonjour tout le monde\" to English with MyMemory", async () =>
                    (await new MyMemoryTranslator().TranslateAsync(new[] { "Bonjour tout le monde" }, "fr", TargetLanguage.For("en"), none))[0]);
                await step("Starting the model that fills in drawings", () =>
                {
                    if (!GraphicsCard.Installed) return Task.FromResult("Not installed: there is no folder \"model\" beside the program.");
                    var card = GraphicsCard.Shared();
                    if (card == null) return Task.FromResult("FAILED: " + GraphicsCard.Problem);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    card.Fill(new float[ArtFill.Size * ArtFill.Size * 3], new bool[ArtFill.Size * ArtFill.Size]);
                    return Task.FromResult("Runs on " + GraphicsCard.Device + ", " + clock.ElapsedMilliseconds + " ms for one piece of text." + (GraphicsCard.Problem == null ? "" : " " + GraphicsCard.Problem));
                });
                await step("Reading a sound effect with local AI in LM Studio", async () =>
                {
                    var settings = Settings.Load();
                    if (!settings.Effects) return "Switched off in Settings.";
                    var ai = new LocalAi(settings.EffectsAddress, settings.EffectsModel);
                    using (var bitmap = new Bitmap(800, 600))
                    using (var stream = new MemoryStream())
                    {
                        using (var g = Graphics.FromImage(bitmap))
                        using (var font = new Font("Impact", 110f))
                        {
                            g.Clear(Color.White);
                            for (int i = 0; i < 60; i++) g.DrawLine(Pens.Gray, 400, 300, (float)(400 + 600 * Math.Cos(i / 9.55)), (float)(300 + 600 * Math.Sin(i / 9.55)));
                            g.RotateTransform(-10);
                            g.DrawString("BOOM!", font, Brushes.Black, 90, 250);
                        }
                        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                        string model = await ai.ModelAsync(none);
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        var found = await ai.FindAsync(stream.ToArray(), none);
                        return (found.Count == 0 ? "FAILED: found nothing" : "Read " + string.Join(" / ", found.Select(f => f.Text))) + " with " + model + ", " + clock.ElapsedMilliseconds + " ms.";
                    }
                });
                box.AppendText("Done.");
            };
            Application.Run(form);
        }
    }
}
