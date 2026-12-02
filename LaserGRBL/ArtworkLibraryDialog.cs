// Native, library-only picker for the isolated dashboard desktop.
// No editable paths, drives or shell shortcuts; the regular import code is unchanged.
using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LaserGRBL
{
    public sealed class ArtworkLibraryDialog : Form
    {
        string root;
        readonly string artworkRoot, jobsRoot;
        Dictionary<string, string> displayNames;
        readonly Button librarySwitch = new Button();
        string current;
        readonly Label location = new Label();
        readonly ListView entries = new ListView();
        readonly Button up = new Button();
        readonly Button open = new Button();
        public string FileName { get; private set; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);

        static string ResolvePath(string path)
        {
            // Attribute flags alone miss Linux-host symlinks under Wine.
            // Metadata-only access, all sharing modes, and directory handles allowed.
            using (SafeFileHandle handle = CreateFileW(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (handle.IsInvalid) return null;
                StringBuilder buffer = new StringBuilder(1024);
                uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
                if (length == 0 || length >= buffer.Capacity) return null;
                string result = buffer.ToString();
                return result.StartsWith(@"\\?\", StringComparison.Ordinal) ? result.Substring(4) : result;
            }
        }

        public static bool IsAllowedPath(string root, string path)
        {
            try
            {
                string basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string candidate = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!candidate.Equals(basePath, StringComparison.OrdinalIgnoreCase) &&
                    !candidate.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
                if (!Directory.Exists(candidate) && !File.Exists(candidate)) return false;
                return String.Equals(ResolvePath(basePath), basePath, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(ResolvePath(candidate), candidate, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)) throw;
            }
            return false;
        }

        public static bool IsSupportedFile(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(new string[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".svg", ".nc", ".cnc", ".tap", ".gcode", ".ngc", ".lps", ".esjob" }, extension) >= 0;
        }

        public ArtworkLibraryDialog(string libraryRoot)
        {
            root = Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            artworkRoot = root;
            jobsRoot = Path.Combine(Path.GetDirectoryName(root), "jobs");
            displayNames = LoadDisplayNames(Path.Combine(Path.GetDirectoryName(root), "index.json"));
            Text = "Open Artwork — Library";
            ClientSize = new Size(680, 430);
            MinimumSize = new Size(460, 300);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            up.Text = "Up";
            up.SetBounds(12, 12, 64, 28);
            up.Click += delegate { Navigate(Path.GetDirectoryName(current)); };
            location.SetBounds(88, 16, 455, 24);
            librarySwitch.SetBounds(556, 12, 112, 28);
            librarySwitch.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            librarySwitch.Text = "Saved jobs";
            librarySwitch.Click += delegate { SwitchLibrary(); };
            location.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            location.AutoEllipsis = true;
            entries.SetBounds(12, 50, 656, 326);
            entries.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            entries.View = View.Details;
            entries.FullRowSelect = true;
            entries.MultiSelect = false;
            entries.HideSelection = false;
            entries.Columns.Add("Name", 320);
            entries.Columns.Add("Type", 65);
            entries.Columns.Add("Stored file", 250);
            entries.ItemActivate += delegate { OpenSelection(); };
            entries.SelectedIndexChanged += delegate { open.Enabled = entries.SelectedItems.Count == 1; };
            open.Text = "Open";
            open.SetBounds(496, 390, 80, 28);
            open.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            open.Click += delegate { OpenSelection(); };
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.SetBounds(588, 390, 80, 28);
            cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = open;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { up, location, librarySwitch, entries, open, cancel });
            Navigate(root);
        }

        void Navigate(string path)
        {
            if (path == null || !IsAllowedPath(root, path) || !Directory.Exists(path)) return;
            try
            {
                string[] directories = Directory.GetDirectories(path);
                string[] files = Directory.GetFiles(path);
                Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                entries.Items.Clear();
                foreach (string directory in directories)
                    if (IsAllowedPath(root, directory)) AddEntry(directory, "Folder");
                foreach (string file in files)
                    if (IsSupportedFile(file) && IsAllowedPath(root, file)) AddEntry(file, Path.GetExtension(file).TrimStart('.').ToUpperInvariant());
                current = Path.GetFullPath(path);
                location.Text = (root == artworkRoot ? "Artwork /" : "Saved jobs /") + current.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                up.Enabled = !current.Equals(root, StringComparison.OrdinalIgnoreCase);
                open.Enabled = false;
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                MessageBox.Show(this, "Cannot read this artwork folder. " + ex.Message, "Artwork Library", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void SwitchLibrary()
        {
            try
            {
                string target = root == artworkRoot ? jobsRoot : artworkRoot;
                Directory.CreateDirectory(target);
                if (!IsAllowedPath(target, target)) throw new IOException("Unsafe library root");
                root = target;
                displayNames = root == artworkRoot ? LoadDisplayNames(Path.Combine(Path.GetDirectoryName(root), "index.json")) : LoadJobDisplayNames(root);
                librarySwitch.Text = root == artworkRoot ? "Saved jobs" : "Artwork";
                Navigate(root);
            }
            catch (IOException ex) { MessageBox.Show(this, ex.Message, "Library unavailable"); }
            catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, "Library unavailable"); }
        }

        [DataContract] sealed class JobLabel
        {
            [DataMember] public string name { get; set; }
        }
        public static Dictionary<string, string> LoadJobDisplayNames(string directory)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(directory, "*.esjob"))
            {
                if (!IsAllowedPath(directory, file) || new FileInfo(file).Length > 32 * 1024 * 1024) continue;
                try
                {
                    using (FileStream input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        JobLabel label = (JobLabel)new DataContractJsonSerializer(typeof(JobLabel)).ReadObject(input);
                        if (label != null && !String.IsNullOrWhiteSpace(label.name) && label.name.Length <= 120)
                            result[Path.GetFileNameWithoutExtension(file)] = label.name;
                    }
                }
                catch (SerializationException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return result;
        }

        [DataContract]
        sealed class LibraryRecord
        {
            [DataMember(Name = "id")] public string Id { get; set; }
            [DataMember(Name = "name")] public string Name { get; set; }
        }

        public static Dictionary<string, string> LoadDisplayNames(string indexPath)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (FileStream input = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    LibraryRecord[] records = (LibraryRecord[])new DataContractJsonSerializer(typeof(LibraryRecord[])).ReadObject(input);
                    if (records != null)
                        foreach (LibraryRecord record in records)
                            if (record != null && !String.IsNullOrWhiteSpace(record.Id) && !String.IsNullOrWhiteSpace(record.Name))
                                result[record.Id] = record.Name;
                }
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException)) throw;
                // Metadata is display-only; ordinary stored files remain selectable.
                result.Clear();
            }
            return result;
        }

        public static ListViewItem CreateLibraryEntry(string path, string type, IDictionary<string, string> names)
        {
            string storedName = Path.GetFileName(path);
            string displayName;
            if (type == "Folder" || !names.TryGetValue(Path.GetFileNameWithoutExtension(path), out displayName)) displayName = storedName;
            ListViewItem item = new ListViewItem(displayName);
            item.SubItems.Add(type);
            item.SubItems.Add(type == "Folder" ? "" : storedName);
            item.Tag = path; // Never use the display-only metadata as an import path.
            return item;
        }

        void AddEntry(string path, string type)
        {
            entries.Items.Add(CreateLibraryEntry(path, type, displayNames));
        }

        void OpenSelection()
        {
            if (entries.SelectedItems.Count != 1) return;
            string path = (string)entries.SelectedItems[0].Tag;
            if (!IsAllowedPath(root, path)) return;
            if (Directory.Exists(path)) { Navigate(path); return; }
            if (!File.Exists(path) || !IsSupportedFile(path)) return;
            FileName = path;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
