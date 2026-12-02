// Data-only saved-job codec. Never deserialize native .lps or caller-supplied CLR types.
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using LaserGRBL.RasterConverter;
using Base.Drawing;

namespace LaserGRBL
{
    [DataContract] public sealed class JobSetting
    {
        [DataMember] public string key { get; set; }
        [DataMember] public string kind { get; set; }
        [DataMember] public string value { get; set; }
    }
    [DataContract] public sealed class JobArtifact
    {
        [DataMember] public string role { get; set; }
        [DataMember] public string media_type { get; set; }
        [DataMember] public string data_base64 { get; set; }
        [DataMember] public int size_bytes { get; set; }
        [DataMember] public string sha256 { get; set; }
    }
    [DataContract] public sealed class JobPackage
    {
        [DataMember] public string schema { get; set; }
        [DataMember] public int schema_version { get; set; }
        [DataMember] public string job_id { get; set; }
        [DataMember] public int revision { get; set; }
        [DataMember] public string name { get; set; }
        [DataMember] public string created_at { get; set; }
        [DataMember] public string application { get; set; }
        [DataMember] public string source_name { get; set; }
        [DataMember] public JobArtifact[] artifacts { get; set; }
    }

    public static partial class PreparedJobs
    {
        const int MiB = 1024 * 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Dictionary<string, Type> EnumKinds = new Dictionary<string, Type> {
            { "enum:tool", typeof(ImageProcessor.Tool) },
            { "enum:direction", typeof(ImageProcessor.Direction) },
            { "enum:interpolation", typeof(System.Drawing.Drawing2D.InterpolationMode) },
            { "enum:formula", typeof(LaserGRBL.RasterConverter.ImageTransform.Formula) },
            { "enum:dithering", typeof(LaserGRBL.RasterConverter.ImageTransform.DitheringMode) }
        };

