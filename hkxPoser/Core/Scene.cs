using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using SharpDX;

namespace hkxPoser
{
    /// A reference object shown around the character (never saved into the animation):
    /// a furniture / architecture .nif, or a simple shape (box, cylinder) for walls, stools, counters.
    public class Prop
    {
        public string Name = "Prop";
        public string Kind = "box";              // box | cylinder | nif
        public string Path = "";                 // nif: relative to data\props, or absolute
        public int Marker = -1;                  // nif: furniture marker to put the character on (-1 = none)
        public Vector3 Size = new Vector3(70, 70, 70); // box: width (X), depth (Y), height (Z); cylinder: diameter (X), height (Z)
        public Vector3 Position;                 // character space (Z up, +Y = where the character faces)
        public Vector3 Rotation;                 // degrees, applied X, then Y, then Z (fixed axes)
        public float Scale = 1f;
        public Color3 Color = new Color3(0.62f, 0.52f, 0.40f);
        public float Opacity = 0.6f;
        public bool Visible = true;

        public Prop Clone()
        {
            return (Prop)MemberwiseClone();
        }

        public bool IsNif { get { return Kind == "nif"; } }

        /// Prop space -> character space.
        public Matrix Placement(StaticNif nif)
        {
            Matrix m = Matrix.Scaling(Scale);
            if (IsNif && nif != null && Marker >= 0 && Marker < nif.Markers.Count)
                m = m * Matrix.Invert(nif.Markers[Marker].ActorToMesh());
            return m
                * Matrix.RotationX(MathUtil.DegreesToRadians(Rotation.X))
                * Matrix.RotationY(MathUtil.DegreesToRadians(Rotation.Y))
                * Matrix.RotationZ(MathUtil.DegreesToRadians(Rotation.Z))
                * Matrix.Translation(Position);
        }

        /// Triangles in prop space (before Placement). nif: loaded by the caller.
        public List<Vector3> LocalTriangles(StaticNif nif)
        {
            if (Kind == "cylinder") return Shapes.Cylinder(Size.X / 2f, Size.Z, 24);
            if (IsNif) return nif != null ? nif.Triangles : new List<Vector3>();
            return Shapes.Box(Size);
        }

        public string Describe()
        {
            if (IsNif)
                return string.Format("{0}: {1}{2}", Name, Path, Marker >= 0 ? " @marker " + Marker : "");
            return string.Format(CultureInfo.InvariantCulture, "{0}: {1} {2:0.#}x{3:0.#}x{4:0.#}", Name, Kind, Size.X, Size.Y, Size.Z);
        }

        // ---------------- presets (70 units ~ 1 m; origin = bottom centre) ----------------

        public static readonly string[] PresetNames = { "Wall", "Stool", "Bar Counter", "Chair Seat", "Bed", "Table", "Box", "Step" };

        public static Prop Preset(string name)
        {
            var wood = new Color3(0.62f, 0.48f, 0.33f);
            var stone = new Color3(0.60f, 0.60f, 0.62f);
            switch (name)
            {
                // 3 m wide, 15 cm thick, 2.8 m high, standing behind the character
                case "Wall": return new Prop { Name = "Wall", Kind = "box", Size = new Vector3(210, 10, 196), Position = new Vector3(0, -30, 0), Color = stone, Opacity = 0.45f };
                // bar stool: 36 cm across, seat at 75 cm (sit animations put the pelvis ~ 40-50 units up)
                case "Stool": return new Prop { Name = "Stool", Kind = "cylinder", Size = new Vector3(25, 25, 52), Position = new Vector3(0, -8, 0), Color = wood };
                // bar counter: 3 m long, 60 cm deep, 1.05 m high, in front of the character
                case "Bar Counter": return new Prop { Name = "Bar Counter", Kind = "box", Size = new Vector3(210, 42, 74), Position = new Vector3(0, 35, 0), Color = wood };
                // chair-height seat block: 45 x 45 cm, 45 cm high (Skyrim chairs: seat ~ 30-35 units)
                case "Chair Seat": return new Prop { Name = "Chair Seat", Kind = "box", Size = new Vector3(32, 32, 32), Position = new Vector3(0, -10, 0), Color = wood };
                // single bed: 1 x 2 m, mattress top ~ 50 cm
                case "Bed": return new Prop { Name = "Bed", Kind = "box", Size = new Vector3(70, 140, 35), Position = new Vector3(0, 0, 0), Color = new Color3(0.55f, 0.45f, 0.55f) };
                case "Table": return new Prop { Name = "Table", Kind = "box", Size = new Vector3(105, 63, 53), Position = new Vector3(0, 40, 0), Color = wood };
                case "Step": return new Prop { Name = "Step", Kind = "box", Size = new Vector3(70, 30, 14), Position = new Vector3(0, 10, 0), Color = stone };
                default: return new Prop { Name = "Box", Kind = "box", Size = new Vector3(35, 35, 35), Color = new Color3(0.5f, 0.6f, 0.7f) };
            }
        }
    }

