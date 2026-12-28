using System;
using System.Collections.Generic;
using System.Linq;
using SharpDX;

namespace hkxPoser
{
    /// Finger edits on hkaAnimation data: bend limits, and fingers / hands kept above the floor.
    /// No UI; shared by the editor and the CLI. Frame numbers are 0-based and inclusive.
    ///
    /// Palm frame of a hand: y = hand axis (Hand -> Finger20 joint), x = knuckle line (Finger10 ->
    /// Finger40 joints) made perpendicular to it, z = x cross y.
    public static class HandOps
    {
        const float ToDeg = 180f / (float)Math.PI;
        /// Length of the last finger bone (it has no child joint) as a part of the one before it.
        const float TipLength = 0.8f;

        public static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "little" };

        public class Hand
        {
            public string Side;                       // "L" / "R"
            public int Bone;
            public int[][] Fingers = new int[5][];    // [thumb..little][joint 0..2]

            public int Knuckle(int finger) { return Fingers[finger][0]; }
        }

        /// The hand of one side ("L" / "R"); null when the skeleton or the animation lacks a bone of it.
        public static Hand Find(hkaSkeleton skeleton, hkaAnimation anim, string side)
        {
            var hand = new Hand { Side = side, Bone = Index(skeleton, anim, "NPC " + side + " Hand [") };
            if (hand.Bone < 0)
                return null;
            for (int f = 0; f < 5; f++)
            {
                hand.Fingers[f] = new int[3];
                for (int j = 0; j < 3; j++)
                    if ((hand.Fingers[f][j] = Index(skeleton, anim, string.Format("NPC {0} Finger{1}{2} [", side, f, j))) < 0)
                        return null;
            }
            return hand;
        }

        static int Index(hkaSkeleton skeleton, hkaAnimation anim, string start)
        {
            int i = Array.FindIndex(skeleton.bones, b => b.name.StartsWith(start, StringComparison.OrdinalIgnoreCase));
            return i < anim.numTransforms ? i : -1;
        }

        /// The hand a bone belongs to (the hand itself or a finger bone), or null.
        public static Hand HandOf(hkaSkeleton skeleton, hkaAnimation anim, int bone)
        {
            foreach (string side in new[] { "L", "R" })
            {
                Hand hand = Find(skeleton, anim, side);
                if (hand != null && (hand.Bone == bone || hand.Fingers.Any(f => f.Contains(bone))))
                    return hand;
            }
            return null;
        }

        /// A direction given in palm coordinates -> character space, on the hand as it is in `world`.
        public static Vector3 FromPalm(Hand hand, Transform[] world, Vector3 v)
        {
            Vector3 y = Vector3.Normalize(world[hand.Knuckle(2)].translation - world[hand.Bone].translation);
            Vector3 x = world[hand.Knuckle(4)].translation - world[hand.Knuckle(1)].translation;
            x = Vector3.Normalize(x - y * Vector3.Dot(x, y));
            return x * v.X + y * v.Y + Vector3.Cross(x, y) * v.Z;
        }

        // ------------------------------------------------------------------ helpers

        /// One frame being edited: local transforms of the pose and the world pose that follows from them.
        class Frame
        {
            readonly hkaSkeleton skeleton;
            readonly hkaPose pose;
            public Transform[] World;

            public Frame(hkaSkeleton skeleton, hkaPose pose)
            {
                this.skeleton = skeleton;
                this.pose = pose;
                Update();
            }

            public void Update() { World = AnimOps.WorldPose(skeleton, AnimOps.LocalPose(skeleton, pose)); }

            public Vector3 Joint(int bone) { return World[bone].translation; }

            /// Far end of finger bone j: the next joint; for the last bone, straight on as in the
            /// skeleton's reference pose.
            public Vector3 End(int[] finger, int j)
            {
                if (j < 2)
                    return Joint(finger[j + 1]);
                Transform rest = skeleton.referencePose[finger[2]];
                Vector3 dir = Vector3.Transform(rest.translation * TipLength, Quaternion.Invert(rest.rotation));
                return Joint(finger[2]) + Vector3.Transform(dir, World[finger[2]].rotation) * World[finger[2]].scale;
            }

            public Vector3 Direction(int[] finger, int j) { return Vector3.Normalize(End(finger, j) - Joint(finger[j])); }

            /// Turns a bone by the world rotation that takes direction `cur` to `target`.
            public void Turn(int bone, Vector3 cur, Vector3 target)
            {
                float dot = Math.Max(-1f, Math.Min(1f, Vector3.Dot(cur, target)));
                Vector3 axis = Vector3.Cross(cur, target);
                if (axis.LengthSquared() < 1e-10f)
                    return;
                axis.Normalize();
                Turn(bone, axis, (float)Math.Acos(dot));
            }

