// Opt-in native saved-job bridge; data-only codec lives in SavedJobPackage.cs.
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Net;
using System.Net.Security;

namespace LaserGRBL
{
    public static partial class PreparedJobs
    {
        sealed class RasterCapture
        {
            public byte[] Source, Working;
            public string SourceName;
            public List<JobSetting> Settings;
        }
        static RasterCapture pending;
        static JobPackage current;
        static string unavailable = "Generate a single PNG/JPEG raster before saving a prepared job.";
        static string editWorkingPath, editSourceName;
        static byte[] editSource;
        static readonly string cache = Path.Combine(Path.GetTempPath(), "engraving-job-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        public static string JobsRoot
        {
            get
            {
                string artwork = Environment.GetEnvironmentVariable("BRADLEYGRBL_ARTWORK_ROOT");
                return String.IsNullOrEmpty(artwork) ? null : Path.Combine(Path.GetDirectoryName(artwork), "jobs");
            }
        }
        public static void NotifyOpening(string filename)
        {
            current = null; pending = null;
            unavailable = "Generate a single PNG/JPEG raster before saving a prepared job.";
            if (!String.Equals(filename, editWorkingPath, StringComparison.OrdinalIgnoreCase))
            { editWorkingPath = null; editSource = null; editSourceName = null; }
        }
        public static void BeginRaster(LaserGRBL.RasterConverter.ImageProcessor processor, Dictionary<string, object> settings)
        {
            current = null; pending = null;
            try
            {
                if (processor.PreparedIsAppend) throw new InvalidDataException("Appended/multi-image jobs are not supported by saved-job v1.");
                string sourcePath = processor.PreparedSourcePath;
                byte[] working = processor.PreparedWorkingPng();
                byte[] source = editSource != null && String.Equals(sourcePath, editWorkingPath, StringComparison.OrdinalIgnoreCase) ? editSource : File.ReadAllBytes(sourcePath);
                ImageMime(source);
                string name = Path.GetFileName(sourcePath), original;
                if (editSource != null && String.Equals(sourcePath, editWorkingPath, StringComparison.OrdinalIgnoreCase)) name = editSourceName;
                else
                {
                    string artwork = Environment.GetEnvironmentVariable("BRADLEYGRBL_ARTWORK_ROOT");
                    if (!String.IsNullOrEmpty(artwork) && ArtworkLibraryDialog.LoadDisplayNames(Path.Combine(Path.GetDirectoryName(artwork), "index.json")).TryGetValue(Path.GetFileNameWithoutExtension(sourcePath), out original)) name = original;
                }
                pending = new RasterCapture { Source = source, Working = working, SourceName = name, Settings = EncodeSettings(settings) };
            }
            catch (Exception ex)
            {
                pending = null; unavailable = "Cannot capture this conversion as a saved job: " + ex.Message;
            }
        }
        static byte[] ProgramBytes(GrblCore core)
        {
            return Encoding.UTF8.GetBytes(String.Join("\n", core.LoadedFile.Commands.Select(x => x.Command)) + "\n");
        }
        public static void CompleteRaster(GrblCore core, Exception error)
        {
            if (pending == null) return;
            try
            {
                if (error != null) throw new InvalidDataException("Generation failed; no prepared job captured.");
                current = BuildPackage(Path.GetFileNameWithoutExtension(pending.SourceName), pending.SourceName, pending.Source, pending.Working, pending.Settings, ProgramBytes(core));
                unavailable = null;
            }
            catch (Exception ex) { current = null; unavailable = "Cannot save this conversion: " + ex.Message; }
            finally { pending = null; }
        }
        static void RequireCapturedProgram(GrblCore core)
        {
            if (current == null) throw new InvalidDataException(unavailable);
            if (!core.HasProgram || Hash(ProgramBytes(core)) != current.artifacts.Single(x => x.role == "gcode").sha256)
                throw new InvalidDataException("The program changed after capture. Regenerate a single raster before saving/editing a prepared job.");
        }
        /// <summary>The image and importer settings behind the loaded job, for Align to turn and place it.</summary>
        internal static void CurrentRaster(GrblCore core, out byte[] working, out Dictionary<string, object> settings)
        {
            RequireCapturedProgram(core);
            working = Decode(current, "working");
            settings = DecodeSettings(Decode(current, "settings"));
        }
        static string AskName(Form parent, string initial) { return Ask(parent, "Save Prepared Job", "Job name (a new immutable snapshot is saved)", initial, 120); }
        internal static string Ask(Form parent, string title, string question, string initial, int maxLength)
        {
            using (Form dialog = new Form())
            {
                dialog.Text = title; dialog.ClientSize = new Size(440, 112);
                dialog.StartPosition = FormStartPosition.CenterParent; dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = false; dialog.MaximizeBox = false; dialog.ShowInTaskbar = false;
                Label label = new Label { Text = question, Left = 12, Top = 12, Width = 410 };
                TextBox name = new TextBox { Text = initial, Left = 12, Top = 36, Width = 410, MaxLength = maxLength };
                Button save = new Button { Text = "Save", Left = 248, Top = 75, Width = 80, DialogResult = DialogResult.OK };
                Button cancel = new Button { Text = "Cancel", Left = 342, Top = 75, Width = 80, DialogResult = DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[] { label, name, save, cancel });
                dialog.AcceptButton = save; dialog.CancelButton = cancel;
                return dialog.ShowDialog(parent) == DialogResult.OK ? name.Text.Trim() : null;
            }
        }
        static void Save(Form parent, GrblCore core)
        {
            RequireCapturedProgram(core);
            string name = AskName(parent, current.name);
            if (name == null) return;
            JobPackage next = BuildPackage(name, current.source_name, Decode(current, "source"), Decode(current, "working"),
                Deserialize<List<JobSetting>>(Decode(current, "settings")), Decode(current, "gcode"));
            if (JobsRoot != null) WritePackage(next, JobsRoot);
            else
            {
                // Away from the station computer: send the job straight to the phone's job server.
                string line = Settings.GetObject<string>("SavedJobServer", null);
                if (String.IsNullOrEmpty(line)) line = Ask(parent, "Phone job server", "Paste the server line (address, fingerprint and key):", "", 400);
                if (String.IsNullOrEmpty(line)) return;
                Upload(line.Trim(), next);
                Settings.SetObject("SavedJobServer", line.Trim());
            }
            current = next;
            MessageBox.Show(parent, "Saved prepared job: " + name + "\nOn the phone, press Check for new jobs.\nNo machine was started.", "Prepared Job", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        static readonly Dictionary<string, string> pinned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>PUT the package to the phone job server. line = "https://host:port SHA1-FINGERPRINT KEY".
        /// The server uses its own certificate, so it is trusted only by that exact fingerprint.</summary>
        public static void Upload(string line, JobPackage package)
        {
            Validate(package);
            string[] part = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (part.Length != 3) throw new InvalidDataException("The server line needs three parts: address, fingerprint and key.");
            Uri server = new Uri(part[0]);
            lock (pinned)
            {
                if (pinned.Count == 0)
                {
                    RemoteCertificateValidationCallback previous = ServicePointManager.ServerCertificateValidationCallback;
                    ServicePointManager.ServerCertificateValidationCallback = delegate (object sender, System.Security.Cryptography.X509Certificates.X509Certificate cert, System.Security.Cryptography.X509Certificates.X509Chain chain, SslPolicyErrors errors)
                    {
                        HttpWebRequest request = sender as HttpWebRequest; string want;
                        lock (pinned)
                            if (request != null && pinned.TryGetValue(request.RequestUri.Authority, out want))
                                return cert != null && String.Equals(cert.GetCertHashString(), want, StringComparison.OrdinalIgnoreCase);
                        return previous != null ? previous(sender, cert, chain, errors) : errors == SslPolicyErrors.None;
                    };
                }
                pinned[server.Authority] = part[1].Replace(":", "");
            }
            // .NET 4.0 apps default to old TLS; 3072 is TLS 1.2.
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            HttpWebRequest put = (HttpWebRequest)WebRequest.Create(new Uri(server, "/publish/v1/jobs/" + package.job_id));
            put.Method = "PUT"; put.ContentType = "application/json"; put.Timeout = 30000;
            put.Headers[HttpRequestHeader.Authorization] = "Bearer " + part[2];
            byte[] body = Serialize(package);
            put.ContentLength = body.Length;
            try
            {
                using (Stream stream = put.GetRequestStream()) stream.Write(body, 0, body.Length);
                using (put.GetResponse()) { }
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.Unauthorized) Settings.SetObject("SavedJobServer", null);
                throw new InvalidDataException("The phone job server did not take the job (" + (response != null ? (int)response.StatusCode + " " + response.StatusDescription : ex.Message) + "). Nothing was saved.");
            }
        }
        public static void Open(GrblCore core, string filename)
        {
            JobPackage package = ReadPackage(filename);
            Directory.CreateDirectory(cache);
            string codePath = Path.Combine(cache, "program.nc");
            File.WriteAllBytes(codePath, Decode(package, "gcode"));
            core.OpenFile(codePath, false);
            current = package;
            unavailable = null;
        }
        static void Edit(Form parent, GrblCore core)
        {
            RequireCapturedProgram(core);
            JobPackage package = current;
            Dictionary<string, object> settings = DecodeSettings(Decode(package, "settings"));
            Directory.CreateDirectory(cache);
            editWorkingPath = Path.Combine(cache, "working.png");
            editSource = Decode(package, "source"); editSourceName = package.source_name;
            File.WriteAllBytes(editWorkingPath, Decode(package, "working"));
            foreach (var setting in settings) Settings.SetObject(setting.Key, setting.Value);
            core.OpenFile(editWorkingPath, false);
        }
        public static void Attach(Form parent, GrblCore core, ToolStripMenuItem fileMenu)
        {
            ToolStripMenuItem save = new ToolStripMenuItem("Save Prepared Job...");
            ToolStripMenuItem edit = new ToolStripMenuItem("Edit Saved Artwork...");
            save.Click += delegate { TryAction(parent, delegate { Save(parent, core); }); };
            edit.Click += delegate { TryAction(parent, delegate { Edit(parent, core); }); };
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add(save); fileMenu.DropDownItems.Add(edit);
            Application.ApplicationExit += delegate
            {
                try
                {
                    foreach (string file in new string[] { "program.nc", "working.png" })
                    { string path = Path.Combine(cache, file); if (File.Exists(path)) File.Delete(path); }
                    if (Directory.Exists(cache) && Directory.GetFileSystemEntries(cache).Length == 0) Directory.Delete(cache);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
        }
        static void TryAction(Form parent, Action action)
        {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(parent, ex.Message, "Prepared Job not saved/opened", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