    public static class Shapes
    {
        public static List<Vector3> Box(Vector3 size)
        {
            float x = size.X / 2, y = size.Y / 2, z = size.Z;
            Vector3[] c =
            {
                new Vector3(-x, -y, 0), new Vector3(x, -y, 0), new Vector3(x, y, 0), new Vector3(-x, y, 0),
                new Vector3(-x, -y, z), new Vector3(x, -y, z), new Vector3(x, y, z), new Vector3(-x, y, z),
            };
            int[] q = { 0, 3, 2, 1, 4, 5, 6, 7, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7 };
            var t = new List<Vector3>(36);
            for (int i = 0; i < q.Length; i += 4)
            {
                t.Add(c[q[i]]); t.Add(c[q[i + 1]]); t.Add(c[q[i + 2]]);
                t.Add(c[q[i]]); t.Add(c[q[i + 2]]); t.Add(c[q[i + 3]]);
            }
            return t;
        }

        public static List<Vector3> Cylinder(float radius, float height, int segments)
        {
            var t = new List<Vector3>();
            var top = new Vector3(0, 0, height);
            for (int i = 0; i < segments; i++)
            {
                double a0 = 2 * Math.PI * i / segments, a1 = 2 * Math.PI * (i + 1) / segments;
                var p0 = new Vector3((float)Math.Cos(a0) * radius, (float)Math.Sin(a0) * radius, 0);
                var p1 = new Vector3((float)Math.Cos(a1) * radius, (float)Math.Sin(a1) * radius, 0);
                var q0 = p0 + top; var q1 = p1 + top;
                t.Add(p0); t.Add(p1); t.Add(q1);
                t.Add(p0); t.Add(q1); t.Add(q0);
                t.Add(Vector3.Zero); t.Add(p1); t.Add(p0);
                t.Add(top); t.Add(q0); t.Add(q1);
            }
            return t;
        }
    }

    /// Props and floor grid around the character. Saved as <animation>.scene.xml (or any name).
    public class Scene
    {
        public bool Floor = true;
        public readonly List<Prop> Props = new List<Prop>();

        /// Bumped after any change to the props, so renderers rebuild their buffers.
        public int Version;
        public void Changed() { Version++; }

        /// Folder that relative nif paths are resolved against (editor: <exe>\data\props).
        public static string PropsDir = "";

        public static string ResolveNif(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (System.IO.Path.IsPathRooted(path)) return path;
            return System.IO.Path.Combine(PropsDir, path);
        }

        public static string DefaultPathFor(string animationFile)
        {
            if (string.IsNullOrEmpty(animationFile)) return null;
            return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(animationFile),
                System.IO.Path.GetFileNameWithoutExtension(animationFile) + ".scene.xml");
        }

        static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static string V(Vector3 v) { return F(v.X) + " " + F(v.Y) + " " + F(v.Z); }

