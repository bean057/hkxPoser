using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using SharpDX;
using hkxPoser;
using Color = System.Drawing.Color;
using RectangleF = System.Drawing.RectangleF;

namespace hkxPoserCli
{
    /// "render": skeleton diagram (front / side / top, orthographic) as PNG, no GPU needed.
    /// "--mesh" hands the job to hkxPoser.exe, which renders the body with D3D off screen.
    public static class Render
    {
        enum View { Front, Side, Top, Back }

        static readonly Dictionary<string, View> ViewNames = new Dictionary<string, View>(StringComparer.OrdinalIgnoreCase)
        {
            { "front", View.Front }, { "side", View.Side }, { "top", View.Top }, { "back", View.Back },
        };

        static string Title(View v)
        {
            switch (v)
            {
                case View.Front: return "front (looking at the face, -Y)";
                case View.Back: return "back (from behind, +Y)";
                case View.Side: return "side (from the right, forward = right)";
                default: return "top (from above, forward = up)";
            }
        }

        /// Character space -> 2D (x right, y up) for a view.
        static PointF Project(View v, Vector3 p)
        {
            switch (v)
            {
                case View.Front: return new PointF(-p.X, p.Z);
                case View.Back: return new PointF(p.X, p.Z);
                case View.Side: return new PointF(p.Y, p.Z);
                default: return new PointF(p.X, p.Y);
            }
        }

        /// Depth toward the viewer (bigger = nearer), to draw far limbs first.
        static float Depth(View v, Vector3 p)
        {
            switch (v)
            {
                case View.Front: return p.Y;
                case View.Back: return -p.Y;
                case View.Side: return p.X;
                default: return p.Z;
            }
        }

        class Figure
        {
            public Vector3[] P;
            public string Label;
        }

        public static object Run(Context ctx, Args args)
        {
            string file = args.Pos(0, "animation file");
            string output = args.Required("out");
            string framesSpec = args.Get("frames") ?? args.Get("frame", "0");
            int step = Math.Max(1, args.GetInt("step", 1));
            string viewsSpec = args.Get("views");
            int cell = Math.Max(160, Math.Min(2000, args.GetInt("cell", 420)));
            string ghostFile = args.Get("ghost");
            int ghostFrameArg = args.GetInt("ghost-frame", -1);
            bool labels = args.Flag("labels");
            float yaw = args.GetInt("yaw", 0);
            bool mesh = args.Flag("mesh");
            bool force = args.Flag("force");
            string setSpec = args.Get("set");
            args.CheckUnused();

            if (File.Exists(output) && !force)
                throw new CliError(output + " exists (add --force to overwrite)");

            if (mesh)
                return MeshRender(ctx, file, output, framesSpec, step, viewsSpec, cell, yaw);

            List<View> views = (viewsSpec ?? "front,side,top").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).Select(s =>
            {
                View v;
                if (!ViewNames.TryGetValue(s, out v)) throw new CliError("unknown view '" + s + "' (front, side, top, back)");
                return v;
            }).ToList();

            hkaAnimation anim = ctx.Load(file);
            List<int> frames = FrameList(framesSpec, step, anim.pose.Length - 1);
            if (frames.Count > 40) throw new CliError("too many frames (" + frames.Count + "); use --step");
            hkaAnimation ghost = ghostFile == null ? null : ctx.Load(ghostFile);

            List<int> drawn = DrawSet(ctx, setSpec);
            Quaternion turn = Quaternion.RotationAxis(Vector3.UnitZ, MathUtil.DegreesToRadians(yaw));
            Func<hkaAnimation, int, Vector3[]> positions = (a, f) =>
            {
                Transform[] world = AnimOps.WorldPose(ctx.Skeleton, AnimOps.LocalPose(ctx.Skeleton, a.pose[f]));
                return world.Select(t => yaw == 0 ? t.translation : Vector3.Transform(t.translation, turn)).ToArray();
            };

