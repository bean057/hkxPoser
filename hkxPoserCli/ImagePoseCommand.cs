using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using hkxPoser;

namespace hkxPoserCli
{
    /// image-pose: photo of a person -> static pose animation (Core\ImagePose).
    static class ImagePoseCommand
    {
        public static object Run(Context ctx, Args args)
        {
            string image = args.Pos(0, "photo file");
            string output = Path.GetFullPath(args.Required("out"));
            bool force = args.Flag("force");
            string work = args.Get("work");
            bool keep = work != null;
            var job = new ImagePose
            {
                ToolRoot = ctx.ToolRoot,
                EnvFolder = args.Get("env"),
                ImageFile = image,
                WorkFolder = Path.GetFullPath(work ?? Path.Combine(ctx.ToolRoot, @"tmp\image_pose", "cli-" + System.Diagnostics.Process.GetCurrentProcess().Id)),
                Box = ParseBox(args.Get("bbox")),
                KeypointsFile = args.Get("keypoints"),
                PoseType = args.Get("pose", "auto").ToLowerInvariant(),
                BaseFile = args.Get("base"),
                BaseFrame = args.GetInt("base-frame", 0),
                Length = args.GetInt("length", 30),
                Roll = Number(args, "roll"),
                Pitch = Number(args, "pitch"),
                Fingers = !args.Flag("no-fingers"),
                Progress = s => Console.Error.WriteLine(s),
            };
            args.CheckUnused();
            if (!File.Exists(image))
                throw new CliError("file not found: " + image);
            if (File.Exists(output) && !force) // before the slow part, not after it
                throw new CliError(output + " exists (add --force to overwrite)");
            if (!ImagePose.PoseTypes.Contains(job.PoseType))
                throw new CliError("--pose must be one of " + string.Join(", ", ImagePose.PoseTypes));
            if (job.BaseFile != null && !File.Exists(job.BaseFile))
                throw new CliError("file not found: " + job.BaseFile);
            if (job.KeypointsFile != null && !File.Exists(job.KeypointsFile))
                throw new CliError("file not found: " + job.KeypointsFile);
            if (job.Length < 2)
                throw new CliError("--length must be at least 2");

            try
            {
                try { job.Run(); }
                catch (InvalidOperationException e) { throw new CliError(e.Message); }
                ctx.Save(ctx.Load(job.PoseFile), output, force);

                var result = new JObj { { "output", output }, { "frames", job.Length } };
                foreach (var p in (IDictionary<string, object>)Json.Parse(job.ResultJson))
                    result[p.Key] = p.Value;
                if (keep)
                {
                    result["edits"] = job.EditsFile;
                    result["base_file"] = Path.Combine(job.WorkFolder, "base.bin");
                    result["keypoints"] = Path.Combine(job.WorkFolder, "est.json");
                    result["keypoints_picture"] = job.KeypointsImage;
                }
                return result;
            }
            finally
            {
                if (!keep && Directory.Exists(job.WorkFolder))
                    try { Directory.Delete(job.WorkFolder, true); } catch (IOException) { }
            }
        }

        static float? Number(Args args, string name)
        {
            string v = args.Get(name);
            if (v == null) return null;
            float f;
            if (!float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                throw new CliError("--" + name + " must be a number (degrees)");
            return f;
        }

        static int[] ParseBox(string text)
        {
            if (text == null) return null;
            var box = new int[4];
            string[] parts = text.Split(',');
            if (parts.Length != 4 || !Enumerable.Range(0, 4).All(i => int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out box[i])))
                throw new CliError("--bbox must be x0,y0,x1,y1 in photo pixels");
            return box;
        }
    }
}
