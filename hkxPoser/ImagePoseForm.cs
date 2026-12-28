using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace hkxPoser
{
    /// Pose > Pose from Image: reads the body pose from a photo (Core\ImagePose) and puts it in the
    /// editor, as a new static animation or on the current frame. The result is previewed behind the
    /// dialog; Apply keeps it as one undoable step, Cancel puts everything back.
    class ImagePoseForm : Form
    {
        static readonly string[] TypeNames =
        {
            "Detect", "Standing", "Kneeling", "Sitting on a chair", "Sitting on a ledge, legs hanging",
            "Sitting on the floor", "Lying on the back", "Lying on the front",
        };
        static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

        // remembered for the next time the dialog opens
        static string lastFolder;
        static bool lastNewAnimation = true;

        readonly Viewer viewer;
        readonly int frame;                  // current frame when the dialog opened
        readonly AnimationState before;
        readonly string workFolder;

        Bitmap photo, keypoints;
        string photoPath;
        Rectangle box;                       // person box in photo pixels; empty = find the person
        Point dragStart;
        bool dragging;

        ImagePose job;                       // running
        bool closing, applied;
        string estimatedFor;                 // photo + box that est.json in workFolder belongs to
        hkaAnimation result;

        Panel canvas;
        ComboBox typeBox;
        RadioButton newAnimation, currentFrame;
        CheckBox fingersCheck, showKeypoints, copyPose;
        Button runButton, applyButton;
        ProgressBar progress;
        Label statusLabel, boxLabel;

        public static bool IsImage(string path)
        {
            return ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public ImagePoseForm(Viewer viewer, int frame, string imagePath)
        {
            this.viewer = viewer;
            this.frame = frame;
            before = AnimationState.Capture(viewer);
            workFolder = Path.Combine(Application.StartupPath, @"tmp\image_pose", "editor-" + System.Diagnostics.Process.GetCurrentProcess().Id);

            Text = "Pose from Image";
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(600, 640);
            MinimumSize = new Size(560, 560);
            AllowDrop = true;
            Build();

            DragOver += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && job == null)
                    LoadPhoto(files[0]);
            };
            Shown += (s, e) => { if (imagePath != null) LoadPhoto(imagePath); };
            FormClosing += OnClosingForm;
            UpdateButtons();
        }

        // ------------------------------------------------------------------ layout

        class Canvas : Panel
        {
            public Canvas() { DoubleBuffered = true; ResizeRedraw = true; }
        }

        void Build()
        {
            const AnchorStyles bottomLeft = AnchorStyles.Bottom | AnchorStyles.Left;
            const AnchorStyles bottomRight = AnchorStyles.Bottom | AnchorStyles.Right;

            var open = new Button { Text = "Open Image...", Left = 10, Top = 10, Width = 110, Height = 26 };
            open.Click += (s, e) => Browse();
            Controls.Add(open);
            boxLabel = new Label { Left = 128, Top = 15, Width = 330, Height = 18, ForeColor = Color.DimGray };
            Controls.Add(boxLabel);
            showKeypoints = new CheckBox { Text = "Show joints found", Left = 464, Top = 13, Width = 130, Enabled = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Right };
            showKeypoints.CheckedChanged += (s, e) => canvas.Invalidate();
            Controls.Add(showKeypoints);

            canvas = new Canvas { Left = 10, Top = 42, Width = 580, Height = 414, BackColor = Color.FromArgb(48, 48, 48), Cursor = Cursors.Cross,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            canvas.Paint += PaintCanvas;
            canvas.MouseDown += CanvasMouseDown;
            canvas.MouseMove += CanvasMouseMove;
            canvas.MouseUp += CanvasMouseUp;
            Controls.Add(canvas);

            int y = 466;
            Controls.Add(new Label { Text = "Body position", Left = 10, Top = y + 4, Width = 90, Anchor = bottomLeft });
            typeBox = new ComboBox { Left = 104, Top = y, Width = 210, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = bottomLeft };
            typeBox.Items.AddRange(TypeNames);
            typeBox.SelectedIndex = 0;
            Controls.Add(typeBox);
            fingersCheck = new CheckBox { Text = "Fingers too", Left = 328, Top = y + 2, Width = 100, Checked = true, Anchor = bottomLeft };
            Controls.Add(fingersCheck);
            runButton = new Button { Text = "Make Pose", Left = 490, Top = y - 1, Width = 100, Height = 27, Anchor = bottomRight };
            runButton.Click += (s, e) => RunOrStop();
            Controls.Add(runButton);
            y += 34;

            newAnimation = new RadioButton { Text = "New animation (30 frames, 1 s, replaces the open one)", Left = 104, Top = y, Width = 400,
                Checked = lastNewAnimation, Anchor = bottomLeft };
            currentFrame = new RadioButton { Text = string.Format("Only frame {0} of the open animation", frame), Left = 104, Top = y + 22, Width = 400,
                Checked = !lastNewAnimation, Anchor = bottomLeft };
            newAnimation.CheckedChanged += (s, e) => Preview();
            Controls.Add(new Label { Text = "Put it in", Left = 10, Top = y + 2, Width = 90, Anchor = bottomLeft });
            Controls.Add(newAnimation);
            Controls.Add(currentFrame);
            copyPose = new CheckBox { Text = "Also copy the pose (Ctrl+V pastes it on another frame)", Left = 104, Top = y + 44, Width = 400, Anchor = bottomLeft };
            Controls.Add(copyPose);
            y += 74;

            progress = new ProgressBar { Left = 10, Top = y, Width = 580, Height = 8, Maximum = 5,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            Controls.Add(progress);
            y += 14;
            statusLabel = new Label { Left = 10, Top = y, Width = 396, Height = 40, ForeColor = Color.DimGray,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Text = "Open or drop a photo of a person. Drag a box around them if there are several people." };
            Controls.Add(statusLabel);
            applyButton = new Button { Text = "Apply", Left = 416, Top = y + 4, Width = 84, Height = 28, Anchor = bottomRight };
            applyButton.Click += (s, e) => Apply();
            Controls.Add(applyButton);
            var cancel = new Button { Text = "Cancel", Left = 506, Top = y + 4, Width = 84, Height = 28, Anchor = bottomRight };
            cancel.Click += (s, e) => Close();
            Controls.Add(cancel);
            CancelButton = cancel;
        }

        void UpdateButtons()
        {
            bool running = job != null;
            runButton.Text = running ? "Stop" : "Make Pose";
            runButton.Enabled = photo != null;
            applyButton.Enabled = result != null && !running;
            typeBox.Enabled = fingersCheck.Enabled = newAnimation.Enabled = currentFrame.Enabled = !running;
            boxLabel.Text = photo == null ? "" : box.IsEmpty
                ? "Whole photo: the person is found automatically"
                : string.Format("Box {0} x {1} (click the photo to remove it)", box.Width, box.Height);
        }

        // ------------------------------------------------------------------ photo and person box

        void Browse()
        {
            if (job != null) return;
            using (var dialog = new OpenFileDialog { Title = "Photo of a person", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp", InitialDirectory = lastFolder ?? "" })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    LoadPhoto(dialog.FileName);
        }

        void LoadPhoto(string path)
        {
            Bitmap loaded;
            try
            {
                using (var stream = new MemoryStream(File.ReadAllBytes(path))) // the file stays free
                using (var image = Image.FromStream(stream))
                {
                    ApplyExifRotation(image); // the estimator reads the photo turned the same way
                    loaded = new Bitmap(image);
                }
            }
            catch (Exception e)
            {
                MessageBox.Show(this, "Could not read this image (use .jpg, .png or .bmp):\n" + path + "\n\n" + e.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            photo?.Dispose();
            photo = loaded;
            photoPath = Path.GetFullPath(path);
            lastFolder = Path.GetDirectoryName(photoPath);
            box = Rectangle.Empty;
            DropKeypoints();
            Status("Press Make Pose. A box around the person helps when there are several people.");
            UpdateButtons();
            canvas.Invalidate();
        }

        static void ApplyExifRotation(Image image)
        {
            const int Orientation = 0x0112;
            if (!image.PropertyIdList.Contains(Orientation))
                return;
            var turns = new[] { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX,
                RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX,
                RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
            int value = BitConverter.ToUInt16(image.GetPropertyItem(Orientation).Value, 0);
            if (value < turns.Length)
                image.RotateFlip(turns[value]);
        }

        void DropKeypoints()
        {
            keypoints?.Dispose();
            keypoints = null;
            showKeypoints.Checked = showKeypoints.Enabled = false;
        }

        float PhotoScale { get { return Math.Min(canvas.ClientSize.Width / (float)photo.Width, canvas.ClientSize.Height / (float)photo.Height); } }

        PointF PhotoOrigin
        {
            get
            {
                float s = PhotoScale;
                return new PointF((canvas.ClientSize.Width - photo.Width * s) / 2, (canvas.ClientSize.Height - photo.Height * s) / 2);
            }
        }

        Point ToPhoto(Point p)
        {
            PointF o = PhotoOrigin;
            float s = PhotoScale;
            return new Point(Math.Max(0, Math.Min(photo.Width, (int)((p.X - o.X) / s))), Math.Max(0, Math.Min(photo.Height, (int)((p.Y - o.Y) / s))));
        }

        void PaintCanvas(object sender, PaintEventArgs e)
        {
            if (photo == null)
                return;
            PointF o = PhotoOrigin;
            float s = PhotoScale;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            e.Graphics.DrawImage(showKeypoints.Checked && keypoints != null ? keypoints : photo, o.X, o.Y, photo.Width * s, photo.Height * s);
            if (!box.IsEmpty)
                using (var pen = new Pen(Color.Lime, 2))
                    e.Graphics.DrawRectangle(pen, o.X + box.X * s, o.Y + box.Y * s, box.Width * s, box.Height * s);
        }

        void CanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (photo == null || job != null || e.Button != MouseButtons.Left)
                return;
            dragging = true;
            dragStart = ToPhoto(e.Location);
            box = Rectangle.Empty;
            canvas.Invalidate();
        }

        void CanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging)
                return;
            Point p = ToPhoto(e.Location);
            box = Rectangle.FromLTRB(Math.Min(p.X, dragStart.X), Math.Min(p.Y, dragStart.Y), Math.Max(p.X, dragStart.X), Math.Max(p.Y, dragStart.Y));
            canvas.Invalidate();
        }

        void CanvasMouseUp(object sender, MouseEventArgs e)
        {
            if (!dragging)
                return;
            dragging = false;
            if (box.Width < 32 || box.Height < 32) // a click, not a box
                box = Rectangle.Empty;
            UpdateButtons();
            canvas.Invalidate();
        }

        // ------------------------------------------------------------------ run

        void Status(string text) { statusLabel.Text = text; }

        /// The SAM 3D Body folder; asks for it when it is not where it is expected. null = given up.
        string EnvFolder()
        {
            string root = Application.StartupPath;
            string dir = ImagePose.FindEnv(root);
            string missing = ImagePose.MissingInEnv(dir);
            if (missing == null)
                return dir;
            if (MessageBox.Show(this, "Reading a pose from a photo needs SAM 3D Body, which is installed separately (docs\\cli.md, \"image-pose\").\n\nNot found:\n"
                    + missing + "\n\nChoose its folder (the one with .venv, repo and checkpoints)?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return null;
            using (var dialog = new FolderBrowserDialog { Description = "SAM 3D Body folder (with .venv, repo, checkpoints)" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return null;
                missing = ImagePose.MissingInEnv(dialog.SelectedPath);
                if (missing != null)
                {
                    MessageBox.Show(this, "Not found:\n" + missing, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return null;
                }
                ImagePose.SaveEnv(root, dialog.SelectedPath);
                return dialog.SelectedPath;
            }
        }

        async void RunOrStop()
        {
            if (job != null)
            {
                Status("Stopping...");
                job.Cancel();
                return;
            }
            string env = EnvFolder();
            if (env == null)
                return;

            string wanted = photoPath + "|" + box;
            string est = Path.Combine(workFolder, "est.json");
            bool again = estimatedFor == wanted && File.Exists(est); // only the body position changed: quick
            var run = new ImagePose
            {
                ToolRoot = Application.StartupPath,
                EnvFolder = env,
                ImageFile = photoPath,
                WorkFolder = workFolder,
                Box = box.IsEmpty ? null : new[] { box.Left, box.Top, box.Right, box.Bottom },
                KeypointsFile = again ? est : null,
                PoseType = ImagePose.PoseTypes[typeBox.SelectedIndex],
                Fingers = fingersCheck.Checked,
            };
            run.Progress = text =>
            {
                try { BeginInvoke((Action)(() => ShowStep(text))); }
                catch (InvalidOperationException) { } // the window is gone
            };
            job = run;
            if (!again)
                estimatedFor = null;
            progress.Value = 0;
            UpdateButtons();

            string error = null;
            hkaAnimation made = null;
            try
            {
                await Task.Run(() => run.Run());
                made = Viewer.ReadAnimationFile(run.PoseFile);
                if (made == null)
                    error = "The pose file could not be read: " + run.PoseFile;
            }
            catch (OperationCanceledException) { error = ""; }
            catch (Exception e) { error = e.Message; }

            job = null;
            if (closing)
            {
                Close();
                return;
            }
            progress.Value = made != null ? progress.Maximum : 0;
            if (made == null)
            {
                Status(error.Length == 0 ? "Stopped." : "Failed.");
                if (error.Length > 0)
                    MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UpdateButtons();
                return;
            }

            estimatedFor = wanted;
            result = made;
            if (!again)
                LoadKeypoints(run.KeypointsImage);
            Match m = Regex.Match(run.ResultJson, "\"pose\": \"(\\w+)\"");
            int type = Array.IndexOf(ImagePose.PoseTypes, m.Groups[1].Value);
            Status(string.Format("Made as: {0}. If that is wrong, choose the body position and press Make Pose again (quick).",
                type > 0 ? TypeNames[type].ToLowerInvariant() : "?"));
            UpdateButtons();
            Preview();
        }

        void ShowStep(string text)
        {
            if (job == null)
                return;
            int n = text[0] - '0', space = text.IndexOf(' ');
            progress.Value = Math.Max(0, Math.Min(progress.Maximum, n - 1));
            Status(text.Substring(space + 1) + "...");
        }

        void LoadKeypoints(string path)
        {
            DropKeypoints();
            if (!File.Exists(path))
                return;
            using (var stream = new MemoryStream(File.ReadAllBytes(path)))
            using (var image = Image.FromStream(stream))
                keypoints = new Bitmap(image);
            showKeypoints.Enabled = showKeypoints.Checked = true;
        }

        // ------------------------------------------------------------------ preview and apply

        void Preview()
        {
            if (result == null)
                return;
            hkaAnimation anim;
            if (newAnimation.Checked)
                anim = AnimOps.CloneAnimation(result);
            else
            {
                anim = before.Baked(); // same look on the other frames, without the offsets
                Transform[] from = AnimOps.ClonePose(result.pose[0]).transforms, to = anim.pose[frame].transforms;
                Array.Copy(from, to, Math.Min(from.Length, to.Length));
            }
            viewer.ClearPatch();
            viewer.ReplaceAnimation(anim);
        }

        void Apply()
        {
            lastNewAnimation = newAnimation.Checked;
            if (copyPose.Checked)
                viewer.exportPose(newAnimation.Checked ? 0 : frame);
            viewer.command_man.Execute(new AnimationStateCommand(viewer, before, AnimationState.Capture(viewer)));
            applied = true;
            DialogResult = DialogResult.OK;
            Close();
        }

        void OnClosingForm(object sender, FormClosingEventArgs e)
        {
            if (job != null) // stop it first; RunOrStop closes the window when it has ended
            {
                e.Cancel = true;
                closing = true;
                Status("Stopping...");
                job.Cancel();
                return;
            }
            if (!applied)
            {
                DialogResult = DialogResult.Cancel;
                if (result != null)
                    before.Restore(viewer);
            }
            DropKeypoints();
            photo?.Dispose();
            photo = null;
            try { if (Directory.Exists(workFolder)) Directory.Delete(workFolder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// The open animation together with the unbaked bone offsets on top of it.
    class AnimationState
    {
        hkaAnimation anim;
        Transform[] patches;

        public static AnimationState Capture(Viewer viewer)
        {
            return new AnimationState
            {
                anim = AnimOps.CloneAnimation(viewer.Animation),
                patches = viewer.Skeleton.bones.Select(b => new Transform(b.patch)).ToArray(),
            };
        }

        /// A copy of the animation with the offsets baked into every frame.
        public hkaAnimation Baked()
        {
            hkaAnimation copy = AnimOps.CloneAnimation(anim);
            AnimOps.Bake(copy, patches, 0, copy.pose.Length - 1);
            return copy;
        }

        public void Restore(Viewer viewer)
        {
            for (int i = 0; i < patches.Length; i++)
                viewer.Skeleton.bones[i].patch = new Transform(patches[i]);
            viewer.ReplaceAnimation(AnimOps.CloneAnimation(anim));
        }
    }

    /// Undo / redo of a change to the animation and the bone offsets in one step.
    class AnimationStateCommand : ICommand
    {
        readonly Viewer viewer;
        readonly AnimationState before, after;

        public AnimationStateCommand(Viewer viewer, AnimationState before, AnimationState after)
        {
            this.viewer = viewer;
            this.before = before;
            this.after = after;
        }

        public bool Execute() { return true; }
        public void Undo() { before.Restore(viewer); }
        public void Redo() { after.Restore(viewer); }
    }
}
