using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace hkxPoser
{
    /// View > Props & Scene: floor grid and reference objects (walls, stools, counters, furniture nifs)
    /// shown around the character. Saved as a .scene.xml next to the animation, never into the .hkx.
    class PropsForm : Form
    {
        readonly Viewer viewer;
        Scene scene { get { return viewer.Scene; } }

        CheckBox floorCheck;
        Label sceneLabel;
        ComboBox presetCombo;
        CheckedListBox list;
        GroupBox props;
        TextBox nameBox;
        NumericUpDown[] pos = new NumericUpDown[3], rot = new NumericUpDown[3], size = new NumericUpDown[3];
        NumericUpDown scaleBox;
        Label sizeLabel, scaleLabel, markerLabel, pathLabel;
        ComboBox markerCombo;
        Button colorButton;
        TrackBar opacityBar;
        bool loading;

        public PropsForm(Viewer viewer)
        {
            this.viewer = viewer;
            Text = "Props & Scene";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(330, 640);
            MinimumSize = new Size(346, 560);
            Font = new Font("Segoe UI", 9f);
            KeyPreview = true;
            Build();
            viewer.SceneChanged += (s, e) => { if (!IsDisposed) RefreshAll(); };
            RefreshAll();
        }

        // ------------------------------------------------------------------ layout

        void Build()
        {
            int y = 8;
            floorCheck = new CheckBox { Text = "Floor grid (z = 0, lines every 35 = half a metre)", Left = 8, Top = y, Width = 314 };
            floorCheck.CheckedChanged += (s, e) => { if (loading) return; scene.Floor = floorCheck.Checked; scene.Changed(); };
            Controls.Add(floorCheck);
            y += 26;

            sceneLabel = new Label { Left = 8, Top = y, Width = 314, Height = 18, AutoEllipsis = true, ForeColor = Color.DimGray };
            Controls.Add(sceneLabel);
            y += 20;
            AddButton("Open Scene...", 8, y, 100, OpenScene);
            AddButton("Save Scene", 112, y, 100, () => SaveScene(false));
            AddButton("Save As...", 216, y, 106, () => SaveScene(true));
            y += 34;

            presetCombo = new ComboBox { Left = 8, Top = y + 1, Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
            presetCombo.Items.AddRange(Prop.PresetNames);
            presetCombo.SelectedIndex = 0;
            Controls.Add(presetCombo);
            AddButton("Add Shape", 162, y, 76, () => AddProp(Prop.Preset((string)presetCombo.SelectedItem)));
            AddButton("Clear", 242, y, 80, ClearAll);
            y += 30;
            AddButton("Add NIF File...", 8, y, 154, AddNifFile);
            AddButton("Add Game Mesh...", 166, y, 156, AddGameMesh);
            y += 34;

            list = new CheckedListBox { Left = 8, Top = y, Width = 314, Height = 110, CheckOnClick = false, IntegralHeight = false,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            list.SelectedIndexChanged += (s, e) => ShowSelected();
            list.ItemCheck += (s, e) =>
            {
                if (loading || e.Index < 0 || e.Index >= scene.Props.Count) return;
                scene.Props[e.Index].Visible = e.NewValue == CheckState.Checked;
                scene.Changed();
            };
            Controls.Add(list);
            y += 114;
            AddButton("Duplicate", 8, y, 100, Duplicate);
            AddButton("Remove", 112, y, 100, Remove);
            AddButton("Put on Floor", 216, y, 106, PutOnFloor);
            y += 34;

            props = new GroupBox { Text = "Selected prop", Left = 8, Top = y, Width = 314, Height = 300, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            Controls.Add(props);
            int gy = 20;
            props.Controls.Add(new Label { Text = "Name", Left = 8, Top = gy + 3, Width = 60 });
            nameBox = new TextBox { Left = 72, Top = gy, Width = 230 };
            nameBox.TextChanged += (s, e) => Edit(p => p.Name = nameBox.Text);
            props.Controls.Add(nameBox);
            gy += 28;
            pathLabel = new Label { Left = 8, Top = gy, Width = 296, Height = 18, AutoEllipsis = true, ForeColor = Color.DimGray };
            props.Controls.Add(pathLabel);
            gy += 20;

            gy = VectorRow("Position", pos, gy, -3000, 3000, 1m, 1);
            gy = VectorRow("Rotation°", rot, gy, -360, 360, 5m, 1);
            sizeLabel = new Label();
            gy = VectorRow("Size", size, gy, 1, 3000, 1m, 1, sizeLabel);

            scaleLabel = new Label { Text = "Scale", Left = 8, Top = gy + 3, Width = 60 };
            props.Controls.Add(scaleLabel);
            scaleBox = new NumericUpDown { Left = 72, Top = gy, Width = 70, Minimum = 0.05m, Maximum = 20m, DecimalPlaces = 2, Increment = 0.05m };
            scaleBox.ValueChanged += (s, e) => Edit(p => p.Scale = (float)scaleBox.Value);
            props.Controls.Add(scaleBox);
            gy += 28;

            markerLabel = new Label { Text = "Marker", Left = 8, Top = gy + 3, Width = 60 };
            props.Controls.Add(markerLabel);
            markerCombo = new ComboBox { Left = 72, Top = gy, Width = 230, DropDownStyle = ComboBoxStyle.DropDownList };
            markerCombo.SelectedIndexChanged += (s, e) => Edit(p => p.Marker = markerCombo.SelectedIndex - 1);
            props.Controls.Add(markerCombo);
            gy += 30;

            props.Controls.Add(new Label { Text = "Colour", Left = 8, Top = gy + 5, Width = 60 });
            colorButton = new Button { Left = 72, Top = gy, Width = 50, Height = 24, FlatStyle = FlatStyle.Flat };
            colorButton.Click += (s, e) => PickColor();
            props.Controls.Add(colorButton);
            props.Controls.Add(new Label { Text = "Opacity", Left = 132, Top = gy + 5, Width = 52 });
            opacityBar = new TrackBar { Left = 184, Top = gy, Width = 120, Minimum = 5, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, AutoSize = false, Height = 28 };
            opacityBar.ValueChanged += (s, e) => Edit(p => p.Opacity = opacityBar.Value / 100f);
            props.Controls.Add(opacityBar);
            gy += 36;
            props.Controls.Add(new Label
            {
                Left = 8, Top = gy, Width = 296, Height = 30, ForeColor = Color.DimGray,
                Text = "70 units ≈ 1 m. +Y = where the character faces. Shapes: origin at the bottom centre.",
            });
            props.Height = gy + 38;
        }

        Button AddButton(string text, int x, int y, int w, Action click)
        {
            var b = new Button { Text = text, Left = x, Top = y, Width = w, Height = 26 };
            b.Click += (s, e) =>
            {
                try { click(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            Controls.Add(b);
            return b;
        }

        int VectorRow(string label, NumericUpDown[] boxes, int gy, int min, int max, decimal inc, int decimals, Label labelControl = null)
        {
            Label l = labelControl ?? new Label();
            l.Text = label; l.Left = 8; l.Top = gy + 3; l.Width = 64;
            props.Controls.Add(l);
            string[] axis = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var n = new NumericUpDown { Left = 72 + i * 78, Top = gy, Width = 74, Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = inc };
                new ToolTip().SetToolTip(n, label + " " + axis[i]);
                n.ValueChanged += (s, e) => Edit(p =>
                {
                    if (boxes == pos) p.Position[k] = (float)n.Value;
                    else if (boxes == rot) p.Rotation[k] = (float)n.Value;
                    else p.Size[k] = (float)n.Value;
                });
                props.Controls.Add(n);
                boxes[i] = n;
            }
            return gy + 28;
        }

        // ------------------------------------------------------------------ state <-> controls

        Prop Selected
        {
            get
            {
                int i = list.SelectedIndex;
                return i >= 0 && i < scene.Props.Count ? scene.Props[i] : null;
            }
        }

        void Edit(Action<Prop> change)
        {
            if (loading) return;
            Prop p = Selected;
            if (p == null) return;
            change(p);
            scene.Changed();
            int i = list.SelectedIndex;
            string text = p.Describe();
            if ((string)list.Items[i] != text)
            {
                loading = true;
                list.Items[i] = text;
                list.SetItemChecked(i, p.Visible);
                loading = false;
            }
        }

        public void RefreshFromViewer()
        {
            if (!IsDisposed) RefreshAll();
        }

        void RefreshAll(int select = -2)
        {
            loading = true;
            try
            {
                floorCheck.Checked = scene.Floor;
                sceneLabel.Text = viewer.ScenePath == null ? "Scene: (not saved)" : "Scene: " + viewer.ScenePath;
                int keep = select == -2 ? list.SelectedIndex : select;
                list.Items.Clear();
                foreach (Prop p in scene.Props)
                    list.Items.Add(p.Describe(), p.Visible);
                if (list.Items.Count > 0)
                    list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, keep));
            }
            finally { loading = false; }
            ShowSelected();
        }

        static decimal Clamp(NumericUpDown n, float v)
        {
            return Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)Math.Round(v, n.DecimalPlaces)));
        }

        void ShowSelected()
        {
            if (loading && list.Items.Count > 0 && list.SelectedIndex < 0) return;
            Prop p = Selected;
            props.Enabled = p != null;
            if (p == null) return;
            bool wasLoading = loading;
            loading = true;
            try
            {
                nameBox.Text = p.Name;
                for (int i = 0; i < 3; i++)
                {
                    pos[i].Value = Clamp(pos[i], p.Position[i]);
                    rot[i].Value = Clamp(rot[i], p.Rotation[i]);
                    size[i].Value = Clamp(size[i], p.Size[i]);
                    size[i].Visible = !p.IsNif && !(p.Kind == "cylinder" && i == 1);
                }
                sizeLabel.Text = p.Kind == "cylinder" ? "Ø  /  height" : "Size";
                sizeLabel.Visible = !p.IsNif;
                scaleBox.Value = Clamp(scaleBox, p.Scale);
                scaleLabel.Visible = scaleBox.Visible = p.IsNif;

                markerCombo.Items.Clear();
                markerCombo.Items.Add("(none: nif origin at the character root)");
                string err = null;
                StaticNif nif = p.IsNif ? scene.GetNif(p, out err) : null;
                if (nif != null)
                    for (int i = 0; i < nif.Markers.Count; i++)
                        markerCombo.Items.Add(i + ": " + nif.Markers[i]);
                markerCombo.SelectedIndex = Math.Max(0, Math.Min(markerCombo.Items.Count - 1, p.Marker + 1));
                markerLabel.Visible = markerCombo.Visible = p.IsNif;
                pathLabel.Text = p.IsNif ? (err != null ? "Error: " + err : p.Path) : p.Kind;
                pathLabel.ForeColor = err != null ? Color.Firebrick : Color.DimGray;

                colorButton.BackColor = Color.FromArgb((int)(p.Color.Red * 255), (int)(p.Color.Green * 255), (int)(p.Color.Blue * 255));
                opacityBar.Value = Math.Max(5, Math.Min(100, (int)Math.Round(p.Opacity * 100)));
            }
            finally { loading = wasLoading; }
        }

        // ------------------------------------------------------------------ actions

        void AddProp(Prop p)
        {
            scene.Props.Add(p);
            scene.Changed();
            RefreshAll(scene.Props.Count - 1);
        }

        void ClearAll()
        {
            if (scene.Props.Count == 0) return;
            if (MessageBox.Show(this, "Remove all " + scene.Props.Count + " props?", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            scene.Props.Clear();
            scene.Changed();
            RefreshAll();
        }

        void Duplicate()
        {
            Prop p = Selected;
            if (p == null) return;
            Prop c = p.Clone();
            c.Name = p.Name + " 2";
            c.Position += new SharpDX.Vector3(Math.Max(10, p.IsNif ? 30 : p.Size.X), 0, 0);
            AddProp(c);
        }

        void Remove()
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            scene.Props.RemoveAt(i);
            scene.Changed();
            RefreshAll(Math.Min(i, scene.Props.Count - 1));
        }

        /// Moves the selected prop up or down so its lowest point is on the floor.
        void PutOnFloor()
        {
            Prop p = Selected;
            if (p == null) return;
            List<SharpDX.Vector3> tris = scene.WorldTriangles(p);
            if (tris.Count == 0) return;
            float low = tris.Min(v => v.Z);
            p.Position.Z -= low;
            scene.Changed();
            ShowSelected();
        }

        void PickColor()
        {
            Prop p = Selected;
            if (p == null) return;
            using (var d = new ColorDialog { Color = colorButton.BackColor, FullOpen = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                p.Color = new SharpDX.Color3(d.Color.R / 255f, d.Color.G / 255f, d.Color.B / 255f);
                scene.Changed();
                ShowSelected();
            }
        }

        static string RelativeToProps(string file)
        {
            string dir = Path.GetFullPath(Scene.PropsDir).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(file);
            return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) ? full.Substring(dir.Length) : full;
        }

        void AddNifFile()
        {
            Directory.CreateDirectory(Scene.PropsDir);
            using (var d = new OpenFileDialog { Filter = "Skyrim SE/VR meshes (*.nif)|*.nif", InitialDirectory = Scene.PropsDir })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                AddNif(RelativeToProps(d.FileName));
            }
        }

        void AddNif(string path)
        {
            var p = new Prop
            {
                Name = Path.GetFileNameWithoutExtension(path), Kind = "nif", Path = path,
                Color = new SharpDX.Color3(0.62f, 0.50f, 0.38f), Opacity = 0.6f,
            };
            scene.ForgetNif(path);
            string err;
            StaticNif nif = scene.GetNif(p, out err);
            if (nif == null) throw new InvalidDataException(err);
            if (nif.Triangles.Count == 0 && nif.Markers.Count == 0)
                throw new InvalidDataException(path + ": no static geometry or furniture markers in this nif");
            // furniture: put the character on the first marker that fits the current pose kind
            if (nif.Markers.Count > 0) p.Marker = 0;
            AddProp(p);
        }

        void AddGameMesh()
        {
            using (var d = new GameMeshDialog())
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Selected == null) return;
                AddNif(d.Selected);
            }
        }

        void OpenScene()
        {
            using (var d = new OpenFileDialog { Filter = "hkxPoser scene (*.scene.xml)|*.scene.xml|XML (*.xml)|*.xml" })
            {
                if (viewer.ScenePath != null) d.InitialDirectory = Path.GetDirectoryName(viewer.ScenePath);
                else if (viewer.AnimationFilePath != null) d.InitialDirectory = Path.GetDirectoryName(viewer.AnimationFilePath);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                viewer.LoadScene(d.FileName);
            }
        }

        void SaveScene(bool ask)
        {
            string path = viewer.ScenePath ?? Scene.DefaultPathFor(viewer.AnimationFilePath);
            if (ask || path == null)
            {
                using (var d = new SaveFileDialog { Filter = "hkxPoser scene (*.scene.xml)|*.scene.xml", DefaultExt = "scene.xml" })
                {
                    if (path != null) { d.InitialDirectory = Path.GetDirectoryName(path); d.FileName = Path.GetFileName(path); }
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    path = d.FileName;
                    if (!path.EndsWith(".scene.xml", StringComparison.OrdinalIgnoreCase))
                        path = Path.ChangeExtension(path, null) + ".scene.xml";
                }
            }
            viewer.SaveScene(path);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // keep the window (and its position) for the next View > Props & Scene
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                Owner?.Activate();
                return;
            }
            base.OnFormClosing(e);
        }
    }

    /// Picks a vanilla mesh from the game's BSA archives and copies it to data\props.
    class GameMeshDialog : Form
    {
        public string Selected { get; private set; } // path relative to data\props

        static List<BsaArchive> archives;
        static string dataDir;
        static readonly string[] Suggestions =
        {
            "furniture\\woodenbarstool01.nif", "clutter\\barset\\barstraight01.nif", "clutter\\counterset\\counterstraight01.nif",
            "furniture\\common\\commonchair01.nif", "furniture\\common\\commonbench01.nif", "furniture\\common\\commonbed01.nif",
            "furniture\\noble\\noblechair01.nif", "furniture\\noble\\noblebedsingle01.nif", "furniture\\woodenchair01.nif",
            "furniture\\counterleanmarker.nif", "furniture\\wallleanmarker.nif",
        };

        TextBox filter;
        ListBox list;
        Label status;

        public GameMeshDialog()
        {
            Text = "Add Game Mesh";
            ClientSize = new Size(520, 460);
            MinimumSize = new Size(400, 300);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f);
            ShowInTaskbar = false;

            Controls.Add(new Label { Text = "Search (words, all must match):", Left = 8, Top = 10, Width = 200 });
            filter = new TextBox { Left = 210, Top = 7, Width = 302, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            filter.TextChanged += (s, e) => Fill();
            Controls.Add(filter);
            list = new ListBox { Left = 8, Top = 36, Width = 504, Height = 360, IntegralHeight = false, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom };
            list.DoubleClick += (s, e) => Accept();
            Controls.Add(list);
            status = new Label { Left = 8, Top = 402, Width = 330, Height = 40, ForeColor = Color.DimGray, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            Controls.Add(status);
            var ok = new Button { Text = "Add", Left = 352, Top = 420, Width = 76, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
            ok.Click += (s, e) => Accept();
            var cancel = new Button { Text = "Cancel", Left = 436, Top = 420, Width = 76, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += (s, e) => LoadArchives();
        }

        void LoadArchives()
        {
            if (archives == null)
            {
                Cursor = Cursors.WaitCursor;
                try
                {
                    List<string> dirs = BsaArchive.FindGameDataDirs();
                    if (dirs.Count == 0)
                    {
                        status.Text = "Skyrim Data folder not found (registry / Steam). Use Add NIF File with extracted meshes.";
                        return;
                    }
                    dataDir = dirs[0];
                    archives = BsaArchive.MeshArchives(dataDir).Select(BsaArchive.Open).ToList();
                }
                catch (Exception ex)
                {
                    status.Text = "Cannot read the archives: " + ex.Message;
                    return;
                }
                finally { Cursor = Cursors.Default; }
            }
            Fill();
        }

        void Fill()
        {
            if (archives == null) return;
            string[] words = filter.Text.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            IEnumerable<string> items;
            if (words.Length == 0)
                items = Suggestions.Select(s => "meshes\\" + s);
            else
                items = archives.SelectMany(a => a.Entries).Select(e => e.Path)
                    .Where(p => p.EndsWith(".nif") && words.All(w => p.Contains(w))).Distinct().OrderBy(p => p).Take(500);
            list.BeginUpdate();
            list.Items.Clear();
            foreach (string s in items) list.Items.Add(s);
            list.EndUpdate();
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            status.Text = (words.Length == 0 ? "Suggestions (type to search all meshes). " : list.Items.Count + " found. ") + "From " + dataDir;
        }

        void Accept()
        {
            string key = list.SelectedItem as string;
            if (key == null) return;
            BsaArchive src = null;
            BsaArchive.Entry entry = null;
            foreach (BsaArchive a in archives)
            {
                var e = a.Find(key);
                if (e != null) { src = a; entry = e; }
            }
            if (entry == null) { status.Text = "Not in the archives: " + key; return; }
            string rel = key.Substring("meshes\\".Length);
            string dest = Path.Combine(Scene.PropsDir, rel);
            try
            {
                if (!File.Exists(dest))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.WriteAllBytes(dest, src.Read(entry));
                }
            }
            catch (Exception ex)
            {
                status.Text = "Cannot extract: " + ex.Message;
                return;
            }
            Selected = rel;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
