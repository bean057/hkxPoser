using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SharpDX;

namespace hkxPoser
{
    /// Body contacts on hkaAnimation data: sitting at the height of a reference animation, feet and
    /// hands not under the floor. No UI; shared by the editor and the CLI. Frame numbers are 0-based
    /// and inclusive, heights are character space (Z up, the character's root = 0).
    public static class ContactOps
    {
        const float ToDeg = 180f / (float)Math.PI;
        /// Room an ankle needs above the floor when the foot lies on its side or on its back.
        const float AnkleThickness = 1.5f;
        /// Lowest knee joint (kneeling), for raising the body.
        const float KneeThickness = 4.5f;

        static readonly string[] Sides = { "L", "R" };

        /// The bones the contact edits use.
        class Body
        {
            public int Com, Pelvis;
            public int[] Thigh = new int[2], Calf = new int[2], Foot = new int[2], Hand = new int[2];

            public Body(hkaSkeleton skeleton, hkaAnimation anim)
            {
                Func<string, int> find = name =>
                {
                    int i = LimbOps.Index(skeleton, anim.numTransforms, "NPC " + name + " [");
                    if (i < 0) throw new ArgumentException("the animation has no track for the bone " + name);
                    return i;
                };
                Com = find("COM");
                Pelvis = find("Pelvis");
                for (int s = 0; s < 2; s++)
                {
                    Thigh[s] = find(Sides[s] + " Thigh");
                    Calf[s] = find(Sides[s] + " Calf");
                    Foot[s] = find(Sides[s] + " Foot");
                    Hand[s] = find(Sides[s] + " Hand");
                }
            }
        }

        // ------------------------------------------------------------------ reference

        /// What a sitting animation says about its seat.
        public class Seat
        {
            public string Kind;       // see KindOf
            public float Pelvis;      // lowest pelvis height
            public float Ankle;       // lowest ankle height
            public float[] ThighPitch = new float[2]; // lowest L / R thigh, degrees above horizontal
        }

        public static Seat ReadSeat(hkaAnimation anim, hkaSkeleton skeleton)
        {
            var body = new Body(skeleton, anim);
            var seat = new Seat { Pelvis = float.MaxValue, Ankle = float.MaxValue };
            seat.ThighPitch[0] = seat.ThighPitch[1] = 90f;
            foreach (hkaPose pose in anim.pose)
            {
                var frame = new PoseFrame(skeleton, pose);
                seat.Pelvis = Math.Min(seat.Pelvis, frame.Joint(body.Pelvis).Z);
                for (int s = 0; s < 2; s++)
                {
                    seat.Ankle = Math.Min(seat.Ankle, frame.Joint(body.Foot[s]).Z);
                    seat.ThighPitch[s] = Math.Min(seat.ThighPitch[s], Pitch(frame.Joint(body.Calf[s]) - frame.Joint(body.Thigh[s])));
                }
            }
            seat.Kind = KindOf(seat.Pelvis, seat.Ankle, -5f);
            return seat;
        }

        /// "ledge" (legs hang below the seat, the root is on the seat), "standing", "chair" or "floor".
        static string KindOf(float pelvis, float ankle, float ledgeAnkle)
        {
            if (pelvis >= 60f) return "standing";
            if (ankle < ledgeAnkle) return "ledge";
            return pelvis >= 25f ? "chair" : "floor";
        }

        static float Pitch(Vector3 v)
        {
            return (float)Math.Atan2(v.Z, Math.Sqrt(v.X * v.X + v.Y * v.Y)) * ToDeg;
        }

        // ------------------------------------------------------------------ seat

        public class ThighResult
        {
            public string Side;
            public float PitchBefore, PitchAfter, RefPitch;
        }

        public class SeatResult
        {
            public float PelvisBefore, PelvisAfter, MovedBy; // lowest pelvis of the range
            public List<ThighResult> Thighs = new List<ThighResult>(); // the lifted ones
        }

