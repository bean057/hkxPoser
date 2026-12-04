// Command-line helper for regression tests. Compiled by tests\run-roundtrip.ps1
// together with hkxPoser\hka.cs and hkxPoser\extensions\*.cs (no UI, no D3D).
//
//   AnimTool resave  <in.bin> <out.bin>       load with hkaAnimation and save again
//   AnimTool compare <a.bin> <b.bin>          compare two animation dumps (SAME / LOSSY / DIFFERENT)
//   AnimTool info    <in.bin>                 print frame count, duration, tracks
//   AnimTool selftest                         check Transform.Compose / SolvePatch / EulerAngles

using System;
using SharpDX;

static class AnimTool
{
    static int Main(string[] args)
    {
        try
        {
            if (args.Length >= 3 && args[0] == "resave") return Resave(args[1], args[2]);
            if (args.Length >= 3 && args[0] == "compare")
                return Compare(args[1], args[2]);
            if (args.Length >= 2 && args[0] == "info") return Info(args[1]);
            if (args.Length >= 1 && args[0] == "selftest") return SelfTest.Run();
            Console.Error.WriteLine("usage: AnimTool resave|compare|info ...");
            return 2;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("ERROR: " + e.Message);
            return 3;
        }
    }

    static hkaAnimation Load(string path)
    {
        var anim = new hkaAnimation();
        if (!anim.Load(path)) throw new Exception("cannot load " + path);
        return anim;
    }

    static int Resave(string src, string dst)
    {
        Load(src).Save(dst);
        return 0;
    }

    static int Info(string path)
    {
        var a = Load(path);
        Console.WriteLine("frames={0} duration={1:F4} transforms={2} floats={3} annotations={4}",
            a.numOriginalFrames, a.duration, a.numTransforms, a.numFloats, a.annotations.Length);
        return 0;
    }

    // Angle between two rotations in degrees. q and -q are the same rotation, so use |dot|.
    static float RotDiffDeg(Quaternion a, Quaternion b)
    {
        a.Normalize(); b.Normalize();
        double dot = Math.Min(1.0, Math.Abs((double)Quaternion.Dot(a, b)));
        return (float)(2.0 * Math.Acos(dot) * 180.0 / Math.PI);
    }

    static int Compare(string pa, string pb)
    {
        var a = Load(pa);
        var b = Load(pb);
        bool ok = true;
        if (a.numOriginalFrames != b.numOriginalFrames || a.numTransforms != b.numTransforms || a.numFloats != b.numFloats)
        {
            Console.WriteLine("SHAPE frames {0}/{1} transforms {2}/{3} floats {4}/{5}",
                a.numOriginalFrames, b.numOriginalFrames, a.numTransforms, b.numTransforms, a.numFloats, b.numFloats);
            return 1;
        }
        if (Math.Abs(a.duration - b.duration) > 1e-3f)
        {
            Console.WriteLine("DURATION {0} != {1}", a.duration, b.duration);
            ok = false;
        }

        float maxT = 0, maxR = 0;
        for (int f = 0; f < a.numOriginalFrames; f++)
            for (int i = 0; i < a.numTransforms; i++)
            {
                Transform ta = a.pose[f].transforms[i], tb = b.pose[f].transforms[i];
                maxT = Math.Max(maxT, (ta.translation - tb.translation).Length());
                maxR = Math.Max(maxR, RotDiffDeg(ta.rotation, tb.rotation));
            }
        // hkconv stores spline-compressed animation, so small differences are expected.
        // SAME: < 0.5 deg, LOSSY: < 5 deg (compression), DIFFERENT: larger (a real bug).
        // Translations are game units (~70 per metre).
        string verdict = maxR < 0.5f && maxT < 0.05f ? "SAME" : maxR < 5f && maxT < 0.5f ? "LOSSY" : "DIFFERENT";
        Console.WriteLine("frames={0} maxMove={1:F4}u maxRot={2:F2}deg {3}", a.numOriginalFrames, maxT, maxR, verdict);
        if (verdict == "DIFFERENT") ok = false;
        return ok ? 0 : 1;
    }
}
