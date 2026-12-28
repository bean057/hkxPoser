using System;
using System.Collections.Generic;
using System.Globalization;

namespace hkxPoserCli
{
    /// An error for the user (bad argument, unknown bone...). Printed without a stack trace.
    public class CliError : Exception
    {
        public CliError(string message) : base(message) { }
    }

    /// command [positional...] [--name value] [--flag]; "-o" = "--out".
    public class Args
    {
        public readonly string Command;
        public readonly List<string> Positional = new List<string>();
        readonly Dictionary<string, string> options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static readonly HashSet<string> Flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "force", "help", "quat", "labels", "mesh", "floor", "no-fingers" };

        public Args(string[] argv)
        {
            for (int i = 0; i < argv.Length; i++)
            {
                string a = argv[i];
                string name = a == "-o" ? "out" : a.StartsWith("--") ? a.Substring(2) : null;
                if (name == null)
                {
                    Positional.Add(a);
                    continue;
                }
                if (Flags.Contains(name))
                    options[name] = "true";
                else if (i + 1 < argv.Length)
                    options[name] = argv[++i];
                else
                    throw new CliError("--" + name + " needs a value");
            }
            if (Positional.Count > 0)
            {
                Command = Positional[0].ToLowerInvariant();
                Positional.RemoveAt(0);
            }
        }

        public string Get(string name, string fallback = null)
        {
            used.Add(name);
            string v;
            return options.TryGetValue(name, out v) ? v : fallback;
        }

        public bool Flag(string name)
        {
            return Get(name) != null;
        }

        public int GetInt(string name, int fallback)
        {
            string v = Get(name);
            if (v == null) return fallback;
            int n;
            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                throw new CliError("--" + name + " must be a whole number");
            return n;
        }

        public string Required(string name)
        {
            string v = Get(name);
            if (v == null) throw new CliError("--" + name + " is required");
            return v;
        }

        public string Pos(int index, string what)
        {
            if (index >= Positional.Count) throw new CliError("missing " + what);
            return Positional[index];
        }

        /// Fails on options the command does not know (typos would otherwise be ignored silently).
        public void CheckUnused()
        {
            foreach (string name in options.Keys)
                if (!used.Contains(name))
                    throw new CliError("unknown option --" + name + " for '" + Command + "'");
        }

        /// "all", "12", "10-40", "10-end", "5-" ; last = last frame index.
        public static void ParseFrames(string spec, int last, out int from, out int to)
        {
            spec = (spec ?? "all").Trim().ToLowerInvariant();
            if (spec == "all")
            {
                from = 0; to = last;
                return;
            }
            int dash = spec.IndexOf('-', 1);
            if (dash < 0)
            {
                from = to = FrameNumber(spec, last);
            }
            else
            {
                from = FrameNumber(spec.Substring(0, dash), last);
                string rest = spec.Substring(dash + 1);
                to = rest.Length == 0 ? last : FrameNumber(rest, last);
            }
            if (from < 0 || to > last || from > to)
                throw new CliError(string.Format("frames '{0}' must be within 0..{1} (from <= to)", spec, last));
        }

        static int FrameNumber(string s, int last)
        {
            s = s.Trim();
            if (s == "end" || s == "last") return last;
            int n;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                throw new CliError("bad frame number '" + s + "'");
            return n;
        }
    }
}
