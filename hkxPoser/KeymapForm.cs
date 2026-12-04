using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace hkxPoser
{
    /// Help > Keyboard Shortcuts: every action with its current key, grouped by menu.
    public class KeymapForm : Form
    {
        public KeymapForm(IList<EditorAction> actions)
        {
            Text = "Keyboard Shortcuts";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 600);
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.F1) Close(); };

            var list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                Font = new Font("Segoe UI", 9f),
            };
            list.Columns.Add("Action", 270);
            list.Columns.Add("Key", 120);
            list.Columns.Add("Id", 150);

            var groups = new Dictionary<string, ListViewGroup>();
            foreach (EditorAction a in actions)
            {
                string groupName = a.Menu == null ? "Keyboard" : a.Menu.Replace("&", "").Replace("/", " > ");
                ListViewGroup g;
                if (!groups.TryGetValue(groupName, out g))
                {
                    g = new ListViewGroup(groupName);
                    groups[groupName] = g;
                    list.Groups.Add(g);
                }
                string text = a.Text.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
                string key = Keymap.ToText(a.Key);
                if (a.ShiftFine && key.Length > 0)
                    key += "  (Shift: fine)";
                var item = new ListViewItem(new[] { text, key, a.Id }, g);
                if (a.Key == Keys.None)
                    item.ForeColor = Color.Gray;
                list.Items.Add(item);
            }

            var note = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                Padding = new Padding(8, 4, 8, 4),
                Font = new Font("Segoe UI", 9f),
                Text = "Keys are read from keymap.xml next to hkxPoser.exe.\n" +
                       "Change them with Help > Edit keymap.xml, then Help > Reload Keymap.",
            };

            Controls.Add(list);
            Controls.Add(note);
        }
    }
}
