// Align button: ask the measuring page (camera over the bed) where the net's logo is, then turn the job's image to
// match and reopen it in the image importer, placed on the logo spot. Nothing is sent to the machine.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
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

        static readonly string alignedImage = Path.Combine(Path.GetTempPath(),
            "engraving-aligned-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".png");
        // The image job as it was before the first Align, so aligning again starts from it rather than adding turns up.
        static byte[] baseImage;
        static Dictionary<string, object> baseSettings;

        public static void Run(Form parent, GrblCore core)
        {
            try
            {
                if (!core.HasProgram || !core.CanLoadNewFile)
                    throw new InvalidDataException("Load the job first, and wait until nothing is running.");
                string page = Settings.GetObject<string>("Camera Page", null);
                if (String.IsNullOrEmpty(page) && (page = SetAddress(parent)) == null) return;
                if (baseImage == null || !String.Equals(Settings.GetObject<string>("Core.LastOpenFile", null), alignedImage, StringComparison.OrdinalIgnoreCase))
                {
                    try { PreparedJobs.CurrentRaster(core, out baseImage, out baseSettings); }
                    catch (InvalidDataException ex)
                    {
                        baseImage = null;
                        throw new InvalidDataException("Align works on image jobs: open the logo image (or a saved job) and create it first.\n\n" + ex.Message);
                    }
                }
                Answer answer;
                Cursor.Current = Cursors.WaitCursor;
                try { answer = Ask(page); }
                finally { Cursor.Current = Cursors.Default; }
                SizeF size;
                using (Bitmap image = new Bitmap(new MemoryStream(baseImage)))
                {
                    float mmPerPx = Convert.ToSingle(baseSettings["GrayScaleConversion.Gcode.ImageSize.W"], CultureInfo.InvariantCulture) / image.Width;
                    using (Bitmap turned = Turn(image, answer.turn_deg))
                    {
                        turned.SetResolution(25.4f / mmPerPx, 25.4f / mmPerPx); // for importer tools that size by DPI
                        turned.Save(alignedImage, ImageFormat.Png);
                        size = new SizeF(turned.Width * mmPerPx, turned.Height * mmPerPx);
                    }
                }
                foreach (KeyValuePair<string, object> setting in baseSettings) Settings.SetObject(setting.Key, setting.Value);
                // shortcut: the logo is taken to be the image centre; crop the image tight if a margin is lopsided.
                Settings.SetObject("GrayScaleConversion.Gcode.ImageSize.W", size.Width);
                Settings.SetObject("GrayScaleConversion.Gcode.ImageSize.H", size.Height);
                Settings.SetObject("GrayScaleConversion.Gcode.Offset.X", (float)answer.x - size.Width / 2);
                Settings.SetObject("GrayScaleConversion.Gcode.Offset.Y", (float)answer.y - size.Height / 2);
                MessageBox.Show(parent, String.Format(CultureInfo.InvariantCulture,
                    "Logo spot X{0:0.0} Y{1:0.0}, handle turned {2:+0.0;-0.0;0.0}°.\n\nThe image opens next, turned to match. Press Create, then OK: size and offset are filled in. Then press 3% to check it on the net.\n\n(The camera had moved {3:0.0} mm since calibration; that is corrected.)",
                    answer.x, answer.y, answer.turn_deg, answer.camera_moved_mm), "Align", MessageBoxButtons.OK, MessageBoxIcon.Information);
                core.OpenFile(alignedImage, false);
            }
            catch (InvalidDataException ex)
            {
                MessageBox.Show(parent, ex.Message, "Align: job not moved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>The image turned turn_deg anticlockwise (as seen on the bed) on a canvas just big enough to hold it.</summary>
        public static Bitmap Turn(Bitmap image, double turnDeg)
        {
            double a = turnDeg * Math.PI / 180, cos = Math.Abs(Math.Cos(a)), sin = Math.Abs(Math.Sin(a));
            Bitmap turned = new Bitmap((int)Math.Round(image.Width * cos + image.Height * sin),
                                       (int)Math.Round(image.Width * sin + image.Height * cos), PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(turned))
            {
                g.Clear(Color.Transparent); // the importer flattens transparency to white, so the new corners don't burn
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TranslateTransform(turned.Width / 2f, turned.Height / 2f);
                g.RotateTransform((float)-turnDeg); // screen y points down, so anticlockwise on the bed is negative here
                g.DrawImage(image, -image.Width / 2f, -image.Height / 2f, image.Width, image.Height);
            }
            return turned;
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
    }
}