            var rows = new List<Tuple<Figure, Figure>>();
            float ft = ctx.FrameTime(anim);
            foreach (int f in frames)
            {
                var fig = new Figure { P = positions(anim, f), Label = string.Format(CultureInfo.InvariantCulture, "frame {0}  ({1:0.00}s)", f, f * ft) };
                Figure g = null;
                if (ghost != null)
                {
                    int gf = ghostFrameArg >= 0 ? ghostFrameArg : Math.Min(f, ghost.pose.Length - 1);
                    AnimOps.CheckFrame(ghost, gf, "--ghost-frame");
                    g = new Figure { P = positions(ghost, gf), Label = "ghost: " + Path.GetFileName(ghostFile) + " #" + gf };
                }
                rows.Add(Tuple.Create(fig, g));
            }

            // one scale for the whole sheet so sizes compare; each view centred on its own content
            var bounds = new Dictionary<View, RectangleF>();
            foreach (View v in views)
            {
                var pts = new List<PointF>();
                foreach (var row in rows)
                    foreach (Figure fig in new[] { row.Item1, row.Item2 }.Where(x => x != null))
                        pts.AddRange(drawn.Select(i => Project(v, fig.P[i])));
                if (v != View.Top) pts.Add(new PointF(pts.Average(p => p.X), 0)); // keep the floor in view
                float minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
                bounds[v] = new RectangleF(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
            }
            const int margin = 34, header = 22;
            float scale = views.Min(v => Math.Min((cell - 2 * margin) / bounds[v].Width, (cell - 2 * margin - header) / bounds[v].Height));

            int width = cell * views.Count, height = cell * rows.Count;
            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.White);
                using (var font = new Font("Segoe UI", 9f))
                using (var bold = new Font("Segoe UI", 9f, FontStyle.Bold))
                {
                    for (int r = 0; r < rows.Count; r++)
                        for (int c = 0; c < views.Count; c++)
                        {
                            View v = views[c];
                            var area = new System.Drawing.Rectangle(c * cell, r * cell, cell, cell);
                            RectangleF b = bounds[v];
                            float ox = area.X + cell / 2f - (b.X + b.Width / 2) * scale;
                            float oy = area.Y + header + (cell - header) / 2f + (b.Y + b.Height / 2) * scale;
                            Func<Vector3, PointF> toScreen = p => { PointF q = Project(v, p); return new PointF(ox + q.X * scale, oy - q.Y * scale); };

                            DrawGrid(g, font, v, area, header, scale, ox, oy);
                            if (rows[r].Item2 != null)
                                DrawFigure(g, ctx, drawn, rows[r].Item2, v, toScreen, scale, true, false, font);
                            DrawFigure(g, ctx, drawn, rows[r].Item1, v, toScreen, scale, false, labels, font);

                            g.DrawString(Title(v), font, Brushes.DimGray, area.X + 6, area.Y + 4);
                            if (c == 0)
                            {
                                g.DrawString(rows[r].Item1.Label, bold, Brushes.Black, area.X + 6, area.Bottom - 20);
                                if (rows[r].Item2 != null)
                                    g.DrawString(rows[r].Item2.Label, font, Brushes.Gray, area.X + 6, area.Bottom - 36);
                            }
                            g.DrawRectangle(Pens.Gainsboro, area.X, area.Y, area.Width - 1, area.Height - 1);
                        }
                    string legend = "blue = left, red = right, grey = centre" + (ghost != null ? ", light = ghost" : "") +
                                    (yaw != 0 ? string.Format(CultureInfo.InvariantCulture, ", turned {0} deg", yaw) : "") + "; grid 10 units, 70 = 1 m";
                    SizeF ls = g.MeasureString(legend, font);
                    g.DrawString(legend, font, Brushes.Gray, width - ls.Width - 6, height - 20);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                bmp.Save(output, ImageFormat.Png);
            }

            var o = new JObj();
            o["written"] = Path.GetFullPath(output);
            o["frames"] = frames;
            o["views"] = views.Select(v => (object)v.ToString().ToLowerInvariant()).ToList();
            o["size"] = new[] { width, height };
            o["scale_px_per_unit"] = Json.N(scale, 3);
            string note = Commands.TrackNote(ctx, anim);
            if (note != null) o["note"] = note;
            return o;
        }

