using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SharpDX;
using hkxPoser;

namespace hkxPoserCli
{
    /// "apply": runs a list of edit operations from a JSON file and saves the result.
    /// See docs\cli.md for the operation reference.
    public static class EditOps
    {
        public static object Apply(Context ctx, Args args)
        {
            string file = args.Pos(0, "animation file");
            string editsFile = args.Pos(1, "edits JSON file");
            string output = args.Required("out");
            bool force = args.Flag("force");
            args.CheckUnused();

            if (!File.Exists(editsFile))
                throw new CliError("file not found: " + editsFile);
            object root;
            try { root = Json.Parse(File.ReadAllText(editsFile)); }
            catch (ArgumentException e) { throw new CliError("bad JSON in " + editsFile + ": " + e.Message); }
            var rootObj = root as IDictionary<string, object>;
            object[] ops = rootObj != null && rootObj.ContainsKey("ops") ? Json.AsArray(rootObj["ops"], "ops") : Json.AsArray(root, "edits");

            hkaAnimation anim = ctx.Load(file);
            var done = new List<object>();
            for (int n = 0; n < ops.Length; n++)
            {
                var op = new Op(Json.AsObject(ops[n], "ops[" + n + "]"), n);
                try
                {
                    done.Add(Run(ctx, anim, op, Path.GetDirectoryName(Path.GetFullPath(editsFile))));
                    op.CheckUnused();
                }
                catch (CliError e) { throw new CliError(op.Where + ": " + e.Message); }
                catch (ArgumentException e) { throw new CliError(op.Where + ": " + e.Message); }
            }

            ctx.Save(anim, output, force);
            var o = new JObj();
            o["output"] = Path.GetFullPath(output);
            o["frames"] = anim.pose.Length;
            o["duration_s"] = Json.N(anim.duration, 4);
            o["done"] = done;
            if (output.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase))
                o["note"] = "hkconv compresses the animation; expect up to ~3 degrees difference when read back";
            return o;
        }

        /// One operation object, with typed getters and a check for unknown keys.
        class Op
        {
            readonly IDictionary<string, object> d;
            readonly HashSet<string> used = new HashSet<string> { "op" };
            public readonly string Name;
            public readonly string Where;

            public Op(IDictionary<string, object> d, int index)
            {
                this.d = d;
                Name = d.ContainsKey("op") ? Convert.ToString(d["op"]).ToLowerInvariant() : null;
                Where = "ops[" + index + "] (" + (Name ?? "no op") + ")";
                if (Name == null) throw new CliError(Where + ": missing \"op\"");
            }

            public bool Has(string key) { return d.ContainsKey(key); }

            public object Raw(string key)
            {
                used.Add(key);
                object v;
                return d.TryGetValue(key, out v) ? v : null;
            }

            public object Need(string key)
            {
                object v = Raw(key);
                if (v == null) throw new CliError("\"" + key + "\" is required");
                return v;
            }

            public string Str(string key, string fallback)
            {
                object v = Raw(key);
                return v == null ? fallback : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            }

            public int Int(string key, int fallback)
            {
                object v = Raw(key);
                return v == null ? fallback : Json.AsInt(v, key);
            }

            public bool Bool(string key, bool fallback)
            {
                object v = Raw(key);
                return v == null ? fallback : v is bool ? (bool)v : throw new CliError("\"" + key + "\" must be true or false");
            }

            public void CheckUnused()
            {
                foreach (string k in d.Keys)
                    if (!used.Contains(k))
                        throw new CliError("unknown key \"" + k + "\"");
            }

            /// "frames": "10-40" | 12 | "all", or "frame": 12. Default: all.
            public void Frames(hkaAnimation anim, out int from, out int to, string fallback = "all")
            {
                object v = Raw("frames") ?? Raw("frame");
                string spec = v == null ? fallback : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
                if (spec == null) throw new CliError("\"frames\" is required");
                Args.ParseFrames(spec, anim.pose.Length - 1, out from, out to);
            }
        }

        static int Track(Context ctx, hkaAnimation anim, string bone)
        {
            int i = ctx.Bones.Find(bone);
            if (i >= anim.numTransforms)
                throw new CliError("bone '" + ctx.Bones.Name(i) + "' has no track in this animation (" + anim.numTransforms + " tracks)");
            return i;
        }

