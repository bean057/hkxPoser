using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SharpDX;
using hkxPoser;

namespace hkxPoserCli
{
    /// Shared state: tool folder, skeleton, animation loading/saving.
    public class Context
    {
        public readonly string ToolRoot;
        public readonly hkaSkeleton Skeleton;
        public readonly Bones Bones;

        public Context(Args args)
        {
            ToolRoot = Path.GetFullPath(args.Get("tools", AppDomain.CurrentDomain.BaseDirectory));
            string skel = args.Get("skeleton", Path.Combine(ToolRoot, @"resources\skeleton.bin"));
            if (!File.Exists(skel))
                throw new CliError("skeleton not found: " + skel + " (use --skeleton)");
            Skeleton = new hkaSkeleton();
            Skeleton.Load(skel);
            Bones = new Bones(Skeleton);
        }

        string TempPath(string name)
        {
            return Path.Combine(ToolRoot, "tmp", "cli", string.Format("{0}-{1}{2}",
                Path.GetFileNameWithoutExtension(name), System.Diagnostics.Process.GetCurrentProcess().Id, Path.GetExtension(name)));
        }

        /// .hkx (through the Havok tools) or .bin (hkdump format).
        public hkaAnimation Load(string path)
        {
            if (!File.Exists(path))
                throw new CliError("file not found: " + path);
            string bin = path;
            bool temp = false;
            if (!path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                string hct = TempPath(Path.GetFileNameWithoutExtension(path) + ".hct.hkx");
                bin = TempPath(Path.GetFileNameWithoutExtension(path) + ".bin");
                HavokTools.Result r = HavokTools.HkxToBin(ToolRoot, Path.GetFullPath(path), hct, bin);
                TryDelete(hct);
                if (!r.Ok)
                    throw new CliError("Havok tools could not read " + path + " (exit " + r.ExitCode + ")\n" + r.Output.Trim());
                temp = true;
            }
            var anim = new hkaAnimation();
            TextWriter stdout = Console.Out;
            Console.SetOut(Console.Error); // hka.cs prints its errors to stdout; keep stdout for JSON
            try
            {
                if (!anim.Load(bin))
                    throw new CliError("not an hkdump animation: " + path);
            }
            finally
            {
                Console.SetOut(stdout);
                if (temp) TryDelete(bin);
            }
            if (anim.pose.Length == 0)
                throw new CliError("animation has no frames: " + path);
            return anim;
        }

        /// .hkx (hkconv, spline compressed) or .bin. Refuses to overwrite unless force.
        public void Save(hkaAnimation anim, string path, bool force)
        {
            if (File.Exists(path) && !force)
                throw new CliError(path + " exists (add --force to overwrite)");
            string full = Path.GetFullPath(path);
            if (full.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                anim.Save(full);
                return;
            }
            string bin = TempPath(Path.GetFileNameWithoutExtension(full) + ".out.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(bin));
            anim.Save(bin);
            HavokTools.Result r = HavokTools.BinToHkx(ToolRoot, bin, full);
            TryDelete(bin);
            if (!r.Ok || !File.Exists(full))
                throw new CliError("hkconv could not write " + path + " (exit " + r.ExitCode + ")\n" + r.Output.Trim());
        }

        static void TryDelete(string path)
        {
            try { File.Delete(path); } catch { }
        }

        public float FrameTime(hkaAnimation anim)
        {
            int n = anim.pose.Length;
            return n > 1 && anim.duration > 0 ? anim.duration / (n - 1) : 1f / 30f;
        }
    }

    public static class Commands
    {
        public const string Conventions =
            "Units: game units (about 70 per metre). Positions 'p' are in character space: Z up, " +
            "+Y forward, +X to the character's right; summary.facing = where the hips face. " +
            "'r' = local rotation as Euler degrees " +
            "[x, y, z], applied X then Y then Z in the parent's axes (same as the Transform window). " +
            "'t' = local translation from the parent joint. 'from_ref' = rotation from the skeleton's " +
            "reference (bind) pose in the bone's own axes, Euler degrees; 'ref_deg' = its total angle. " +
            "'dir' = unit vector from the joint toward its child (limb direction).";

