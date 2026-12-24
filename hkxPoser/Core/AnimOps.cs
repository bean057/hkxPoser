using System;
using System.Collections.Generic;
using SharpDX;

namespace hkxPoser
{
    /// Animation edits on hkaAnimation data. No UI; shared by the editor (Viewer) and the CLI.
    /// Track i of a pose is bone i of the skeleton. Frame numbers are 0-based and inclusive.
    public static class AnimOps
    {
        /// Smoothstep ease in/out (the editor calls it "Bezier").
        public static float Ease(float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return t * t * (3f - 2f * t);
        }

        public static void CheckFrame(hkaAnimation anim, int frame, string what)
        {
            if (frame < 0 || frame >= anim.pose.Length)
                throw new ArgumentException(string.Format("{0} = {1} is outside 0..{2}", what, frame, anim.pose.Length - 1));
        }

        public static hkaPose ClonePose(hkaPose pose)
        {
            var copy = new hkaPose();
            copy.time = pose.time;
            copy.transforms = new Transform[pose.transforms.Length];
            for (int i = 0; i < pose.transforms.Length; i++)
                copy.transforms[i] = new Transform(pose.transforms[i]);
            copy.floats = (float[])pose.floats.Clone();
            return copy;
        }

        /// Copy of the animation whose frames can be edited without touching the original.
        /// Annotations and extracted motion are shared (no edit changes them).
        public static hkaAnimation CloneAnimation(hkaAnimation anim)
        {
            var copy = new hkaAnimation();
            copy.numOriginalFrames = anim.numOriginalFrames;
            copy.duration = anim.duration;
            copy.pose = new hkaPose[anim.pose.Length];
            for (int f = 0; f < anim.pose.Length; f++)
                copy.pose[f] = ClonePose(anim.pose[f]);
            copy.annotations = anim.annotations;
            copy.defaultMotion = anim.defaultMotion;
            return copy;
        }

        /// Applies bone patches (editor offsets) to frames from..to.
        public static void Bake(hkaAnimation anim, Transform[] patches, int from, int to)
        {
            for (int f = Math.Max(0, from); f <= Math.Min(to, anim.pose.Length - 1); f++)
            {
                Transform[] tr = anim.pose[f].transforms;
                int n = Math.Min(patches.Length, tr.Length);
                for (int i = 0; i < n; i++)
                    if (!patches[i].IsIdentityPatch)
                        tr[i] = Transform.Compose(tr[i], patches[i]);
            }
        }

        /// Rebuilds frames from+1..to-1 by interpolating pose[from] -> pose[to] for the given tracks
        /// (null = all tracks). ease = smoothstep, otherwise linear.
        public static void Tween(hkaAnimation anim, int from, int to, IEnumerable<int> tracks, bool ease)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            if (from >= to)
                throw new ArgumentException("from must be before to");
            if (tracks == null)
                tracks = AllTracks(anim);

            foreach (int i in tracks)
            {
                Transform a = anim.pose[from].transforms[i];
                Transform b = anim.pose[to].transforms[i];
                for (int f = from + 1; f < to; f++)
                {
                    float ratio = (float)(f - from) / (to - from);
                    if (ease)
                        ratio = Ease(ratio);
                    anim.pose[f].transforms[i] = new Transform(
                        Vector3.Lerp(a.translation, b.translation, ratio),
                        Quaternion.Slerp(a.rotation, b.rotation, ratio), 1.0f);
                }
            }
        }

        /// The editor's Inbetween: frame `to` and everything after it get the patches (Hold Offset),
        /// and the patched bones are tweened from frame `from` to the new `to` pose.
        public static void Inbetween(hkaAnimation anim, Transform[] patches, int from, int to, bool ease)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            if (from >= to)
                throw new ArgumentException("from must be before to");

            var patched = new List<int>();
            for (int i = 0; i < Math.Min(patches.Length, anim.numTransforms); i++)
                if (!patches[i].IsIdentityPatch)
                    patched.Add(i);

