using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using SharpDX;

namespace hkxPoser
{
    public partial class Form1 : Form
    {
        internal Viewer viewer = null;

        readonly List<EditorAction> actions = new List<EditorAction>();
        readonly Stopwatch playClock = new Stopwatch();
        bool playing;
        int playStartFrame;

        public Form1(Settings settings)
        {
            InitializeComponent();
            this.ClientSize = settings.ClientSize;
            viewer = new Viewer(settings);
            viewer.LoadAnimationEvent += viewer_LoadAnimationEvent;
            viewer.LimbDragStarted += (s, e) => StopPlay();

            BuildActions();
            LoadKeymap(false);
            BuildMenus();
            Shown += (s, e) => ReleaseTextFocus();

            if (viewer.InitializeGraphics(this))
            {
                timer1.Enabled = true;
            }
            UpdateStatus();
        }

        int CurrentFrame { get { return timeline.Value; } }

        // ------------------------------------------------------------------
        // actions
        // ------------------------------------------------------------------

        EditorAction Add(string id, string menu, string text, Keys key, Action<bool> run,
            bool boneEdit = false, bool shiftFine = false, bool separator = false, Func<bool> isChecked = null)
        {
            var a = new EditorAction
            {
                Id = id, Menu = menu, Text = text, DefaultKey = key, Run = run,
                BoneEdit = boneEdit, ShiftFine = shiftFine, SeparatorBefore = separator, Checked = isChecked
            };
            actions.Add(a);
            return a;
        }

        static readonly string[,] BoneHotkeys =
        {
            // id suffix, bone name, menu text, default key
            { "COM",       "NPC COM [COM ]",        "COM",            "Space" },
            { "Spine0",    "NPC Spine [Spn0]",      "Spine",          "1" },
            { "Spine1",    "NPC Spine1 [Spn1]",     "Spine 1",        "2" },
            { "Spine2",    "NPC Spine2 [Spn2]",     "Spine 2",        "3" },
            { "Neck",      "NPC Neck [Neck]",       "Neck",           "4" },
            { "RUpperArm", "NPC R UpperArm [RUar]", "R Upper Arm",    "E" },
            { "LUpperArm", "NPC L UpperArm [LUar]", "L Upper Arm",    "R" },
            { "RForearm",  "NPC R Forearm [RLar]",  "R Forearm",      "D" },
            { "LForearm",  "NPC L Forearm [LLar]",  "L Forearm",      "F" },
            { "RHand",     "NPC R Hand [RHnd]",     "R Hand",         "C" },
            { "LHand",     "NPC L Hand [LHnd]",     "L Hand",         "V" },
            { "RThigh",    "NPC R Thigh [RThg]",    "R Thigh",        "T" },
            { "LThigh",    "NPC L Thigh [LThg]",    "L Thigh",        "Y" },
            { "RCalf",     "NPC R Calf [RClf]",     "R Calf",         "G" },
            { "LCalf",     "NPC L Calf [LClf]",     "L Calf",         "H" },
            { "RFoot",     "NPC R Foot [Rft ]",     "R Foot",         "B" },
            { "LFoot",     "NPC L Foot [Lft ]",     "L Foot",         "N" },
        };

        internal static readonly float[] RotationSteps = { 0.5f, 1f, 3f, 5f, 10f, 15f, 45f };

        static Keys K(string text)
        {
            Keys k;
            if (!Keymap.TryParse(text, out k))
                throw new ArgumentException("bad default key " + text);
            return k;
        }

