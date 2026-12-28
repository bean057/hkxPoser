using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace hkxPoser
{
    /// Pose > Fix Fingers: limits how far fingers bend and lays hands that go through the floor flat
    /// on it (Core\HandOps). Live preview; Apply keeps it as one undoable step, Cancel puts it back.
    class FixFingersForm : Form
    {
        // remembered for the next time the dialog opens
        static bool lastLimit = true, lastFloor = true, lastReset = true, lastAllFrames = true, lastLeft = true, lastRight = true;
        static decimal lastBend = 110, lastOff = 90, lastZ = 0, lastClearance = 0.8m;

        readonly Viewer viewer;
        readonly int frame;
        readonly AnimationState before;
        readonly hkaAnimation baked;   // the animation with the bone offsets in it: what is on screen
        bool applied, ready;

        CheckBox leftCheck, rightCheck, limitCheck, resetCheck, floorCheck;
        NumericUpDown bendBox, offBox, zBox, clearanceBox;
        RadioButton allFrames, oneFrame;
        Label statusLabel;
        Button applyButton;

        public FixFingersForm(Viewer viewer, int frame)
        {
            this.viewer = viewer;
            this.frame = frame;
            before = AnimationState.Capture(viewer);
            baked = before.Baked();

            Text = "Fix Fingers";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(460, 412);
            Build();

            Shown += (s, e) => { ready = true; UpdatePreview(); };
            FormClosing += (s, e) =>
            {
                lastLimit = limitCheck.Checked; lastFloor = floorCheck.Checked; lastReset = resetCheck.Checked;
                lastAllFrames = allFrames.Checked; lastLeft = leftCheck.Checked; lastRight = rightCheck.Checked;
                lastBend = bendBox.Value; lastOff = offBox.Value; lastZ = zBox.Value; lastClearance = clearanceBox.Value;
                if (!applied)
                    before.Restore(viewer);
            };
        }

        void Build()
        {
            int y = 10;
            Controls.Add(new Label { Text = "Hands", Left = 10, Top = y + 3, Width = 70 });
            leftCheck = Check(this, "Left", 84, y, 70, lastLeft);
            rightCheck = Check(this, "Right", 160, y, 70, lastRight);
            y += 26;
            Controls.Add(new Label { Text = "Frames", Left = 10, Top = y + 3, Width = 70 });
            allFrames = new RadioButton { Text = string.Format("All ({0})", baked.pose.Length), Left = 84, Top = y, Width = 100, Checked = lastAllFrames };
            oneFrame = new RadioButton { Text = "Only frame " + frame, Left = 190, Top = y, Width = 200, Checked = !lastAllFrames };
            allFrames.CheckedChanged += (s, e) => UpdatePreview();
            Controls.Add(allFrames);
            Controls.Add(oneFrame);
            y += 34;

            var limit = new GroupBox { Left = 10, Top = y, Width = 440, Height = 126 };
            Controls.Add(limit);
            limitCheck = Check(limit, "Limit bends", 10, 0, 94, lastLimit);
            limit.Controls.Add(new Label { Text = "Each joint bends at most", Left = 12, Top = 27, Width = 200 });
            bendBox = Number(limit, 216, 24, 10, 180, 0, 5, lastBend);
            limit.Controls.Add(new Label { Text = "degrees", Left = 290, Top = 27, Width = 120 });
            resetCheck = Check(limit, "Open fingers pointing over", 12, 51, 200, lastReset);
            offBox = Number(limit, 216, 51, 10, 179, 0, 5, lastOff);
            limit.Controls.Add(new Label { Text = "degrees off the hand", Left = 290, Top = 54, Width = 140 });
            limit.Controls.Add(new Label { Left = 12, Top = 80, Width = 420, Height = 36, ForeColor = Color.DimGray,
                Text = "An opened finger gets the rest pose in all chosen frames.\nTurn this off for tight fists." });
            y += 134;

            var floor = new GroupBox { Left = 10, Top = y, Width = 440, Height = 120 };
            Controls.Add(floor);
            floorCheck = Check(floor, "Keep above the floor", 10, 0, 146, lastFloor);
            floor.Controls.Add(new Label { Text = "Floor height", Left = 12, Top = 27, Width = 90 });
            zBox = Number(floor, 104, 24, -200, 300, 1, 1, lastZ);
            floor.Controls.Add(new Label { Text = "Finger thickness", Left = 196, Top = 27, Width = 104 });
            clearanceBox = Number(floor, 304, 24, 0, 5, 1, 0.1m, lastClearance);
            floor.Controls.Add(new Label { Left = 12, Top = 54, Width = 420, Height = 54, ForeColor = Color.DimGray,
                Text = "The hand turns at the wrist until it lies on the floor, then the fingers\nstraighten. The wrist itself stays where it is.\nFloor height 0 = the character's feet; 70 units = 1 m." });
            y += 128;

            statusLabel = new Label { Left = 10, Top = y, Width = 264, Height = 52, ForeColor = Color.DimGray };
            Controls.Add(statusLabel);
            applyButton = new Button { Text = "Apply", Left = 276, Top = y + 8, Width = 84, Height = 28, Enabled = false };
            applyButton.Click += (s, e) => Apply();
            Controls.Add(applyButton);
            var cancel = new Button { Text = "Cancel", Left = 366, Top = y + 8, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
            Controls.Add(cancel);
            AcceptButton = applyButton;
            CancelButton = cancel;
        }

        CheckBox Check(Control parent, string text, int x, int y, int width, bool on)
        {
            var c = new CheckBox { Text = text, Left = x, Top = y, Width = width, Height = 22, Checked = on };
            c.CheckedChanged += (s, e) => UpdatePreview();
            parent.Controls.Add(c);
            return c;
        }

        NumericUpDown Number(Control parent, int x, int y, decimal min, decimal max, int decimals, decimal step, decimal value)
        {
            var n = new NumericUpDown { Left = x, Top = y, Width = 68, Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = step, Value = value };
            n.ValueChanged += (s, e) => UpdatePreview();
            parent.Controls.Add(n);
            return n;
        }

        void UpdatePreview()
        {
            if (!ready)
                return;
            bendBox.Enabled = resetCheck.Enabled = limitCheck.Checked;
            offBox.Enabled = limitCheck.Checked && resetCheck.Checked;
            zBox.Enabled = clearanceBox.Enabled = floorCheck.Checked;

            int from = allFrames.Checked ? 0 : frame, to = allFrames.Checked ? baked.pose.Length - 1 : frame;
            hkaAnimation anim = AnimOps.CloneAnimation(baked);
            var changed = new HashSet<int>();
            var lines = new List<string>();
            foreach (string side in new[] { "L", "R" })
            {
                if (!(side == "L" ? leftCheck : rightCheck).Checked)
                    continue;
                string name = side == "L" ? "Left" : "Right";
                HandOps.Hand hand = HandOps.Find(viewer.Skeleton, anim, side);
                if (hand == null)
                {
                    lines.Add(name + ": no finger tracks");
                    continue;
                }
                var did = new List<string>();
                if (limitCheck.Checked)
                {
                    var r = HandOps.LimitFingers(anim, viewer.Skeleton, hand, from, to, (float)bendBox.Value, resetCheck.Checked ? (float)offBox.Value : 180f, null);
                    changed.UnionWith(r.Frames);
                    if (r.Limited.Count > 0) did.Add(r.Limited.Count + (r.Limited.Count == 1 ? " joint limited" : " joints limited"));
                    if (r.Reset.Count > 0) did.Add(string.Join(", ", r.Reset) + " opened");
                }
                if (floorCheck.Checked)
                {
                    float z = (float)zBox.Value, clearance = (float)clearanceBox.Value;
                    var r = HandOps.LiftFingers(anim, viewer.Skeleton, hand, from, to, z, clearance);
                    changed.UnionWith(r.Frames);
                    if (r.Frames.Count > 0) did.Add("raised from the floor");
                    if (r.WristUnder > 0) did.Add("wrist under the floor in " + r.WristUnder + (r.WristUnder == 1 ? " frame" : " frames"));
                }
                lines.Add(name + ": " + (did.Count == 0 ? "nothing to fix" : string.Join("; ", did)));
            }
            lines.Add(string.Format("{0} of {1} frames change", changed.Count, to - from + 1));
            viewer.ClearPatch();
            viewer.ReplaceAnimation(anim);
            statusLabel.Text = string.Join("\n", lines);
            applyButton.Enabled = changed.Count > 0;
        }

        void Apply()
        {
            viewer.command_man.Execute(new AnimationStateCommand(viewer, before, AnimationState.Capture(viewer)));
            applied = true;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