        // ---------------- info / bones ----------------

        public static object Info(Context ctx, Args args)
        {
            string file = args.Pos(0, "animation file");
            args.CheckUnused();
            hkaAnimation anim = ctx.Load(file);
            var o = new JObj();
            o["file"] = Path.GetFullPath(file);
            o["frames"] = anim.pose.Length;
            o["last_frame"] = anim.pose.Length - 1;
            o["duration_s"] = Json.N(anim.duration, 4);
            o["fps"] = Json.N(1.0 / ctx.FrameTime(anim), 2);
            o["bone_tracks"] = anim.numTransforms;
            o["float_tracks"] = anim.numFloats;
            o["skeleton_bones"] = ctx.Bones.Count;
            o["root_motion"] = anim.hasExtractedMotion;
            o["loop_gap"] = EditOps.GapJson(ctx, AnimOps.LoopGap(anim, null));
            o["annotations"] = anim.annotations.Select(a => (object)new JObj { { "time", Json.N(a.time, 4) }, { "text", a.text } }).ToList();
            string note = TrackNote(ctx, anim);
            if (note != null) o["note"] = note;
            return o;
        }

        public static object BoneList(Context ctx, Args args)
        {
            List<int> set = ctx.Bones.Set(args.Get("set", "all"));
            args.CheckUnused();
            var list = new List<object>();
            foreach (int i in set)
            {
                int p = ctx.Bones.Parent(i);
                list.Add(new JObj {
                    { "i", i }, { "name", ctx.Bones.Name(i) }, { "short", Bones.Short(ctx.Bones.Name(i)) },
                    { "code", Bones.Code(ctx.Bones.Name(i)) }, { "parent", p < 0 ? null : ctx.Bones.Name(p) } });
            }
            return new JObj { { "count", list.Count }, { "bones", list } };
        }

        // ---------------- pose ----------------

        public class FramePose
        {
            public Transform[] Local, World;
        }

        public static FramePose Evaluate(Context ctx, hkaAnimation anim, int frame)
        {
            var fp = new FramePose();
            fp.Local = AnimOps.LocalPose(ctx.Skeleton, anim.pose[frame]);
            fp.World = AnimOps.WorldPose(ctx.Skeleton, fp.Local);
            return fp;
        }

        static Quaternion FromRef(Context ctx, Transform local, int i)
        {
            Quaternion r = Quaternion.Invert(ctx.Skeleton.referencePose[i].rotation) * local.rotation;
            r.Normalize();
            return r;
        }

        static double AngleDeg(Quaternion q)
        {
            q.Normalize();
            return 2.0 * Math.Acos(Math.Min(1.0, Math.Abs((double)q.W))) * 180.0 / Math.PI;
        }

        static JObj BoneEntry(Context ctx, FramePose fp, int i, bool quat)
        {
            Transform l = fp.Local[i];
            Quaternion fromRef = FromRef(ctx, l, i);
            var o = new JObj();
            o["r"] = Json.V(EulerAngles.FromQuaternion(l.rotation), 2);
            if (quat) o["q"] = Json.Q(l.rotation);
            o["t"] = Json.V(l.translation, 3);
            o["from_ref"] = Json.V(EulerAngles.FromQuaternion(fromRef), 1);
            o["ref_deg"] = Json.N(AngleDeg(fromRef), 1);
            o["p"] = Json.V(fp.World[i].translation, 2);
            foreach (int c in ctx.Bones.DirectionChildren(i))
            {
                Vector3 d = fp.World[c].translation - fp.World[i].translation;
                if (d.Length() > 1e-3f)
                {
                    o["dir"] = Json.V(Vector3.Normalize(d), 3);
                    break;
                }
            }
            return o;
        }

        static Vector3? Joint(Context ctx, FramePose fp, string shortName)
        {
            for (int i = 0; i < ctx.Bones.Count; i++)
                if (string.Equals(Bones.Short(ctx.Bones.Name(i)), shortName, StringComparison.OrdinalIgnoreCase))
                    return fp.World[i].translation;
            return null;
        }

