using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace hkxPoser
{
    /// hkxPoser.exe --render <file.hkx> --out <sheet.png> [--frames 0,30 | A-B] [--step K]
    ///                [--yaws 0,90] [--cell PX] [--bones]
    /// Renders the body mesh off screen (the window is never shown) into a contact sheet:
    /// rows = frames, columns = camera yaw (0 = front, 90 = from the right, 180 = back).
    /// Prints one JSON line on success; errors go to stderr with exit code 1.
    static class RenderMode
    {
        public static int Run(string[] argv)
        {
            try
            {
                var opt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string file = null;
                for (int i = 1; i < argv.Length; i++)
                {
                    if (argv[i] == "--bones") { opt["bones"] = "1"; continue; }
                    if (argv[i].StartsWith("--") && i + 1 < argv.Length) { opt[argv[i].Substring(2)] = argv[++i]; continue; }
                    if (file == null) { file = argv[i]; continue; }
                    throw new ArgumentException("unexpected argument " + argv[i]);
                }
                Func<string, string, string> get = (k, d) => { string v; return opt.TryGetValue(k, out v) ? v : d; };
                if (file == null) throw new ArgumentException("missing animation file");
                string output = get("out", null);
                if (output == null) throw new ArgumentException("--out is required");
                int cell = Math.Max(160, Math.Min(2000, int.Parse(get("cell", "420"), CultureInfo.InvariantCulture)));
                int step = Math.Max(1, int.Parse(get("step", "1"), CultureInfo.InvariantCulture));
                float[] yaws = get("yaws", "0").Split(',').Select(s => float.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
                bool bones = opt.ContainsKey("bones");

                Settings settings = Settings.Load(Path.Combine(Application.StartupPath, @"config.xml"));
                settings.ClientSize = new Size(cell, cell);
                using (var form = new Form1(settings)) // creates the D3D device on the hidden window
                {
                    Viewer viewer = form.viewer;
                    viewer.SetFixedRenderSize(new Size(cell, cell)); // the window may have been clamped to the screen
                    if (!viewer.LoadAnimation(Path.GetFullPath(file)))
                        throw new ArgumentException("could not load " + file + " (Havok tools failed)");
                    List<int> frames = Frames(get("frames", "0"), step, viewer.GetNumFrames() - 1);
                    if (frames.Count * yaws.Length > 60) throw new ArgumentException("too many images; use --step");

                    // frame the camera once for all images so sizes compare: centre of the bone extent,
                    // distance so that the whole extent fits for any yaw (horizontal radius around the centre)
                    var min = new SharpDX.Vector3(float.MaxValue);
                    var max = new SharpDX.Vector3(float.MinValue);
                    foreach (int f in frames)
                    {
                        viewer.SetCurrentPose(f);
                        viewer.ExtendPoseBounds(ref min, ref max);
                    }
                    min.Z = Math.Min(min.Z - 4f, 0f);  // feet below the ankle joints; keep the floor (z = 0) in view
                    max.Z += 12f;                      // top of the head above the head joint
                    var target = (min + max) / 2f;
                    float radius = 0f;
                    foreach (int f in frames)
                    {
                        viewer.SetCurrentPose(f);
                        var lo = new SharpDX.Vector3(float.MaxValue);
                        var hi = new SharpDX.Vector3(float.MinValue);
                        viewer.ExtendPoseBounds(ref lo, ref hi);
                        foreach (var corner in new[] { lo, hi, new SharpDX.Vector3(lo.X, hi.Y, 0), new SharpDX.Vector3(hi.X, lo.Y, 0) })
                            radius = Math.Max(radius, new SharpDX.Vector2(corner.X - target.X, corner.Y - target.Y).Length());
                    }
                    float extent = Math.Max(max.Z - min.Z, 2f * radius + 10f) * 1.08f;
                    float distance = extent / 2f / (float)Math.Tan(Viewer.FieldOfView / 2f) + radius;

                    using (var sheet = new Bitmap(cell * yaws.Length, cell * frames.Count, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(sheet))
                    using (var font = new Font("Segoe UI", 9f, FontStyle.Bold))
                    {
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        for (int r = 0; r < frames.Count; r++)
                            for (int c = 0; c < yaws.Length; c++)
                            {
                                viewer.SetCurrentPose(frames[r]);
                                viewer.SetCamera(yaws[c], target, distance);
                                viewer.Update();
                                using (Bitmap img = viewer.CaptureImage(bones))
                                    g.DrawImage(img, c * cell, r * cell, cell, cell);
                                string label = string.Format(CultureInfo.InvariantCulture, "frame {0}  {1}", frames[r], YawName(yaws[c]));
                                g.DrawString(label, font, Brushes.Black, c * cell + 7, r * cell + 7);
                                g.DrawString(label, font, Brushes.White, c * cell + 6, r * cell + 6);
                            }
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                        sheet.Save(output, ImageFormat.Png);
                    }

                    Console.WriteLine("{{\"written\": \"{0}\", \"frames\": [{1}], \"yaws\": [{2}], \"size\": [{3}, {4}]}}",
                        Path.GetFullPath(output).Replace("\\", "\\\\"), string.Join(", ", frames),
                        string.Join(", ", yaws.Select(y => y.ToString(CultureInfo.InvariantCulture))), cell * yaws.Length, cell * frames.Count);
                }
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("error: " + (e is ArgumentException || e is FormatException ? e.Message : e.ToString()));
                return 1;
            }
        }

        /// Last resort for exceptions raised outside Run's try block (window messages, other threads):
        /// print and exit with code 1 so the caller never waits on a dialog.
        public static void Fail(Exception e)
        {
            try { Console.Error.WriteLine("error: " + (e != null ? e.ToString() : "unknown failure")); Console.Error.Flush(); }
            finally { Environment.Exit(1); }
        }

        static string YawName(float yaw)
        {
            float a = ((yaw % 360) + 360) % 360;
            if (a == 0) return "front";
            if (a == 90) return "right side";
            if (a == 180) return "back";
            if (a == 270) return "left side";
            return "yaw " + yaw.ToString(CultureInfo.InvariantCulture);
        }

        /// "0,30,60", "10-40", "10-end"; ranges use step and always include their end.
        static List<int> Frames(string spec, int step, int last)
        {
            var list = new List<int>();
            foreach (string part in spec.Split(',').Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0))
            {
                int from = 0, to = last;
                if (part != "all")
                {
                    int dash = part.IndexOf('-', 1);
                    Func<string, int> num = s => s == "end" || s == "last" ? last : int.Parse(s, CultureInfo.InvariantCulture);
                    from = dash < 0 ? num(part) : num(part.Substring(0, dash));
                    to = dash < 0 ? from : (part.Length == dash + 1 ? last : num(part.Substring(dash + 1)));
                }
                if (from < 0 || to > last || from > to) throw new ArgumentException("frames '" + part + "' must be within 0.." + last);
                for (int f = from; f <= to; f += step) list.Add(f);
                if (from != to && (to - from) % step != 0) list.Add(to);
            }
            return list.Distinct().ToList();
        }
    }
}
