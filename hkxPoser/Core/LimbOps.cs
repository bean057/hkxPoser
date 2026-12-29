using System;
using System.Collections.Generic;
using SharpDX;

namespace hkxPoser
{
    /// One pose being edited: the local transforms and the character-space pose that follows from them.
    /// Turns change the local transforms in place. Bones past the animation's tracks share the
    /// skeleton's reference pose, so only bones with a track may be turned.
    public class PoseFrame
    {
        public readonly hkaSkeleton Skeleton;
        public readonly Transform[] Local;
        public Transform[] World;

        public PoseFrame(hkaSkeleton skeleton, Transform[] local)
        {
            Skeleton = skeleton;
            Local = local;
            Update();
        }

        public PoseFrame(hkaSkeleton skeleton, hkaPose pose) : this(skeleton, AnimOps.LocalPose(skeleton, pose)) { }

        public void Update() { World = AnimOps.WorldPose(Skeleton, Local); }

        public Vector3 Joint(int bone) { return World[bone].translation; }

        Quaternion ParentRotation(int bone)
        {
            int parent = Skeleton.parentIndices[bone];
            return parent < 0 ? Quaternion.Identity : World[parent].rotation;
        }

        /// Turns a bone about its joint, around a character-space axis (angle in radians).
        public void Turn(int bone, Vector3 axis, float angle)
        {
            Quaternion p = ParentRotation(bone);
            Local[bone].rotation = Quaternion.Normalize(Quaternion.Invert(p) * Quaternion.RotationAxis(axis, angle) * p * Local[bone].rotation);
            Update();
        }

        /// Turns a bone the shortest way that takes the unit vector `cur` to `target` (or the part
        /// `weight` of that way). Returns the angle turned, in radians.
        public float Turn(int bone, Vector3 cur, Vector3 target, float weight = 1f)
        {
            // atan2 stays exact for small angles, where acos of a dot product does not
            Vector3 axis = Vector3.Cross(cur, target);
            float angle = (float)Math.Atan2(axis.Length(), Vector3.Dot(cur, target)) * weight;
            if (Math.Abs(angle) < 1e-6f)
                return 0f;
            if (axis.LengthSquared() < 1e-12f) // opposite: any perpendicular axis
                axis = Vector3.Cross(cur, Math.Abs(cur.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX);
            axis.Normalize();
            Turn(bone, axis, angle);
            return angle;
        }

        /// Gives a bone this character-space rotation.
        public void SetWorldRotation(int bone, Quaternion rotation)
        {
            Local[bone].rotation = Quaternion.Normalize(Quaternion.Invert(ParentRotation(bone)) * rotation);
            Update();
        }

        /// Moves a bone (and what hangs from it) by a character-space vector.
        public void Move(int bone, Vector3 by)
        {
            int parent = Skeleton.parentIndices[bone];
            float scale = parent < 0 ? 1f : World[parent].scale;
            Local[bone].translation += Vector3.Transform(by, Quaternion.Invert(ParentRotation(bone))) / scale;
            Update();
        }
    }

    /// Arm and leg edits: aim, two-bone IK, calf to a height. No UI; shared by the editor and the CLI.
    public static class LimbOps
    {
        /// Below this much bend (as a part of the limb's length) the elbow / knee also takes its natural
        /// side into account, because the direction of a nearly straight limb's bend means nothing.
        const float StraightBend = 0.03f;

        /// Index of a bone by the start of its name, or -1 when it is missing or has no track.
        public static int Index(hkaSkeleton skeleton, int tracks, string start)
        {
            int i = Array.FindIndex(skeleton.bones, b => b.name.StartsWith(start, StringComparison.OrdinalIgnoreCase));
            return i < tracks ? i : -1;
        }

        /// Turns `bone` so that the line from it to `child` points along the unit vector `dir`.
        /// Returns the angle in radians.
        public static float AimBone(PoseFrame frame, int bone, int child, Vector3 dir, float weight = 1f)
        {
            Vector3 cur = frame.Joint(child) - frame.Joint(bone);
            if (cur.LengthSquared() < 1e-8f)
                throw new ArgumentException("child is at the joint; cannot aim");
            return frame.Turn(bone, Vector3.Normalize(cur), dir, weight);
        }