        /// Direction the hips face, in the ground plane: perpendicular to the L Thigh -> R Thigh line
        /// (+X is the character's right, so forward = up x right).
        static Vector3? Facing(Context ctx, FramePose fp)
        {
            Vector3? l = Joint(ctx, fp, "L Thigh"), r = Joint(ctx, fp, "R Thigh");
            if (l == null || r == null) return null;
            Vector3 right = r.Value - l.Value;
            Vector3 forward = new Vector3(-right.Y, right.X, 0);
            if (forward.Length() < 1e-3f) return null;
            return Vector3.Normalize(forward);
        }

        /// Tracks are matched to skeleton bones by index; say so when the counts differ.
        public static string TrackNote(Context ctx, hkaAnimation anim)
        {
            if (anim.numTransforms == ctx.Bones.Count) return null;
            return string.Format("The animation has {0} bone tracks and the skeleton has {1} bones. Tracks are matched to bones by index{2}; " +
                "if the animation was made for another skeleton (e.g. XPMSE), bones far down the list may be mismatched.",
                anim.numTransforms, ctx.Bones.Count, anim.numTransforms > ctx.Bones.Count ? ", extra tracks are kept but not shown" : ", bones without a track use the reference pose");
        }

        static JObj Summary(Context ctx, FramePose fp)
        {
            var s = new JObj();
            var feet = new[] { "L Foot", "R Foot", "L Toe0", "R Toe0" }.Select(n => Joint(ctx, fp, n)).Where(v => v != null).ToList();
            if (feet.Count > 0) s["lowest_foot_z"] = Json.N(feet.Min(v => v.Value.Z), 2);
            Vector3? f = Facing(ctx, fp);
            if (f != null)
            {
                s["facing"] = Json.V(f.Value, 3);
                s["facing_yaw_deg"] = Json.N(Math.Atan2(f.Value.X, f.Value.Y) * 180.0 / Math.PI, 1);
            }
            var joints = new JObj();
            foreach (string n in new[] { "COM", "Pelvis", "Head", "L Hand", "R Hand", "L Foot", "R Foot" })
            {
                Vector3? p = Joint(ctx, fp, n);
                if (p != null) joints[n] = Json.V(p.Value, 2);
            }
            s["joints"] = joints;
            return s;
        }

        public static object Pose(Context ctx, Args args)
        {
            string file = args.Pos(0, "animation file");
            int frameArg = args.GetInt("frame", 0);
            List<int> set = ctx.Bones.Set(args.Get("set"));
            bool quat = args.Flag("quat");
            args.CheckUnused();

            hkaAnimation anim = ctx.Load(file);
            AnimOps.CheckFrame(anim, frameArg, "--frame");
            FramePose fp = Evaluate(ctx, anim, frameArg);

            var o = new JObj();
            o["file"] = Path.GetFullPath(file);
            o["frame"] = frameArg;
            o["time_s"] = Json.N(frameArg * ctx.FrameTime(anim), 4);
            o["frames"] = anim.pose.Length;
            o["conventions"] = Conventions;
            string note = TrackNote(ctx, anim);
            if (note != null) o["note"] = note;
            o["summary"] = Summary(ctx, fp);
            var bones = new JObj();
            foreach (int i in set)
                bones[ctx.Bones.Name(i)] = BoneEntry(ctx, fp, i, quat);
            o["bones"] = bones;
            return o;
        }

        // ---------------- track / export ----------------

        public static object Track(Context ctx, Args args)
        {
            string file = args.Pos(0, "animation file");
            int bone = ctx.Bones.Find(args.Required("bone"));
            string frames = args.Get("frames", "all");
            int step = Math.Max(1, args.GetInt("step", 1));
            args.CheckUnused();

            hkaAnimation anim = ctx.Load(file);
            int from, to;
            Args.ParseFrames(frames, anim.pose.Length - 1, out from, out to);
            float ft = ctx.FrameTime(anim);