        static List<int> FrameList(string spec, int step, int last)
        {
            var list = new List<int>();
            foreach (string part in spec.Split(','))
            {
                int from, to;
                Args.ParseFrames(part, last, out from, out to);
                for (int f = from; f <= to; f += step) list.Add(f);
                if (from != to && (to - from) % step != 0) list.Add(to); // always show the end of a range
            }
            return list.Distinct().ToList();
        }

        /// body bones + fingers (default), "all" without helper nodes, or a list.
        static List<int> DrawSet(Context ctx, string spec)
        {
            if (!string.IsNullOrWhiteSpace(spec) && !spec.Equals("body", StringComparison.OrdinalIgnoreCase))
                return ctx.Bones.Set(spec);
            var set = ctx.Bones.Set("body");
            for (int i = 0; i < ctx.Bones.Count; i++)
            {
                string s = Bones.Short(ctx.Bones.Name(i));
                if (s.StartsWith("L Finger") || s.StartsWith("R Finger")) set.Add(i);
            }
            return set.Where(i => Bones.Short(ctx.Bones.Name(i)) != "Root").ToList();
        }

        static int Side(string name)
        {
            string s = Bones.Short(name);
            return s.StartsWith("L ") ? -1 : s.StartsWith("R ") ? 1 : 0;
        }

        static void DrawGrid(Graphics g, Font font, View v, System.Drawing.Rectangle area, int header, float scale, float ox, float oy)
        {
            g.SetClip(new System.Drawing.Rectangle(area.X, area.Y + header, area.Width, area.Height - header));
            using (var minor = new Pen(Color.FromArgb(240, 240, 240)))
            using (var major = new Pen(Color.FromArgb(215, 215, 215)))
            using (var floor = new Pen(Color.FromArgb(120, 100, 70), 2f))
            {
                float step = 10 * scale;
                if (step >= 4)
                {
                    for (float x = ox % step; x < area.Right; x += step) if (x >= area.X) g.DrawLine(minor, x, area.Y, x, area.Bottom);
                    for (float y = oy % step; y < area.Bottom; y += step) if (y >= area.Y) g.DrawLine(minor, area.X, y, area.Right, y);
                }
                float big = 70 * scale;
                for (float x = ox % big; x < area.Right; x += big) if (x >= area.X) g.DrawLine(major, x, area.Y, x, area.Bottom);
                for (float y = oy % big; y < area.Bottom; y += big) if (y >= area.Y) g.DrawLine(major, area.X, y, area.Right, y);

                if (v != View.Top)
                {
                    g.DrawLine(floor, area.X, oy, area.Right, oy); // z = 0
                    for (int h = 0; h <= 210; h += 35)
                    {
                        float y = oy - h * scale;
                        if (y < area.Y + header + 10 || y > area.Bottom) continue;
                        g.DrawString(h.ToString(), font, Brushes.Silver, area.X + 2, y - 8);
                    }
                }
                else
                {
                    // character-space origin
                    g.DrawLine(major, ox - 6, oy, ox + 6, oy);
                    g.DrawLine(major, ox, oy - 6, ox, oy + 6);
                }
            }
            g.ResetClip();
        }

