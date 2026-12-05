using System;
using System.Collections.Generic;
using System.Linq;

namespace hkxPoserCli
{
    /// Bone lookup by friendly names, and the bone sets used by pose/export.
    /// Skyrim bone names look like "NPC L UpperArm [LUar]".
    public class Bones
    {
        readonly hkaSkeleton skeleton;

        public Bones(hkaSkeleton skeleton)
        {
            this.skeleton = skeleton;
        }

        public int Count { get { return skeleton.bones.Length; } }
        public string Name(int i) { return skeleton.bones[i].name; }
        public int Parent(int i) { return skeleton.parentIndices[i]; }

        /// "NPC L UpperArm [LUar]" -> "L UpperArm"
        public static string Short(string name)
        {
            string s = name;
            int b = s.IndexOf('[');
            if (b >= 0) s = s.Substring(0, b);
            s = s.Trim();
            if (s.StartsWith("NPC ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4);
            return s.Trim();
        }

        /// "NPC L UpperArm [LUar]" -> "LUar" (null if there is no [code])
        public static string Code(string name)
        {
            int b = name.IndexOf('['), e = name.IndexOf(']');
            return b >= 0 && e > b ? name.Substring(b + 1, e - b - 1).Trim() : null;
        }

        /// Accepts the full name, the [code] ("LUar"), the short name ("L UpperArm"), "#index",
        /// or a part of the name that matches only one bone.
        public int Find(string query)
        {
            string q = query.Trim();
            int index;
            if (q.StartsWith("#") && int.TryParse(q.Substring(1), out index))
            {
                if (index < 0 || index >= Count) throw new CliError("bone index " + q + " is outside 0.." + (Count - 1));
                return index;
            }

            Func<int, bool>[] rules =
            {
                i => string.Equals(Name(i), q, StringComparison.OrdinalIgnoreCase),
                i => string.Equals(Code(Name(i)), q, StringComparison.OrdinalIgnoreCase),
                i => string.Equals(Short(Name(i)), q, StringComparison.OrdinalIgnoreCase),
                i => Name(i).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0,
            };
            foreach (var rule in rules)
            {
                var hits = Enumerable.Range(0, Count).Where(rule).ToList();
                if (hits.Count == 1) return hits[0];
                if (hits.Count > 1)
                    throw new CliError(string.Format("bone '{0}' matches {1} bones: {2}", query, hits.Count,
                        string.Join(", ", hits.Take(8).Select(Name)) + (hits.Count > 8 ? ", ..." : "")));
            }
            throw new CliError("no bone matches '" + query + "' (see: hkxposer-cli bones)");
        }

        /// Main body bones: enough to read a pose without fingers, twist, weapon and cloth bones.
        public static readonly string[] BodyShortNames =
        {
            "Root", "COM", "Pelvis", "Spine", "Spine1", "Spine2", "Neck", "Head",
            "L Clavicle", "L UpperArm", "L Forearm", "L Hand",
            "R Clavicle", "R UpperArm", "R Forearm", "R Hand",
            "L Thigh", "L Calf", "L Foot", "L Toe0",
            "R Thigh", "R Calf", "R Foot", "R Toe0",
        };

        /// "body" (default), "all", or a comma separated list of bone names.
        public List<int> Set(string spec)
        {
            spec = string.IsNullOrWhiteSpace(spec) ? "body" : spec.Trim();
            if (spec.Equals("all", StringComparison.OrdinalIgnoreCase))
                return Enumerable.Range(0, Count).ToList();
            if (spec.Equals("body", StringComparison.OrdinalIgnoreCase))
            {
                var set = new List<int>();
                foreach (string s in BodyShortNames)
                {
                    int i = Enumerable.Range(0, Count).FirstOrDefault(k => string.Equals(Short(Name(k)), s, StringComparison.OrdinalIgnoreCase));
                    if (string.Equals(Short(Name(i)), s, StringComparison.OrdinalIgnoreCase))
                        set.Add(i);
                }
                return set;
            }
            return spec.Split(',').Where(s => s.Trim().Length > 0).Select(Find).Distinct().ToList();
        }

        /// Children that give the bone's limb direction, best first. Empty when it is ambiguous
        /// (e.g. Pelvis -> L Thigh / R Thigh).
        public List<int> DirectionChildren(int i)
        {
            var children = skeleton.bones[i].children;
            var body = children.Where(c => BodyShortNames.Contains(Short(c.name), StringComparer.OrdinalIgnoreCase)).ToList();
            if (body.Count > 0)
            {
                // the chain continues in the middle (COM -> Spine, Spine2 -> Neck), or in a single limb
                var center = body.Where(c => !Short(c.name).StartsWith("L ") && !Short(c.name).StartsWith("R ")).ToList();
                if (center.Count > 0) return center.Select(c => (int)c.idx).ToList();
                return body.Count == 1 ? new List<int> { body[0].idx } : new List<int>();
            }
            return children.Count == 1 ? new List<int> { children[0].idx } : new List<int>();
        }
    }
}
