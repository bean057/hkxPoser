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