        /// Sits the character at the height of `seat` in frames from..to: the body moves up or down as a
        /// whole until its lowest pelvis is at the seat's. On a chair, a thigh whose lowest pitch is more
        /// than `tolerance` degrees under the seat's is lifted to it, by the same angle in every frame so
        /// that the motion is kept, and the calf is solved again so that the ankle keeps its height.
        public static SeatResult SitOn(hkaAnimation anim, hkaSkeleton skeleton, int from, int to, Seat seat, bool thighs, float tolerance)
        {
            var body = new Body(skeleton, anim);
            var result = new SeatResult { PelvisBefore = float.MaxValue };
            float[] lowest = { 90f, 90f };
            for (int f = from; f <= to; f++)
            {
                var frame = new PoseFrame(skeleton, anim.pose[f]);
                result.PelvisBefore = Math.Min(result.PelvisBefore, frame.Joint(body.Pelvis).Z);
                for (int s = 0; s < 2; s++)
                    lowest[s] = Math.Min(lowest[s], Pitch(frame.Joint(body.Calf[s]) - frame.Joint(body.Thigh[s])));
            }
            result.PelvisAfter = result.PelvisBefore;
            if (seat.Kind == "standing")
                return result;
            result.MovedBy = seat.Pelvis - result.PelvisBefore;
            result.PelvisAfter = seat.Pelvis;

            var lift = new float[2];
            for (int s = 0; s < 2; s++)
                if (thighs && seat.Kind == "chair" && lowest[s] < seat.ThighPitch[s] - tolerance)
                {
                    lift[s] = seat.ThighPitch[s] - lowest[s];
                    result.Thighs.Add(new ThighResult { Side = Sides[s], PitchBefore = lowest[s], PitchAfter = seat.ThighPitch[s], RefPitch = seat.ThighPitch[s] });
                }

            for (int f = from; f <= to; f++)
            {
                var frame = new PoseFrame(skeleton, anim.pose[f]);
                frame.Move(body.Com, new Vector3(0f, 0f, result.MovedBy));
                for (int s = 0; s < 2; s++)
                {
                    if (lift[s] <= 0f)
                        continue;
                    float ankle = Math.Max(frame.Joint(body.Foot[s]).Z, seat.Ankle);
                    Quaternion foot = frame.World[body.Foot[s]].rotation;
                    Vector3 thigh = Vector3.Normalize(frame.Joint(body.Calf[s]) - frame.Joint(body.Thigh[s]));
                    var heading = new Vector3(thigh.X, thigh.Y, 0f);
                    heading = heading.Length() > 1e-3f ? Vector3.Normalize(heading) : Vector3.UnitY;
                    float pitch = Math.Min(89f, Pitch(thigh) + lift[s]) / ToDeg;
                    Vector3 calf = Vector3.Normalize(frame.Joint(body.Foot[s]) - frame.Joint(body.Calf[s]));
                    frame.Turn(body.Thigh[s], thigh, heading * (float)Math.Cos(pitch) + Vector3.UnitZ * (float)Math.Sin(pitch));
                    // the calf points where it did, then only its slope changes
                    frame.Turn(body.Calf[s], Vector3.Normalize(frame.Joint(body.Foot[s]) - frame.Joint(body.Calf[s])), calf);
                    frame.SetWorldRotation(body.Foot[s], foot);
                    LimbOps.CalfToHeight(frame, body.Foot[s], ankle);
                }
            }
            return result;
        }

        // ------------------------------------------------------------------ floor

        public class FloorSettings
        {
            public float Z;                 // floor height
            public float Hand = 2f;         // lowest hand joint above it
            public float? Ankle;            // lowest ankle above it; null = as high as the sole of the foot needs
            public Seat Reference;          // tells how the character sits; null = from the animation itself
            public bool RaiseBody;          // lift the whole body instead of bending the legs
        }

        public class LimbResult
        {
            public string Name;             // "L foot" ...
            public int Frames;              // frames changed
            public float LowestBefore = float.MaxValue, LowestAfter = float.MaxValue; // joint height
            public string Note;
        }

        public class FloorResult
        {
            public string Kind;
            public float BodyRaised;
            public List<LimbResult> Limbs = new List<LimbResult>();
            public string Note;
        }

