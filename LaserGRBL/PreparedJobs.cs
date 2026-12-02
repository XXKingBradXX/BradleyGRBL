// Opt-in native saved-job bridge; data-only codec lives in SavedJobPackage.cs.
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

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
            if (JobsRoot == null) return;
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
        static string AskName(Form parent, string initial)
        {
            using (Form dialog = new Form())
            {
                dialog.Text = "Save Prepared Job"; dialog.ClientSize = new Size(440, 112);
                dialog.StartPosition = FormStartPosition.CenterParent; dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = false; dialog.MaximizeBox = false; dialog.ShowInTaskbar = false;
                Label label = new Label { Text = "Job name (a new immutable snapshot is saved)", Left = 12, Top = 12, Width = 410 };
                TextBox name = new TextBox { Text = initial, Left = 12, Top = 36, Width = 410, MaxLength = 120 };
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
            WritePackage(next, JobsRoot);
            current = next;
            MessageBox.Show(parent, "Saved prepared job: " + name + "\nThe dashboard Saved Jobs library will show it shortly.\nNo machine was started.", "Prepared Job", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            if (JobsRoot == null) return;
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