        void BuildActions()
        {
            // File
            Add("File.Open", "File", "&Open...", K("Ctrl+O"), _ => OpenFile());
            Add("File.Reload", "File", "&Reload from Disk", K("F5"), _ => ReloadFile());
            Add("File.SaveAs", "File", "&Save As...", K("Ctrl+S"), _ => SaveFile());
            Add("File.Exit", "File", "E&xit", Keys.None, _ => Close(), separator: true);

            // Edit
            Add("Edit.Undo", "Edit", "&Undo", K("Ctrl+Z"), _ => viewer.command_man.Undo());
            Add("Edit.Redo", "Edit", "&Redo", K("Ctrl+Y"), _ => viewer.command_man.Redo());

            // Pose
            Add("Pose.Copy", "Pose", "&Copy Pose", K("Ctrl+E"), _ =>
            {
                viewer.exportPose(CurrentFrame);
                Info("Copied pose of frame " + CurrentFrame);
            });
            Add("Pose.PasteOffset", "Pose", "Paste Pose as &Offset", K("Ctrl+Shift+V"), _ =>
            {
                viewer.importPose();
                Info("Pasted pose as offset (not baked yet)");
            });
            Add("Pose.PasteInbetween", "Pose", "&Paste Pose to Frame && Inbetween", K("Ctrl+V"), _ => PasteToFrameAndInbetween());
            Add("Pose.FromImage", "Pose", "Pose from I&mage...", K("Ctrl+I"), _ => PoseFromImage(null), separator: true);
            Add("Pose.FixFingers", "Pose", "&Fix Fingers...", Keys.None, _ => FixFingers());
            Add("Pose.FixContacts", "Pose", "Fix C&ontacts...", Keys.None, _ => FixContacts());

            // Clip (range = Mark In .. current frame)
            Add("Clip.MarkIn", "Clip", "Mark &In", K("Ctrl+F"), _ => SetMarkIn(CurrentFrame));
            Add("Clip.GoToMarkIn", "Clip", "&Go to Mark In", K("I"), _ => GoToFrame(viewer.StartFrame));
            Add("Clip.InbetweenEase", "Clip/&Inbetween", "&Ease In/Out", K("Ctrl+G"), _ => Inbetween(true), separator: true);
            Add("Clip.InbetweenLinear", "Clip/&Inbetween", "&Linear", K("Ctrl+H"), _ => Inbetween(false));
            Add("Clip.CopyRange", "Clip", "&Copy Range", Keys.None, _ => CopyRange(), separator: true);
            Add("Clip.InsertClip", "Clip", "I&nsert Clip After Frame", Keys.None, _ => InsertClip());
            Add("Clip.DeleteRange", "Clip", "&Delete Range...", Keys.None, _ => DeleteRange(), separator: true);

            // Layer
            Add("Layer.Bake", "Layer", "&Bake Offset to All Frames", Keys.None, _ => BakeOffset());
            Add("Layer.AddAdditive", "Layer", "Add &Additive Layer...", K("Ctrl+Shift+A"), _ => AddAdditiveLayer(), separator: true);

            // Bone
            for (int i = 0; i < BoneHotkeys.GetLength(0); i++)
            {
                string bone = BoneHotkeys[i, 1];
                Add("Bone.Select." + BoneHotkeys[i, 0], "Bone/&Select", BoneHotkeys[i, 2], K(BoneHotkeys[i, 3]),
                    _ => { if (!viewer.SelectBone(bone)) Info("Bone not found: " + bone); });
            }
            AddRotate("XMinus", "X -", "Q", Vector3.UnitX, -1, true);
            AddRotate("XPlus", "X +", "W", Vector3.UnitX, +1, false);
            AddRotate("YMinus", "Y -", "A", Vector3.UnitY, -1, true);
            AddRotate("YPlus", "Y +", "S", Vector3.UnitY, +1, false);
            AddRotate("ZMinus", "Z -", "Z", Vector3.UnitZ, -1, true);
            AddRotate("ZPlus", "Z +", "X", Vector3.UnitZ, +1, false);
            foreach (float s in RotationSteps)
            {
                float step = s;
                Add("Bone.Step." + step.ToString(System.Globalization.CultureInfo.InvariantCulture), "Bone/Rotation S&tep",
                    step + "°", Keys.None, _ => viewer.KeyRotationStepDeg = step,
                    isChecked: () => Math.Abs(viewer.KeyRotationStepDeg - step) < 1e-4f);
            }
            Add("Bone.StepDown", "Bone/Rotation S&tep", "Smaller Step", K("["), _ => ChangeStep(-1), separator: true);
            Add("Bone.StepUp", "Bone/Rotation S&tep", "Larger Step", K("]"), _ => ChangeStep(+1));

            // View / playback
            Add("View.PlayPause", "View", "&Play / Pause", K("P"), _ => TogglePlay());
            Add("View.NextFrame", "View", "&Next Frame", K("Right"), _ => StepFrames(1), separator: true);
            Add("View.PrevFrame", "View", "P&revious Frame", K("Left"), _ => StepFrames(-1));
            Add("View.Next10", "View", "Forward 10 Frames", K("Shift+Right"), _ => StepFrames(10));
            Add("View.Prev10", "View", "Back 10 Frames", K("Shift+Left"), _ => StepFrames(-10));
            Add("View.FirstFrame", "View", "&First Frame", K("Home"), _ => GoToFrame(0));
            Add("View.LastFrame", "View", "&Last Frame", K("End"), _ => GoToFrame(timeline.FrameCount - 1));
            Add("View.FloorGrid", "View", "Floor &Grid", K("Ctrl+L"), _ =>
            {
                viewer.Scene.Floor = !viewer.Scene.Floor;
                viewer.Scene.Changed();
                propsForm?.RefreshFromViewer();
            }, separator: true, isChecked: () => viewer.Scene.Floor);
            Add("View.Props", "View", "Props && &Scene...", K("Ctrl+P"), _ => ShowProps());
            Add("View.ToggleProps", "View", "Show &Props", K("Ctrl+Shift+P"), _ =>
            {
                bool any = viewer.Scene.Props.Any(p => p.Visible);
                foreach (Prop p in viewer.Scene.Props) p.Visible = !any;
                viewer.Scene.Changed();
                propsForm?.RefreshFromViewer();
            }, isChecked: () => viewer.Scene.Props.Any(p => p.Visible));

            // Help
            Add("Help.Keymap", "Help", "&Keyboard Shortcuts...", K("F1"), _ => ShowKeymap());
            Add("Help.EditKeymap", "Help", "&Edit keymap.xml", Keys.None, _ => EditKeymapFile(), separator: true);
            Add("Help.ReloadKeymap", "Help", "&Reload Keymap", Keys.None, _ => LoadKeymap(true));
            Add("Help.About", "Help", "&About hkxPoser", Keys.None, _ => ShowAbout(), separator: true);
        }