        public static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
        static byte[] Serialize<T>(T value)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                return stream.ToArray();
            }
        }
        static T Deserialize<T>(byte[] bytes)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(bytes)) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
            }
            catch (Exception ex)
            {
                if (!(ex is SerializationException || ex is System.Xml.XmlException || ex is FormatException)) throw;
                throw new InvalidDataException("Invalid saved-job JSON", ex);
            }
        }
        static void Text(string value, int maximum, string label)
        {
            if (String.IsNullOrWhiteSpace(value) || value.Length > maximum || value.Any(Char.IsControl))
                throw new InvalidDataException("Invalid " + label);
        }
        static JobArtifact Artifact(string role, string mime, byte[] bytes)
        {
            return new JobArtifact { role = role, media_type = mime, data_base64 = Convert.ToBase64String(bytes), size_bytes = bytes.Length, sha256 = Hash(bytes) };
        }
        static string ImageMime(byte[] bytes)
        {
            if (bytes.Length == 0 || bytes.Length > 8 * MiB) throw new InvalidDataException("Image exceeds saved-job limits");
            try
            {
                using (MemoryStream stream = new MemoryStream(bytes))
                using (Image image = Image.FromStream(stream, false, true))
                {
                    if ((long)image.Width * image.Height > 4000000) throw new InvalidDataException("Image exceeds four million pixels");
                    string mime = image.RawFormat.Guid == ImageFormat.Png.Guid ? "image/png" : image.RawFormat.Guid == ImageFormat.Jpeg.Guid ? "image/jpeg" : null;
                    if (mime == null) throw new InvalidDataException("Only PNG/JPEG artwork is supported");
                    using (Bitmap decoded = new Bitmap(image)) { }
                    return mime;
                }
            }
            catch (ArgumentException ex) { throw new InvalidDataException("Invalid saved-job image", ex); }
        }
        public static List<JobSetting> EncodeSettings(Dictionary<string, object> values)
        {
            List<JobSetting> records = new List<JobSetting>();
            foreach (var pair in values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                object v = pair.Value;
                string kind = v is bool ? "bool" : v is int ? "int" : v is decimal ? "decimal" : v is float ? "float" : v is string ? "string" : null;
                if (kind == null && v != null)
                    foreach (var enumKind in EnumKinds) if (enumKind.Value == v.GetType()) { kind = enumKind.Key; break; }
                if (kind == null) throw new InvalidDataException("Unsupported native setting type");
                string value = v is bool ? ((bool)v ? "true" : "false") : v.GetType().IsEnum ? Convert.ToInt32(v).ToString(CultureInfo.InvariantCulture) : v is float ? ((float)v).ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture);
                records.Add(new JobSetting { key = pair.Key, kind = kind, value = value });
            }
            DecodeSettings(Serialize(records));
            return records;
        }
        public static Dictionary<string, object> DecodeSettings(byte[] bytes)
        {
            if (bytes.Length > 128 * 1024) throw new InvalidDataException("Settings exceed saved-job limit");
            List<JobSetting> records = Deserialize<List<JobSetting>>(bytes);
            if (records == null || records.Count == 0 || records.Count > 128) throw new InvalidDataException("Invalid settings count");
            Dictionary<string, object> result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (JobSetting record in records)
                {
                    if (record == null || record.key == null || !record.key.StartsWith("GrayScaleConversion.", StringComparison.Ordinal) || record.key.Length > 160 || record.value == null || record.value.Length > 256 || result.ContainsKey(record.key))
                        throw new InvalidDataException("Invalid setting record");
                    object value;
                    Type enumType;
                    if (record.kind != null && EnumKinds.TryGetValue(record.kind, out enumType))
                    {
                        int number = Int32.Parse(record.value, CultureInfo.InvariantCulture);
                        if (!Enum.IsDefined(enumType, number)) throw new InvalidDataException("Unknown enum setting value");
                        value = Enum.ToObject(enumType, number);
                    }
                    else if (record.kind == "bool" && (record.value == "true" || record.value == "false")) value = record.value == "true";
                    else if (record.kind == "int") value = Int32.Parse(record.value, CultureInfo.InvariantCulture);
                    else if (record.kind == "decimal") value = Decimal.Parse(record.value, NumberStyles.Float, CultureInfo.InvariantCulture);
                    else if (record.kind == "float")
                    {
                        float number = Single.Parse(record.value, CultureInfo.InvariantCulture);
                        if (Single.IsNaN(number) || Single.IsInfinity(number)) throw new InvalidDataException("Nonfinite setting");
                        value = number;
                    }
                    else if (record.kind == "string" && ((record.key == "GrayScaleConversion.Gcode.LaserOptions.LaserOn" && (record.value == "M3" || record.value == "M4")) || (record.key == "GrayScaleConversion.Gcode.LaserOptions.LaserOff" && (record.value == "M5" || record.value == "S0")))) value = record.value;
                    else throw new InvalidDataException("Unsupported setting kind/value");
                    result.Add(record.key, value);
                }
            }
            catch (FormatException ex) { throw new InvalidDataException("Invalid numeric setting", ex); }
            catch (OverflowException ex) { throw new InvalidDataException("Setting outside native numeric range", ex); }
            return result;
        }
        public static byte[] Decode(JobPackage package, string role)
        {
            JobArtifact a = package.artifacts.SingleOrDefault(x => x != null && x.role == role);
            if (a == null || a.data_base64 == null || a.data_base64.Length > 24 * MiB) throw new InvalidDataException("Invalid artifact");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(a.data_base64); }
            catch (FormatException ex) { throw new InvalidDataException("Invalid artifact encoding", ex); }
            if (Convert.ToBase64String(bytes) != a.data_base64 || bytes.Length != a.size_bytes || Hash(bytes) != a.sha256)
                throw new InvalidDataException("Artifact encoding, size or hash mismatch");
            return bytes;
        }
        public static void Validate(JobPackage package)
        {
            Guid id;
            DateTime created;
            if (package == null || package.schema != "engraving-station.saved-job" || package.schema_version != 1 || package.revision != 1 || !Guid.TryParse(package.job_id, out id) || id.ToString("D") != package.job_id || !DateTime.TryParse(package.created_at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out created) || created.Kind != DateTimeKind.Utc)
                throw new InvalidDataException("Unsupported saved-job envelope");
            Text(package.name, 120, "job name"); Text(package.source_name, 255, "source name"); Text(package.application, 120, "application identity");
            string[] roles = new string[] { "source", "working", "settings", "gcode" };
            if (package.artifacts == null || package.artifacts.Length != 4 || package.artifacts.Any(x => x == null) || !package.artifacts.Select(x => x.role).OrderBy(x => x).SequenceEqual(roles.OrderBy(x => x))) throw new InvalidDataException("Invalid artifact roles");
            foreach (JobArtifact artifact in package.artifacts)
            {
                byte[] bytes = Decode(package, artifact.role);
                if (artifact.role == "source" || artifact.role == "working")
                {
                    if (ImageMime(bytes) != artifact.media_type || (artifact.role == "working" && artifact.media_type != "image/png")) throw new InvalidDataException("Image media type mismatch");
                }
                else if (artifact.role == "settings")
                {
                    if (artifact.media_type != "application/json") throw new InvalidDataException("Settings media type mismatch");
                    DecodeSettings(bytes);
                }
                else
                {
                    if (artifact.media_type != "text/x-gcode" || bytes.Length == 0 || bytes.Length > 16 * MiB) throw new InvalidDataException("Invalid G-code artifact");
                    string text = Utf8.GetString(bytes);
                    if (String.IsNullOrWhiteSpace(text) || text.IndexOf('\0') >= 0) throw new InvalidDataException("Invalid G-code text");
                }
            }
        }
        public static JobPackage BuildPackage(string name, string sourceName, byte[] source, byte[] working, List<JobSetting> settings, byte[] gcode)
        {
            JobPackage p = new JobPackage {
                schema = "engraving-station.saved-job", schema_version = 1, job_id = Guid.NewGuid().ToString("D"), revision = 1,
                name = name, source_name = sourceName, created_at = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                application = "BradleyGRBL " + typeof(GrblCore).Assembly.GetName().Version,
                artifacts = new JobArtifact[] { Artifact("source", ImageMime(source), source), Artifact("working", "image/png", working), Artifact("settings", "application/json", Serialize(settings)), Artifact("gcode", "text/x-gcode", gcode) }
            };
            Validate(p);
            return p;
        }
        public static JobPackage ReadPackage(string path)
        {
            if (new FileInfo(path).Length > 32 * MiB) throw new InvalidDataException("Saved job exceeds 32MiB");
            JobPackage package = Deserialize<JobPackage>(File.ReadAllBytes(path));
            Validate(package);
            return package;
        }
        public static string WritePackage(JobPackage package, string root)
        {
            Validate(package);
            byte[] bytes = Serialize(package);
            if (bytes.Length > 32 * MiB) throw new InvalidDataException("Saved job exceeds 32MiB");
            Directory.CreateDirectory(root);
            if (!ArtworkLibraryDialog.IsAllowedPath(root, root)) throw new InvalidDataException("Unsafe saved-job root");
            string destination = Path.Combine(root, package.job_id + ".esjob");
            string temporary = Path.Combine(root, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try { File.WriteAllBytes(temporary, bytes); File.Move(temporary, destination); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return destination;
        }
    }
}
