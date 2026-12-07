using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using hkxPoser;
using SharpDX;

namespace hkxPoserCli
{
    /// "props": find vanilla meshes in the game's BSA archives, extract them into the editor's data\props,
    /// and show a nif's size and furniture markers (for scene files: see docs\cli.md "Scenes").
    static class Props
    {
        public static object Run(Context ctx, Args args)
        {
            string sub = args.Pos(0, "props subcommand (list, extract, info, presets)").ToLowerInvariant();
            switch (sub)
            {
                case "list": return List(ctx, args);
                case "extract": return Extract(ctx, args);
                case "info": return Info(ctx, args);
                case "presets": args.CheckUnused(); return Presets();
                default: throw new CliError("props: unknown subcommand '" + sub + "' (list, extract, info, presets)");
            }
        }

        static string PropsDir(Context ctx) { return Path.Combine(ctx.ToolRoot, "data", "props"); }

        static string DataDir(Args args)
        {
            string d = args.Get("data");
            if (d != null)
            {
                if (!Directory.Exists(d)) throw new CliError("--data folder not found: " + d);
                return d;
            }
            List<string> found = BsaArchive.FindGameDataDirs();
            if (found.Count == 0) throw new CliError("Skyrim Data folder not found; pass --data <game>\\Data");
            return found[0];
        }

        static List<BsaArchive> Archives(Args args, out string dataDir)
        {
            dataDir = DataDir(args);
            var list = BsaArchive.MeshArchives(dataDir).Select(BsaArchive.Open).ToList();
            if (list.Count == 0) throw new CliError("no mesh archives (Skyrim - Meshes*.bsa) in " + dataDir);
            return list;
        }

        /// props list [--filter text[,text]] [--data <Data>] [--limit N]
        static object List(Context ctx, Args args)
        {
            string filter = args.Get("filter", "furniture");
            int limit = args.GetInt("limit", 300);
            string dataDir;
            List<BsaArchive> archives = Archives(args, out dataDir);
            args.CheckUnused();
            string[] words = filter.ToLowerInvariant().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = new SortedDictionary<string, string>();
            foreach (BsaArchive a in archives)
                foreach (var e in a.Entries)
                    if (e.Path.EndsWith(".nif") && words.All(w => e.Path.Contains(w)))
                        hits[e.Path] = Path.GetFileName(a.FilePath);
            return new JObj
            {
                { "data", dataDir },
                { "filter", filter },
                { "count", hits.Count },
                { "shown", Math.Min(limit, hits.Count) },
                { "files", hits.Take(limit).Select(h => (object)h.Key).ToList() },
            };
        }

        /// props extract <meshes\path.nif>... [--data <Data>] [--force]   -> <tool root>\data\props\<path>
        static object Extract(Context ctx, Args args)
        {
            bool force = args.Flag("force");
            string dataDir;
            List<BsaArchive> archives = Archives(args, out dataDir);
            args.CheckUnused();
            if (args.Positional.Count < 2) throw new CliError("props extract: give one or more mesh paths (see props list)");
            var written = new List<object>();
            foreach (string want in args.Positional.Skip(1))
            {
                string key = BsaArchive.Normalize(want);
                if (!key.StartsWith("meshes\\")) key = "meshes\\" + key;
                BsaArchive src = null;
                BsaArchive.Entry entry = null;
                foreach (BsaArchive a in archives) // later archives override earlier ones
                {
                    var e = a.Find(key);
                    if (e != null) { src = a; entry = e; }
                }
                if (entry == null) throw new CliError("not found in the mesh archives: " + key);
                string rel = key.Substring("meshes\\".Length);
                string dest = Path.Combine(PropsDir(ctx), rel);
                if (File.Exists(dest) && !force)
                {
                    written.Add(new JObj { { "path", rel }, { "file", dest }, { "skipped", "exists (--force to overwrite)" } });
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllBytes(dest, src.Read(entry));
                written.Add(new JObj { { "path", rel }, { "file", dest }, { "from", Path.GetFileName(src.FilePath) } });
            }
            return new JObj { { "props_dir", PropsDir(ctx) }, { "extracted", written } };
        }

        static List<object> V(Vector3 v)
        {
            return new List<object> { Math.Round(v.X, 2), Math.Round(v.Y, 2), Math.Round(v.Z, 2) };
        }

        /// props info <file.nif | path relative to data\props>
        static object Info(Context ctx, Args args)
        {
            args.CheckUnused();
            string p = args.Pos(1, "nif file");
            string file = File.Exists(p) ? p : Path.Combine(PropsDir(ctx), p);
            if (!File.Exists(file)) throw new CliError("nif not found: " + p);
            StaticNif nif = StaticNif.Load(file);
            var o = new JObj
            {
                { "file", Path.GetFullPath(file) },
                { "triangles", nif.Triangles.Count / 3 },
                { "shapes", nif.Shapes.Cast<object>().ToList() },
                { "skipped", nif.Skipped.Cast<object>().ToList() },
            };
            if (nif.Triangles.Count > 0)
            {
                o["min"] = V(nif.Min);
                o["max"] = V(nif.Max);
                o["size"] = V(nif.Max - nif.Min);
            }
            o["markers"] = nif.Markers.Select((m, i) => (object)new JObj
            {
                { "index", i }, { "kind", m.Kind }, { "offset", V(m.Offset) },
                { "heading_deg", Math.Round(MathUtil.RadiansToDegrees(m.Heading), 1) }, { "entry", (int)m.Entry },
            }).ToList();
            o["note"] = "scene: <prop kind=\"nif\" path=\"...\" marker=\"N\"/> puts the character's root on marker N, facing its heading";
            return o;
        }

        static object Presets()
        {
            return Prop.PresetNames.Select(n =>
            {
                Prop p = Prop.Preset(n);
                return (object)new JObj
                {
                    { "name", n }, { "kind", p.Kind }, { "size", V(p.Size) }, { "position", V(p.Position) },
                    { "color", Scene.ColorText(p.Color) }, { "opacity", p.Opacity },
                };
            }).ToList();
        }
    }
}
