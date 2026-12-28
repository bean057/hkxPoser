using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace hkxPoser
{
    /// Photo -> static pose: runs photo\image2pose.py (3D body estimation with SAM 3D Body, then
    /// aim edits, contacts and hands through hkxposer-cli). No UI; used by the editor and the CLI.
    /// The model is not part of hkxPoser: EnvFolder holds .venv\, repo\ and checkpoints\ (docs\cli.md).
    public class ImagePose
    {
        public static readonly string[] PoseTypes = { "auto", "standing", "kneeling", "chair", "ledge", "floor", "lying", "prone" };

        public string ToolRoot;            // folder with hkxposer-cli.exe, photo\, win32\
        public string EnvFolder;           // null = FindEnv
        public string ImageFile;
        public string WorkFolder;          // pose.bin, pose.json, est_kp2d.png ... are written here
        public int[] Box;                  // x0, y0, x1, y1 of the person in photo pixels; null = find it
        public string KeypointsFile;       // est.json of an earlier run on the same photo and box: skips the estimation
        public string PoseType = "auto";
        public string BaseFile;            // null = the sample for the pose type
        public int BaseFrame;
        public int Length = 30;
        public float? Roll, Pitch;         // camera tilt; null = estimated
        public bool Fingers = true;

        /// "n/5 text" of each step. Raised on a worker thread.
        public Action<string> Progress;

        /// The JSON line image2pose.py ends with.
        public string ResultJson { get; private set; }
        public string PoseFile { get { return Path.Combine(WorkFolder, "pose.bin"); } }
        public string EditsFile { get { return Path.Combine(WorkFolder, "pose.json"); } }
        public string KeypointsImage { get { return Path.Combine(WorkFolder, "est_kp2d.png"); } }

        Process process;
        volatile bool cancelled;
        readonly object gate = new object();

        // ------------------------------------------------------------------ environment

        static string SettingFile(string toolRoot) { return Path.Combine(toolRoot, @"data\sam3d_dir.txt"); }

        /// HKX_SAM3D_DIR, then data\sam3d_dir.txt, then %USERPROFILE%\work\ai_study\sam3d_body.
        public static string FindEnv(string toolRoot)
        {
            string dir = Environment.GetEnvironmentVariable("HKX_SAM3D_DIR");
            if (!string.IsNullOrWhiteSpace(dir))
                return dir;
            if (File.Exists(SettingFile(toolRoot)))
            {
                dir = File.ReadAllText(SettingFile(toolRoot)).Trim();
                if (dir.Length > 0)
                    return dir;
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"work\ai_study\sam3d_body");
        }

        public static void SaveEnv(string toolRoot, string dir)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingFile(toolRoot)));
            File.WriteAllText(SettingFile(toolRoot), dir);
        }

        /// null when the folder has everything, else the first missing path.
        public static string MissingInEnv(string dir)
        {
            foreach (string need in new[] { @".venv\Scripts\python.exe", @"repo\sam_3d_body", @"checkpoints\sam-3d-body-dinov3\model.ckpt" })
            {
                string path = Path.Combine(dir, need);
                if (!File.Exists(path) && !Directory.Exists(path))
                    return path;
            }
            return null;
        }

        // ------------------------------------------------------------------ run

        /// Quotes one argument for the Windows command line (a trailing backslash must not escape the quote).
        static string Quote(string s)
        {
            int slashes = 0;
            for (int i = s.Length - 1; i >= 0 && s[i] == '\\'; i--)
                slashes++;
            return '"' + s + new string('\\', slashes) + '"';
        }

        string Arguments(string env)
        {
            var a = new List<string>
            {
                Path.Combine(ToolRoot, @"photo\image2pose.py"), Path.GetFullPath(ImageFile),
                "--cli", Path.Combine(ToolRoot, "hkxposer-cli.exe"), "--bases", Path.Combine(ToolRoot, "win32"),
                "--work", Path.GetFullPath(WorkFolder), "--env", env,
                "--pose", PoseType, "--length", Length.ToString(CultureInfo.InvariantCulture),
            };
            if (Box != null)
                a.Add("--bbox=" + string.Join(",", Box));
            if (KeypointsFile != null)
                a.AddRange(new[] { "--keypoints", Path.GetFullPath(KeypointsFile) });
            if (BaseFile != null)
                a.AddRange(new[] { "--base", Path.GetFullPath(BaseFile), "--base-frame", BaseFrame.ToString(CultureInfo.InvariantCulture) });
            if (Roll.HasValue)
                a.Add("--roll=" + Roll.Value.ToString(CultureInfo.InvariantCulture));
            if (Pitch.HasValue)
                a.Add("--pitch=" + Pitch.Value.ToString(CultureInfo.InvariantCulture));
            if (!Fingers)
                a.Add("--no-fingers");
            return string.Join(" ", a.ConvertAll(Quote));
        }

        /// Blocks until done. Throws InvalidOperationException with a message for the user, or
        /// OperationCanceledException after Cancel().
        public void Run()
        {
            string env = EnvFolder ?? FindEnv(ToolRoot);
            string missing = MissingInEnv(env);
            if (missing != null)
                throw new InvalidOperationException("SAM 3D Body is not set up: " + missing + " not found (docs\\cli.md, \"image-pose\")");
            Directory.CreateDirectory(WorkFolder);

            var info = new ProcessStartInfo(Path.Combine(env, @".venv\Scripts\python.exe"), Arguments(env))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = ToolRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["PYTHONUTF8"] = "1";
            info.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"] = "1";

            lock (gate)
            {
                if (cancelled)
                    throw new OperationCanceledException();
                process = Process.Start(info);
            }
            using (process)
            {
                var error = process.StandardError.ReadToEndAsync();
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    if (line.StartsWith("STEP "))
                        Progress?.Invoke(line.Substring(5));
                    else if (line.StartsWith("RESULT "))
                        ResultJson = line.Substring(7);
                }
                process.WaitForExit();
                int code = process.ExitCode;
                lock (gate)
                    process = null;
                if (cancelled)
                    throw new OperationCanceledException();
                if (code != 0 || ResultJson == null || !File.Exists(PoseFile))
                {
                    string text = error.Result.Trim();
                    throw new InvalidOperationException(text.Length > 0 ? text : "image2pose.py failed (exit " + code + ")");
                }
            }
        }

        /// Stops the run with its child processes (the model runs in a child and holds GPU memory).
        public void Cancel()
        {
            lock (gate)
            {
                cancelled = true;
                if (process == null)
                    return;
                var kill = new ProcessStartInfo("taskkill.exe", "/T /F /PID " + process.Id) { UseShellExecute = false, CreateNoWindow = true };
                using (Process p = Process.Start(kill))
                    p.WaitForExit(5000);
            }
        }
    }
}