        static void DrawFigure(Graphics g, Context ctx, List<int> drawn, Figure fig, View v, Func<Vector3, PointF> toScreen,
            float scale, bool ghost, bool labels, Font font)
        {
            var inSet = new HashSet<int>(drawn);
            // segments: bone -> nearest drawn ancestor
            var segs = new List<Tuple<int, int>>();
            foreach (int i in drawn)
            {
                int p = ctx.Bones.Parent(i);
                while (p >= 0 && !inSet.Contains(p)) p = ctx.Bones.Parent(p);
                if (p >= 0) segs.Add(Tuple.Create(p, i));
            }
            float w = Math.Max(1.5f, scale * 1.6f);
            foreach (var s in segs.OrderBy(s => Depth(v, (fig.P[s.Item1] + fig.P[s.Item2]) / 2)))
            {
                int side = Side(ctx.Bones.Name(s.Item2));
                bool finger = Bones.Short(ctx.Bones.Name(s.Item2)).Contains("Finger");
                Color c = ghost ? Color.FromArgb(205, 205, 205)
                    : side < 0 ? Color.FromArgb(40, 90, 210) : side > 0 ? Color.FromArgb(210, 50, 50) : Color.FromArgb(70, 70, 70);
                using (var pen = new Pen(c, finger ? Math.Max(1f, w * 0.45f) : w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, toScreen(fig.P[s.Item1]), toScreen(fig.P[s.Item2]));
            }

            // head: circle around head joint .. eye bone, and a nose line toward the eyes
            int head = FindShort(ctx, "Head"), eye = FindShort(ctx, "NPCEyeBone");
            if (head >= 0 && inSet.Contains(head))
            {
                Vector3 h = fig.P[head];
                Vector3 e = eye >= 0 ? fig.P[eye] : h + new Vector3(0, 0, 6);
                Vector3 center = h + (e - h) * 0.55f;
                float r = 8f * scale;
                PointF pc = toScreen(center);
                using (var pen = new Pen(ghost ? Color.FromArgb(205, 205, 205) : Color.FromArgb(70, 70, 70), Math.Max(1.5f, scale)))
                {
                    g.DrawEllipse(pen, pc.X - r, pc.Y - r, 2 * r, 2 * r);
                    if (eye >= 0) g.DrawLine(pen, pc, toScreen(center + (e - h) * 1.1f));
                }
            }

            if (ghost) return;
            float dot = Math.Max(2f, scale * 1.4f);
            foreach (int i in drawn)
            {
                if (Bones.Short(ctx.Bones.Name(i)).Contains("Finger")) continue;
                PointF q = toScreen(fig.P[i]);
                g.FillEllipse(Brushes.Black, q.X - dot, q.Y - dot, 2 * dot, 2 * dot);
            }
            if (labels)
                foreach (string n in new[] { "Head", "L Hand", "R Hand", "L Foot", "R Foot", "Pelvis", "L Forearm", "R Forearm", "L Calf", "R Calf" })
                {
                    int i = FindShort(ctx, n);
                    if (i < 0 || !inSet.Contains(i)) continue;
                    PointF q = toScreen(fig.P[i]);
                    g.DrawString(n, font, Brushes.DimGray, q.X + 4, q.Y - 6);
                }
        }

        static int FindShort(Context ctx, string shortName)
        {
            for (int i = 0; i < ctx.Bones.Count; i++)
                if (string.Equals(Bones.Short(ctx.Bones.Name(i)), shortName, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        // ---------------- mesh (through the editor) ----------------

        static object MeshRender(Context ctx, string file, string output, string framesSpec, int step, string viewsSpec, int cell, float yaw)
        {
            string editor = Path.Combine(ctx.ToolRoot, "hkxPoser.exe");
            if (!File.Exists(editor)) throw new CliError("hkxPoser.exe not found next to the CLI (" + editor + ")");
            // views for the mesh are camera yaw angles: front = 0, side = 90 (from the right), back = 180
            var yaws = new List<string>();
            foreach (string s in (viewsSpec ?? "front,side").Split(',').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0))
            {
                float a;
                if (s == "front") a = 0; else if (s == "side") a = 90; else if (s == "back") a = 180;
                else if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out a))
                    throw new CliError("mesh views: front, side, back or an angle in degrees");
                yaws.Add((a + yaw).ToString(CultureInfo.InvariantCulture));
            }

            string args = string.Format(CultureInfo.InvariantCulture, "--render \"{0}\" --out \"{1}\" --frames \"{2}\" --step {3} --yaws \"{4}\" --cell {5}",
                Path.GetFullPath(file), Path.GetFullPath(output), framesSpec, step, string.Join(",", yaws), cell);
            var info = new System.Diagnostics.ProcessStartInfo(editor, args)
            {
                UseShellExecute = false,
                WorkingDirectory = ctx.ToolRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = System.Diagnostics.Process.Start(info))
            {
                var err = p.StandardError.ReadToEndAsync();
                string stdout = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0 || !File.Exists(output))
                    throw new CliError("mesh render failed (exit " + p.ExitCode + "): " + err.Result.Trim());
                string last = stdout.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("{"));
                return last != null ? Json.Parse(last) : new JObj { { "written", Path.GetFullPath(output) } };
            }
        }
    }
}
