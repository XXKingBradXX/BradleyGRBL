// Align button: ask the measuring page (camera over the bed) where the net's logo is, then slide and turn the
// loaded job onto it. Only the job on screen changes: nothing is sent to the machine.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LaserGRBL
{
    public static class CameraAlign
    {
        [DataContract]
        public sealed class Answer
        {
            [DataMember] public double x, y, turn_deg, angle_deg, camera_moved_mm;
            [DataMember] public string photo, error;
        }

        static readonly Regex Word = new Regex(@"([A-Za-z])\s*([-+]?(?:\d+\.?\d*|\.\d+))");
        static readonly string aligned = Path.Combine(Path.GetTempPath(),
            "engraving-aligned-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".nc");
        // The job as it was before the first Align, so aligning again starts from it rather than adding turns up.
        static List<string> original;
        static double centreX, centreY;

        public static void Run(Form parent, GrblCore core)
        {
            try
            {
                if (!core.HasProgram || !core.CanLoadNewFile)
                    throw new InvalidDataException("Load the job first, and wait until nothing is running.");
                string page = Settings.GetObject<string>("Camera Page", null);
                if (String.IsNullOrEmpty(page) && (page = SetAddress(parent)) == null) return;
                if (original == null || !String.Equals(Settings.GetObject<string>("Core.LastOpenFile", null), aligned, StringComparison.OrdinalIgnoreCase))
                {
                    ProgramRange.XYRange burn = core.LoadedFile.Range.DrawingRange;
                    if (!burn.ValidRange) throw new InvalidDataException("This job never turns the laser on, so there is nothing to line up.");
                    original = core.LoadedFile.Commands.Select(c => c.Command).ToList();
                    centreX = (double)(burn.X.Min + burn.X.Max) / 2;
                    centreY = (double)(burn.Y.Min + burn.Y.Max) / 2;
                }
                Answer answer;
                Cursor.Current = Cursors.WaitCursor;
                try { answer = Ask(page); }
                finally { Cursor.Current = Cursors.Default; }
                File.WriteAllLines(aligned, Place(original, centreX, centreY, answer));
                core.OpenFile(aligned, false);
                MessageBox.Show(parent, String.Format(CultureInfo.InvariantCulture,
                    "Job centred on the logo spot X{0:0.0} Y{1:0.0} and turned {2:+0.0;-0.0;0.0}°.\nNothing moved on the machine: press Outline at 3% to check it on the net.\n\n(The camera had moved {3:0.0} mm since calibration; that is corrected.)",
                    answer.x, answer.y, answer.turn_deg, answer.camera_moved_mm), "Align", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (InvalidDataException ex)
            {
                MessageBox.Show(parent, ex.Message, "Align: job not moved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static string SetAddress(Form parent)
        {
            string page = PreparedJobs.Ask(parent, "Camera page", "Measuring page address (the Mac running dev/camera.sh), e.g. http://<Mac address>:8090",
                Settings.GetObject<string>("Camera Page", ""), 200);
            if (String.IsNullOrEmpty(page)) return null;
            Uri uri;
            if (!Uri.TryCreate(page, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                MessageBox.Show(parent, "That isn't a web address: " + page, "Camera page", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            Settings.SetObject("Camera Page", page);
            return page;
        }

        /// <summary>POST page/align: the page takes a photo and answers where to centre the job and how far to turn it.</summary>
        public static Answer Ask(string page)
        {
            HttpWebRequest post = (HttpWebRequest)WebRequest.Create(new Uri(new Uri(page), "/align"));
            post.Method = "POST"; post.ContentLength = 0; post.Timeout = 30000;
            post.Proxy = null; // the page is on the home network
            post.ServicePoint.Expect100Continue = false;
            try
            {
                using (WebResponse response = post.GetResponse()) return Read(response);
            }
            catch (WebException ex)
            {
                if (ex.Response == null)
                    throw new InvalidDataException("Can't reach the camera page at " + page + " (" + ex.Message + "). Is dev/camera.sh running on the Mac?");
                Answer refusal = Read(ex.Response);
                throw new InvalidDataException(refusal.error ?? "The camera page said no (" + (int)((HttpWebResponse)ex.Response).StatusCode + ").");
            }
        }

        static Answer Read(WebResponse response)
        {
            using (response)
            using (Stream body = response.GetResponseStream())
            {
                try { return (Answer)new DataContractJsonSerializer(typeof(Answer)).ReadObject(body); }
                catch (SerializationException)
                {
                    throw new InvalidDataException("The camera page answered something Align can't read. Is it the latest version (with /align)?");
                }
            }
        }

        /// <summary>The job's G-code moved so (centreX, centreY) lands on the answer's x, y and turned turn_deg
        /// anticlockwise about it. Absolute millimetre jobs only: anything that would shift the coordinates is refused.</summary>
        public static List<string> Place(IEnumerable<string> lines, double centreX, double centreY, Answer to)
        {
            double turn = to.turn_deg * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn);
            double x = 0, y = 0; // LaserGRBL starts its own preview at 0,0 too
            List<string> result = new List<string>();
            foreach (string line in lines)
            {
                string code = line;
                int comment = code.IndexOfAny(new[] { ';', '(' });
                if (comment >= 0) code = code.Substring(0, comment);
                code = code.Trim();
                if (code.Length == 0) continue;
                if (code.StartsWith("$") || Word.Replace(code, "").Trim().Length > 0)
                    throw new InvalidDataException("Align can't move this job line: " + line);
                List<KeyValuePair<char, string>> words = Word.Matches(code).Cast<Match>()
                    .Select(m => new KeyValuePair<char, string>(Char.ToUpperInvariant(m.Groups[1].Value[0]), m.Groups[2].Value)).ToList();
                double i = 0, j = 0;
                foreach (KeyValuePair<char, string> w in words)
                {
                    double v = Double.Parse(w.Value, CultureInfo.InvariantCulture);
                    if (w.Key == 'G' && ShiftsCoordinates(v))
                        throw new InvalidDataException("The job uses G" + w.Value + " (relative moves, inches, homing or offsets), so Align can't move it.");
                    if (w.Key == 'X') x = v; else if (w.Key == 'Y') y = v; else if (w.Key == 'I') i = v; else if (w.Key == 'J') j = v;
                }
                double dx = x - centreX, dy = y - centreY;
                List<string> output = new List<string>();
                bool point = false, arc = false;
                foreach (KeyValuePair<char, string> w in words)
                {
                    if (w.Key == 'X' || w.Key == 'Y')
                    {
                        if (!point) output.Add("X" + Mm(to.x + dx * cos - dy * sin) + " Y" + Mm(to.y + dx * sin + dy * cos));
                        point = true;
                    }
                    else if (w.Key == 'I' || w.Key == 'J')
                    {
                        if (!arc) output.Add("I" + Mm(i * cos - j * sin) + " J" + Mm(i * sin + j * cos));
                        arc = true;
                    }
                    else output.Add(w.Key + w.Value);
                }
                result.Add(String.Join(" ", output));
            }
            return result;
        }

        static bool ShiftsCoordinates(double g)
        {
            double code = Math.Floor(g);
            return (code == 91 && g != 91.1) || new double[] { 10, 18, 19, 20, 28, 30, 53, 92 }.Contains(code);
        }

        static string Mm(double v)
        {
            v = Math.Round(v, 3);
            if (v == 0) v = 0; // no "-0"
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