            public void Turn(int bone, Vector3 axis, float angle)
            {
                Quaternion p = World[skeleton.parentIndices[bone]].rotation;
                Transform t = pose.transforms[bone];
                t.rotation = Quaternion.Normalize(Quaternion.Invert(p) * Quaternion.RotationAxis(axis, angle) * p * t.rotation);
                Update();
            }
        }

        static float AngleDeg(Vector3 a, Vector3 b)
        {
            return (float)Math.Acos(Math.Max(-1f, Math.Min(1f, Vector3.Dot(a, b)))) * ToDeg;
        }

        /// Direction from `start` whose end, `length` away, is at height z (or as near as it gets),
        /// keeping the horizontal heading.
        static Vector3 ToHeight(Vector3 start, float length, float z, Vector3 heading)
        {
            float dz = Math.Max(-length, Math.Min(length, z - start.Z));
            float r = (float)Math.Sqrt(Math.Max(0f, length * length - dz * dz));
            heading.Z = 0f;
            heading.Normalize();
            return Vector3.Normalize(new Vector3(heading.X * r, heading.Y * r, dz));
        }

        // ------------------------------------------------------------------ bend limits

        public class LimitResult
        {
            public string Side;
            public List<string> Reset = new List<string>();           // fingers put back to the rest rotation
            public SortedDictionary<string, float> Limited = new SortedDictionary<string, float>(); // bone -> largest bend found
            public HashSet<int> Frames = new HashSet<int>();
        }

        /// Limits how far fingers bend in frames from..to. A joint bends at most maxBend degrees from the
        /// segment before it (hand axis -> first -> second -> last bone); what is beyond is turned back.
        /// A finger whose first bone points more than maxOff degrees away from the hand axis is broken:
        /// its three joints get the rest rotation (`rest` pose, null = the skeleton's reference pose) in
        /// all frames of the range, so that it does not jump where the angle passes the limit.
        /// maxOff >= 180 switches that off.
        public static LimitResult LimitFingers(hkaAnimation anim, hkaSkeleton skeleton, Hand hand, int from, int to,
            float maxBend, float maxOff, Transform[] rest)
        {
            var result = new LimitResult { Side = hand.Side };
            var broken = new bool[5];
            for (int f = from; f <= to; f++)
            {
                var frame = new Frame(skeleton, anim.pose[f]);
                Vector3 axis = Vector3.Normalize(frame.Joint(hand.Knuckle(2)) - frame.Joint(hand.Bone));
                for (int i = 0; i < 5; i++)
                    broken[i] |= AngleDeg(axis, frame.Direction(hand.Fingers[i], 0)) > maxOff;
            }
            for (int i = 0; i < 5; i++)
                if (broken[i])
                    result.Reset.Add(FingerNames[i]);

            for (int f = from; f <= to; f++)
            {
                for (int i = 0; i < 5; i++)
                    if (broken[i])
                    {
                        foreach (int bone in hand.Fingers[i])
                            anim.pose[f].transforms[bone].rotation = (rest ?? skeleton.referencePose)[bone].rotation;
                        result.Frames.Add(f);
                    }
                var frame = new Frame(skeleton, anim.pose[f]);
                Vector3 axis = Vector3.Normalize(frame.Joint(hand.Knuckle(2)) - frame.Joint(hand.Bone));
                foreach (int[] finger in hand.Fingers)
                {
                    Vector3 before = axis;
                    for (int j = 0; j < 3; j++)
                    {
                        Vector3 cur = frame.Direction(finger, j);
                        float bend = AngleDeg(before, cur);
                        if (bend > maxBend + 0.05f)
                        {
                            Vector3 side = cur - before * Vector3.Dot(before, cur);
                            if (side.LengthSquared() > 1e-8f) // straight back: no plane to turn in
                            {
                                side.Normalize();
                                float a = maxBend / ToDeg;
                                Vector3 target = before * (float)Math.Cos(a) + side * (float)Math.Sin(a);
                                frame.Turn(finger[j], cur, target);
                                cur = target;
                                string name = skeleton.bones[finger[j]].name;
                                float largest;
                                result.Limited.TryGetValue(name, out largest);
                                result.Limited[name] = Math.Max(largest, bend);
                                result.Frames.Add(f);
                            }
                        }
                        before = cur;
                    }
                }
            }
            return result;
        }

        // ------------------------------------------------------------------ floor

        public class FloorResult
        {
            public string Side;
            public HashSet<int> Frames = new HashSet<int>();
            public float LowestBefore = float.MaxValue, LowestAfter = float.MaxValue; // lowest finger point in the range
            public int WristUnder;                                                    // frames left alone: the wrist is under the floor
            public float HandTurned;                                                  // largest turn of the hand, degrees
        }