        static Vector3 ParseV(string s, Vector3 def)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            float[] p = s.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            if (p.Length != 3) throw new FormatException("expected 3 numbers: " + s);
            return new Vector3(p[0], p[1], p[2]);
        }

        static float ParseF(string s, float def)
        {
            return string.IsNullOrWhiteSpace(s) ? def : float.Parse(s, CultureInfo.InvariantCulture);
        }

        public static string ColorText(Color3 c)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", (int)Math.Round(c.Red * 255), (int)Math.Round(c.Green * 255), (int)Math.Round(c.Blue * 255));
        }

        public static Color3 ParseColor(string s, Color3 def)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            s = s.Trim().TrimStart('#');
            int rgb = int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new Color3(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<!-- hkxPoser scene: reference objects around the character (not part of the animation).");
            sb.AppendLine("     Units: 70 ~ 1 m. Z up, +Y = where the character faces, origin = character root (floor).");
            sb.AppendLine("     kind: box | cylinder | nif. size: box = width depth height, cylinder = diameter _ height.");
            sb.AppendLine("     nif path: relative to the editor's data\\props folder, or absolute. marker: furniture marker index -->");
            sb.AppendFormat("<scene floor=\"{0}\">\r\n", Floor ? "true" : "false");
            foreach (Prop p in Props)
            {
                sb.AppendFormat("  <prop name=\"{0}\" kind=\"{1}\"", Esc(p.Name), p.Kind);
                if (p.IsNif) sb.AppendFormat(" path=\"{0}\" marker=\"{1}\"", Esc(p.Path), p.Marker);
                else sb.AppendFormat(" size=\"{0}\"", V(p.Size));
                sb.AppendFormat(" position=\"{0}\" rotation=\"{1}\"", V(p.Position), V(p.Rotation));
                if (p.Scale != 1f) sb.AppendFormat(" scale=\"{0}\"", F(p.Scale));
                sb.AppendFormat(" color=\"{0}\" opacity=\"{1}\" visible=\"{2}\" />\r\n", ColorText(p.Color), F(p.Opacity), p.Visible ? "true" : "false");
            }
            sb.AppendLine("</scene>");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        static string Esc(string s)
        {
            return System.Security.SecurityElement.Escape(s ?? "");
        }

        public static Scene Load(string path)
        {
            var doc = new XmlDocument();
            doc.Load(path);
            var root = doc.DocumentElement;
            if (root == null || root.Name != "scene") throw new FormatException(path + ": not a scene file");
            var scene = new Scene { Floor = root.GetAttribute("floor") != "false" };
            foreach (XmlElement e in root.SelectNodes("prop"))
            {
                var p = new Prop();
                p.Kind = e.HasAttribute("kind") ? e.GetAttribute("kind").ToLowerInvariant() : "box";
                if (p.Kind != "box" && p.Kind != "cylinder" && p.Kind != "nif")
                    throw new FormatException("unknown prop kind " + p.Kind);
                p.Name = e.HasAttribute("name") ? e.GetAttribute("name") : p.Kind;
                p.Path = e.GetAttribute("path");
                p.Marker = e.HasAttribute("marker") ? int.Parse(e.GetAttribute("marker"), CultureInfo.InvariantCulture) : -1;
                p.Size = ParseV(e.GetAttribute("size"), p.Size);
                p.Position = ParseV(e.GetAttribute("position"), Vector3.Zero);
                p.Rotation = ParseV(e.GetAttribute("rotation"), Vector3.Zero);
                p.Scale = ParseF(e.GetAttribute("scale"), 1f);
                p.Color = ParseColor(e.GetAttribute("color"), p.Color);
                p.Opacity = Math.Max(0.05f, Math.Min(1f, ParseF(e.GetAttribute("opacity"), p.Opacity)));
                p.Visible = e.GetAttribute("visible") != "false";
                scene.Props.Add(p);
            }
            return scene;
        }

        // ---------------- geometry for drawing / bounds ----------------

        readonly Dictionary<string, StaticNif> nifCache = new Dictionary<string, StaticNif>(StringComparer.OrdinalIgnoreCase);

        /// Loads (cached) the nif of a prop; null and an error message if it cannot be read.
        public StaticNif GetNif(Prop p, out string error)
        {
            error = null;
            if (!p.IsNif) return null;
            string file = ResolveNif(p.Path);
            StaticNif nif;
            if (nifCache.TryGetValue(file, out nif)) return nif;
            try
            {
                nif = StaticNif.Load(file);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                nif = null;
            }
            nifCache[file] = nif;
            return nif;
        }

        public void ForgetNif(string path)
        {
            nifCache.Remove(ResolveNif(path));
        }

        /// Character-space triangles of a prop.
        public List<Vector3> WorldTriangles(Prop p)
        {
            string err;
            StaticNif nif = GetNif(p, out err);
            Matrix m = p.Placement(nif);
            return p.LocalTriangles(nif).Select(v => Vector3.TransformCoordinate(v, m)).ToList();
        }

        public bool Bounds(out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            bool any = false;
            foreach (Prop p in Props.Where(x => x.Visible))
                foreach (Vector3 v in WorldTriangles(p))
                {
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                    any = true;
                }
            return any;
        }
    }
}
