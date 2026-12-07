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
            string sceneFile = args.Get("scene");
            bool floor = args.Flag("floor");
            string setSpec = args.Get("set");
            args.CheckUnused();

            if (File.Exists(output) && !force)
                throw new CliError(output + " exists (add --force to overwrite)");

            if (sceneFile != null && !File.Exists(sceneFile))
                throw new CliError("scene file not found: " + sceneFile);
            if (mesh)
                return MeshRender(ctx, file, output, framesSpec, step, viewsSpec, cell, yaw, sceneFile, floor);
            List<PropShape> props = sceneFile == null ? new List<PropShape>() : LoadProps(ctx, sceneFile, yaw);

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

            // props near the figure join the framing: up to 35 units sideways past it, not higher than it
            var propCorners = new List<Vector3>();
            if (props.Count > 0)
            {
                var all = rows.SelectMany(r => new[] { r.Item1, r.Item2 }).Where(x => x != null).SelectMany(fg => drawn.Select(i => fg.P[i])).ToList();
                Vector3 lo = all.Aggregate(new Vector3(float.MaxValue), Vector3.Min) - new Vector3(35, 35, 0);
                Vector3 hi = all.Aggregate(new Vector3(float.MinValue), Vector3.Max) + new Vector3(35, 35, 0);
                lo.Z = Math.Min(lo.Z, 0);
                var ps = props.SelectMany(p => p.Triangles).ToList();
                Vector3 pmin = Vector3.Max(ps.Aggregate(new Vector3(float.MaxValue), Vector3.Min), lo);
                Vector3 pmax = Vector3.Min(ps.Aggregate(new Vector3(float.MinValue), Vector3.Max), hi);
                if (pmin.X <= pmax.X && pmin.Y <= pmax.Y && pmin.Z <= pmax.Z)
                    for (int k = 0; k < 8; k++)
                        propCorners.Add(new Vector3((k & 1) != 0 ? pmax.X : pmin.X, (k & 2) != 0 ? pmax.Y : pmin.Y, (k & 4) != 0 ? pmax.Z : pmin.Z));
            }

            // one scale for the whole sheet so sizes compare; each view centred on its own content
            var bounds = new Dictionary<View, RectangleF>();
            foreach (View v in views)
            {
                var pts = new List<PointF>(propCorners.Select(p => Project(v, p)));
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
                            DrawProps(g, props, v, area, header, toScreen);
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
                                    (props.Count > 0 ? ", shaded = scene props" : "") +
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

        class PropShape
        {
            public List<Vector3> Triangles;
            public Color Fill;
        }

        /// Scene props as character-space triangles (turned by --yaw like the figure).
        static List<PropShape> LoadProps(Context ctx, string sceneFile, float yaw)
        {
            Scene.PropsDir = Path.Combine(ctx.ToolRoot, "data", "props");
            Scene scene = Scene.Load(sceneFile);
            Quaternion turn = Quaternion.RotationAxis(Vector3.UnitZ, MathUtil.DegreesToRadians(yaw));
            var list = new List<PropShape>();
            foreach (Prop p in scene.Props.Where(x => x.Visible))
            {
                string err;
                if (p.IsNif && scene.GetNif(p, out err) == null)
                    throw new CliError("scene prop '" + p.Name + "': " + err);
                var tris = scene.WorldTriangles(p);
                if (yaw != 0) tris = tris.Select(t => Vector3.Transform(t, turn)).ToList();
                int a = (int)Math.Round(40 + 50 * Math.Min(1f, p.Opacity));
                list.Add(new PropShape
                {
                    Triangles = tris,
                    Fill = Color.FromArgb(Math.Min(255, a), (int)(p.Color.Red * 255), (int)(p.Color.Green * 255), (int)(p.Color.Blue * 255)),
                });
            }
            return list;
        }

        /// Props seen from the view: projected triangles, far first, translucent so the figure stays visible.
        static void DrawProps(Graphics g, List<PropShape> props, View v, System.Drawing.Rectangle area, int header, Func<Vector3, PointF> toScreen)
        {
            if (props.Count == 0) return;
            g.SetClip(new System.Drawing.Rectangle(area.X, area.Y + header, area.Width, area.Height - header));
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None; // no seams between neighbouring triangles
            foreach (PropShape p in props)
            {
                // all triangles in one path with the winding rule: the silhouette is filled once (no darker overlaps)
                var edgeOn = new List<PointF[]>();
                using (var path = new GraphicsPath(FillMode.Winding))
                {
                    for (int i = 0; i + 2 < p.Triangles.Count; i += 3)
                    {
                        PointF a = toScreen(p.Triangles[i]), b = toScreen(p.Triangles[i + 1]), c = toScreen(p.Triangles[i + 2]);
                        float area2 = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                        if (Math.Abs(area2) < 1f)
                        {
                            // a face seen edge-on (a board from the side): keep it as a line
                            edgeOn.Add(new[] { a, b, c });
                            continue;
                        }
                        // same orientation for every triangle, or front and back faces would cancel out
                        path.AddPolygon(area2 > 0 ? new[] { a, b, c } : new[] { a, c, b });
                    }
                    using (var brush = new SolidBrush(p.Fill))
                        g.FillPath(brush, path);
                }
                using (var pen = new Pen(Color.FromArgb(Math.Min(255, p.Fill.A + 60), p.Fill.R, p.Fill.G, p.Fill.B), 1.5f))
                    foreach (PointF[] t in edgeOn)
                    {
                        g.DrawLine(pen, t[0], t[1]);
                        g.DrawLine(pen, t[1], t[2]);
                    }
            }
            g.SmoothingMode = old;
            g.ResetClip();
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

        static object MeshRender(Context ctx, string file, string output, string framesSpec, int step, string viewsSpec, int cell, float yaw,
            string sceneFile, bool floor)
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
            if (sceneFile != null) args += " --scene \"" + Path.GetFullPath(sceneFile) + "\"";
            if (floor) args += " --floor";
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