        /// Lays a hand that goes through the floor flat on it, in frames from..to: the hand is turned at the
        /// wrist until its knuckles are at least `clearance` above floor z, then every finger bone whose far
        /// end is lower is raised to that height, base to tip. The wrist itself does not move; frames
        /// where it is under the floor are left alone (raise the arm first).
        public static FloorResult LiftFingers(hkaAnimation anim, hkaSkeleton skeleton, Hand hand, int from, int to,
            float z, float clearance)
        {
            var result = new FloorResult { Side = hand.Side };
            float min = z + clearance;
            for (int f = from; f <= to; f++)
            {
                var frame = new Frame(skeleton, anim.pose[f]);
                float lowest = Lowest(frame, hand);
                result.LowestBefore = Math.Min(result.LowestBefore, lowest);
                if (lowest < min - 0.02f && frame.Joint(hand.Bone).Z < z)
                    result.WristUnder++;
                else if (lowest < min - 0.02f)
                {
                    result.HandTurned = Math.Max(result.HandTurned, RaiseKnuckles(frame, hand, min));
                    foreach (int[] finger in hand.Fingers)
                        for (int j = 0; j < 3; j++)
                        {
                            Vector3 start = frame.Joint(finger[j]), end = frame.End(finger, j);
                            if (end.Z >= min - 0.01f)
                                continue;
                            Vector3 cur = end - start;
                            float length = cur.Length();
                            cur.Normalize();
                            // a bone pointing almost straight down follows the hand's direction
                            Vector3 heading = Math.Abs(cur.Z) < 0.97f ? cur : frame.Joint(hand.Knuckle(2)) - frame.Joint(hand.Bone);
                            if (new Vector2(heading.X, heading.Y).LengthSquared() < 1e-6f)
                                heading = Vector3.UnitY;
                            frame.Turn(finger[j], cur, ToHeight(start, length, min, heading));
                        }
                    result.Frames.Add(f);
                    lowest = Lowest(frame, hand);
                }
                result.LowestAfter = Math.Min(result.LowestAfter, lowest);
            }
            return result;
        }

        static float Lowest(Frame frame, Hand hand)
        {
            float z = float.MaxValue;
            foreach (int[] finger in hand.Fingers)
                for (int j = 0; j < 3; j++)
                    z = Math.Min(z, Math.Min(frame.Joint(finger[j]).Z, frame.End(finger, j).Z));
            return z;
        }

        static float KnuckleZ(Frame frame, Hand hand)
        {
            return hand.Fingers.Min(f => frame.Joint(f[0]).Z);
        }

        /// Turns the hand up about the horizontal line across its direction, by the smallest angle that
        /// brings every knuckle to height z. Returns the angle in degrees.
        static float RaiseKnuckles(Frame frame, Hand hand, float z)
        {
            if (KnuckleZ(frame, hand) >= z - 0.01f)
                return 0f;
            Vector3 wrist = frame.Joint(hand.Bone);
            Vector3 dir = Vector3.Normalize(frame.Joint(hand.Knuckle(2)) - wrist);
            Vector3 heading = new Vector3(dir.X, dir.Y, 0f);
            if (heading.LengthSquared() < 0.02f)
            {
                // straight down: a hand put on the floor bends back at the wrist, palm down
                Vector3 back = BackOfHand(frame, hand);
                heading = new Vector3(back.X, back.Y, 0f);
                if (heading.LengthSquared() < 1e-6f)
                    return 0f;
            }
            heading.Normalize();
            Vector3 axis = Vector3.Cross(heading, Vector3.UnitZ); // + angle raises the hand
            Vector3[] knuckles = hand.Fingers.Select(f => frame.Joint(f[0]) - wrist).ToArray();
            Func<float, float> low = angle =>
            {
                Quaternion q = Quaternion.RotationAxis(axis, angle);
                return wrist.Z + knuckles.Min(k => Vector3.Transform(k, q).Z);
            };
            float best = 0f, bestZ = low(0f);
            for (int d = 1; d <= 120; d++) // one-degree steps, then refined; the highest when z is out of reach
            {
                float h = low(d / ToDeg);
                if (h > bestZ) { best = d / ToDeg; bestZ = h; }
                if (h >= z) break;
            }
            if (bestZ >= z)
            {
                float a = best - 1f / ToDeg, b = best;
                for (int i = 0; i < 12; i++)
                {
                    float m = (a + b) / 2;
                    if (low(m) >= z) b = m; else a = m;
                }
                best = b;
            }
            frame.Turn(hand.Bone, axis, best);
            return best * ToDeg;
        }

        /// Unit vector out of the back of the hand (away from the palm).
        static Vector3 BackOfHand(Frame frame, Hand hand)
        {
            Vector3 z = FromPalm(hand, frame.World, Vector3.UnitZ); // x (index -> little) cross y (hand axis)
            return hand.Side == "L" ? -z : z;
        }
    }
}