        /// Brings feet and hands that are under the floor up to it in frames from..to. A foot is raised by
        /// the calf (the knee stays), a hand by the whole arm (its place seen from above stays).
        /// Sitting on a ledge the feet and the hands in front of the knees hang free and are left alone.
        /// A standing leg is straight, so bending it is no fix: it is only reported, unless RaiseBody
        /// moves the body up (by the same amount in all frames).
        public static FloorResult Floor(hkaAnimation anim, hkaSkeleton skeleton, int from, int to, FloorSettings settings)
        {
            var body = new Body(skeleton, anim);
            var result = new FloorResult();
            Vector3[][] sole = Sides.Select((s, i) => Sole(skeleton, body.Foot[i], s)).ToArray();

            float pelvis = float.MaxValue, ankle = float.MaxValue, sink = 0f;
            for (int f = from; f <= to; f++)
            {
                var frame = new PoseFrame(skeleton, anim.pose[f]);
                pelvis = Math.Min(pelvis, frame.Joint(body.Pelvis).Z - settings.Z);
                for (int s = 0; s < 2; s++)
                {
                    float z = frame.Joint(body.Foot[s]).Z;
                    ankle = Math.Min(ankle, z - settings.Z);
                    sink = Math.Max(sink, LowestAnkle(frame, body.Foot[s], sole[s], settings) - z);
                    if (settings.RaiseBody)
                        sink = Math.Max(sink, settings.Z + KneeThickness - frame.Joint(body.Calf[s]).Z);
                }
            }
            // without a reference, feet a little under the floor are a mistake and not a ledge
            result.Kind = settings.Reference != null ? settings.Reference.Kind : KindOf(pelvis, ankle, -20f);
            bool ledge = result.Kind == "ledge";
            bool raise = settings.RaiseBody && !ledge && sink > 0.01f;
            if (raise)
                result.BodyRaised = sink;
            bool legs = !ledge && !raise && result.Kind != "standing";
            if (result.Kind == "standing" && !raise && sink > 0.1f)
                result.Note = string.Format(CultureInfo.InvariantCulture,
                    "standing with a foot {0:0.0} under the floor: left as it is, raise the body by that much", sink);

            var feet = Sides.Select(s => new LimbResult { Name = s + " foot" }).ToArray();
            var hands = Sides.Select(s => new LimbResult { Name = s + " hand" }).ToArray();
            for (int f = from; f <= to; f++)
            {
                var frame = new PoseFrame(skeleton, anim.pose[f]);
                if (raise)
                    frame.Move(body.Com, new Vector3(0f, 0f, sink));
                for (int s = 0; legs && s < 2; s++)
                {
                    float z = frame.Joint(body.Foot[s]).Z, min = LowestAnkle(frame, body.Foot[s], sole[s], settings);
                    bool low = z < min - 0.01f;
                    if (low)
                        LimbOps.CalfToHeight(frame, body.Foot[s], min);
                    float after = frame.Joint(body.Foot[s]).Z;
                    Count(feet[s], low, z, after);
                    if (low && after < min - 0.1f)
                        feet[s].Note = "still under the floor: the knee is too low for it";
                }
                float handMin = settings.Z + settings.Hand;
                float knees = Math.Max(frame.Joint(body.Calf[0]).Y, frame.Joint(body.Calf[1]).Y);
                for (int s = 0; s < 2; s++)
                {
                    Vector3 hand = frame.Joint(body.Hand[s]);
                    bool low = hand.Z < handMin - 0.01f;
                    if (low && ledge && hand.Y > knees)
                    {
                        hands[s].Note = "under the seat but in front of the knees: left hanging";
                        low = false;
                    }
                    if (low && !LimbOps.Solve(frame, body.Hand[s], new Vector3(hand.X, hand.Y, handMin), null, true).Reached)
                        hands[s].Note = "out of reach: the arm is stretched toward the floor";
                    Count(hands[s], low, hand.Z, frame.Joint(body.Hand[s]).Z);
                }
            }
            result.Limbs.AddRange(feet);
            result.Limbs.AddRange(hands);
            return result;
        }

        static void Count(LimbResult limb, bool changed, float before, float after)
        {
            if (changed) limb.Frames++;
            limb.LowestBefore = Math.Min(limb.LowestBefore, before);
            limb.LowestAfter = Math.Min(limb.LowestAfter, after);
        }

        /// Floor points under the ankle and under the ball of the foot in the reference pose (which stands
        /// on z = 0), in the foot bone's own axes.
        static Vector3[] Sole(hkaSkeleton skeleton, int foot, string side)
        {
            Transform[] rest = AnimOps.WorldPose(skeleton, skeleton.referencePose);
            int toe = LimbOps.Index(skeleton, skeleton.bones.Length, "NPC " + side + " Toe0 [");
            Vector3 ankle = rest[foot].translation, ball = toe < 0 ? ankle : rest[toe].translation;
            Quaternion inverse = Quaternion.Invert(rest[foot].rotation);
            return new[] { ankle, ball }.Select(p => Vector3.Transform(new Vector3(p.X, p.Y, 0f) - ankle, inverse)).ToArray();
        }

        /// Lowest height the ankle may have in this frame.
        static float LowestAnkle(PoseFrame frame, int foot, Vector3[] sole, FloorSettings settings)
        {
            if (settings.Ankle.HasValue)
                return settings.Z + settings.Ankle.Value;
            float under = -AnkleThickness;
            foreach (Vector3 p in sole)
                under = Math.Min(under, Vector3.Transform(p, frame.World[foot].rotation).Z);
            return settings.Z - under;
        }
    }
}
