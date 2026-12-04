using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml;

namespace hkxPoser
{
    /// One user command: shown in the menu and the keymap window, bound to a key.
    public class EditorAction
    {
        public string Id;              // stable name used in keymap.xml, e.g. "Pose.Copy"
        public string Menu;            // menu path, e.g. "Pose" or "Bone/Select"; null = keyboard only
        public string Text;            // menu text
        public Keys DefaultKey;
        public Keys Key;               // current binding (Keys.None = unbound)
        public Action<bool> Run;       // argument: fine (Shift held for a ShiftFine action)
        public bool BoneEdit;          // records an undoable bone change (ends on key up)
        public bool ShiftFine;         // Shift+key runs the same action with fine = true
        public bool SeparatorBefore;
        public Func<bool> Checked;     // shows a check mark in the menu

        public string Category { get { return Menu == null ? "Keyboard" : Menu.Split('/')[0]; } }
    }

    /// Loads and saves key bindings (keymap.xml) and converts keys to/from text.
    public static class Keymap
    {
        public static string FilePath { get { return Path.Combine(Application.StartupPath, "keymap.xml"); } }

        /// Applies defaults, then keymap.xml if present (creating it with defaults otherwise).
        /// Returns warnings (unknown actions, bad keys, duplicates).
        public static List<string> Load(IList<EditorAction> actions)
        {
            var warnings = new List<string>();
            foreach (var a in actions)
                a.Key = a.DefaultKey;

            if (!File.Exists(FilePath))
            {
                try { Save(actions); }
                catch (Exception e) { warnings.Add("Cannot write " + FilePath + ": " + e.Message); }
                return warnings;
            }

            try
            {
                var doc = new XmlDocument();
                doc.Load(FilePath);
                foreach (XmlElement e in doc.SelectNodes("/keymap/bind"))
                {
                    string id = e.GetAttribute("action");
                    var action = actions.FirstOrDefault(a => a.Id == id);
                    if (action == null) { warnings.Add("Unknown action: " + id); continue; }
                    Keys key;
                    if (TryParse(e.GetAttribute("key"), out key))
                        action.Key = key;
                    else
                        warnings.Add(string.Format("Bad key \"{0}\" for {1}", e.GetAttribute("key"), id));
                }
            }
            catch (Exception e)
            {
                warnings.Add("Cannot read " + FilePath + ": " + e.Message + " (defaults used)");
            }

            foreach (var g in actions.Where(a => a.Key != Keys.None).GroupBy(a => a.Key).Where(g => g.Count() > 1))
                warnings.Add(string.Format("{0} is bound to {1}", ToText(g.Key), string.Join(", ", g.Select(a => a.Id))));
            return warnings;
        }

        public static void Save(IList<EditorAction> actions)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<!--");
            sb.AppendLine("  hkxPoser keymap. Edit the key attribute, then Help > Reload Keymap.");
            sb.AppendLine("  Examples: Ctrl+E, Ctrl+Shift+V, Shift+Right, Q, 1, F1, [, ], Space, Home. Empty key = unbound.");
            sb.AppendLine("  Actions marked (Shift = fine) also run with Shift held, using a smaller step.");
            sb.AppendLine("-->");
            sb.AppendLine("<keymap>");
            foreach (var a in actions)
                sb.AppendFormat("  <bind action=\"{0}\" key=\"{1}\" />  <!-- {2}{3} -->\r\n",
                    a.Id, ToText(a.Key), (a.Menu ?? "Keyboard") + " > " + a.Text.Replace("&&", "&").Replace("--", "-"),
                    a.ShiftFine ? " (Shift = fine)" : "");
            sb.AppendLine("</keymap>");
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }

        static readonly Dictionary<string, Keys> aliases = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase)
        {
            { "[", Keys.OemOpenBrackets }, { "]", Keys.OemCloseBrackets },
            { "-", Keys.OemMinus }, { "=", Keys.Oemplus }, { "+", Keys.Oemplus },
            { ",", Keys.Oemcomma }, { ".", Keys.OemPeriod }, { "/", Keys.OemQuestion },
            { ";", Keys.OemSemicolon }, { "'", Keys.OemQuotes }, { "`", Keys.Oemtilde }, { "\\", Keys.OemPipe },
            { "Esc", Keys.Escape }, { "Del", Keys.Delete }, { "Ins", Keys.Insert },
            { "PageUp", Keys.PageUp }, { "PageDown", Keys.PageDown }, { "Enter", Keys.Enter },
        };

        public static bool TryParse(string text, out Keys key)
        {
            key = Keys.None;
            text = (text ?? "").Trim();
            if (text.Length == 0)
                return true;

            // split on '+' but allow "Ctrl++" / "+" as the key itself
            var parts = new List<string>();
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '+' && i > start)
                {
                    parts.Add(text.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            parts.Add(text.Substring(start).Trim());

            Keys mods = Keys.None;
            for (int i = 0; i < parts.Count - 1; i++)
            {
                string m = parts[i].ToLowerInvariant();
                if (m == "ctrl" || m == "control") mods |= Keys.Control;
                else if (m == "shift") mods |= Keys.Shift;
                else if (m == "alt") mods |= Keys.Alt;
                else return false;
            }

            string k = parts[parts.Count - 1];
            Keys code;
            if (aliases.TryGetValue(k, out code)) { }
            else if (k.Length == 1 && char.IsDigit(k[0])) code = Keys.D0 + (k[0] - '0');
            else if (!Enum.TryParse(k, true, out code) || (code & Keys.Modifiers) != 0 || int.TryParse(k, out _))
                return false;

            key = mods | code;
            return true;
        }

        public static string ToText(Keys key)
        {
            if (key == Keys.None)
                return "";
            var sb = new StringBuilder();
            if ((key & Keys.Control) != 0) sb.Append("Ctrl+");
            if ((key & Keys.Shift) != 0) sb.Append("Shift+");
            if ((key & Keys.Alt) != 0) sb.Append("Alt+");
            Keys code = key & Keys.KeyCode;
            if (code >= Keys.D0 && code <= Keys.D9) sb.Append((char)('0' + (code - Keys.D0)));
            else
            {
                string alias = aliases.Where(p => p.Value == code).Select(p => p.Key).FirstOrDefault(s => s.Length == 1);
                if (code == Keys.Next) sb.Append("PageDown");
                else if (code == Keys.Prior) sb.Append("PageUp");
                else if (code == Keys.Return) sb.Append("Enter");
                else sb.Append(alias ?? code.ToString());
            }
            return sb.ToString();
        }
    }
}
