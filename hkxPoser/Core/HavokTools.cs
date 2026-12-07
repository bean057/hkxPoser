using System.Diagnostics;
using System.IO;

namespace hkxPoser
{
    /// Runs the Havok command-line tools under <toolRoot>\bin. No UI; used by the editor and the CLI.
    ///   load: any .hkx -> hct.exe -> win32 packfile (editor: tmp\<name>.hct.hkx) -> hkdump-bin.exe -> hkdump .bin (hkaAnimation)
    ///   save: hkdump .bin -> hkconv.exe -> .hkx
    /// hct.exe needs win32.hko / amd64.hko in its working directory, so the tools run in toolRoot.
    public static class HavokTools
    {
        public class Result
        {
            public int ExitCode;
            public string Output = "";
            public bool Ok { get { return ExitCode == 0; } }
        }

        static string Quote(string path)
        {
            return '"' + path + '"';
        }

        static Result Run(string toolRoot, string exe, string args)
        {
            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(toolRoot, "bin", exe), args);
            info.UseShellExecute = false;
            info.WorkingDirectory = toolRoot;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true; // hkconv reports compression stats on stderr

            using (Process process = Process.Start(info))
            {
                var error = process.StandardError.ReadToEndAsync(); // read both streams to avoid a pipe deadlock
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return new Result { ExitCode = process.ExitCode, Output = output + error.Result };
            }
        }

        /// Converts an .hkx animation to the hkdump .bin format that hkaAnimation reads.
        public static Result HkxToBin(string toolRoot, string hkxFile, string hctOutFile, string binFile)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(hctOutFile)));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(binFile)));

            Result hct = Run(toolRoot, "hct.exe", Quote(hkxFile) + " -o " + Quote(hctOutFile));
            if (!hct.Ok)
                return hct;
            Result dump = Run(toolRoot, "hkdump-bin.exe", Quote(hctOutFile) + " -o " + Quote(binFile));
            dump.Output = hct.Output + dump.Output;
            return dump;
        }

        /// Converts an hkdump .bin animation to .hkx (spline compressed by hkconv; up to ~3 deg error).
        public static Result BinToHkx(string toolRoot, string binFile, string hkxFile)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(hkxFile)));
            return Run(toolRoot, "hkconv.exe", Quote(binFile) + " -o " + Quote(hkxFile));
        }
    }
}