            var rows = new List<object>();
            for (int f = from; f <= to; f += step)
            {
                FramePose fp = Evaluate(ctx, anim, f);
                Transform l = fp.Local[bone];
                rows.Add(new JObj {
                    { "f", f }, { "s", Json.N(f * ft, 3) },
                    { "r", Json.V(EulerAngles.FromQuaternion(l.rotation), 2) },
                    { "t", Json.V(l.translation, 3) },
                    { "ref_deg", Json.N(AngleDeg(FromRef(ctx, l, bone)), 1) },
                    { "p", Json.V(fp.World[bone].translation, 2) } });
            }
            return new JObj { { "file", Path.GetFullPath(file) }, { "bone", ctx.Bones.Name(bone) }, { "frames", rows } };
        }

        public static object Export(Context ctx, Args args)
        {
            string file = args.Pos(0, "animation file");
            string frames = args.Get("frames", "all");
            int step = Math.Max(1, args.GetInt("step", 1));
            List<int> set = ctx.Bones.Set(args.Get("set"));
            args.CheckUnused();

            hkaAnimation anim = ctx.Load(file);
            int from, to;
            Args.ParseFrames(frames, anim.pose.Length - 1, out from, out to);
            float ft = ctx.FrameTime(anim);

            var list = new List<object>();
            for (int f = from; f <= to; f += step)
            {
                FramePose fp = Evaluate(ctx, anim, f);
                var bones = new JObj();
                foreach (int i in set)
                    bones[ctx.Bones.Name(i)] = new JObj {
                        { "r", Json.V(EulerAngles.FromQuaternion(fp.Local[i].rotation), 2) },
                        { "t", Json.V(fp.Local[i].translation, 3) },
                        { "p", Json.V(fp.World[i].translation, 2) } };
                list.Add(new JObj { { "frame", f }, { "time_s", Json.N(f * ft, 4) }, { "summary", Summary(ctx, fp) }, { "bones", bones } });
            }
            var o = new JObj();
            o["file"] = Path.GetFullPath(file);
            o["frames"] = anim.pose.Length;
            o["duration_s"] = Json.N(anim.duration, 4);
            o["conventions"] = Conventions;
            o["poses"] = list;
            return o;
        }

        // ---------------- diff ----------------

        /// What changes between two frames (or the same frame of two files), biggest first.
        public static object Diff(Context ctx, Args args)
        {
            string fileA = args.Pos(0, "animation file");
            string fileB = args.Positional.Count > 1 ? args.Positional[1] : null;
            int fa = args.GetInt("frame", 0);
            int fb = args.GetInt("frame2", fa);
            List<int> set = ctx.Bones.Set(args.Get("set"));
            float minDeg = args.GetInt("min", 1);
            args.CheckUnused();

            hkaAnimation a = ctx.Load(fileA);
            hkaAnimation b = fileB == null ? a : ctx.Load(fileB);
            AnimOps.CheckFrame(a, fa, "--frame");
            AnimOps.CheckFrame(b, fb, "--frame2");
            FramePose pa = Evaluate(ctx, a, fa), pb = Evaluate(ctx, b, fb);

            var rows = new List<Tuple<double, JObj>>();
            foreach (int i in set)
            {
                Quaternion d = Quaternion.Invert(pa.Local[i].rotation) * pb.Local[i].rotation;
                d.Normalize();
                double deg = AngleDeg(d);
                float move = (pb.World[i].translation - pa.World[i].translation).Length();
                if (deg < minDeg && move < 0.5f) continue;
                rows.Add(Tuple.Create(deg, new JObj {
                    { "bone", ctx.Bones.Name(i) }, { "deg", Json.N(deg, 1) },
                    { "delta_r", Json.V(EulerAngles.FromQuaternion(d), 1) },
                    { "moved", Json.N(move, 2) },
                    { "p_from", Json.V(pa.World[i].translation, 2) }, { "p_to", Json.V(pb.World[i].translation, 2) } }));
            }
            var o = new JObj();
            o["a"] = Path.GetFullPath(fileA) + " #" + fa;
            o["b"] = (fileB == null ? Path.GetFullPath(fileA) : Path.GetFullPath(fileB)) + " #" + fb;
            o["note"] = "deg = rotation change in the bone's own axes (delta_r as Euler); moved = change of world position";
            o["changes"] = rows.OrderByDescending(r => r.Item1).Select(r => (object)r.Item2).ToList();
            return o;
        }
    }
}
