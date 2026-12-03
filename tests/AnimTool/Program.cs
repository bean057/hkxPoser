// Command-line helper for regression tests. Compiled by tests\run-roundtrip.ps1
// together with hkxPoser\hka.cs and hkxPoser\extensions\*.cs (no UI, no D3D).
//
//   AnimTool resave  <in.bin> <out.bin>       load with hkaAnimation and save again
//   AnimTool compare <a.bin> <b.bin> [eps]    compare two animation dumps numerically
//   AnimTool info    <in.bin>                 print frame count, duration, tracks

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
                return Compare(args[1], args[2], args.Length >= 4 ? float.Parse(args[3]) : 1e-4f);
            if (args.Length >= 2 && args[0] == "info") return Info(args[1]);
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

    // Quaternions q and -q are the same rotation, so compare with |dot|.
    static float RotDiff(Quaternion a, Quaternion b)
    {
        return 1f - Math.Min(1f, Math.Abs(Quaternion.Dot(a, b)));
    }

    static int Compare(string pa, string pb, float eps)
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
                maxR = Math.Max(maxR, RotDiff(ta.rotation, tb.rotation));
            }
        Console.WriteLine("frames={0} maxTranslationDiff={1:E2} maxRotationDiff={2:E2}", a.numOriginalFrames, maxT, maxR);
        if (maxT > eps * 100 || maxR > eps) ok = false;   // translations are in game units (~70/m)
        Console.WriteLine(ok ? "SAME" : "DIFFERENT");
        return ok ? 0 : 1;
    }
}