        static List<int> Tracks(Context ctx, hkaAnimation anim, object spec)
        {
            List<int> set;
            if (spec == null) set = Enumerable.Range(0, anim.numTransforms).ToList();
            else if (spec is object[]) set = ((object[])spec).Select(s => ctx.Bones.Find(Convert.ToString(s))).ToList();
            else set = ctx.Bones.Set(Convert.ToString(spec));
            return set.Where(i => i < anim.numTransforms).Distinct().ToList();
        }

        static Quaternion ParentWorldRotation(Context ctx, hkaAnimation anim, int frame, int bone, out float scale)
        {
            int parent = ctx.Skeleton.parentIndices[bone];
            scale = 1f;
            if (parent < 0) return Quaternion.Identity;
            Transform[] world = AnimOps.WorldPose(ctx.Skeleton, AnimOps.LocalPose(ctx.Skeleton, anim.pose[frame]));
            scale = world[parent].scale;
            return world[parent].rotation;
        }

        /// "hands": "L", "R" or "both" (default).
        static List<HandOps.Hand> Hands(Context ctx, hkaAnimation anim, Op op)
        {
            string which = op.Str("hands", "both").ToUpperInvariant();
            if (which != "L" && which != "R" && which != "BOTH")
                throw new CliError("\"hands\" must be L, R or both");
            var hands = new List<HandOps.Hand>();
            foreach (string side in which == "BOTH" ? new[] { "L", "R" } : new[] { which })
            {
                HandOps.Hand hand = HandOps.Find(ctx.Skeleton, anim, side);
                if (hand == null)
                    throw new CliError("the animation has no tracks for the " + side + " hand and all its fingers");
                hands.Add(hand);
            }
            return hands;
        }

        /// "ref": a sitting animation that gives the seat height and the lowest ankle; null without it.
        static ContactOps.Seat LoadSeat(Context ctx, Op op, string baseDir)
        {
            string file = op.Str("ref", null);
            return file == null ? null : ContactOps.ReadSeat(ctx.Load(Path.Combine(baseDir, file)), ctx.Skeleton);
        }

        static List<object> Pair(float before, float after)
        {
            return new List<object> { Json.N(before, 1), Json.N(after, 1) };
        }

        static string Range(int from, int to)
        {
            return from == to ? from.ToString() : from + "-" + to;
        }

