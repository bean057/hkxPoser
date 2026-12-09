using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace hkxPoser
{
    /// Layer > Add Additive Layer: adds the motion of another animation (an idle's breathing and sway)
    /// on top of the open one, relative to a reference frame of that animation, with a weight and a
    /// bone mask. The result is previewed live (the editor keeps playing behind the dialog);
    /// Apply keeps it as one undoable step, Cancel puts the animation back.
    class AdditiveLayerForm : Form
    {
        // remembered for the next time the dialog opens
        static string lastSource;
        static int lastRef;
        static decimal lastWeight = 1m;
        static bool lastMatch = true;
        static HashSet<string> lastExcluded = new HashSet<string>();

        readonly Viewer viewer;
        readonly hkaAnimation baseAnim;    // the animation as it was when the dialog opened
        readonly string[] trackNames;
        readonly string[] trackGroup;
        hkaAnimation source;
        string sourcePath;
        bool applied, syncing;

        TextBox sourceBox;
        Label sourceInfo, statusLabel;
        NumericUpDown refBox, weightBox;
        TrackBar weightBar;
        CheckBox matchCheck;
        CheckedListBox boneList;
        readonly Dictionary<string, CheckBox> groupChecks = new Dictionary<string, CheckBox>();
        Button applyButton;

        /// Raised after every preview update (the editor starts playing so the motion is visible).
        public event EventHandler Previewed;

        static readonly string[] Groups =
            { "COM", "Pelvis", "Spine", "Neck & Head", "L Arm", "R Arm", "L Fingers", "R Fingers", "L Leg", "R Leg", "Root & Other" };

        public AdditiveLayerForm(Viewer viewer)
        {
            this.viewer = viewer;
            baseAnim = AnimOps.CloneAnimation(viewer.Animation);

            int n = baseAnim.numTransforms;
            hkaSkeleton skel = viewer.Skeleton;
            trackNames = new string[n];
            trackGroup = new string[n];
            for (int i = 0; i < n; i++)
            {
                trackNames[i] = i < skel.bones.Length ? skel.bones[i].name : "track " + i;
                trackGroup[i] = i < skel.bones.Length ? GroupOf(skel, i) : "Root & Other";
            }

            Text = "Add Additive Layer";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(600, 616);
            Build();
            RestoreSettings();

            Shown += (s, e) =>
            {
                if (lastSource != null && File.Exists(lastSource))
                    LoadSource(lastSource);
                else
                    UpdatePreview();
            };
            FormClosing += (s, e) =>
            {
                SaveSettings();
                if (!applied)
                    viewer.ReplaceAnimation(baseAnim);
            };
        }

        // ------------------------------------------------------------------ bone groups

        /// Group of a bone: the first of these bones found going up from it (itself included).
        static string GroupOf(hkaSkeleton skel, int i)
        {
            for (hkaBone b = skel.bones[i]; b != null; b = b.parent)
            {
                string name = b.name;
                if (name.StartsWith("NPC L Finger")) return "L Fingers";
                if (name.StartsWith("NPC R Finger")) return "R Fingers";
                switch (name)
                {
                    case "NPC L Thigh [LThg]": return "L Leg";
                    case "NPC R Thigh [RThg]": return "R Leg";
                    case "NPC L Clavicle [LClv]": return "L Arm";
                    case "NPC R Clavicle [RClv]": return "R Arm";
                    case "NPC Neck [Neck]": return "Neck & Head";
                    case "NPC Spine [Spn0]": return "Spine";
                    case "NPC Pelvis [Pelv]": return "Pelvis";
                    case "NPC COM [COM ]": return "COM";
                }
            }
            return "Root & Other";
        }

        static string ShortName(string name)
        {
            if (name.StartsWith("NPC "))
                name = name.Substring(4);
            int k = name.IndexOf(" [");
            return k > 0 ? name.Substring(0, k) : name;
        }

        // ------------------------------------------------------------------ layout

        void Build()
        {
            int y = 10;
            Controls.Add(new Label { Text = "Motion from", Left = 10, Top = y + 4, Width = 104 });
            sourceBox = new TextBox { Left = 116, Top = y, Width = 384, ReadOnly = true };
            Controls.Add(sourceBox);
            var browse = new Button { Text = "Browse...", Left = 506, Top = y - 1, Width = 84, Height = 25 };
            browse.Click += (s, e) => Browse();
            Controls.Add(browse);
            y += 28;
            sourceInfo = new Label { Left = 116, Top = y, Width = 474, Height = 18, ForeColor = Color.DimGray,
                Text = "An idle (e.g. win32\\idlesitledge.hkx): its breathing / sway goes on top of this animation." };
            Controls.Add(sourceInfo);
            y += 28;

            Controls.Add(new Label { Text = "Reference frame", Left = 10, Top = y + 3, Width = 104 });
            refBox = new NumericUpDown { Left = 116, Top = y, Width = 70, Minimum = 0, Maximum = 0 };
            refBox.ValueChanged += (s, e) => UpdatePreview();
            Controls.Add(refBox);
            Controls.Add(new Label { Left = 196, Top = y + 3, Width = 394, Height = 18, ForeColor = Color.DimGray,
                Text = "Neutral frame: the layer adds each frame's difference from it." });
            y += 30;

            Controls.Add(new Label { Text = "Weight", Left = 10, Top = y + 3, Width = 104 });
            weightBox = new NumericUpDown { Left = 116, Top = y, Width = 70, Minimum = 0m, Maximum = 3m, DecimalPlaces = 2, Increment = 0.05m, Value = 1m };
            weightBox.ValueChanged += (s, e) =>
            {
                int v = (int)Math.Round(weightBox.Value * 100m);
                if (weightBar.Value != Math.Min(weightBar.Maximum, v))
                    weightBar.Value = Math.Min(weightBar.Maximum, v);
                UpdatePreview();
            };
            Controls.Add(weightBox);
            weightBar = new TrackBar { Left = 192, Top = y - 2, Width = 204, Height = 28, AutoSize = false, Minimum = 0, Maximum = 200,
                TickFrequency = 25, SmallChange = 5, LargeChange = 25, Value = 100 };
            weightBar.ValueChanged += (s, e) =>
            {
                decimal v = weightBar.Value / 100m;
                if (weightBar.Value < weightBar.Maximum || weightBox.Value < v)
                    if (weightBox.Value != v) weightBox.Value = v;
            };
            Controls.Add(weightBar);
            Controls.Add(new Label { Left = 402, Top = y + 3, Width = 188, Height = 18, ForeColor = Color.DimGray, Text = "1 = as strong as the source" });
            y += 32;

            matchCheck = new CheckBox { Left = 116, Top = y, Width = 474, Checked = true, Text = "Make this animation as long as the source" };
            matchCheck.CheckedChanged += (s, e) => UpdatePreview();
            Controls.Add(matchCheck);
            y += 30;

            var bones = new GroupBox { Text = "Bones that get the motion", Left = 10, Top = y, Width = 580, Height = 400 };
            Controls.Add(bones);

            int gy = 22;
            foreach (string g in Groups)
            {
                string group = g;
                var c = new CheckBox { Text = g.Replace("&", "&&"), Left = 12, Top = gy, Width = 150, ThreeState = true, AutoCheck = false };
                c.Click += (s, e) => SetGroup(group, c.CheckState != CheckState.Checked);
                groupChecks[g] = c;
                bones.Controls.Add(c);
                gy += 24;
            }
            gy += 6;
            AddPreset(bones, "All", 12, gy, Groups);
            AddPreset(bones, "None", 86, gy);
            gy += 30;
            AddPreset(bones, "Torso && Head", 12, gy, "Spine", "Neck & Head");
            gy += 30;
            AddPreset(bones, "Upper Body", 12, gy, "Spine", "Neck & Head", "L Arm", "R Arm", "L Fingers", "R Fingers");

            boneList = new CheckedListBox { Left = 172, Top = 22, Width = 396, Height = 366, CheckOnClick = true, IntegralHeight = false, MultiColumn = false };
            for (int i = 0; i < trackNames.Length; i++)
                boneList.Items.Add(string.Format("{0,3}  {1}   ({2})", i, ShortName(trackNames[i]), trackGroup[i]), true);
            boneList.ItemCheck += (s, e) =>
            {
                if (syncing) return;
                BeginInvoke((Action)(() => { RefreshGroupChecks(); UpdatePreview(); }));
            };
            bones.Controls.Add(boneList);
            y += 408;

            statusLabel = new Label { Left = 10, Top = y + 6, Width = 400, Height = 36, ForeColor = Color.DimGray };
            Controls.Add(statusLabel);
            applyButton = new Button { Text = "Apply", Left = 416, Top = y + 6, Width = 84, Height = 28 };
            applyButton.Click += (s, e) => { applied = true; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(applyButton);
            var cancel = new Button { Text = "Cancel", Left = 506, Top = y + 6, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
            Controls.Add(cancel);
            AcceptButton = applyButton;
            CancelButton = cancel;
        }

        void AddPreset(Control parent, string text, int x, int y, params string[] groups)
        {
            var b = new Button { Text = text, Left = x, Top = y, Width = groups.Length == 0 || groups.Length == Groups.Length ? 70 : 144, Height = 26 };
            b.Click += (s, e) => SetGroups(new HashSet<string>(groups));
            parent.Controls.Add(b);
        }

        void SetGroup(string group, bool on)
        {
            syncing = true;
            for (int i = 0; i < trackGroup.Length; i++)
                if (trackGroup[i] == group)
                    boneList.SetItemChecked(i, on);
            syncing = false;
            RefreshGroupChecks();
            UpdatePreview();
        }

        void SetGroups(HashSet<string> groups)
        {
            syncing = true;
            for (int i = 0; i < trackGroup.Length; i++)
                boneList.SetItemChecked(i, groups.Contains(trackGroup[i]));
            syncing = false;
            RefreshGroupChecks();
            UpdatePreview();
        }

        void RefreshGroupChecks()
        {
            foreach (string g in Groups)
            {
                int on = 0, all = 0;
                for (int i = 0; i < trackGroup.Length; i++)
                    if (trackGroup[i] == g)
                    {
                        all++;
                        if (boneList.GetItemChecked(i)) on++;
                    }
                CheckBox c = groupChecks[g];
                c.Enabled = all > 0;
                c.CheckState = on == 0 ? CheckState.Unchecked : on == all ? CheckState.Checked : CheckState.Indeterminate;
            }
        }

        // ------------------------------------------------------------------ settings

        void RestoreSettings()
        {
            syncing = true;
            for (int i = 0; i < trackNames.Length; i++)
                boneList.SetItemChecked(i, !lastExcluded.Contains(trackNames[i]));
            syncing = false;
            RefreshGroupChecks();
            weightBox.Value = lastWeight;
            matchCheck.Checked = lastMatch;
        }

        void SaveSettings()
        {
            lastSource = sourcePath ?? lastSource;
            lastRef = (int)refBox.Value;
            lastWeight = weightBox.Value;
            lastMatch = matchCheck.Checked;
            lastExcluded = new HashSet<string>(Enumerable.Range(0, trackNames.Length)
                .Where(i => !boneList.GetItemChecked(i)).Select(i => trackNames[i]));
        }

        // ------------------------------------------------------------------ source and preview

        void Browse()
        {
            string dir = lastSource != null ? Path.GetDirectoryName(lastSource) : Path.Combine(Application.StartupPath, "win32");
            using (var dialog = new OpenFileDialog
            {
                Title = "Animation whose motion is added",
                Filter = "Animations (*.hkx;*.bin)|*.hkx;*.bin|All files|*.*",
                InitialDirectory = Directory.Exists(dir) ? dir : Application.StartupPath,
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    LoadSource(dialog.FileName);
            }
        }

        void LoadSource(string path)
        {
            hkaAnimation loaded;
            Cursor = Cursors.WaitCursor;
            try { loaded = Viewer.ReadAnimationFile(path); }
            finally { Cursor = Cursors.Default; }
            if (loaded == null)
            {
                MessageBox.Show(this, "Could not load:\n" + path + "\n\nThe Havok tools failed; see the console window.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool sameFile = sourcePath != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase);
            int keepRef = sameFile ? (int)refBox.Value : path == lastSource ? lastRef : 0;
            source = loaded;
            sourcePath = Path.GetFullPath(path);
            sourceBox.Text = sourcePath;
            sourceBox.SelectionStart = sourceBox.Text.Length;

            syncing = true; // one preview below, not one per changed control
            refBox.Maximum = source.pose.Length - 1;
            refBox.Value = Math.Min(keepRef, source.pose.Length - 1);
            syncing = false;

            string tracks = source.numTransforms < baseAnim.numTransforms
                ? string.Format("   (only {0} bone tracks: bones {0}+ keep their pose)", source.numTransforms) : "";
            sourceInfo.Text = string.Format("{0} frames, {1:0.00} s, {2} bone tracks{3}",
                source.pose.Length, source.duration, source.numTransforms, tracks);
            UpdatePreview();
        }

        List<int> SelectedTracks()
        {
            var tracks = new List<int>();
            for (int i = 0; i < trackNames.Length; i++)
                if (boneList.GetItemChecked(i))
                    tracks.Add(i);
            return tracks;
        }

        void UpdatePreview()
        {
            if (syncing || matchCheck == null)
                return;

            bool lengthsDiffer = source != null && source.pose.Length != baseAnim.pose.Length;
            matchCheck.Enabled = lengthsDiffer;
            matchCheck.Text = source == null
                ? "Make this animation as long as the source"
                : lengthsDiffer
                    ? string.Format("As long as the source: {0} → {1} frames, {2:0.00} s (holds its own frames)",
                        baseAnim.pose.Length, source.pose.Length, source.duration)
                    : string.Format("Both animations have {0} frames", source.pose.Length);

            if (source == null)
            {
                applyButton.Enabled = false;
                statusLabel.Text = "Choose the animation whose motion is added.";
                return;
            }

            hkaAnimation preview = AnimOps.CloneAnimation(baseAnim);
            List<int> used = AnimOps.Additive(preview, source, (int)refBox.Value, SelectedTracks(), (float)weightBox.Value,
                matchCheck.Checked && lengthsDiffer);
            viewer.ReplaceAnimation(preview);

            string loop = !matchCheck.Checked && preview.pose.Length > source.pose.Length ? ", the motion loops" : "";
            statusLabel.Text = string.Format("Preview: {0} bones, weight {1:0.00}, {2} frames{3}.\nApply keeps it (Edit > Undo removes it again).",
                used.Count, weightBox.Value, preview.pose.Length, loop);
            applyButton.Enabled = true;
            Previewed?.Invoke(this, EventArgs.Empty);
        }

        /// The animation before the layer (for the undo step).
        public hkaAnimation Original { get { return baseAnim; } }
    }
}