        void AddRotate(string id, string text, string key, Vector3 axis, int sign, bool separator)
        {
            Add("Bone.Rotate." + id, "Bone/&Rotate", text, K(key),
                fine => viewer.RotateSelectedStep(axis, sign, fine),
                boneEdit: true, shiftFine: true, separator: separator && id != "XMinus");
        }

        // ------------------------------------------------------------------
        // keymap and menus
        // ------------------------------------------------------------------

        void LoadKeymap(bool interactive)
        {
            List<string> warnings = Keymap.Load(actions);
            foreach (string w in warnings)
                Console.WriteLine("keymap: " + w);
            if (interactive || warnings.Count > 0)
            {
                if (warnings.Count > 0)
                    MessageBox.Show(this, string.Join("\n", warnings), "keymap.xml", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                    Info("Keymap reloaded");
            }
            if (interactive)
                BuildMenus();
        }

        static readonly string[] MenuOrder = { "File", "Edit", "Pose", "Clip", "Layer", "Bone", "View", "Help" };

        void BuildMenus()
        {
            menuStrip1.Items.Clear();
            var tops = new Dictionary<string, ToolStripMenuItem>();
            var subs = new Dictionary<string, ToolStripMenuItem>();

            foreach (string name in MenuOrder)
            {
                var top = new ToolStripMenuItem("&" + name);
                top.DropDownOpening += (s, e) => RefreshChecks((ToolStripMenuItem)s);
                tops[name] = top;
                menuStrip1.Items.Add(top);
            }

            foreach (EditorAction a in actions.Where(x => x.Menu != null))
            {
                string[] path = a.Menu.Split('/');
                ToolStripMenuItem parent = tops[path[0]];
                if (path.Length > 1)
                {
                    ToolStripMenuItem sub;
                    if (!subs.TryGetValue(a.Menu, out sub))
                    {
                        sub = new ToolStripMenuItem(path[1]);
                        sub.DropDownOpening += (s, e) => RefreshChecks((ToolStripMenuItem)s);
                        parent.DropDownItems.Add(sub);
                        subs[a.Menu] = sub;
                    }
                    parent = sub;
                }
                if (a.SeparatorBefore && parent.DropDownItems.Count > 0)
                    parent.DropDownItems.Add(new ToolStripSeparator());

                EditorAction action = a;
                var item = new ToolStripMenuItem(a.Text) { Tag = a, ShortcutKeyDisplayString = Keymap.ToText(a.Key) };
                item.Click += (s, e) => Execute(action, false, false);
                parent.DropDownItems.Add(item);
            }
        }

        static void RefreshChecks(ToolStripMenuItem menu)
        {
            foreach (ToolStripItem i in menu.DropDownItems)
            {
                var item = i as ToolStripMenuItem;
                var a = item?.Tag as EditorAction;
                if (a != null && a.Checked != null)
                    item.Checked = a.Checked();
            }
        }

        void Execute(EditorAction action, bool fine, bool fromKey)
        {
            try
            {
                if (action.BoneEdit)
                {
                    if (!viewer.HasBoneCommand())
                        viewer.BeginBoneCommand();
                    action.Run(fine);
                    if (!fromKey)
                        viewer.EndBoneCommand(); // keys end the command on key up
                }
                else
                {
                    viewer.EndBoneCommand();
                    action.Run(fine);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                MessageBox.Show(this, ex.Message, action.Text.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&"),
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            UpdateStatus();
        }

        EditorAction FindAction(Keys key)
        {
            return key == Keys.None ? null : actions.FirstOrDefault(a => a.Key == key);
        }

        /// All keyboard shortcuts are handled here, whichever child control has focus,
        /// except while typing in a text box (only F-keys work there).
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (viewer.LimbDragging)
                return true; // no undo, frame change ... in the middle of a drag
            Control focused = Control.FromHandle(msg.HWnd);
            Keys code = keyData & Keys.KeyCode;
            bool functionKey = code >= Keys.F1 && code <= Keys.F24;
            if (focused is TextBoxBase && !functionKey)
                return base.ProcessCmdKey(ref msg, keyData);

            bool fine = false;
            EditorAction action = FindAction(keyData);
            if (action == null && (keyData & Keys.Shift) != 0)
            {
                EditorAction a = FindAction(keyData & ~Keys.Shift);
                if (a != null && a.ShiftFine)
                {
                    action = a;
                    fine = true;
                }
            }
            if (action == null)
                return base.ProcessCmdKey(ref msg, keyData);

            Execute(action, fine, true);
            return true;
        }

        private void Form1_KeyUp(object sender, KeyEventArgs e)
        {
            viewer.EndBoneCommand();
        }

        // ------------------------------------------------------------------
        // frames, range and playback
        // ------------------------------------------------------------------

        private void viewer_LoadAnimationEvent(object sender, AnimationChangedEventArgs e)
        {
            timeline.FrameCount = viewer.GetNumFrames();
            if (e.NewFile)
            {
                StopPlay();
                timeline.Value = 0;
                Text = "hkxPoser - " + viewer.AnimationFileName;
            }
            viewer.SetCurrentPose(timeline.Value);
            UpdateStatus();
        }

        private void timeline_ValueChanged(object sender, EventArgs e)
        {
            viewer.SetCurrentPose(timeline.Value);
            UpdateStatus();
        }

        private void timeline_MouseDown(object sender, MouseEventArgs e)
        {
            StopPlay();
        }

        void GoToFrame(int frame)
        {
            StopPlay();
            timeline.Value = frame;
        }

        void StepFrames(int delta)
        {
            StopPlay();
            timeline.Value = CurrentFrame + delta;
        }

        void TogglePlay()
        {
            if (playing)
            {
                StopPlay();
                return;
            }
            StartPlay();
        }

        /// Plays from the current frame (looping). Does nothing for a single-frame animation.
        void StartPlay()
        {
            if (timeline.FrameCount < 2)
                return;
            playing = true;
            playStartFrame = CurrentFrame;
            playClock.Restart();
        }

        void StopPlay()
        {
            playing = false;
            playClock.Stop();
        }

        void SetMarkIn(int frame)
        {
            viewer.SetStartFrame(frame);
            UpdateStatus();
        }

        void Inbetween(bool ease)
        {
            int frame = CurrentFrame;
            if (ease)
                viewer.makeToAnimationBezier(frame);
            else
                viewer.makeToAnimation(frame);
            SetMarkIn(frame);
            viewer.SetCurrentPose(frame);
        }

        /// Ctrl+V: paste the copied pose to the current frame, then inbetween (ease in/out) from Mark In.
        void PasteToFrameAndInbetween()
        {
            int frame = CurrentFrame;
            if (!viewer.importPoseFrame(frame))
                return;
            viewer.makeToAnimationBezier(frame);
            SetMarkIn(frame);
            viewer.SetCurrentPose(frame);
        }

        bool CheckRange(string what)
        {
            if (viewer.StartFrame > CurrentFrame)
            {
                MessageBox.Show(this, string.Format("{0}: Mark In ({1}) is after the current frame ({2}).", what, viewer.StartFrame, CurrentFrame),
                    "hkxPoser", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            return true;
        }

        void CopyRange()
        {
            if (!CheckRange("Copy Range"))
                return;
            viewer.exportAnimation(CurrentFrame);
            Info(string.Format("Copied frames {0}-{1}", viewer.StartFrame, CurrentFrame));
        }

        void InsertClip()
        {
            int n = viewer.importAnimation(CurrentFrame);
            if (n > 0)
                Info(string.Format("Inserted {0} frames after frame {1}", n, CurrentFrame));
        }

        void DeleteRange()
        {
            int a = viewer.StartFrame, b = CurrentFrame;
            if (a >= b)
            {
                MessageBox.Show(this, "Set Mark In before the current frame first (Clip > Mark In).", "Delete Range",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, string.Format("Delete frames {0}-{1} ({2} frames)?\nThis cannot be undone.", a, b, b - a + 1),
                    "Delete Range", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;
            if (viewer.deleteAnimationFrame(b))
            {
                timeline.Value = a;
                viewer.SetCurrentPose(a);
                Info(string.Format("Deleted frames {0}-{1}", a, b));
            }
        }

        void BakeOffset()
        {
            viewer.ApplyPatchToAnimation();
            viewer.SetCurrentPose(CurrentFrame);
            Info("Offsets baked into all frames (undo history cleared)");
        }

        /// Layer > Add Additive Layer: live preview while the dialog is open, one undo step on Apply.
        void AddAdditiveLayer()
        {
            using (var f = new AdditiveLayerForm(viewer))
            {
                f.Previewed += (s, e) => { if (!playing) StartPlay(); };
                PlaceBeside(f);
                if (f.ShowDialog(this) != DialogResult.OK)
                {
                    Info("Additive layer cancelled");
                    return;
                }
                viewer.command_man.Execute(new AnimationSnapshotCommand(viewer, f.Original, viewer.Animation));
                Info(string.Format("Additive layer added ({0} frames). Ctrl+Z removes it", viewer.GetNumFrames()));
            }
        }

        /// Pose > Pose from Image (or an image dropped on the window): one undo step on Apply.
        void PoseFromImage(string path)
        {
            StopPlay();
            int frame = CurrentFrame;
            using (var f = new ImagePoseForm(viewer, frame, path))
            {
                PlaceBeside(f);
                bool ok = f.ShowDialog(this) == DialogResult.OK;
                viewer.SetCurrentPose(CurrentFrame);
                Info(ok ? "Pose from image added. Ctrl+Z removes it" : "Pose from image cancelled");
            }
        }

        /// Pose > Fix Fingers: bend limits and hands on the floor, one undo step on Apply.
        void FixFingers()
        {
            StopPlay();
            using (var f = new FixFingersForm(viewer, CurrentFrame))
            {
                PlaceBeside(f);
                bool ok = f.ShowDialog(this) == DialogResult.OK;
                viewer.SetCurrentPose(CurrentFrame);
                Info(ok ? "Fingers fixed. Ctrl+Z puts them back" : "Fix fingers cancelled");
            }
        }

        /// Pose > Fix Contacts: seat height, feet and hands on the floor, one undo step on Apply.
        void FixContacts()
        {
            StopPlay();
            using (var f = new FixContactsForm(viewer, CurrentFrame))
            {
                PlaceBeside(f);
                bool ok = f.ShowDialog(this) == DialogResult.OK;
                viewer.SetCurrentPose(CurrentFrame);
                Info(ok ? "Contacts fixed. Ctrl+Z puts them back" : "Fix contacts cancelled");
            }
        }

        /// Puts a tool window to the right of the main window (or over its right edge if the screen is full).
        void PlaceBeside(Form f)
        {
            var r = RectangleToScreen(ClientRectangle);
            var area = Screen.FromControl(this).WorkingArea;
            int x = r.Right + 4 + f.Width <= area.Right ? r.Right + 4 : Math.Max(area.Left, r.Right - f.Width - 8);
            f.Location = new System.Drawing.Point(x, Math.Max(area.Top, Math.Min(r.Top, area.Bottom - f.Height)));
        }

        void ChangeStep(int dir)
        {
            int i = Array.FindIndex(RotationSteps, s => s >= viewer.KeyRotationStepDeg - 1e-4f);
            if (i < 0) i = RotationSteps.Length - 1;
            i = Math.Max(0, Math.Min(RotationSteps.Length - 1, i + dir));
            viewer.KeyRotationStepDeg = RotationSteps[i];
        }

        // ------------------------------------------------------------------
        // file
        // ------------------------------------------------------------------

        void OpenFile()
        {
            using (var dialog = new OpenFileDialog { Filter = "hkx files|*.hkx", FilterIndex = 0 })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    OpenPath(dialog.FileName);
            }
        }

        /// Opens an .hkx (menu, drag & drop, command line) and starts playing it from frame 0.
        /// Shows a message on failure.
        internal bool OpenPath(string path)
        {
            if (!LoadPath(path))
                return false;
            StartPlay();
            return true;
        }

        bool LoadPath(string path)
        {
            if (!System.IO.File.Exists(path))
            {
                MessageBox.Show(this, "File not found:\n" + path, "hkxPoser", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (!viewer.LoadAnimation(path))
            {
                MessageBox.Show(this, "Could not load:\n" + path + "\n\nThe Havok tools (bin\\hct.exe, hkdump-bin.exe) failed; see the console window.",
                    "hkxPoser", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        /// Reads the current file again from disk, e.g. after hkxposer-cli changed it. Keeps the frame.
        void ReloadFile()
        {
            string path = viewer.AnimationFilePath;
            if (path == null)
            {
                Info("Nothing to reload (built-in idle)");
                return;
            }
            if (MessageBox.Show(this, "Reload " + System.IO.Path.GetFileName(path) + " from disk?\nUnsaved changes are lost.",
                    "hkxPoser", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;
            int frame = CurrentFrame;
            bool wasPlaying = playing;
            if (LoadPath(path))
            {
                timeline.Value = Math.Min(frame, timeline.FrameCount - 1);
                if (wasPlaying)
                    StartPlay(); // keep playing (from the same frame) when it was playing before
                Info("Reloaded " + System.IO.Path.GetFileName(path));
            }
        }

        void SaveFile()
        {
            using (var dialog = new SaveFileDialog { FileName = "out.hkx", Filter = "hkx files|*.hkx", FilterIndex = 0 })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    viewer.SaveAnimation(dialog.FileName);
                    viewer.SetCurrentPose(CurrentFrame);
                    Info("Saved " + System.IO.Path.GetFileName(dialog.FileName) + " (edits baked)");
                }
            }
        }

        private void Form1_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                foreach (string source_file in (string[])e.Data.GetData(DataFormats.FileDrop))
                {
                    if (ImagePoseForm.IsImage(source_file))
                    {
                        // after the drop has ended: a dialog here would block the program it came from
                        BeginInvoke((Action)(() => PoseFromImage(source_file)));
                        return;
                    }
                    OpenPath(source_file);
                }
            }
        }

        private void Form1_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Move;
        }

        // ------------------------------------------------------------------
        // help
        // ------------------------------------------------------------------

        PropsForm propsForm;

        void ShowProps()
        {
            if (propsForm == null || propsForm.IsDisposed)
            {
                propsForm = new PropsForm(viewer) { Owner = this };
                PlaceBeside(propsForm);
            }
            propsForm.Show();
            propsForm.Activate();
        }

        void ShowKeymap()
        {
            using (var f = new KeymapForm(actions))
                f.ShowDialog(this);
        }

        void EditKeymapFile()
        {
            if (!System.IO.File.Exists(Keymap.FilePath))
                Keymap.Save(actions);
            Process.Start("notepad.exe", "\"" + Keymap.FilePath + "\"");
            Info("After saving keymap.xml use Help > Reload Keymap");
        }

        void ShowAbout()
        {
            MessageBox.Show(this,
                "hkxPoser (Skyrim SE) - modified build\n\n" +
                "Original: opparco (MIT License)\n" +
                "Additions: pose/clip copy and insert, inbetween, range delete,\n" +
                "keyboard editing, timeline, keymap.\n\n" +
                "hkxPoser uses Havok(R). (C) Copyright 1999-2008 Havok.com Inc.\n" +
                "(and its Licensors). All Rights Reserved.",
                "About hkxPoser", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ------------------------------------------------------------------
        // loop and status
        // ------------------------------------------------------------------

        private void timer1_Tick(object sender, EventArgs e)
        {
            if (playing)
            {
                int n = timeline.FrameCount;
                int advance = (int)(playClock.Elapsed.TotalSeconds / viewer.FrameTime);
                timeline.Value = (playStartFrame + advance) % n;
            }
            viewer.Update();
            viewer.Render();
            UpdateStatus();
        }

        string infoText = "";
        DateTime infoUntil;

        void Info(string text)
        {
            infoText = text;
            infoUntil = DateTime.Now.AddSeconds(6);
        }

        static void SetText(ToolStripItem item, string text)
        {
            if (item.Text != text)
                item.Text = text;
        }

        void UpdateStatus()
        {
            if (viewer == null)
                return;
            int cur = CurrentFrame, last = timeline.FrameCount - 1;
            float ft = viewer.FrameTime;
            SetText(statusFrame, string.Format("{0} Frame {1} / {2}   {3:0.00}s / {4:0.00}s",
                playing ? "▶" : "■", cur, last, cur * ft, last * ft));

            int markIn = viewer.StartFrame;
            timeline.MarkIn = markIn;
            SetText(statusRange, markIn <= cur
                ? string.Format("In {0} → {1}  ({2} frames)", markIn, cur, cur - markIn + 1)
                : string.Format("In {0} (after current frame)", markIn));

            string bone = viewer.SelectedBoneName;
            Vector3? bonePos = bone == null ? null : viewer.BoneWorldPosition(bone);
            string boneText = bone == null ? "Bone: -"
                : bonePos.HasValue ? string.Format("Bone: {0}  z {1:0.0}", bone, bonePos.Value.Z) : "Bone: " + bone;
            if (viewer.Scene.Floor)
            {
                var low = viewer.LowestBone();
                if (low != null && low.Item2 < -0.5f)
                    boneText += string.Format("   ⚠ {0} {1:0.0} under the floor", low.Item1, -low.Item2);
            }
            SetText(statusBone, boneText);
            SetText(statusStep, string.Format("Step {0}°", viewer.KeyRotationStepDeg));
            SetText(statusInfo, viewer.LimbDragStatus ?? (DateTime.Now < infoUntil ? infoText : ""));
        }

        private void Form1_MouseDown(object sender, MouseEventArgs e)
        {
            ReleaseTextFocus();
        }

        /// Take keyboard focus away from the Transform text boxes so shortcuts work again.
        /// (A plain Focus() would hand focus straight back to the last active child.)
        internal void ReleaseTextFocus()
        {
            var inner = ActiveControl as ContainerControl;
            if (inner != null)
                inner.ActiveControl = null;
            ActiveControl = null;
            Focus();
        }
    }
}
