using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using SharpDX;

namespace hkxPoser
{
    /// Transform window: drag X/Y/Z buttons to move/rotate the selected bone,
    /// or type exact values (local translation in game units, rotation in degrees).
    public partial class Form2 : Form
    {
        internal Viewer viewer = null;

        TextBox[] locBoxes, rotBoxes;

        public Form2()
        {
            InitializeComponent();

            foreach (Control c in new Control[] { btnLocX, btnLocY, btnLocZ, btnRotX, btnRotY, btnRotZ, this })
            {
                c.MouseDown += Control_MouseDown;
                c.MouseMove += Control_MouseMove;
                c.MouseUp += Control_MouseUp;
            }

            locBoxes = new[] { txtLocX, txtLocY, txtLocZ };
            rotBoxes = new[] { txtRotX, txtRotY, txtRotZ };
            // The default UI font (Gulim on Korean Windows) draws '.' almost like ','.
            var valueFont = new Font("Segoe UI", 9f);
            foreach (TextBox t in locBoxes)
            {
                t.Font = valueFont;
                t.KeyDown += Value_KeyDown;
            }
            foreach (TextBox t in rotBoxes)
            {
                t.Font = valueFont;
                t.KeyDown += Value_KeyDown;
            }

            foreach (float s in Form1.RotationSteps)
                cmbStep.Items.Add(s.ToString(CultureInfo.InvariantCulture) + "°");
            cmbStep.SelectedIndexChanged += (s, e) =>
            {
                if (viewer != null && cmbStep.SelectedIndex >= 0)
                    viewer.KeyRotationStepDeg = Form1.RotationSteps[cmbStep.SelectedIndex];
            };

            toolTip1.SetToolTip(btnLocX, "Drag: move along X (left = bone axes, right = parent axes)");
            toolTip1.SetToolTip(btnRotX, "Drag: rotate about X (left = bone axes, right = parent axes)");
            toolTip1.SetToolTip(cmbStep, "Rotation per key press (Q/W, A/S, Z/X). [ and ] change it, Shift = fine");

            refreshTimer.Tick += (s, e) => RefreshValues();
            FormClosing += (s, e) => e.Cancel = true;
        }

        // ---------------- drag on X/Y/Z buttons ----------------

        System.Drawing.Point lastScreenPoint = System.Drawing.Point.Empty;

        private void Control_MouseDown(object sender, MouseEventArgs e)
        {
            this.ActiveControl = null;
            lastScreenPoint = e.Location;
            viewer.BeginBoneCommand();
        }

        private void Control_MouseMove(object sender, MouseEventArgs e)
        {
            if (viewer == null || !viewer.HasBoneCommand() || e.Button == MouseButtons.None)
                return;

            int dx = e.X - lastScreenPoint.X;
            int dy = e.Y - lastScreenPoint.Y;
            bool left = e.Button == MouseButtons.Left, right = e.Button == MouseButtons.Right;

            if (sender == btnLocX || sender == btnLocY || sender == btnLocZ)
            {
                Vector3 axis = sender == btnLocX ? Vector3.UnitX : sender == btnLocY ? Vector3.UnitY : Vector3.UnitZ;
                if (left) viewer.TranslateAxis(dx, dy, axis);
                else if (right) viewer.TranslateRootAxis(dx, dy, axis);
            }
            else if (sender == btnRotX || sender == btnRotY || sender == btnRotZ)
            {
                Vector3 axis = sender == btnRotX ? Vector3.UnitX : sender == btnRotY ? Vector3.UnitY : Vector3.UnitZ;
                if (left) viewer.RotateAxis(dx, dy, axis);
                else if (right) viewer.RotateCenterAxis(dx, dy, axis);
            }

            lastScreenPoint = e.Location;
            RefreshValues(true);
        }

        private void Control_MouseUp(object sender, MouseEventArgs e)
        {
            viewer.EndBoneCommand();
        }

        // ---------------- values ----------------

        bool Editing
        {
            get
            {
                foreach (TextBox t in locBoxes) if (t.Focused) return true;
                foreach (TextBox t in rotBoxes) if (t.Focused) return true;
                return false;
            }
        }

        static string F(float v, string format)
        {
            string s = v.ToString(format, CultureInfo.InvariantCulture);
            return s == "-0.000" || s == "-0.0" ? s.Substring(1) : s;
        }

        void RefreshValues(bool force = false)
        {
            if (viewer == null)
                return;

            int step = Array.FindIndex(Form1.RotationSteps, s => Math.Abs(s - viewer.KeyRotationStepDeg) < 1e-4f);
            if (!cmbStep.DroppedDown && cmbStep.SelectedIndex != step)
                cmbStep.SelectedIndex = step;

            if (!force && Editing)
                return;

            Vector3 t, r;
            bool has = viewer.GetSelectedBoneValues(out t, out r);
            for (int i = 0; i < 3; i++)
            {
                locBoxes[i].Enabled = rotBoxes[i].Enabled = has;
                string ls = has ? F(t[i], "0.000") : "";
                string rs = has ? F(r[i], "0.0") : "";
                if (locBoxes[i].Text != ls) locBoxes[i].Text = ls;
                if (rotBoxes[i].Text != rs) rotBoxes[i].Text = rs;
            }
        }

        static bool TryRead(TextBox box, out float value)
        {
            double d;
            string s = box.Text.Trim();
            bool ok = double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                   || double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d);
            value = (float)d;
            return ok && !double.IsNaN(d) && !double.IsInfinity(d);
        }

        void ApplyValues()
        {
            Vector3 t = Vector3.Zero, r = Vector3.Zero;
            for (int i = 0; i < 3; i++)
            {
                float v;
                if (!TryRead(locBoxes[i], out v)) { Flash(locBoxes[i]); return; }
                t[i] = v;
                if (!TryRead(rotBoxes[i], out v)) { Flash(rotBoxes[i]); return; }
                r[i] = v;
            }
            viewer.SetSelectedBoneValues(t, r);
            LeaveEditing();
        }

        void Flash(TextBox box)
        {
            box.BackColor = System.Drawing.Color.MistyRose;
            box.SelectAll();
            var timer = new Timer { Interval = 600 };
            timer.Tick += (s, e) => { box.BackColor = SystemColors.Window; timer.Dispose(); };
            timer.Start();
        }

        void LeaveEditing()
        {
            this.ActiveControl = null;
            var main = ParentForm as Form1;
            if (main != null)
                main.ReleaseTextFocus();
            RefreshValues(true);
        }

        private void Value_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ApplyValues();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                LeaveEditing();
            }
        }
    }
}