            Bake(anim, patches, to, anim.pose.Length - 1);
            Tween(anim, from, to, patched, ease);
        }

        /// Removes frames from..to and keeps the time per frame. Returns false if nothing would remain.
        public static bool DeleteRange(hkaAnimation anim, int from, int to)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            if (from > to)
                throw new ArgumentException("from must not be after to");
            int length = anim.pose.Length - (to - from + 1);
            if (length < 1)
                return false;

            var poses = new hkaPose[length];
            Array.Copy(anim.pose, 0, poses, 0, from);
            Array.Copy(anim.pose, to + 1, poses, from, anim.pose.Length - to - 1);
            anim.duration = anim.duration * ((float)length / anim.pose.Length);
            anim.pose = poses;
            anim.numOriginalFrames = length;
            return true;
        }

        /// Copies frames from..to (deep copy).
        public static hkaPose[] ExtractClip(hkaAnimation anim, int from, int to)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            if (from > to)
                throw new ArgumentException("from must not be after to");
            var clip = new hkaPose[to - from + 1];
            for (int f = from; f <= to; f++)
                clip[f - from] = ClonePose(anim.pose[f]);
            return clip;
        }

        /// Inserts clip after frame `after` (-1 = at the start). Time per frame is kept.
        public static void InsertClip(hkaAnimation anim, hkaPose[] clip, int after)
        {
            if (after < -1 || after >= anim.pose.Length)
                throw new ArgumentException(string.Format("after frame {0} is outside -1..{1}", after, anim.pose.Length - 1));
            if (clip.Length == 0)
                return;
            if (clip[0].transforms.Length != anim.numTransforms || clip[0].floats.Length != anim.numFloats)
                throw new ArgumentException(string.Format(
                    "The clip has {0} bone tracks / {1} float tracks, but this animation has {2} / {3}.",
                    clip[0].transforms.Length, clip[0].floats.Length, anim.numTransforms, anim.numFloats));

            int orgLength = anim.pose.Length;
            var poses = new hkaPose[orgLength + clip.Length];
            Array.Copy(anim.pose, 0, poses, 0, after + 1);
            Array.Copy(clip, 0, poses, after + 1, clip.Length);
            Array.Copy(anim.pose, after + 1, poses, after + 1 + clip.Length, orgLength - after - 1);
            anim.pose = poses;
            anim.numOriginalFrames = poses.Length;
            anim.duration = anim.duration * (float)poses.Length / orgLength;
        }

        /// Makes the animation as long as `source` (frame count, frame times, duration): each new frame is
        /// a copy of the nearest old frame at the same relative position. Meant for a static pose that is
        /// about to get a motion layer.
        public static void MatchLength(hkaAnimation anim, hkaAnimation source)
        {
            int n = source.pose.Length, m = anim.pose.Length;
            var poses = new hkaPose[n];
            for (int f = 0; f < n; f++)
            {
                int g = n == 1 ? 0 : (int)Math.Round((double)f * (m - 1) / (n - 1));
                poses[f] = ClonePose(anim.pose[g]);
                poses[f].time = source.pose[f].time;
            }
            anim.pose = poses;
            anim.numOriginalFrames = n;
            anim.duration = source.duration;
        }

        /// Additive layer: adds the motion of `source` relative to its frame refFrame on top of this
        /// animation, in each bone's own axes: rotation = pose * inv(ref) * source[f], translation =
        /// pose.t + (source.t[f] - ref.t), scaled by weight. A bone that matches source's ref frame
        /// therefore plays exactly like source. Source frames wrap around (loop) when this animation
        /// is longer. Only tracks both animations have are touched.
        public static void AddLayer(hkaAnimation anim, hkaAnimation source, int refFrame, IEnumerable<int> tracks, float weight)
        {
            CheckFrame(source, refFrame, "ref");
            if (tracks == null)
                tracks = AllTracks(anim);
            Transform[] reference = source.pose[refFrame].transforms;
            for (int f = 0; f < anim.pose.Length; f++)
            {
                Transform[] src = source.pose[f % source.pose.Length].transforms;
                Transform[] tr = anim.pose[f].transforms;
                foreach (int i in tracks)
                {
                    if (i >= tr.Length || i >= src.Length)
                        continue;
                    Quaternion d = Quaternion.Invert(reference[i].rotation) * src[i].rotation;
                    d.Normalize();
                    if (weight != 1f)
                        d = Quaternion.Slerp(Quaternion.Identity, d, weight);
                    tr[i].rotation = Quaternion.Normalize(tr[i].rotation * d);
                    tr[i].translation += (src[i].translation - reference[i].translation) * weight;
                }
            }
        }

        /// The "additive" edit (CLI op and the editor's Layer > Add Additive Layer): with matchLength
        /// the animation first takes source's frame count and duration (holding its own frames), then
        /// AddLayer. Tracks the source does not have are skipped. Returns the tracks that were changed.
        public static List<int> Additive(hkaAnimation anim, hkaAnimation source, int refFrame, IEnumerable<int> tracks,
            float weight, bool matchLength)
        {
            CheckFrame(source, refFrame, "ref");
            var used = new List<int>();
            foreach (int i in tracks ?? AllTracks(anim))
                if (i < anim.numTransforms && i < source.numTransforms)
                    used.Add(i);
            if (matchLength && anim.pose.Length != source.pose.Length)
                MatchLength(anim, source);
            AddLayer(anim, source, refFrame, used, weight);
            return used;
        }

        /// Largest difference between the first and the last frame over the given tracks (null = all):
        /// the jump a looping animation shows when it wraps around. Havok plays the last frame at
        /// t = duration and then continues from frame 0, so a seamless loop has last frame = first frame.
        public class Gap
        {
            public float Degrees;      // largest rotation difference
            public int DegreesTrack = -1;
            public float Distance;     // largest local translation difference
            public int DistanceTrack = -1;
        }

        public static Gap LoopGap(hkaAnimation anim, IEnumerable<int> tracks)
        {
            var gap = new Gap();
            Transform[] a = anim.pose[0].transforms, b = anim.pose[anim.pose.Length - 1].transforms;
            foreach (int i in tracks ?? AllTracks(anim))
            {
                Quaternion d = Quaternion.Invert(a[i].rotation) * b[i].rotation;
                d.Normalize();
                float deg = (float)(2.0 * Math.Acos(Math.Min(1.0, Math.Abs((double)d.W))) * 180.0 / Math.PI);
                float dist = Vector3.Distance(a[i].translation, b[i].translation);
                if (deg > gap.Degrees) { gap.Degrees = deg; gap.DegreesTrack = i; }
                if (dist > gap.Distance) { gap.Distance = dist; gap.DistanceTrack = i; }
            }
            return gap;
        }

        /// Makes the animation loop seamlessly: afterwards the last frame equals the first one (see LoopGap).
        /// The gap is added as an offset on top of the motion, faded in with ease in/out over the last
        /// `blend` frames (weight 0 at frame last-blend, 1 at the last frame), so the motion underneath
        /// is kept. With split the gap is shared: the end moves half way and frames 0..blend-1 move the
        /// other half (fading out), so neither end changes as much; frame 0 then changes too.
        /// Only the given tracks (null = all) are matched; float tracks are always matched.
        public static void MakeLoop(hkaAnimation anim, int blend, IEnumerable<int> tracks, bool split)
        {
            int last = anim.pose.Length - 1;
            if (last < 1)
                throw new ArgumentException("a loop needs at least 2 frames");
            int max = split ? last / 2 : last;
            if (blend < 1 || blend > max)
                throw new ArgumentException(string.Format("blend = {0} is outside 1..{1}{2}", blend, max,
                    split ? " (with split, the start and the end blends must not overlap)" : ""));

            var list = new List<int>(tracks ?? AllTracks(anim));
            hkaPose first = ClonePose(anim.pose[0]), end = ClonePose(anim.pose[last]);

            // Target for both ends, per track.
            var target = new Transform[anim.numTransforms];
            foreach (int i in list)
            {
                Transform a = first.transforms[i], b = end.transforms[i];
                target[i] = split
                    ? new Transform(Vector3.Lerp(b.translation, a.translation, 0.5f),
                                    Quaternion.Normalize(Quaternion.Slerp(b.rotation, a.rotation, 0.5f)), b.scale)
                    : new Transform(a);
            }
            var floatTarget = new float[first.floats.Length];
            for (int k = 0; k < floatTarget.Length; k++)
                floatTarget[k] = split ? (first.floats[k] + end.floats[k]) * 0.5f : first.floats[k];

            Shift(anim, end, target, floatTarget, list, last - blend + 1, last, f => Ease((float)(f - (last - blend)) / blend));
            if (split)
                Shift(anim, first, target, floatTarget, list, 0, blend - 1, f => Ease((float)(blend - f) / blend));
        }

        /// Frames from..to get weight(f) of the offset that takes `basis` to `target` (weight 1 = exactly target).
        static void Shift(hkaAnimation anim, hkaPose basis, Transform[] target, float[] floatTarget, List<int> tracks,
            int from, int to, Func<int, float> weight)
        {
            for (int f = from; f <= to; f++)
            {
                float w = weight(f);
                Transform[] tr = anim.pose[f].transforms;
                float[] fl = anim.pose[f].floats;
                foreach (int i in tracks)
                {
                    if (w >= 1f)
                    {
                        tr[i] = new Transform(target[i]);
                        continue;
                    }
                    Quaternion d = Quaternion.Invert(basis.transforms[i].rotation) * target[i].rotation;
                    d.Normalize();
                    tr[i].rotation = Quaternion.Normalize(tr[i].rotation * Quaternion.Slerp(Quaternion.Identity, d, w));
                    tr[i].translation += (target[i].translation - basis.transforms[i].translation) * w;
                }
                for (int k = 0; k < fl.Length; k++)
                    fl[k] = w >= 1f ? floatTarget[k] : fl[k] + (floatTarget[k] - basis.floats[k]) * w;
            }
        }

        // ---------------- speed (resample) ----------------

        /// Pose at a fractional frame position: bones slerp/lerp between the two nearest frames, floats lerp.
        public static hkaPose SamplePose(hkaAnimation anim, double position)
        {
            int last = anim.pose.Length - 1;
            position = Math.Max(0, Math.Min(last, position));
            int a = (int)Math.Floor(position);
            int b = Math.Min(a + 1, last);
            float u = (float)(position - a);
            if (u < 1e-6f || a == b)
                return ClonePose(anim.pose[a]);
            if (u > 1f - 1e-6f)
                return ClonePose(anim.pose[b]);
            hkaPose pa = anim.pose[a], pb = anim.pose[b];
            var p = new hkaPose();
            p.transforms = new Transform[pa.transforms.Length];
            for (int i = 0; i < p.transforms.Length; i++)
            {
                Transform ta = pa.transforms[i], tb = pb.transforms[i];
                p.transforms[i] = new Transform(Vector3.Lerp(ta.translation, tb.translation, u),
                    Quaternion.Normalize(Quaternion.Slerp(ta.rotation, tb.rotation, u)), ta.scale + (tb.scale - ta.scale) * u);
            }
            p.floats = new float[pa.floats.Length];
            for (int k = 0; k < p.floats.Length; k++)
                p.floats[k] = pa.floats[k] + (pb.floats[k] - pa.floats[k]) * u;
            return p;
        }

        /// Speed change: frames from..to (from < to) are resampled to newSpan frame steps (from..from+newSpan),
        /// keeping the frame rate, so that part plays (to-from)/newSpan times as fast. Frames outside the
        /// range are kept and the ones after it move. The range's end frames are kept exactly. Annotation
        /// times and extracted root motion follow the new timing. Frame times are rewritten as f * dt.
        public static void Resample(hkaAnimation anim, int from, int to, int newSpan)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            if (from >= to)
                throw new ArgumentException("the range needs at least 2 frames");
            if (newSpan < 1)
                throw new ArgumentException("the range must keep at least 2 frames");
            int oldLength = anim.pose.Length, span = to - from;
            float dt = anim.duration > 0 ? anim.duration / (oldLength - 1) : 1f / 30f;

            // new frame position -> old frame position (piecewise linear)
            Func<double, double> oldPos = g =>
                g <= from ? g : g >= from + newSpan ? g - newSpan + span : from + (g - from) * span / (double)newSpan;
            // old frame position -> new frame position
            Func<double, double> newPos = f =>
                f <= from ? f : f >= to ? f + newSpan - span : from + (f - from) * newSpan / (double)span;

            int newLength = oldLength + newSpan - span;
            var poses = new hkaPose[newLength];
            for (int g = 0; g < newLength; g++)
            {
                double s = oldPos(g);
                poses[g] = (g <= from || g >= from + newSpan) ? ClonePose(anim.pose[(int)Math.Round(s)]) : SamplePose(anim, s);
                poses[g].time = g * dt;
            }

            var annotations = new Annotation[anim.annotations.Length];
            for (int a = 0; a < annotations.Length; a++)
                annotations[a] = new Annotation { time = (float)(newPos(anim.annotations[a].time / dt) * dt), text = anim.annotations[a].text };

            hkaDefaultMotion m = anim.defaultMotion;
            if (m != null && m.referenceFrameSamples != null && m.referenceFrameSamples.Length > 1)
            {
                // Samples are spread evenly over the motion's duration; sample the old motion at the old time.
                Vector4[] old = m.referenceFrameSamples;
                float oldDur = m.duration > 0 ? m.duration : anim.duration;
                float newDur = oldDur * (newLength - 1) / (oldLength - 1);
                int count = Math.Max(2, (int)Math.Round((old.Length - 1) * (double)(newLength - 1) / (oldLength - 1)) + 1);
                var samples = new Vector4[count];
                for (int s = 0; s < count; s++)
                {
                    double t = newDur * s / (count - 1);                       // new time
                    double ot = oldPos(t / dt) * dt;                            // old time
                    double x = Math.Max(0, Math.Min(old.Length - 1, ot / oldDur * (old.Length - 1)));
                    int i0 = (int)Math.Floor(x), i1 = Math.Min(i0 + 1, old.Length - 1);
                    samples[s] = Vector4.Lerp(old[i0], old[i1], (float)(x - i0));
                }
                anim.defaultMotion = new hkaDefaultMotion { up = m.up, forward = m.forward, duration = newDur, referenceFrameSamples = samples };
            }

            anim.pose = poses;
            anim.annotations = annotations;
            anim.numOriginalFrames = newLength;
            anim.duration = dt * (newLength - 1);
        }

        // ---------------- crossfade ----------------

        public class CrossfadeResult
        {
            public int Length;              // frames in the result
            public int HeldTracks;          // tracks `next` does not have (kept at this animation's pose)
            public int IgnoredTracks;       // tracks only `next` has
            public bool Resampled;          // `next` had another frame rate and was resampled
            public int AnnotationsKept, AnnotationsAdded;
        }

        /// Joins `next` (its frames nextFrom..nextTo) after this animation with a crossfade: frames at..at+blend
        /// of this animation are blended into frames nextFrom..nextFrom+blend of `next` (weight 0 -> 1, ease in/out
        /// or linear), frames of this animation after the blend are dropped, and the rest of `next` follows.
        /// Past this animation's last frame its last frame is held. blend = 0 is a hard cut at frame `at`.
        /// Result: frames 0..at-1 of this, blend+1 blended frames, then next[nextFrom+blend+1..nextTo]; length
        /// at + (nextTo - nextFrom) + 1, at this animation's frame rate (`next` is resampled if its rate differs).
        /// Annotations: this animation's before the middle of the blend, next's from the middle on (moved).
        /// Neither animation may have extracted root motion.
        public static CrossfadeResult Crossfade(hkaAnimation anim, hkaAnimation next, int at, int nextFrom, int nextTo, int blend, bool ease)
        {
            if (anim.hasExtractedMotion || next.hasExtractedMotion)
                throw new ArgumentException("animations with extracted root motion cannot be joined yet");
            CheckFrame(anim, at, "at");
            CheckFrame(next, nextFrom, "next from");
            CheckFrame(next, nextTo, "next to");
            if (nextFrom > nextTo)
                throw new ArgumentException("next from must not be after next to");
            if (blend < 0)
                throw new ArgumentException("blend must not be negative");

            var result = new CrossfadeResult();
            int last = anim.pose.Length - 1;
            float dt = anim.duration > 0 && last > 0 ? anim.duration / last : 1f / 30f;

            // Bring `next` to this frame rate.
            int nextLast = next.pose.Length - 1;
            float nextDt = next.duration > 0 && nextLast > 0 ? next.duration / nextLast : dt;
            if (nextLast > 0 && Math.Abs(nextDt - dt) > dt * 0.01f)
            {
                next = CloneAnimation(next);
                int span = Math.Max(1, (int)Math.Round(nextLast * nextDt / dt));
                Resample(next, 0, nextLast, span);
                nextFrom = (int)Math.Round(nextFrom * (double)span / nextLast);
                nextTo = (int)Math.Round(nextTo * (double)span / nextLast);
                nextDt = dt;
                result.Resampled = true;
            }
            if (nextFrom + blend > nextTo)
                throw new ArgumentException(string.Format("blend = {0} is longer than the part of the next animation ({1} frame steps)",
                    blend, nextTo - nextFrom));

            int tracks = anim.numTransforms, shared = Math.Min(tracks, next.numTransforms);
            int floats = anim.numFloats;
            bool sameFloats = next.numFloats == floats;
            result.HeldTracks = tracks - shared;
            result.IgnoredTracks = Math.Max(0, next.numTransforms - tracks);
            hkaPose hold = anim.pose[Math.Min(at + blend, last)];

            int length = at + (nextTo - nextFrom) + 1;
            var poses = new hkaPose[length];
            for (int g = 0; g < length; g++)
            {
                hkaPose p;
                if (g < at)
                    p = ClonePose(anim.pose[g]);
                else
                {
                    int k = g - at;
                    hkaPose b = next.pose[nextFrom + k];
                    hkaPose a = k <= blend ? anim.pose[Math.Min(at + k, last)] : hold;
                    float w = k >= blend ? 1f : (float)k / blend;
                    if (ease && w < 1f) w = Ease(w);
                    p = new hkaPose { transforms = new Transform[tracks], floats = new float[floats] };
                    for (int i = 0; i < tracks; i++)
                    {
                        Transform ta = a.transforms[i];
                        if (i >= shared || w <= 0f) { p.transforms[i] = new Transform(ta); continue; }
                        Transform tb = b.transforms[i];
                        p.transforms[i] = w >= 1f ? new Transform(tb) : new Transform(
                            Vector3.Lerp(ta.translation, tb.translation, w),
                            Quaternion.Normalize(Quaternion.Slerp(ta.rotation, tb.rotation, w)), ta.scale + (tb.scale - ta.scale) * w);
                    }
                    for (int f = 0; f < floats; f++)
                        p.floats[f] = sameFloats ? a.floats[f] + (b.floats[f] - a.floats[f]) * w : a.floats[f];
                }
                p.time = g * dt;
                poses[g] = p;
            }

            // Annotations: whichever animation dominates at that point.
            double middle = blend / 2.0;
            var annotations = new List<Annotation>();
            foreach (Annotation a in anim.annotations)
                if (a.time / dt < at + middle - 1e-4)
                {
                    annotations.Add(new Annotation { time = a.time, text = a.text });
                    result.AnnotationsKept++;
                }
            foreach (Annotation a in next.annotations)
            {
                double f = a.time / nextDt;
                if (f >= nextFrom + middle - 1e-4 && f <= nextTo + 1e-4)
                {
                    annotations.Add(new Annotation { time = (float)((f - nextFrom + at) * dt), text = a.text });
                    result.AnnotationsAdded++;
                }
            }
            annotations.Sort((x, y) => x.time.CompareTo(y.time));

            anim.pose = poses;
            anim.annotations = annotations.ToArray();
            anim.numOriginalFrames = length;
            anim.duration = dt * (length - 1);
            result.Length = length;
            return result;
        }

        // ---------------- mirror ----------------

        /// Name parts that mark a side; the mirror partner of a bone is the bone whose name has them swapped.
        static readonly string[][] SidePairs =
        {
            new[] { " L ", " R " }, new[] { "[L", "[R" }, new[] { " LB ", " RB " }, new[] { " LT ", " RT " },
            new[] { "SkirtL", "SkirtR" }, new[] { "ObjectL", "ObjectR" }, new[] { "Left", "Right" },
        };

        public static string SwapSides(string text)
        {
            foreach (string[] p in SidePairs)
                text = text.Replace(p[0], "\u0001").Replace(p[1], p[0]).Replace("\u0001", p[1]);
            return text;
        }

        /// Bones that are left/right partners without a side in their names (left hand / right hand nodes).
        static readonly string[][] NamedPairs = { new[] { "Shield", "Weapon" } };

        /// Left/right partner of every skeleton bone (itself for centre bones), or -1 for a bone that cannot
        /// be mirrored because it and its partner do not hang from mirrored parents (Mirror leaves it as it is).
        public static int[] MirrorPartners(hkaSkeleton skeleton)
        {
            int n = skeleton.bones.Length;
            var byName = new Dictionary<string, int>();
            for (int i = 0; i < n; i++)
                byName[skeleton.bones[i].name] = i;
            var partner = new int[n];
            for (int i = 0; i < n; i++)
            {
                string name = skeleton.bones[i].name, other = SwapSides(name);
                foreach (string[] p in NamedPairs)
                    if (name == p[0]) other = p[1];
                    else if (name == p[1]) other = p[0];
                int j;
                partner[i] = byName.TryGetValue(other, out j) ? j : i;
            }
            for (bool changed = true; changed; )
            {
                changed = false;
                for (int i = 0; i < n; i++)
                {
                    if (partner[i] < 0) continue;
                    int p = skeleton.parentIndices[i], pj = skeleton.parentIndices[partner[i]];
                    if ((p < 0) != (pj < 0) || (p >= 0 && partner[p] != pj))
                    {
                        partner[i] = -1;
                        changed = true;
                    }
                }
            }
            return partner;
        }

        /// Rotation seen in a mirror across the character's YZ plane (X -> -X).
        static Quaternion MirrorRotation(Quaternion q)
        {
            return new Quaternion(q.X, -q.Y, -q.Z, q.W);
        }

        /// Mirrors frames from..to left <-> right across the character's YZ plane (X = the character's right):
        /// each bone takes its partner's motion, reflected. The bind pose is used to line up the partners' own
        /// axes, so the mirrored bind pose is the bind pose again. Tracks past the skeleton (e.g. XPMSE extras)
        /// and bones MirrorPartners cannot pair are left as they are. Mirroring twice gives the original back.
        /// Returns the tracks that were left as they are (skeleton bones only).
        public static List<int> Mirror(hkaAnimation anim, hkaSkeleton skeleton, int from, int to)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            int[] partner = MirrorPartners(skeleton);
            int n = Math.Min(anim.numTransforms, skeleton.bones.Length);
            var kept = new List<int>();
            for (int i = 0; i < n; i++)
                if (partner[i] < 0) kept.Add(i);

            // K[i]: from bone i's bind axes to its partner's mirrored bind axes (identity on a symmetric rig).
            Transform[] bind = WorldPose(skeleton, skeleton.referencePose);
            var k = new Quaternion[skeleton.bones.Length];
            for (int i = 0; i < k.Length; i++)
                k[i] = partner[i] < 0 ? Quaternion.Identity
                    : Quaternion.Normalize(Quaternion.Invert(bind[i].rotation) * MirrorRotation(bind[partner[i]].rotation));

            for (int f = from; f <= to; f++)
            {
                Transform[] local = LocalPose(skeleton, anim.pose[f]);
                Transform[] tr = anim.pose[f].transforms;
                for (int i = 0; i < n; i++)
                {
                    if (partner[i] < 0) continue;
                    Transform src = local[partner[i]];
                    int p = skeleton.parentIndices[i];
                    Quaternion kp = p < 0 ? Quaternion.Identity : k[p];
                    Vector3 t = new Vector3(-src.translation.X, src.translation.Y, src.translation.Z);
                    tr[i] = new Transform(Vector3.Transform(t, kp),
                        Quaternion.Normalize(kp * MirrorRotation(src.rotation) * Quaternion.Invert(k[i])), src.scale);
                }
            }
            return kept;
        }

        /// Mirrors the extracted root motion (x -> -x, turn angle -> -turn) when its up axis is Z.
        /// Returns false if there is none or it uses another up axis. A new sample array is made.
        public static bool MirrorMotion(hkaAnimation anim)
        {
            hkaDefaultMotion m = anim.defaultMotion;
            if (m == null || m.referenceFrameSamples == null || Math.Abs(m.up.Z) < 0.99f)
                return false;
            var samples = new Vector4[m.referenceFrameSamples.Length];
            for (int s = 0; s < samples.Length; s++)
            {
                Vector4 v = m.referenceFrameSamples[s];
                samples[s] = new Vector4(-v.X, v.Y, v.Z, -v.W);
            }
            anim.defaultMotion = new hkaDefaultMotion { up = m.up, forward = m.forward, duration = m.duration, referenceFrameSamples = samples };
            return true;
        }

        /// Annotation texts with Left/Right (and L/R bone names) swapped, e.g. FootLeft -> FootRight.
        /// Returns how many changed. A new array is made, so a shared annotation list is not touched.
        public static int MirrorAnnotations(hkaAnimation anim)
        {
            int changed = 0;
            var list = new Annotation[anim.annotations.Length];
            for (int a = 0; a < list.Length; a++)
            {
                list[a] = new Annotation { time = anim.annotations[a].time, text = SwapSides(anim.annotations[a].text) };
                if (list[a].text != anim.annotations[a].text) changed++;
            }
            anim.annotations = list;
            return changed;
        }

        /// patch scaled by weight w (0 = nothing, 1 = full).
        public static Transform WeightedPatch(Transform patch, float w)
        {
            var p = new Transform();
            p.translation = patch.translation * w;
            p.rotation = Quaternion.Slerp(Quaternion.Identity, patch.rotation, w);
            p.axisTranslation = patch.axisTranslation * w;
            p.axisRotation = Quaternion.Slerp(Quaternion.Identity, patch.axisRotation, w);
            return p;
        }

        /// Adds an offset (patch) to one track on frames from..to. The offset fades in over the first
        /// blendIn frames (weight 0 at `from`, 1 at from+blendIn) and out over the last blendOut frames,
        /// with ease in/out. The motion underneath is kept (Blend-in Offset).
        public static void ApplyOffset(hkaAnimation anim, int track, Transform patch, int from, int to, int blendIn, int blendOut)
        {
            CheckFrame(anim, from, "from");
            CheckFrame(anim, to, "to");
            for (int f = from; f <= to; f++)
            {
                float w = BlendWeight(f, from, to, blendIn, blendOut);
                if (w <= 0f)
                    continue;
                Transform[] tr = anim.pose[f].transforms;
                tr[track] = Transform.Compose(tr[track], w >= 1f ? patch : WeightedPatch(patch, w));
            }
        }

        /// Weight of frame f in from..to: 0 at `from` rising to 1 at from+blendIn, 1 down to 0 at `to`
        /// over the last blendOut frames (ease in/out). 1 everywhere when both are 0.
        public static float BlendWeight(int f, int from, int to, int blendIn, int blendOut)
        {
            float w = 1f;
            if (blendIn > 0 && f - from < blendIn)
                w = Math.Min(w, Ease((float)(f - from) / blendIn));
            if (blendOut > 0 && to - f < blendOut)
                w = Math.Min(w, Ease((float)(to - f) / blendOut));
            return w;
        }

        /// Local transforms for a frame: animation tracks, and the reference pose for bones without a track.
        public static Transform[] LocalPose(hkaSkeleton skeleton, hkaPose pose)
        {
            int n = skeleton.bones.Length;
            var local = new Transform[n];
            for (int i = 0; i < n; i++)
                local[i] = i < pose.transforms.Length ? pose.transforms[i] : skeleton.referencePose[i];
            return local;
        }

        /// Character-space (model space) transforms of all bones.
        public static Transform[] WorldPose(hkaSkeleton skeleton, Transform[] local)
        {
            int n = skeleton.bones.Length;
            var world = new Transform[n];
            for (int i = 0; i < n; i++)
                Resolve(skeleton, local, world, i);
            return world;
        }

        static Transform Resolve(hkaSkeleton skeleton, Transform[] local, Transform[] world, int i)
        {
            if (world[i] != null)
                return world[i];
            int parent = skeleton.parentIndices[i];
            world[i] = parent < 0 ? new Transform(local[i]) : Resolve(skeleton, local, world, parent) * local[i];
            return world[i];
        }

        static IEnumerable<int> AllTracks(hkaAnimation anim)
        {
            for (int i = 0; i < anim.numTransforms; i++)
                yield return i;
        }
    }
}