        public class IkResult
        {
            public bool Reached;
            public float Error;  // distance from the end joint to the target afterwards
            public float Moved;  // distance the end joint moved
        }

        /// True if the bone can be the end of a two-bone chain: it, its parent and its grandparent have tracks.
        public static bool CanSolve(hkaSkeleton skeleton, int tracks, int end)
        {
            int mid = end < 0 ? -1 : skeleton.parentIndices[end];
            int root = mid < 0 ? -1 : skeleton.parentIndices[mid];
            return root >= 0 && end < tracks && mid < tracks && root < tracks && skeleton.parentIndices[root] >= 0;
        }

        /// Two-bone IK: turns the grandparent and the parent of `end` (upper arm and forearm of a hand,
        /// thigh and calf of a foot) so that the end joint gets to `target`; out of reach, the limb is
        /// stretched toward it. `pole` is the character-space direction the elbow / knee points to;
        /// null keeps the way it bends now. With keepRotation the hand / foot keeps its own
        /// character-space rotation, otherwise it turns with the forearm / calf.
        public static IkResult Solve(PoseFrame frame, int end, Vector3 target, Vector3? pole, bool keepRotation)
        {
            hkaSkeleton skeleton = frame.Skeleton;
            int mid = skeleton.parentIndices[end], root = skeleton.parentIndices[mid];
            Vector3 a = frame.Joint(root), b = frame.Joint(mid), c = frame.Joint(end);
            Quaternion endRotation = frame.World[end].rotation;
            float l1 = (b - a).Length(), l2 = (c - b).Length();
            float shortest = Math.Abs(l1 - l2) + 1e-3f, longest = l1 + l2 - 1e-3f;

            Vector3 to = target - a;
            float wanted = to.Length();
            float d = Math.Max(shortest, Math.Min(longest, wanted));
            Vector3 oldLine = Unit(c - a, Unit(b - a, Vector3.UnitZ));
            Vector3 line = wanted > 1e-4f ? to / wanted : oldLine;

            Vector3 p = pole.HasValue ? Across(pole.Value, line) : BendDirection(frame, root, end, b - a, oldLine, line, l1 + l2);
            if (p.LengthSquared() < 1e-8f)
                p = Across(Math.Abs(line.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX, line);
            p.Normalize();

            float along = (l1 * l1 + d * d - l2 * l2) / (2f * d);
            float off = (float)Math.Sqrt(Math.Max(0f, l1 * l1 - along * along));
            Vector3 dir1 = Vector3.Normalize(line * along + p * off);
            Vector3 dir2 = Vector3.Normalize(line * d - dir1 * l1);

            // shortest turn of the upper bone, then a turn about its own length so that the joint keeps
            // bending about the same axis of the bone, like a hinge
            Vector3 normal = Vector3.Cross(b - a, c - b);
            float bendBefore = normal.Length() / (l1 * l2);
            Quaternion before = frame.World[root].rotation;
            frame.Turn(root, Vector3.Normalize(b - a), dir1);
            Vector3 normalNow = Vector3.Cross(dir1, dir2);
            float w = Fade(bendBefore) * Fade(normalNow.Length());
            if (w > 0f)
            {
                Vector3 carried = Vector3.Transform(normal, frame.World[root].rotation * Quaternion.Invert(before));
                float twist = (float)Math.Atan2(Vector3.Dot(Vector3.Cross(carried, normalNow), dir1), Vector3.Dot(carried, normalNow));
                // a joint that has to bend the other way round has no right twist: fade out toward 180 deg
                w *= Math.Max(0f, Math.Min(1f, ((float)Math.PI - Math.Abs(twist)) / ((float)Math.PI / 3f)));
                frame.Turn(root, dir1, twist * w);
            }
            frame.Turn(mid, Vector3.Normalize(frame.Joint(end) - frame.Joint(mid)), dir2);
            if (keepRotation)
                frame.SetWorldRotation(end, endRotation);

            Vector3 now = frame.Joint(end);
            return new IkResult { Reached = wanted >= shortest && wanted <= longest, Error = (now - target).Length(), Moved = (now - c).Length() };
        }

        /// Where the middle joint goes, across the new line root -> end. An arm keeps its elbow as near as
        /// it can to where it is; a leg's bend turns along with the leg, so a knee stays in front.
        static Vector3 BendDirection(PoseFrame frame, int root, int end, Vector3 upper, Vector3 oldLine, Vector3 line, float length)
        {
            string name = frame.Skeleton.bones[end].name;
            bool leg = name.IndexOf(" Foot ", StringComparison.OrdinalIgnoreCase) >= 0;
            bool arm = name.IndexOf(" Hand ", StringComparison.OrdinalIgnoreCase) >= 0;
            Quaternion swing = Shortest(oldLine, line);
            Vector3 bend = leg ? Across(Vector3.Transform(Across(upper, oldLine), swing), line) : Across(upper, line);
            float lack = StraightBend * length - bend.Length();
            if (lack > 0f && (leg || arm))
            {
                // knees point forward, elbows back, seen from the thigh / upper arm in the reference pose
                Transform[] rest = AnimOps.WorldPose(frame.Skeleton, frame.Skeleton.referencePose);
                Vector3 natural = Vector3.Transform(leg ? Vector3.UnitY : -Vector3.UnitY,
                    swing * frame.World[root].rotation * Quaternion.Invert(rest[root].rotation));
                bend += Unit(Across(natural, line), Vector3.Zero) * lack;
            }
            return bend;
        }

        /// Turns the parent of `end` (a foot's calf) so that the end joint is at height z, keeping the knee
        /// and the direction the calf points to seen from above. The foot keeps its rotation.
        public static void CalfToHeight(PoseFrame frame, int end, float z)
        {
            int mid = frame.Skeleton.parentIndices[end];
            Quaternion rotation = frame.World[end].rotation;
            Vector3 cur = frame.Joint(end) - frame.Joint(mid);
            float length = cur.Length();
            frame.Turn(mid, cur / length, ToHeight(frame.Joint(mid), length, z, cur));
            frame.SetWorldRotation(end, rotation);
        }

        /// Direction from `start` whose end, `length` away, is at height z (or as near as it gets),
        /// keeping the horizontal heading.
        public static Vector3 ToHeight(Vector3 start, float length, float z, Vector3 heading)
        {
            float dz = Math.Max(-length, Math.Min(length, z - start.Z));
            float r = (float)Math.Sqrt(Math.Max(0f, length * length - dz * dz));
            heading = Unit(new Vector3(heading.X, heading.Y, 0f), Vector3.UnitY);
            return Vector3.Normalize(new Vector3(heading.X * r, heading.Y * r, dz));
        }

        // ------------------------------------------------------------------ vectors

        static Vector3 Unit(Vector3 v, Vector3 fallback)
        {
            float l = v.Length();
            return l > 1e-5f ? v / l : fallback;
        }

        /// The part of v perpendicular to the unit vector `line`.
        static Vector3 Across(Vector3 v, Vector3 line) { return v - line * Vector3.Dot(v, line); }

        static Quaternion Shortest(Vector3 from, Vector3 to)
        {
            Vector3 axis = Vector3.Cross(from, to);
            float angle = (float)Math.Atan2(axis.Length(), Vector3.Dot(from, to));
            if (axis.LengthSquared() < 1e-12f)
            {
                if (angle < 1f)
                    return Quaternion.Identity;
                axis = Vector3.Cross(from, Math.Abs(from.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX);
            }
            return Quaternion.RotationAxis(Vector3.Normalize(axis), angle);
        }

        /// 0 for a joint bent less than ~5 degrees, 1 from ~20 degrees (given the sine of the bend).
        static float Fade(float sin) { return AnimOps.Ease(Math.Max(0f, Math.Min(1f, (sin - 0.09f) / 0.25f))); }
    }
}
