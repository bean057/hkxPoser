using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace hkxPoser
{
    /// Pose > Fix Contacts: sits the character at the height of a sitting animation, and brings feet and
    /// hands that are under the floor up to it (Core\ContactOps). Live preview; Apply keeps it as one
    /// undoable step, Cancel puts it back.
    class FixContactsForm : Form
    {
        // remembered for the next time the dialog opens
        static string lastRef;
        static bool lastSeat, lastThighs = true, lastFloor = true, lastRefAnkle = true, lastRaise, lastFlat = true, lastAllFrames = true;
        static decimal lastTolerance = 5, lastZ = 0, lastHand = 2;

        readonly Viewer viewer;
        readonly int frame;
        readonly AnimationState before;
        readonly hkaAnimation baked;   // the animation with the bone offsets in it: what is on screen
        ContactOps.Seat seat;
        string seatPath;
        bool applied, ready;

        TextBox refBox;
        Label refInfo, statusLabel;
        CheckBox seatCheck, thighCheck, floorCheck, ankleCheck, raiseCheck, flatCheck;
        NumericUpDown toleranceBox, zBox, handBox;
        RadioButton allFrames, oneFrame;
        Button applyButton;

        public FixContactsForm(Viewer viewer, int frame)
        {
            this.viewer = viewer;
            this.frame = frame;
            before = AnimationState.Capture(viewer);
            baked = before.Baked();

            Text = "Fix Contacts";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(480, 500);
            Build();

            Shown += (s, e) =>
            {
                if (lastRef != null && File.Exists(lastRef))
                    LoadReference(lastRef, false);
                ready = true;
                UpdatePreview();
            };
            FormClosing += (s, e) =>
            {
                lastRef = seatPath; lastSeat = seatCheck.Checked; lastThighs = thighCheck.Checked; lastFloor = floorCheck.Checked;
                lastRefAnkle = ankleCheck.Checked; lastRaise = raiseCheck.Checked; lastFlat = flatCheck.Checked; lastAllFrames = allFrames.Checked;
                lastTolerance = toleranceBox.Value; lastZ = zBox.Value; lastHand = handBox.Value;
                if (!applied)
                    before.Restore(viewer);
            };
        }

        void Build()
        {
            int y = 10;
            Controls.Add(new Label { Text = "Frames", Left = 10, Top = y + 3, Width = 70 });
            allFrames = new RadioButton { Text = string.Format("All ({0})", baked.pose.Length), Left = 84, Top = y, Width = 100, Checked = lastAllFrames };
            oneFrame = new RadioButton { Text = "Only frame " + frame, Left = 190, Top = y, Width = 200, Checked = !lastAllFrames };
            allFrames.CheckedChanged += (s, e) => UpdatePreview();
            Controls.Add(allFrames);
            Controls.Add(oneFrame);
            y += 30;
            Controls.Add(new Label { Text = "Sits like", Left = 10, Top = y + 4, Width = 70 });
            refBox = new TextBox { Left = 84, Top = y, Width = 296, ReadOnly = true };
            Controls.Add(refBox);
            var browse = new Button { Text = "Browse...", Left = 386, Top = y - 1, Width = 84, Height = 25 };
            browse.Click += (s, e) => Browse();
            Controls.Add(browse);
            y += 27;
            refInfo = new Label { Left = 84, Top = y, Width = 386, Height = 18, ForeColor = Color.DimGray, Text = NoReference };
            Controls.Add(refInfo);
            y += 28;

            var sit = new GroupBox { Left = 10, Top = y, Width = 460, Height = 104 };
            Controls.Add(sit);
            seatCheck = Check(sit, "Sit at its height", 10, 0, 116, lastSeat);
            thighCheck = Check(sit, "On a chair, lift thighs hanging more than", 12, 24, 262, lastThighs);
            toleranceBox = Number(sit, 278, 24, 0, 60, 0, 1, lastTolerance);
            sit.Controls.Add(new Label { Text = "degrees lower", Left = 352, Top = 27, Width = 100 });
            sit.Controls.Add(new Label { Left = 12, Top = 54, Width = 440, Height = 40, ForeColor = Color.DimGray,
                Text = "The whole body moves up or down by one amount until the hips are at the\nheight of that animation. Lifted thighs keep the feet at their height." });
            y += 112;

            var floor = new GroupBox { Left = 10, Top = y, Width = 460, Height = 164 };
            Controls.Add(floor);
            floorCheck = Check(floor, "Keep above the floor", 10, 0, 146, lastFloor);
            floor.Controls.Add(new Label { Text = "Floor height", Left = 12, Top = 27, Width = 90 });
            zBox = Number(floor, 104, 24, -200, 300, 1, 1, lastZ);
            floor.Controls.Add(new Label { Text = "Lowest wrist above it", Left = 196, Top = 27, Width = 140 });
            handBox = Number(floor, 340, 24, 0, 20, 1, 0.5m, lastHand);
            ankleCheck = Check(floor, "Ankles as low as in the \"Sits like\" animation (off: soles on the floor)", 12, 54, 436, lastRefAnkle);
            raiseCheck = Check(floor, "Raise the whole body instead of bending the legs", 12, 78, 436, lastRaise);
            flatCheck = Check(floor, "Lay hands that go through the floor flat on it", 12, 102, 436, lastFlat);
            floor.Controls.Add(new Label { Left = 12, Top = 130, Width = 440, Height = 20, ForeColor = Color.DimGray,
                Text = "Floor height 0 = the character's root; 70 units = 1 m." });
            y += 172;

            statusLabel = new Label { Left = 10, Top = y, Width = 460, Height = 70, ForeColor = Color.DimGray };
            Controls.Add(statusLabel);
            applyButton = new Button { Text = "Apply", Left = 296, Top = ClientSize.Height - 36, Width = 84, Height = 28, Enabled = false };
            applyButton.Click += (s, e) => Apply();
            Controls.Add(applyButton);
            var cancel = new Button { Text = "Cancel", Left = 386, Top = ClientSize.Height - 36, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
            Controls.Add(cancel);
            AcceptButton = applyButton;
            CancelButton = cancel;
        }

        const string NoReference = "Optional: a sitting animation, e.g. win32\\idlesitledge.hkx";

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

        void Browse()
        {
            using (var dialog = new OpenFileDialog { Filter = "animations|*.hkx;*.bin", Title = "Sitting animation" })
            {
                string dir = seatPath != null ? Path.GetDirectoryName(seatPath) : Path.Combine(Application.StartupPath, "win32");
                if (Directory.Exists(dir))
                    dialog.InitialDirectory = dir;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    LoadReference(dialog.FileName, true);
            }
        }

        /// Reads the reference animation. Picking one by hand also switches "Sit at its height" on.
        void LoadReference(string path, bool picked)
        {
            ContactOps.Seat loaded = null;
            string problem = "could not be read";
            Cursor = Cursors.WaitCursor;
            try
            {
                hkaAnimation anim = Viewer.ReadAnimationFile(path);
                if (anim != null)
                    loaded = ContactOps.ReadSeat(anim, viewer.Skeleton);
            }
            catch (Exception e) { problem = e.Message; }
            finally { Cursor = Cursors.Default; }
            if (loaded == null)
            {
                if (picked)
                    MessageBox.Show(this, Path.GetFileName(path) + ": " + problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            seat = loaded;
            seatPath = path;
            refBox.Text = path;
            refBox.Select(path.Length, 0);
            refInfo.Text = string.Format("{0}: hips at {1:0.0}, lowest ankle {2:0.0}", KindText(seat.Kind), seat.Pelvis, seat.Ankle);
            bool was = ready;
            ready = false; // one update below, not one for each control
            if (picked)
                seatCheck.Checked = seat.Kind != "standing";
            ready = was;
            UpdatePreview();
        }

        static string KindText(string kind)
        {
            switch (kind)
            {
                case "chair": return "Chair";
                case "ledge": return "Ledge (legs hanging)";
                case "floor": return "On the floor";
                default: return "Standing";
            }
        }

        void UpdatePreview()
        {
            if (!ready)
                return;
            bool sits = seat != null && seat.Kind != "standing";
            seatCheck.Enabled = sits;
            thighCheck.Enabled = sits && seatCheck.Checked && seat.Kind == "chair";
            toleranceBox.Enabled = thighCheck.Enabled && thighCheck.Checked;
            zBox.Enabled = handBox.Enabled = raiseCheck.Enabled = flatCheck.Enabled = floorCheck.Checked;
            ankleCheck.Enabled = floorCheck.Checked && sits;

            int from = allFrames.Checked ? 0 : frame, to = allFrames.Checked ? baked.pose.Length - 1 : frame;
            hkaAnimation anim = AnimOps.CloneAnimation(baked);
            var lines = new List<string>();
            bool changed = false;
            try
            {
                if (sits && seatCheck.Checked)
                {
                    var r = ContactOps.SitOn(anim, viewer.Skeleton, from, to, seat, thighCheck.Checked, (float)toleranceBox.Value);
                    bool moved = Math.Abs(r.MovedBy) > 0.05f;
                    changed |= moved || r.Thighs.Count > 0;
                    string text = moved ? string.Format("body {0} by {1:0.0}", r.MovedBy > 0 ? "raised" : "lowered", Math.Abs(r.MovedBy)) : "hips at that height already";
                    foreach (var t in r.Thighs)
                        text += string.Format("; {0} thigh {1:0}° → {2:0}°", t.Side, t.PitchBefore, t.PitchAfter);
                    lines.Add("Seat: " + text);
                }
                if (floorCheck.Checked)
                    changed |= FixFloor(anim, from, to, sits, lines);
            }
            catch (ArgumentException e) // a bone without a track
            {
                anim = AnimOps.CloneAnimation(baked);
                changed = false;
                lines.Clear();
                lines.Add(e.Message);
            }
            viewer.ClearPatch();
            viewer.ReplaceAnimation(anim);
            statusLabel.Text = lines.Count == 0 ? "Nothing chosen" : string.Join("\n", lines);
            applyButton.Enabled = changed;
        }

        bool FixFloor(hkaAnimation anim, int from, int to, bool sits, List<string> lines)
        {
            var settings = new ContactOps.FloorSettings
            {
                Z = (float)zBox.Value, Hand = (float)handBox.Value, RaiseBody = raiseCheck.Checked, Reference = sits ? seat : null,
                Ankle = sits && ankleCheck.Checked ? seat.Ankle : (float?)null,
            };
            var r = ContactOps.Floor(anim, viewer.Skeleton, from, to, settings);
            var did = new List<string>();
            var notes = new List<string>();
            if (r.BodyRaised > 0f)
                did.Add(string.Format("body raised by {0:0.0}", r.BodyRaised));
            foreach (var l in r.Limbs)
            {
                if (l.Frames > 0) did.Add(string.Format("{0} {1:0.0} → {2:0.0}", l.Name, l.LowestBefore, l.LowestAfter));
                if (l.Note != null) notes.Add(l.Name + " " + l.Note);
            }
            if (r.Note != null)
                notes.Add(r.Note);
            if (flatCheck.Checked && r.Kind != "ledge")
                foreach (string side in new[] { "L", "R" })
                {
                    HandOps.Hand hand = HandOps.Find(viewer.Skeleton, anim, side);
                    if (hand != null && HandOps.LiftFingers(anim, viewer.Skeleton, hand, from, to, settings.Z, 0.8f).Frames.Count > 0)
                        did.Add(side + " hand laid flat");
                }
            lines.Add("Floor: " + (did.Count == 0 ? "nothing under it" : string.Join(", ", did)));
            lines.AddRange(notes);
            if (did.Count == 0 && notes.Count > 0)
                lines.Remove("Floor: nothing under it");
            return did.Count > 0;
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
