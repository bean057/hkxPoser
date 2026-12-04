// Math checks for hka.cs (Transform.Compose, Transform.SolvePatch, EulerAngles).
using System;
using SharpDX;

static class SelfTest
{
    static int failures;
    static readonly Random rng = new Random(1234);

    static float R(float a) { return (float)(rng.NextDouble() * 2 - 1) * a; }
    static Vector3 RV(float a) { return new Vector3(R(a), R(a), R(a)); }
    static Quaternion RQ()
    {
        var q = new Quaternion(R(1), R(1), R(1), R(1));
        q.Normalize();
        return q;
    }

    static void Check(string name, bool ok)
    {
        if (!ok) { failures++; Console.WriteLine("FAIL " + name); }
    }

    static bool Near(Vector3 a, Vector3 b, float eps = 1e-3f) { return (a - b).Length() < eps; }
    static bool Near(Quaternion a, Quaternion b) { return 1 - Math.Abs(Quaternion.Dot(a, b)) < 1e-5f; }

    // The old operator* (before the Compose refactor), for the cases it handled correctly.
    static Transform OldMultiply(Transform t1, Transform t2)
    {
        if (t2.axisTranslation != Vector3.Zero)
            return new Transform(t1.translation + t2.axisTranslation, t1.rotation * t2.rotation, t1.scale * t2.scale);
        if (t2.axisRotation != Quaternion.Identity)
            return new Transform(Vector3.Transform(t1.translation, t2.axisRotation), t2.axisRotation * t1.rotation, t1.scale * t2.scale);
        return t1 * t2;
    }

    public static int Run()
    {
        for (int n = 0; n < 1000; n++)
        {
            var local = new Transform(RV(50), RQ(), 1f);

            // 1. local-only patch: same as before
            var p1 = new Transform(RV(5), RQ(), 1f);
            var a = Transform.Compose(local, p1); var b = OldMultiply(local, p1);
            Check("local patch t", Near(a.translation, b.translation));
            Check("local patch r", Near(a.rotation, b.rotation));

            // 2. axis translation (+ local rotation): same as before
            var p2 = new Transform(Vector3.Zero, RQ(), 1f) { axisTranslation = RV(5) };
            a = Transform.Compose(local, p2); b = OldMultiply(local, p2);
            Check("axis translation t", Near(a.translation, b.translation));
            Check("axis translation r", Near(a.rotation, b.rotation));

            // 3. axis rotation only: same as before
            var p3 = new Transform() { axisRotation = RQ() };
            a = Transform.Compose(local, p3); b = OldMultiply(local, p3);
            Check("axis rotation t", Near(a.translation, b.translation));
            Check("axis rotation r", Near(a.rotation, b.rotation));

            // 4. SolvePatch: Compose(local, solved) hits the target, axis part kept
            var p4 = new Transform(RV(5), RQ(), 1f) { axisRotation = RQ(), axisTranslation = RV(5) };
            var target = new Transform(RV(50), RQ(), 1f);
            var solved = Transform.SolvePatch(local, p4, target.translation, target.rotation);
            a = Transform.Compose(local, solved);
            Check("solve t", Near(a.translation, target.translation));
            Check("solve r", Near(a.rotation, target.rotation));
            Check("solve keeps axis", solved.axisRotation == p4.axisRotation && solved.axisTranslation == p4.axisTranslation);

            // 5. Euler round trip
            var q = RQ();
            var e = EulerAngles.FromQuaternion(q);
            Check("euler round trip", Near(EulerAngles.ToQuaternion(e), q));
        }

        // 6. Euler axes: 90 deg about X only
        var ex = EulerAngles.FromQuaternion(Quaternion.RotationAxis(Vector3.UnitX, (float)Math.PI / 2));
        Check("euler X axis", Near(ex, new Vector3(90, 0, 0), 0.01f));
        var ez = EulerAngles.FromQuaternion(Quaternion.RotationAxis(Vector3.UnitZ, (float)Math.PI / 6));
        Check("euler Z axis", Near(ez, new Vector3(0, 0, 30), 0.01f));

        Console.WriteLine(failures == 0 ? "selftest OK" : "selftest FAILED: " + failures);
        return failures == 0 ? 0 : 1;
    }
}