        static JObj Run(Context ctx, hkaAnimation anim, Op op, string baseDir)
        {
            int from, to;
            switch (op.Name)
            {
                case "rotate":
                {
                    int bone = Track(ctx, anim, Convert.ToString(op.Need("bone")));
                    Quaternion r = EulerAngles.ToQuaternion(Json.AsVector3(op.Need("deg"), "deg"));
                    string space = op.Str("space", "local").ToLowerInvariant();
                    op.Frames(anim, out from, out to);
                    int blendIn = op.Int("blend_in", 0), blendOut = op.Int("blend_out", 0);
                    if (space != "local" && space != "parent" && space != "world")
                        throw new CliError("\"space\" must be local, parent or world");
                    for (int f = from; f <= to; f++)
                    {
                        float w = AnimOps.BlendWeight(f, from, to, blendIn, blendOut);
                        if (w <= 0f) continue;
                        Quaternion rw = Quaternion.Slerp(Quaternion.Identity, r, w);
                        Transform t = anim.pose[f].transforms[bone];
                        if (space == "local")
                            t.rotation = t.rotation * rw;
                        else if (space == "parent")
                            t.rotation = rw * t.rotation;
                        else
                        {
                            float s;
                            Quaternion p = ParentWorldRotation(ctx, anim, f, bone, out s);
                            t.rotation = Quaternion.Invert(p) * rw * p * t.rotation;
                        }
                        t.rotation.Normalize();
                    }
                    return new JObj { { "op", "rotate" }, { "bone", ctx.Bones.Name(bone) }, { "frames", Range(from, to) }, { "space", space } };
                }

                case "aim":
                {
                    int bone = Track(ctx, anim, Convert.ToString(op.Need("bone")));
                    Vector3 target = Json.AsVector3(op.Need("dir"), "dir");
                    if (target.LengthSquared() < 1e-8f) throw new CliError("\"dir\" must not be zero");
                    target.Normalize();
                    string space = op.Str("space", "character").ToLowerInvariant();
                    if (space != "character" && space != "palm")
                        throw new CliError("\"space\" must be character or palm");
                    HandOps.Hand palm = space == "palm" ? HandOps.HandOf(ctx.Skeleton, anim, bone) : null;
                    if (space == "palm" && (palm == null || palm.Bone == bone))
                        throw new CliError("\"space\": \"palm\" is for finger bones, not " + ctx.Bones.Name(bone));
                    Vector3 palmTarget = target;
                    int child;
                    if (op.Has("child")) child = ctx.Bones.Find(Convert.ToString(op.Need("child")));
                    else
                    {
                        List<int> kids = ctx.Bones.DirectionChildren(bone);
                        if (kids.Count == 0)
                            throw new CliError("'" + ctx.Bones.Name(bone) + "' has no single child to aim with; give \"child\"");
                        child = kids[0];
                    }
                    int up = child;
                    while (up >= 0 && up != bone) up = ctx.Skeleton.parentIndices[up];
                    if (up != bone) throw new CliError("\"child\" " + ctx.Bones.Name(child) + " is not below " + ctx.Bones.Name(bone));
                    op.Frames(anim, out from, out to);
                    int blendIn = op.Int("blend_in", 0), blendOut = op.Int("blend_out", 0);
                    float maxTurn = 0f;
                    for (int f = from; f <= to; f++)
                    {
                        float w = AnimOps.BlendWeight(f, from, to, blendIn, blendOut);
                        if (w <= 0f) continue;
                        var frame = new PoseFrame(ctx.Skeleton, anim.pose[f]);
                        if (palm != null) target = HandOps.FromPalm(palm, frame.World, palmTarget);
                        maxTurn = Math.Max(maxTurn, LimbOps.AimBone(frame, bone, child, target, w));
                    }
                    return new JObj { { "op", "aim" }, { "bone", ctx.Bones.Name(bone) }, { "child", ctx.Bones.Name(child) },
                                      { "frames", Range(from, to) }, { "max_turn_deg", Json.N(maxTurn * 180f / (float)Math.PI, 1) } };
                }

                case "move":
                {
                    int bone = Track(ctx, anim, Convert.ToString(op.Need("bone")));
                    Vector3 by = Json.AsVector3(op.Need("by"), "by");
                    string space = op.Str("space", "parent").ToLowerInvariant();
                    op.Frames(anim, out from, out to);
                    int blendIn = op.Int("blend_in", 0), blendOut = op.Int("blend_out", 0);
                    if (space != "local" && space != "parent" && space != "world")
                        throw new CliError("\"space\" must be local, parent or world");
                    for (int f = from; f <= to; f++)
                    {
                        float w = AnimOps.BlendWeight(f, from, to, blendIn, blendOut);
                        if (w <= 0f) continue;
                        Transform t = anim.pose[f].transforms[bone];
                        Vector3 d = by * w;
                        if (space == "local")
                            d = Vector3.Transform(d, t.rotation);
                        else if (space == "world")
                        {
                            float s;
                            Quaternion p = ParentWorldRotation(ctx, anim, f, bone, out s);
                            d = Vector3.Transform(d, Quaternion.Invert(p)) / s;
                        }
                        t.translation += d;
                    }
                    return new JObj { { "op", "move" }, { "bone", ctx.Bones.Name(bone) }, { "frames", Range(from, to) }, { "space", space } };
                }

                case "set":
                {
                    op.Frames(anim, out from, out to, null);
                    var bones = Json.AsObject(op.Need("bones"), "bones");
                    var names = new List<object>();
                    foreach (var kv in bones)
                    {
                        int bone = Track(ctx, anim, kv.Key);
                        var v = Json.AsObject(kv.Value, "bones." + kv.Key);
                        foreach (string k in v.Keys)
                            if (k != "r" && k != "r_ref" && k != "q" && k != "t")
                                throw new CliError("bones." + kv.Key + ": unknown key \"" + k + "\" (use r, r_ref, q, t)");
                        Quaternion? rot = null;
                        if (v.ContainsKey("r")) rot = EulerAngles.ToQuaternion(Json.AsVector3(v["r"], "r"));
                        if (v.ContainsKey("r_ref")) rot = ctx.Skeleton.referencePose[bone].rotation * EulerAngles.ToQuaternion(Json.AsVector3(v["r_ref"], "r_ref"));
                        if (v.ContainsKey("q"))
                        {
                            object[] q = Json.AsArray(v["q"], "q");
                            if (q.Length != 4) throw new CliError("q must be [x, y, z, w]");
                            rot = Quaternion.Normalize(new Quaternion(Json.AsFloat(q[0], "q"), Json.AsFloat(q[1], "q"), Json.AsFloat(q[2], "q"), Json.AsFloat(q[3], "q")));
                        }
                        Vector3? tr = v.ContainsKey("t") ? Json.AsVector3(v["t"], "t") : (Vector3?)null;
                        for (int f = from; f <= to; f++)
                        {
                            Transform t = anim.pose[f].transforms[bone];
                            if (rot != null) t.rotation = Quaternion.Normalize(rot.Value);
                            if (tr != null) t.translation = tr.Value;
                        }
                        names.Add(ctx.Bones.Name(bone));
                    }
                    return new JObj { { "op", "set" }, { "frames", Range(from, to) }, { "bones", names } };
                }

                case "finger_limit":
                {
                    float maxBend = op.Has("max_bend") ? Json.AsFloat(op.Need("max_bend"), "max_bend") : 110f;
                    float maxOff = op.Has("max_off") ? Json.AsFloat(op.Need("max_off"), "max_off") : 90f;
                    if (maxBend <= 0f || maxBend > 180f) throw new CliError("\"max_bend\" must be 1..180");
                    if (maxOff <= 0f || maxOff > 180f) throw new CliError("\"max_off\" must be 1..180 (180 = never reset)");
                    string reset = op.Str("reset", "bind");
                    int resetFrame = op.Int("reset_frame", 0);
                    Transform[] rest = null;
                    if (!reset.Equals("bind", StringComparison.OrdinalIgnoreCase))
                    {
                        hkaAnimation source = ctx.Load(Path.Combine(baseDir, reset));
                        AnimOps.CheckFrame(source, resetFrame, "reset_frame");
                        rest = AnimOps.LocalPose(ctx.Skeleton, source.pose[resetFrame]);
                    }
                    List<HandOps.Hand> hands = Hands(ctx, anim, op);
                    op.Frames(anim, out from, out to);
                    var o = new JObj { { "op", "finger_limit" }, { "frames", Range(from, to) } };
                    foreach (HandOps.Hand hand in hands)
                    {
                        HandOps.LimitResult r = HandOps.LimitFingers(anim, ctx.Skeleton, hand, from, to, maxBend, maxOff, rest);
                        var limited = new JObj();
                        foreach (var kv in r.Limited) limited[Bones.Short(kv.Key)] = Json.N(kv.Value, 1);
                        o[hand.Side] = new JObj { { "frames_changed", r.Frames.Count }, { "limited_from_deg", limited }, { "reset", r.Reset } };
                    }
                    return o;
                }

                case "finger_floor":
                {
                    float z = op.Has("z") ? Json.AsFloat(op.Need("z"), "z") : 0f;
                    float clearance = op.Has("clearance") ? Json.AsFloat(op.Need("clearance"), "clearance") : 0.8f;
                    List<HandOps.Hand> hands = Hands(ctx, anim, op);
                    op.Frames(anim, out from, out to);
                    var o = new JObj { { "op", "finger_floor" }, { "frames", Range(from, to) } };
                    foreach (HandOps.Hand hand in hands)
                    {
                        HandOps.FloorResult r = HandOps.LiftFingers(anim, ctx.Skeleton, hand, from, to, z, clearance);
                        var h = new JObj { { "frames_changed", r.Frames.Count },
                            { "lowest_z", new List<object> { Json.N(r.LowestBefore, 1), Json.N(r.LowestAfter, 1) } }, { "hand_turned_deg", Json.N(r.HandTurned, 1) } };
                        if (r.WristUnder > 0)
                            h["note"] = r.WristUnder + " frame(s) left alone: the wrist is under the floor, raise the arm first";
                        o[hand.Side] = h;
                    }
                    return o;
                }

                case "ik":
                {
                    int bone = Track(ctx, anim, Convert.ToString(op.Need("bone")));
                    if (!LimbOps.CanSolve(ctx.Skeleton, anim.numTransforms, bone))
                        throw new CliError("'" + ctx.Bones.Name(bone) + "' cannot be the end of a two-bone chain (use a hand or a foot)");
                    int mid = ctx.Skeleton.parentIndices[bone], root = ctx.Skeleton.parentIndices[mid];
                    object spec = op.Need("target");
                    int near = -1;
                    Vector3 at;
                    if (spec is object[]) at = Json.AsVector3(spec, "target");
                    else
                    {
                        var t = Json.AsObject(spec, "target");
                        foreach (string k in t.Keys)
                            if (k != "bone" && k != "offset") throw new CliError("target: unknown key \"" + k + "\" (use bone, offset)");
                        if (!t.ContainsKey("bone")) throw new CliError("\"target\" must be [x, y, z] or { \"bone\", \"offset\" }");
                        near = ctx.Bones.Find(Convert.ToString(t["bone"]));
                        for (int i = near; i >= 0; i = ctx.Skeleton.parentIndices[i])
                            if (i == root) throw new CliError("target bone " + ctx.Bones.Name(near) + " moves with the limb itself");
                        at = t.ContainsKey("offset") ? Json.AsVector3(t["offset"], "offset") : Vector3.Zero;
                    }
                    Vector3? pole = op.Has("pole") ? Json.AsVector3(op.Need("pole"), "pole") : (Vector3?)null;
                    if (pole.HasValue && pole.Value.LengthSquared() < 1e-8f) throw new CliError("\"pole\" must not be zero");
                    float weight = op.Has("weight") ? Json.AsFloat(op.Need("weight"), "weight") : 1f;
                    if (weight < 0f || weight > 1f) throw new CliError("\"weight\" must be 0..1");
                    bool keep = op.Bool("keep_rotation", true);
                    op.Frames(anim, out from, out to);
                    int blendIn = op.Int("blend_in", 0), blendOut = op.Int("blend_out", 0);
                    int missed = 0;
                    float error = 0f, moved = 0f;
                    for (int f = from; f <= to; f++)
                    {
                        float w = AnimOps.BlendWeight(f, from, to, blendIn, blendOut) * weight;
                        if (w <= 0f) continue;
                        var frame = new PoseFrame(ctx.Skeleton, anim.pose[f]);
                        Vector3 goal = near < 0 ? at : frame.Joint(near) + at;
                        LimbOps.IkResult r = LimbOps.Solve(frame, bone, Vector3.Lerp(frame.Joint(bone), goal, w), pole, keep);
                        if (!r.Reached) missed++;
                        error = Math.Max(error, r.Error);
                        moved = Math.Max(moved, r.Moved);
                    }
                    var o = new JObj { { "op", "ik" }, { "bone", ctx.Bones.Name(bone) }, { "frames", Range(from, to) },
                        { "reached", missed == 0 }, { "error", Json.N(error, 2) }, { "max_moved", Json.N(moved, 1) } };
                    if (missed > 0)
                        o["note"] = missed + " frame(s) out of reach: the limb is stretched toward the target (or folded, when it is too near)";
                    return o;
                }

                case "seat":
                {
                    ContactOps.Seat seat = LoadSeat(ctx, op, baseDir);
                    if (seat == null) throw new CliError("\"ref\" is required (a sitting animation)");
                    float tol = op.Has("thigh_tol") ? Json.AsFloat(op.Need("thigh_tol"), "thigh_tol") : 5f;
                    if (tol < 0f) throw new CliError("\"thigh_tol\" must not be negative");
                    bool thighs = op.Bool("thighs", true);
                    op.Frames(anim, out from, out to);
                    ContactOps.SeatResult r = ContactOps.SitOn(anim, ctx.Skeleton, from, to, seat, thighs, tol);
                    var o = new JObj { { "op", "seat" }, { "frames", Range(from, to) }, { "ref_kind", seat.Kind },
                        { "pelvis_z", Pair(r.PelvisBefore, r.PelvisAfter) }, { "moved_by", Json.N(r.MovedBy, 1) } };
                    foreach (ContactOps.ThighResult t in r.Thighs)
                        o[t.Side + " thigh"] = new JObj { { "pitch_deg", Pair(t.PitchBefore, t.PitchAfter) }, { "ref_pitch_deg", Json.N(t.RefPitch, 1) } };
                    if (seat.Kind == "standing")
                        o["note"] = "the reference is not sitting (pelvis at " + seat.Pelvis.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "): nothing was changed";
                    return o;
                }

                case "floor":
                {
                    ContactOps.Seat seat = LoadSeat(ctx, op, baseDir);
                    var s = new ContactOps.FloorSettings { Reference = seat };
                    if (op.Has("z")) s.Z = Json.AsFloat(op.Need("z"), "z");
                    if (op.Has("hand")) s.Hand = Json.AsFloat(op.Need("hand"), "hand");
                    object ankle = op.Raw("ankle");
                    if (ankle is string)
                    {
                        string how = ((string)ankle).ToLowerInvariant();
                        if (how != "ref" && how != "sole") throw new CliError("\"ankle\" must be a height, \"ref\" or \"sole\"");
                        if (how == "ref" && seat == null) throw new CliError("\"ankle\": \"ref\" needs \"ref\"");
                        if (how == "ref") s.Ankle = seat.Ankle;
                    }
                    else if (ankle != null) s.Ankle = Json.AsFloat(ankle, "ankle");
                    else if (seat != null) s.Ankle = seat.Ankle;
                    s.RaiseBody = op.Bool("raise_body", false);
                    op.Frames(anim, out from, out to);
                    ContactOps.FloorResult r = ContactOps.Floor(anim, ctx.Skeleton, from, to, s);
                    var o = new JObj { { "op", "floor" }, { "frames", Range(from, to) }, { "kind", r.Kind } };
                    if (r.BodyRaised > 0f) o["body_raised"] = Json.N(r.BodyRaised, 1);
                    bool any = r.BodyRaised > 0f;
                    foreach (ContactOps.LimbResult l in r.Limbs)
                    {
                        if (l.Frames == 0 && l.Note == null) continue;
                        any = true;
                        var j = new JObj { { "frames_changed", l.Frames } };
                        if (l.Frames > 0) j["lowest_z"] = Pair(l.LowestBefore, l.LowestAfter);
                        if (l.Note != null) j["note"] = l.Note;
                        o[l.Name] = j;
                    }
                    if (r.Note != null) o["note"] = r.Note;
                    else if (!any) o["note"] = "nothing under the floor";
                    return o;
                }

                case "copy_pose":
                {
                    string src = op.Str("file", null);
                    hkaAnimation source = src == null ? anim : ctx.Load(Path.Combine(baseDir, src));
                    int sf = op.Int("from", -1);
                    AnimOps.CheckFrame(source, sf, "from");
                    object toSpec = op.Need("to");
                    Args.ParseFrames(Convert.ToString(toSpec, System.Globalization.CultureInfo.InvariantCulture), anim.pose.Length - 1, out from, out to);
                    List<int> tracks = Tracks(ctx, anim, op.Raw("bones"));
                    if (source.numTransforms < anim.numTransforms)
                        tracks = tracks.Where(i => i < source.numTransforms).ToList();
                    hkaPose pose = AnimOps.ClonePose(source.pose[sf]);
                    for (int f = from; f <= to; f++)
                        foreach (int i in tracks)
                            anim.pose[f].transforms[i] = new Transform(pose.transforms[i]);
                    return new JObj { { "op", "copy_pose" }, { "from", (src ?? "this") + " #" + sf }, { "to", Range(from, to) }, { "bones", tracks.Count } };
                }

                case "additive":
                {
                    string src = Convert.ToString(op.Need("file"));
                    hkaAnimation source = ctx.Load(Path.Combine(baseDir, src));
                    int refFrame = op.Int("ref", 0);
                    float weight = op.Has("weight") ? Json.AsFloat(op.Need("weight"), "weight") : 1f;
                    bool match = op.Bool("match_length", true);
                    List<int> tracks = Tracks(ctx, anim, op.Raw("bones"));
                    object ex = op.Raw("exclude");
                    if (ex != null)
                    {
                        var skip = new HashSet<int>(Tracks(ctx, anim, ex));
                        tracks = tracks.Where(i => !skip.Contains(i)).ToList();
                    }
                    int before = anim.pose.Length;
                    tracks = AnimOps.Additive(anim, source, refFrame, tracks, weight, match);
                    return new JObj { { "op", "additive" }, { "file", src }, { "ref", refFrame }, { "weight", Json.N(weight, 3) },
                                      { "bones", tracks.Count }, { "frames", before == anim.pose.Length ? (object)anim.pose.Length : before + " -> " + anim.pose.Length },
                                      { "duration_s", Json.N(anim.duration, 4) } };
                }

                case "speed":
                {
                    op.Frames(anim, out from, out to);
                    if (from >= to) throw new CliError("\"frames\" must cover at least 2 frames");
                    int span = to - from, newSpan;
                    float dt = ctx.FrameTime(anim);
                    int given = (op.Has("factor") ? 1 : 0) + (op.Has("seconds") ? 1 : 0) + (op.Has("to_frames") ? 1 : 0);
                    if (given != 1) throw new CliError("give one of \"factor\", \"seconds\", \"to_frames\"");
                    if (op.Has("factor"))
                    {
                        float factor = Json.AsFloat(op.Need("factor"), "factor");
                        if (!(factor > 0)) throw new CliError("\"factor\" must be positive");
                        newSpan = (int)Math.Round(span / factor);
                    }
                    else if (op.Has("seconds"))
                    {
                        float seconds = Json.AsFloat(op.Need("seconds"), "seconds");
                        if (!(seconds > 0)) throw new CliError("\"seconds\" must be positive");
                        newSpan = (int)Math.Round(seconds / dt);
                    }
                    else
                        newSpan = op.Int("to_frames", 0) - 1;
                    if (newSpan < 1) throw new CliError("too fast: the range would shrink below 2 frames");
                    int before = anim.pose.Length;
                    AnimOps.Resample(anim, from, to, newSpan);
                    return new JObj { { "op", "speed" }, { "frames", Range(from, to) + " -> " + Range(from, from + newSpan) },
                                      { "factor", Json.N((double)span / newSpan, 3) }, { "now_frames", before + " -> " + anim.pose.Length },
                                      { "duration_s", Json.N(anim.duration, 4) } };
                }

                case "crossfade":
                {
                    string src = Convert.ToString(op.Need("file"));
                    hkaAnimation next = ctx.Load(Path.Combine(baseDir, src));
                    if (next.pose.Length < 1) throw new CliError(src + " has no frames");
                    int nFrom, nTo;
                    object spec = op.Raw("frames");
                    Args.ParseFrames(spec == null ? "all" : Convert.ToString(spec, System.Globalization.CultureInfo.InvariantCulture),
                        next.pose.Length - 1, out nFrom, out nTo);
                    int last = anim.pose.Length - 1;
                    int blend = op.Int("blend", Math.Min(10, Math.Min(last, nTo - nFrom)));
                    int at = op.Int("at", Math.Max(0, last - blend));
                    bool ease = op.Bool("ease", true);
                    int before = anim.pose.Length;
                    AnimOps.CrossfadeResult r = AnimOps.Crossfade(anim, next, at, nFrom, nTo, blend, ease);
                    var o = new JObj { { "op", "crossfade" }, { "file", src }, { "next_frames", Range(nFrom, nTo) }, { "at", at }, { "blend", blend },
                                       { "blend_frames", Range(at, at + blend) }, { "now_frames", before + " -> " + r.Length },
                                       { "duration_s", Json.N(anim.duration, 4) },
                                       { "annotations", r.AnnotationsKept + " kept, " + r.AnnotationsAdded + " from " + src } };
                    if (r.Resampled) o["resampled"] = "the next animation had another frame rate and was resampled to this one";
                    if (r.HeldTracks > 0) o["held_tracks"] = r.HeldTracks + " tracks the next animation does not have keep this animation's pose";
                    if (r.IgnoredTracks > 0) o["ignored_tracks"] = r.IgnoredTracks + " extra tracks of the next animation were ignored";
                    return o;
                }

                case "mirror":
                {
                    op.Frames(anim, out from, out to);
                    bool whole = from == 0 && to == anim.pose.Length - 1;
                    bool events = op.Bool("annotations", whole);
                    bool motion = op.Bool("root_motion", whole);
                    List<int> kept = AnimOps.Mirror(anim, ctx.Skeleton, from, to);
                    var o = new JObj { { "op", "mirror" }, { "frames", Range(from, to) } };
                    if (kept.Count > 0) o["not_mirrored"] = kept.Select(i => (object)ctx.Bones.Name(i)).ToList();
                    if (events) o["annotations_swapped"] = AnimOps.MirrorAnnotations(anim);
                    if (anim.hasExtractedMotion)
                        o["root_motion"] = !motion ? "kept" : AnimOps.MirrorMotion(anim) ? "mirrored" : "kept (up axis is not Z)";
                    if (anim.numTransforms > ctx.Bones.Count)
                        o["note"] = "tracks " + ctx.Bones.Count + ".." + (anim.numTransforms - 1) + " have no skeleton bone and were not mirrored";
                    return o;
                }

                case "loop":
                {
                    int last = anim.pose.Length - 1;
                    if (last < 1) throw new CliError("a loop needs at least 2 frames");
                    bool split = op.Bool("split", false);
                    int blend = op.Int("blend", Math.Max(1, Math.Min(split ? last / 2 : last, (int)Math.Round(last / 4.0))));
                    List<int> tracks = Tracks(ctx, anim, op.Raw("bones"));
                    object ex = op.Raw("exclude");
                    if (ex != null)
                    {
                        var skip = new HashSet<int>(Tracks(ctx, anim, ex));
                        tracks = tracks.Where(i => !skip.Contains(i)).ToList();
                    }
                    AnimOps.Gap before = AnimOps.LoopGap(anim, tracks);
                    AnimOps.MakeLoop(anim, blend, tracks, split);
                    AnimOps.Gap after = AnimOps.LoopGap(anim, tracks);
                    return new JObj { { "op", "loop" }, { "blend", blend }, { "split", split },
                                      { "changed", split ? Range(0, blend - 1) + ", " + Range(last - blend + 1, last) : Range(last - blend + 1, last) },
                                      { "bones", tracks.Count }, { "gap_before", GapJson(ctx, before) }, { "gap_after", GapJson(ctx, after) } };
                }

                case "tween":
                {
                    int a = op.Int("from", -1), b = op.Int("to", -1);
                    bool ease = op.Bool("ease", true);
                    List<int> tracks = Tracks(ctx, anim, op.Raw("bones"));
                    AnimOps.Tween(anim, a, b, tracks, ease);
                    return new JObj { { "op", "tween" }, { "frames", Range(a, b) }, { "ease", ease }, { "bones", tracks.Count } };
                }

                case "delete":
                {
                    op.Frames(anim, out from, out to, null);
                    if (!AnimOps.DeleteRange(anim, from, to))
                        throw new CliError("cannot delete every frame");
                    return new JObj { { "op", "delete" }, { "frames", Range(from, to) }, { "now_frames", anim.pose.Length } };
                }

                case "insert":
                {
                    string src = op.Str("file", null);
                    hkaAnimation source = src == null ? anim : ctx.Load(Path.Combine(baseDir, src));
                    int after = op.Int("after", -2);
                    if (after == -2) throw new CliError("\"after\" is required (-1 = at the start)");
                    op.Frames(source, out from, out to);
                    AnimOps.InsertClip(anim, AnimOps.ExtractClip(source, from, to), after);
                    return new JObj { { "op", "insert" }, { "from", (src ?? "this") + " " + Range(from, to) }, { "after", after }, { "now_frames", anim.pose.Length } };
                }

                case "duration":
                {
                    if (op.Has("seconds"))
                        anim.duration = Json.AsFloat(op.Need("seconds"), "seconds");
                    else if (op.Has("fps"))
                        anim.duration = (anim.pose.Length - 1) / Json.AsFloat(op.Need("fps"), "fps");
                    else
                        throw new CliError("give \"seconds\" or \"fps\"");
                    if (!(anim.duration > 0)) throw new CliError("duration must be positive");
                    return new JObj { { "op", "duration" }, { "duration_s", Json.N(anim.duration, 4) } };
                }

                default:
                    throw new CliError("unknown op (rotate, aim, ik, seat, floor, finger_limit, finger_floor, move, set, copy_pose, additive, crossfade, mirror, loop, speed, tween, delete, insert, duration)");
            }
        }

        static string TrackName(Context ctx, int i)
        {
            return i < 0 ? null : i < ctx.Bones.Count ? ctx.Bones.Name(i) : "track " + i;
        }

        /// The first-to-last frame difference as JSON (also used by info).
        public static JObj GapJson(Context ctx, AnimOps.Gap gap)
        {
            return new JObj { { "deg", Json.N(gap.Degrees, 2) }, { "deg_bone", TrackName(ctx, gap.DegreesTrack) },
                              { "move", Json.N(gap.Distance, 3) }, { "move_bone", TrackName(ctx, gap.DistanceTrack) } };
        }
    }
}
