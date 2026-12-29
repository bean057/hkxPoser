using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

using SharpDX;
using SharpDX.Mathematics.Interop;
using SharpDX.DXGI;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;

using System.Windows.Forms;

namespace hkxPoser
{
    public class AnimationChangedEventArgs : EventArgs
    {
        public readonly bool NewFile;
        public AnimationChangedEventArgs(bool newFile) { NewFile = newFile; }
    }

    class Viewer : IDisposable
    {
        Control control;
        int startFrame;
        SharpDX.Direct3D11.Device device;
        SharpDX.DXGI.Factory1 factory1;
        SwapChain swapChain;

        Renderer3d renderer3d;
        Renderer2d renderer2d;

        /// <summary>
        /// マウスポイントしているスクリーン座標
        /// </summary>
        protected Point lastScreenPoint = Point.Zero;

        /// マウスボタンを押したときに実行するハンドラ
        protected void form_OnMouseDown(object sender, MouseEventArgs e)
        {
            lastScreenPoint.X = e.X;
            lastScreenPoint.Y = e.Y;

            if (e.Button == MouseButtons.Left && !LimbDragging)
            {
                bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
                if (!(ctrl && BeginLimbDrag(e.X, e.Y)))
                    SelectBone();
            }
        }

        /// マウスを移動したときに実行するハンドラ
        protected void form_OnMouseMove(object sender, MouseEventArgs e)
        {
            int dx = e.X - lastScreenPoint.X;
            int dy = e.Y - lastScreenPoint.Y;

            if (LimbDragging)
            {
                if ((e.Button & MouseButtons.Left) != 0)
                    DragLimb(e.X, e.Y);
                else
                    EndLimbDrag(); // the button went up somewhere else
                lastScreenPoint.X = e.X;
                lastScreenPoint.Y = e.Y;
                return;
            }

            switch (e.Button)
            {
                case MouseButtons.Left:
                    camera.Move(dx * 0.01f, -dy * 0.01f);
                    break;
                case MouseButtons.Middle:
                    camera.MoveView(-dx * 0.3125f, dy * 0.3125f, 0.0f);
                    break;
                case MouseButtons.Right:
                    camera.MoveView(0.0f, 0.0f, -dy * 0.3125f);
                    break;
            }

            lastScreenPoint.X = e.X;
            lastScreenPoint.Y = e.Y;
        }

        protected void form_OnMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                EndLimbDrag();
        }

        public void AttachMouseEventHandler(Control control)
        {
            control.MouseUp += new MouseEventHandler(form_OnMouseUp);
            control.MouseDown += new MouseEventHandler(form_OnMouseDown);
            control.MouseMove += new MouseEventHandler(form_OnMouseMove);
        }

        public void DetachMouseEventHandler(Control control)
        {
            control.MouseUp -= new MouseEventHandler(form_OnMouseUp);
            control.MouseMove -= new MouseEventHandler(form_OnMouseMove);
            control.MouseDown -= new MouseEventHandler(form_OnMouseDown);
        }

        Viewport viewport;

        Matrix view;
        Matrix proj;
        Matrix wvp;
        Matrix world_to_screen;

        hkaSkeleton skeleton;
        hkaAnimation anim;

        /// Raised when the frame count changes (file loaded, frames deleted or inserted).
        public event EventHandler<AnimationChangedEventArgs> LoadAnimationEvent;

        void CreateViewportAndProjection(ref System.Drawing.Size clientSize)
        {
            viewport = new Viewport(0, 0, clientSize.Width, clientSize.Height, 0.0f, 1.0f);

            Matrix.PerspectiveFovRH(
                    (float)(Math.PI / 6.0),
                    (float)viewport.Width / (float)viewport.Height,
                    1.0f,
                    3000.0f, // room-sized scenes (walls, counters) stay in view
                    out proj);
        }

        protected void form_Resize(object sender, EventArgs e)
        {
            System.Console.WriteLine("Viewer.form_Resize");

            // Windows can resize the window while it is being created (a window taller than the
            // screen is shrunk in WM_CREATE), i.e. before the swap chain exists.
            if (swapChain == null || fixedSize.HasValue)
                return;
            System.Drawing.Size clientSize = control.ClientSize;
            if (clientSize.Width <= 0 || clientSize.Height <= 0) // minimized
                return;
            ResizeTarget(clientSize);
        }

        System.Drawing.Size? fixedSize;

        /// Renders at this size from now on, whatever the window's size (hkxPoser.exe --render: the
        /// hidden window may be smaller than the requested image when the screen is small).
        public void SetFixedRenderSize(System.Drawing.Size size)
        {
            fixedSize = size;
            ResizeTarget(size);
        }

        void ResizeTarget(System.Drawing.Size size)
        {
            renderer2d.DiscardDeviceResources();
            renderer3d.DiscardDeviceResources();

            CreateViewportAndProjection(ref size);

            SwapChainDescription desc = swapChain.Description;
            swapChain.ResizeBuffers(desc.BufferCount, viewport.Width, viewport.Height, desc.ModeDescription.Format, desc.Flags);

            renderer3d.CreateDeviceResources(swapChain, ref viewport);
        }

        static SampleDescription DetectSampleDescription(SharpDX.Direct3D11.Device device, Format format)
        {
            var desc = new SampleDescription();
            for (int sampleCount = SharpDX.Direct3D11.Device.MultisampleCountMaximum; sampleCount > 0; --sampleCount)
            {
                int qualiryLevels = device.CheckMultisampleQualityLevels(format, sampleCount);
                if (qualiryLevels > 0)
                {
                    desc.Count = sampleCount;
                    desc.Quality = qualiryLevels - 1;
                    break;
                }
            }
            Console.WriteLine("sample count {0} quality {1}", desc.Count, desc.Quality);
            return desc;
        }

        public bool InitializeGraphics(Control control)
        {
            startFrame = 0;
            this.control = control;

            AttachMouseEventHandler(control);
            control.Resize += new System.EventHandler(form_Resize);

            System.Drawing.Size clientSize = control.ClientSize;

            // Create Device and SwapChain
            device = new SharpDX.Direct3D11.Device(DriverType.Hardware, DeviceCreationFlags.BgraSupport, new SharpDX.Direct3D.FeatureLevel[] { SharpDX.Direct3D.FeatureLevel.Level_10_0 });

            factory1 = new SharpDX.DXGI.Factory1();
            swapChain = new SwapChain(factory1, device, new SwapChainDescription()
            {
                ModeDescription = new ModeDescription(clientSize.Width, clientSize.Height, new Rational(60, 1), Format.R8G8B8A8_UNorm),
                SampleDescription = DetectSampleDescription(device, Format.D32_Float_S8X24_UInt),
                Usage = Usage.RenderTargetOutput,
                BufferCount = 1,
                OutputHandle = control.Handle,
                IsWindowed = true,
                SwapEffect = SwapEffect.Discard
            });
            // Ignore all windows events
            factory1.MakeWindowAssociation(control.Handle, WindowAssociationFlags.IgnoreAll);

            CreateViewportAndProjection(ref clientSize);

            string skel_file = Path.Combine(Application.StartupPath, @"resources\skeleton.bin");
            skeleton = new hkaSkeleton();
            skeleton.Load(skel_file);

            string anim_file = Path.Combine(Application.StartupPath, @"resources\idle.bin");
            anim = new hkaAnimation();
            if (anim.Load(anim_file))
            {
                string source_file = Path.ChangeExtension(anim_file, ".hkx");
                LoadAnimationSuccessful(source_file);
            }

            renderer3d.InitializeGraphics(device, skeleton);
            renderer3d.CreateDeviceResources(swapChain, ref viewport);

            renderer2d.CreateDeviceIndependentResources(skeleton);

            return true;
        }

        public void AssignAnimationPose(int idx)
        {
            // Show the frame that is actually edited. (Was idx %= N-1, which showed frame 0
            // for the last frame of loop animations.)
            idx = System.Math.Max(0, System.Math.Min(idx, anim.pose.Length - 1));
            hkaPose pose = anim.pose[idx];
            int nbones = System.Math.Min(skeleton.bones.Length, pose.transforms.Length);
            for (int i = 0; i < nbones; i++)
            {
                skeleton.bones[i].local = pose.transforms[i];
            }
        }


        Transform[] Patches()
        {
            var patches = new Transform[skeleton.bones.Length];
            for (int i = 0; i < patches.Length; i++)
                patches[i] = skeleton.bones[i].patch;
            return patches;
        }

        public void ApplyPatchToAnimation()
        {
            AnimOps.Bake(anim, Patches(), 0, anim.pose.Length - 1);
            ClearPatch();
            command_man.ClearCommands();
        }

        public void makeToAnimation(int toFrame)
        {
            MakeInbetween(toFrame, false);
        }

        public void makeToAnimationBezier(int toFrame)
        {
            MakeInbetween(toFrame, true);
        }

        /// Inbetween from StartFrame to toFrame (see AnimOps.Inbetween).
        void MakeInbetween(int toFrame, bool ease)
        {
            if (startFrame >= toFrame)
            {
                MessageBox.Show("Failed to make animation", "Error Detected in Input", MessageBoxButtons.OK);
                return;
            }
            AnimOps.Inbetween(anim, Patches(), startFrame, toFrame, ease);
            ClearPatch();
            command_man.ClearCommands();
        }

        /// Deletes frames StartFrame..toFrame. Returns false if the range is invalid.
        public bool deleteAnimationFrame(int toFrame)
        {
            if (startFrame >= toFrame || !AnimOps.DeleteRange(anim, startFrame, toFrame))
                return false;
            // the frame count changed; the form updates the timeline and shows its current frame
            if (LoadAnimationEvent != null)
                LoadAnimationEvent(this, new AnimationChangedEventArgs(false));
            return true;
        }


        public void ClearPatch()
        {
            foreach (hkaBone bone in skeleton.bones)
            {
                bone.patch = new Transform();
            }
        }

        public static string EscapeFileName(string file)
        {
            return '"' + file + '"';
        }

        public static string CreateRawFileName(string file)
        {
            string basename = Path.GetFileNameWithoutExtension(file);
            return Path.Combine(Application.StartupPath, @"tmp\" + basename + ".bin");
        }

        /// hct.exe's intermediate packfile. Kept in tmp\: it used to go to win32\<name>.hkx, which
        /// silently replaced the sample animation of the same name whenever such a file was opened.
        public static string CreateHctOutputFileName(string file)
        {
            string basename = Path.GetFileNameWithoutExtension(file);
            return Path.Combine(Application.StartupPath, @"tmp\" + basename + ".hct.hkx");
        }

        /// Loads an .hkx through the Havok tools. Returns false (and keeps the current animation) on failure.
        public bool LoadAnimation(string source_file)
        {
            hkaAnimation loaded = ReadAnimationFile(source_file);
            if (loaded == null)
                return false;
            anim = loaded;
            LoadAnimationSuccessful(source_file);
            return true;
        }

        /// Reads an .hkx (through the Havok tools) or an hkdump .bin without opening it. null on failure.
        public static hkaAnimation ReadAnimationFile(string source_file)
        {
            if (!File.Exists(source_file))
                return null;
            var loaded = new hkaAnimation();
            if (source_file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                // hkdump .bin (e.g. hkxposer-cli work file): no Havok conversion needed
                return loaded.Load(source_file) ? loaded : null;
            }
            string hctout_file = CreateHctOutputFileName(source_file);
            Directory.CreateDirectory(Path.GetDirectoryName(hctout_file));
            string raw_file = CreateRawFileName(source_file);
            HavokTools.Result result = HavokTools.HkxToBin(Application.StartupPath, source_file, hctout_file, raw_file);
            Console.WriteLine(result.Output);
            if (!result.Ok)
                return null;
            return loaded.Load(raw_file) ? loaded : null;
        }

        public hkaAnimation Animation { get { return anim; } }
        public hkaSkeleton Skeleton { get { return skeleton; } }

        /// Swaps in another version of the current animation (same file: layer preview, undo/redo).
        /// Bone offsets and Mark In are kept.
        public void ReplaceAnimation(hkaAnimation replacement)
        {
            anim = replacement;
            startFrame = Math.Min(startFrame, anim.pose.Length - 1);
            if (LoadAnimationEvent != null)
                LoadAnimationEvent(this, new AnimationChangedEventArgs(false));
        }

        string anim_filename = "idle.hkx";
        string anim_path = null;

        void LoadAnimationSuccessful(string source_file)
        {
            this.anim_filename = Path.GetFileName(source_file);
            this.anim_path = File.Exists(source_file) && source_file.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(source_file) : null;
            this.startFrame = 0;

            // <name>.scene.xml next to the animation: its props come with it (otherwise keep the current scene)
            string scenePath = AutoLoadScene ? Scene.DefaultPathFor(source_file) : null;
            if (scenePath != null && File.Exists(scenePath))
            {
                try { LoadScene(scenePath); }
                catch (Exception e) { Console.WriteLine("scene: cannot load " + scenePath + ": " + e.Message); }
            }

            AssignAnimationPose(0);
            if (LoadAnimationEvent != null)
                LoadAnimationEvent(this, new AnimationChangedEventArgs(true));
        }

        public string AnimationFileName { get { return anim_filename; } }
        /// Full path of the loaded or last saved .hkx (null for the built-in idle).
        public string AnimationFilePath { get { return anim_path; } }
        public float Duration { get { return anim.duration; } }
        public int StartFrame { get { return startFrame; } }

        /// Seconds per frame (frames span the duration end to end); 1/30 if unknown.
        public float FrameTime
        {
            get
            {
                int n = anim.pose.Length;
                return n > 1 && anim.duration > 0 ? anim.duration / (n - 1) : 1f / 30f;
            }
        }

        public void SaveAnimation(string dest_file)
        {
            string raw_file = CreateRawFileName(dest_file);

            ApplyPatchToAnimation();

            //anim.numOriginalFrames = 1;
            //anim.duration = 1.0f/30.0f;
            anim.Save(raw_file);

            HavokTools.Result result = HavokTools.BinToHkx(Application.StartupPath, raw_file, dest_file);
            Console.WriteLine(result.Output);
            if (result.Ok)
                anim_path = Path.GetFullPath(dest_file);
        }

        SimpleCamera camera = new SimpleCamera();

        public int GetNumFrames()
        {
            return anim.numOriginalFrames;
        }

        public void SetCurrentPose(int pose_i)
        {
            AssignAnimationPose(pose_i);
        }

        public void Update()
        {
            camera.Update();
            view = camera.ViewMatrix;
            wvp = view * proj;
            world_to_screen = view * proj * CreateViewportMatrix(viewport);
            renderer3d.Update(ref wvp);
            renderer2d.Update(ref world_to_screen);
        }

        public void Render()
        {
            //TODO: create resources if discarded
            renderer3d.Render();
            renderer2d.Render(swapChain, ref viewport, selected_bone, anim_filename);

            swapChain.Present(0, PresentFlags.None);
        }

        /// Camera looking horizontally at target from `distance` away, turned around the vertical axis.
        /// yawDeg 0 = front (looking at the face), 90 = from the character's right, 180 = from behind.
        public void SetCamera(float yawDeg, Vector3 target, float distance)
        {
            camera.Reset();
            camera.SetAngle(new Vector3(MathUtil.PiOverTwo, 0.0f, MathUtil.Pi - MathUtil.DegreesToRadians(yawDeg)));
            camera.SetCenter(new Vector3(target.X, target.Y, 0.0f));
            camera.SetTranslation(0.0f, target.Z, distance);
        }

        /// Extends min/max by the character-space positions of the body bones ("NPC ...") in the current pose.
        public void ExtendPoseBounds(ref Vector3 min, ref Vector3 max)
        {
            foreach (hkaBone bone in skeleton.bones)
            {
                if (!bone.name.StartsWith("NPC "))
                    continue;
                Vector3 p = bone.GetWorldCoordinate().translation;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }

        /// Vertical field of view of the 3D view (radians).
        public static float FieldOfView { get { return (float)(Math.PI / 6.0); } }

        /// Renders the current pose (body only, or with the bone overlay) into a bitmap without
        /// presenting it. Works on a form that was never shown (used by hkxPoser.exe --render).
        public System.Drawing.Bitmap CaptureImage(bool withBones)
        {
            renderer3d.Render();
            if (withBones)
                renderer2d.Render(swapChain, ref viewport, selected_bone, anim_filename);

            DeviceContext context = device.ImmediateContext;
            using (var back = Texture2D.FromSwapChain<Texture2D>(swapChain, 0))
            {
                Texture2DDescription desc = back.Description;
                var plain = new Texture2DDescription
                {
                    Width = desc.Width, Height = desc.Height, MipLevels = 1, ArraySize = 1, Format = desc.Format,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Default, BindFlags = BindFlags.None, CpuAccessFlags = CpuAccessFlags.None,
                };
                Texture2D resolved = null;
                try
                {
                    Texture2D source = back;
                    if (desc.SampleDescription.Count > 1) // multisampled back buffer: resolve first
                    {
                        resolved = new Texture2D(device, plain);
                        context.ResolveSubresource(back, 0, resolved, 0, desc.Format);
                        source = resolved;
                    }
                    plain.Usage = ResourceUsage.Staging;
                    plain.CpuAccessFlags = CpuAccessFlags.Read;
                    using (var staging = new Texture2D(device, plain))
                    {
                        context.CopyResource(source, staging);
                        DataBox box = context.MapSubresource(staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
                        try
                        {
                            var bmp = new System.Drawing.Bitmap(desc.Width, desc.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, desc.Width, desc.Height),
                                System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
                            var row = new byte[desc.Width * 4];
                            for (int y = 0; y < desc.Height; y++)
                            {
                                System.Runtime.InteropServices.Marshal.Copy(box.DataPointer + y * box.RowPitch, row, 0, row.Length);
                                for (int x = 0; x < row.Length; x += 4) // RGBA -> BGRA, opaque
                                {
                                    byte r = row[x];
                                    row[x] = row[x + 2];
                                    row[x + 2] = r;
                                    row[x + 3] = 255;
                                }
                                System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
                            }
                            bmp.UnlockBits(data);
                            return bmp;
                        }
                        finally
                        {
                            context.UnmapSubresource(staging, 0);
                        }
                    }
                }
                finally
                {
                    if (resolved != null) resolved.Dispose();
                }
            }
        }

        /// <summary>
        /// viewport行列を作成します。
        /// </summary>
        /// <param name="viewport">viewport</param>
        /// <returns>viewport行列</returns>
        public static Matrix CreateViewportMatrix(Viewport viewport)
        {
            Matrix m = Matrix.Identity;
            m.M11 = (float)viewport.Width / 2;
            m.M22 = -1.0f * (float)viewport.Height / 2;
            m.M33 = (float)viewport.MaxDepth - (float)viewport.MinDepth;
            m.M41 = (float)(viewport.X + viewport.Width / 2);
            m.M42 = (float)(viewport.Y + viewport.Height / 2);
            m.M43 = viewport.MinDepth;
            return m;
        }

        /// ワールド座標をスクリーン位置へ変換します。
        public Vector3 WorldToScreen(Vector3 v)
        {
            return Vector3.TransformCoordinate(v, world_to_screen);
        }

        Vector3 GetBonePositionOnScreen(hkaBone bone)
        {
            Transform t = bone.GetWorldCoordinate();
            return WorldToScreen(t.translation);
        }

        hkaBone selected_bone = null;

        /// boneを選択します。
        /// returns: boneを見つけたかどうか
        public bool SelectBone()
        {
            bool found = false;

            //スクリーン座標からboneを見つけます。
            //衝突する頂点の中で最も近い位置にあるboneを返します。

            float x = lastScreenPoint.X;
            float y = lastScreenPoint.Y;

            int width = 5;//頂点ハンドルの幅
            float min_z = 1e12f;

            hkaBone found_bone = null;

            foreach (hkaBone bone in skeleton.bones)
            {
                if (bone.hide)
                    continue;

                Vector3 p2 = GetBonePositionOnScreen(bone);
                if (p2.X - width <= x && x <= p2.X + width && p2.Y - width <= y && y <= p2.Y + width)
                {
                    if (p2.Z < min_z)
                    {
                        min_z = p2.Z;
                        found = true;
                        found_bone = bone;
                    }
                }
            }

            if (found)
            {
                selected_bone = found_bone;
                Console.WriteLine("Select Bone: {0}", selected_bone.name);

                camera.Center = selected_bone.GetWorldCoordinate().translation;
                camera.UpdateTranslation();
            }
            return found;
        }

        public bool SelectBone(String name)
        {
            bool found = false;
            hkaBone found_bone = null;
            foreach (hkaBone bone in skeleton.bones)
            {
                if (bone.hide)
                    continue;
                if(name.Equals(bone.name))
                {
                    found_bone = bone;
                    found = true;
                }

            }

            if (found)
            {
                selected_bone = found_bone;
                Console.WriteLine("Select Bone: {0}", selected_bone.name);

                camera.Center = selected_bone.GetWorldCoordinate().translation;
                camera.UpdateTranslation();
            }
            return found;
        }

        public CommandManager command_man { get; }
        BoneCommand bone_command = null;

        public Viewer(Settings settings)
        {
            renderer3d = new Renderer3d();
            renderer3d.ScreenColor = settings.ScreenColor;

            renderer2d = new Renderer2d();
            renderer2d.ScreenColor = settings.ScreenColor;

            command_man = new CommandManager();

            Scene.PropsDir = Path.Combine(Application.StartupPath, @"data\props");
            SetScene(new Scene(), null);
        }

        // ------------------------------------------------------------------
        // scene: floor grid and reference objects (not part of the animation)
        // ------------------------------------------------------------------

        public Scene Scene { get; private set; }
        /// File the scene was loaded from or saved to (null = not saved yet).
        public string ScenePath { get; private set; }
        /// Load <animation>.scene.xml when an animation with one next to it is opened.
        public bool AutoLoadScene = true;
        public event EventHandler SceneChanged;

        public void SetScene(Scene scene, string path)
        {
            Scene = scene;
            ScenePath = path;
            renderer3d.Scene = scene;
            renderer2d.Scene = scene;
            SceneChanged?.Invoke(this, EventArgs.Empty);
        }

        public void LoadScene(string path)
        {
            SetScene(Scene.Load(path), Path.GetFullPath(path));
        }

        public void SaveScene(string path)
        {
            Scene.Save(path);
            ScenePath = Path.GetFullPath(path);
            SceneChanged?.Invoke(this, EventArgs.Empty);
        }

        /// Character-space position of a bone in the current frame (with offsets), or null.
        public Vector3? BoneWorldPosition(string name)
        {
            foreach (hkaBone b in skeleton.bones)
                if (b.name == name)
                    return b.GetWorldCoordinate().translation;
            return null;
        }

        /// Lowest body bone in the current frame (name, height); feet below z = 0 are under the floor.
        public Tuple<string, float> LowestBone()
        {
            hkaBone low = null;
            float z = float.MaxValue;
            foreach (hkaBone b in skeleton.bones)
            {
                if (!b.name.StartsWith("NPC ") || b.name.StartsWith("NPC Root")) continue;
                float bz = b.GetWorldCoordinate().translation.Z;
                if (bz < z) { z = bz; low = b; }
            }
            return low == null ? null : Tuple.Create(low.name, z);
        }

        /// bone操作を開始します。
        public void BeginBoneCommand()
        {
            if (selected_bone == null)
                return;

            bone_command = new BoneCommand(selected_bone);
        }

        /// boneを操作中であるか。
        public bool HasBoneCommand()
        {
            return bone_command != null;
        }

        /// bone操作を終了します。
        public void EndBoneCommand()
        {
            if (bone_command != null)
                command_man.Execute(bone_command);

            bone_command = null;
        }

        // ------------------------------------------------------------------
        // Ctrl + left drag on a joint: two-bone IK (LimbOps.Solve)
        // ------------------------------------------------------------------

        /// A hand / foot being dragged (its arm / leg follows), or an elbow / knee (it swings around
        /// while the hand / foot stays).
        class LimbDrag
        {
            public int Root, Mid, End;
            public bool Swing;                  // the elbow / knee is dragged
            public Transform[] Local, Patches;  // the pose at the start, with offsets, and the offsets
            public Vector3 EndStart;
            public Vector3 Screen;              // dragged joint on the screen (x, y, depth) at the start
            public float MouseX, MouseY;
            public PatchSnapshotCommand Command;
        }

        LimbDrag limbDrag;

        public bool LimbDragging { get { return limbDrag != null; } }
        /// What the drag does, for the status bar (null = no drag).
        public string LimbDragStatus { get; private set; }
        /// Raised when a drag starts (the editor stops playing).
        public event EventHandler LimbDragStarted;

        static readonly string[] LimbEnds = { "NPC L Hand [LHnd]", "NPC R Hand [RHnd]", "NPC L Foot [Lft ]", "NPC R Foot [Rft ]" };

        /// Starts dragging the hand, foot, elbow or knee at this point of the view. False if there is none.
        public bool BeginLimbDrag(float x, float y)
        {
            const float reach = 9f; // pixels
            var drag = new LimbDrag();
            int joint = -1;
            float nearest = reach * reach;
            foreach (string name in LimbEnds)
            {
                int end = Array.FindIndex(skeleton.bones, b => b.name == name);
                if (!LimbOps.CanSolve(skeleton, Math.Min(anim.numTransforms, skeleton.bones.Length), end))
                    continue;
                int mid = skeleton.parentIndices[end];
                foreach (int i in new[] { end, mid })
                {
                    Vector3 p = GetBonePositionOnScreen(skeleton.bones[i]);
                    float d = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
                    if (d >= nearest)
                        continue;
                    nearest = d;
                    joint = i;
                    drag.Screen = p;
                    drag.End = end;
                    drag.Mid = mid;
                    drag.Root = skeleton.parentIndices[mid];
                    drag.Swing = i == mid;
                }
            }
            if (joint < 0)
                return false;

            LimbDragStarted?.Invoke(this, EventArgs.Empty);
            EndBoneCommand();
            selected_bone = skeleton.bones[joint];
            drag.MouseX = x;
            drag.MouseY = y;
            drag.Patches = Array.ConvertAll(skeleton.bones, b => new Transform(b.patch));
            drag.Local = Array.ConvertAll(skeleton.bones, b => Transform.Compose(b.local, b.patch));
            drag.EndStart = skeleton.bones[drag.End].GetWorldCoordinate().translation;
            drag.Command = new PatchSnapshotCommand(skeleton);
            limbDrag = drag;
            LimbDragStatus = drag.Swing ? "Swinging the joint" : "Dragging the limb (IK)";
            return true;
        }

        /// Moves the dragged joint to this point of the view, at the depth it had.
        public void DragLimb(float x, float y)
        {
            LimbDrag drag = limbDrag;
            if (drag == null)
                return;
            Vector3 target = Vector3.TransformCoordinate(
                new Vector3(drag.Screen.X + x - drag.MouseX, drag.Screen.Y + y - drag.MouseY, drag.Screen.Z),
                Matrix.Invert(world_to_screen));

            // always from the pose at the start: the result depends on where the mouse is, not on its path
            var frame = new PoseFrame(skeleton, Array.ConvertAll(drag.Local, t => new Transform(t)));
            LimbOps.IkResult r;
            if (drag.Swing)
            {
                Vector3 pole = target - frame.Joint(drag.Root);
                if (pole.LengthSquared() < 1e-6f)
                    return;
                r = LimbOps.Solve(frame, drag.End, drag.EndStart, pole, true);
            }
            else
                r = LimbOps.Solve(frame, drag.End, target, null, true);
            foreach (int i in new[] { drag.Root, drag.Mid, drag.End })
                skeleton.bones[i].patch = Transform.SolvePatch(skeleton.bones[i].local, drag.Patches[i], frame.Local[i].translation, frame.Local[i].rotation);
            LimbDragStatus = drag.Swing ? "Swinging the joint"
                : r.Reached ? "Dragging the limb (IK)" : "Out of reach";
        }

        /// Ends the drag: one undo step.
        public void EndLimbDrag()
        {
            if (limbDrag == null)
                return;
            command_man.Execute(limbDrag.Command);
            limbDrag = null;
            LimbDragStatus = null;
        }

        /// 選択boneを指定軸方向に移動します。
        public void TranslateAxis(int dx, int dy, Vector3 axis)
        {
            hkaBone bone = selected_bone;

            if (bone == null)
                return;

            // move along the bone's own (edited) axes. patch.translation is already in the local
            // frame (Compose rotates it by local.rotation), so only the patch rotation applies here.
            axis = Vector3.Transform(axis, bone.patch.rotation);

            float len = dx * 0.0125f;
            bone.patch.translation += axis * len;
        }

        public void TranslateRootAxis(int dx, int dy, Vector3 axis)
        {
            hkaBone bone = selected_bone;  

            if (bone == null)
                return;
            float len = dx * 0.025f;
            bone.patch.axisTranslation += axis * len;
        }

        /// 選択boneを指定軸中心に回転します。
        public void RotateAxis(int dx, int dy, Vector3 axis)
        {
            hkaBone bone = selected_bone;

            if (bone == null)
                return;

            float angle = dx * 0.005f;
            bone.patch.rotation *= Quaternion.RotationAxis(axis, angle);
        }


        public void RotateCenterAxis(int dx, int dy, Vector3 axis)
        {
            hkaBone bone = selected_bone;

            if (bone == null)
                return;

            float angle = dx * 0.01f;
            // fixed parent/world axis: apply the new rotation after the existing one
            bone.patch.axisRotation = Quaternion.RotationAxis(axis, angle) * bone.patch.axisRotation;
        }

        // Pose / clip "clipboard" files. Fixed under <exe>\tmp\ (were relative to the current directory).
        static string PoseClipboardPath { get { return Path.Combine(Application.StartupPath, @"tmp\pose_temp.dat"); } }
        static string ClipClipboardPath { get { return Path.Combine(Application.StartupPath, @"tmp\anime_temp.dat"); } }

        static BinaryWriter CreateClipboard(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return new BinaryWriter(new FileStream(path, FileMode.Create));
        }

        /// Opens a clipboard file, or shows a message and returns null if nothing was exported yet.
        static BinaryReader OpenClipboard(string path, string what)
        {
            if (!File.Exists(path))
            {
                MessageBox.Show(string.Format("No {0} has been exported yet.\n({1})", what, path), "hkxPoser",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            return new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read));
        }

        public void exportPose(int idx)
        {
            hkaPose pose = anim.pose[idx];
            using (BinaryWriter bw = CreateClipboard(PoseClipboardPath))
                pose.WriteExport(bw);
        }

        public void exportAnimation(int idx)
        {
            if (startFrame > idx)
            {
                MessageBox.Show("StartFrame is after the current frame.", "hkxPoser", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            using (BinaryWriter bw = CreateClipboard(ClipClipboardPath))
                anim.Write(bw, startFrame, idx);
        }

        /// Inserts the exported clip after frame idx. Returns the number of inserted frames (0 = nothing).
        public int importAnimation(int idx)
        {
            hkaAnimation hkaTemp = new hkaAnimation();

            using (BinaryReader br = OpenClipboard(ClipClipboardPath, "animation clip"))
            {
                if (br == null)
                    return 0;
                hkaTemp.Read(br);
            }
            try
            {
                AnimOps.InsertClip(anim, hkaTemp.pose, idx);
            }
            catch (ArgumentException e)
            {
                MessageBox.Show(e.Message, "hkxPoser", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 0;
            }

            if (LoadAnimationEvent != null)
                LoadAnimationEvent(this, new AnimationChangedEventArgs(false));
            return hkaTemp.pose.Length;
        }

        public void importPose()
        {
            hkaPose pose = new hkaPose();

            using (BinaryReader br = OpenClipboard(PoseClipboardPath, "pose"))
            {
                if (br == null)
                    return;
                pose.readimport(br);
            }

            int nbones = System.Math.Min(skeleton.bones.Length, pose.transforms.Length);

            var command = new PatchSnapshotCommand(skeleton);
            for (int i = 0; i < nbones; i++)
            {
                hkaBone bone = skeleton.bones[i];
                if (!"NPC Root [Root]".Equals(bone.name) && !"NPC COM [COM ]".Equals(bone.name))
                {
                    // offset so that the edited bone equals the pasted pose (axis offsets are kept)
                    Transform target = pose.transforms[i];
                    bone.patch = Transform.SolvePatch(bone.local, bone.patch, target.translation, target.rotation);
                }
            }
            command_man.Execute(command);
        }

        /// Rotation step for keyboard rotation (degrees). Shift = fine (x0.2).
        public float KeyRotationStepDeg = 3f;

        /// Rotates the selected bone about its own axis by KeyRotationStepDeg * sign.
        public void RotateSelectedStep(Vector3 axis, int sign, bool fine)
        {
            hkaBone bone = selected_bone;
            if (bone == null)
                return;
            float deg = KeyRotationStepDeg * sign * (fine ? 0.2f : 1f);
            bone.patch.rotation *= Quaternion.RotationAxis(axis, MathUtil.DegreesToRadians(deg));
        }

        public string SelectedBoneName { get { return selected_bone == null ? null : selected_bone.name; } }

        /// Local translation and Euler rotation (degrees) of the selected bone with its edit applied.
        public bool GetSelectedBoneValues(out Vector3 translation, out Vector3 eulerDeg)
        {
            translation = Vector3.Zero; eulerDeg = Vector3.Zero;
            if (selected_bone == null)
                return false;
            Transform t = Transform.Compose(selected_bone.local, selected_bone.patch);
            translation = t.translation;
            eulerDeg = EulerAngles.FromQuaternion(t.rotation);
            return true;
        }

        /// Sets the selected bone to the given local translation / Euler rotation (undoable).
        public void SetSelectedBoneValues(Vector3 translation, Vector3 eulerDeg)
        {
            hkaBone bone = selected_bone;
            if (bone == null)
                return;
            EndBoneCommand();
            BeginBoneCommand();
            Transform p = Transform.SolvePatch(bone.local, bone.patch, translation, EulerAngles.ToQuaternion(eulerDeg));
            bone.patch.translation = p.translation;
            bone.patch.rotation = p.rotation;
            EndBoneCommand();
        }


        /// Overwrites the frame with the exported pose. Returns false if there is no exported pose.
        public bool importPoseFrame(int frame)
        {
            hkaPose pose = new hkaPose();

            using (BinaryReader br = OpenClipboard(PoseClipboardPath, "pose"))
            {
                if (br == null)
                    return false;
                pose.readimport(br);
            }

            int nbones = System.Math.Min(skeleton.bones.Length, pose.transforms.Length);
            nbones = System.Math.Min(anim.pose[frame].transforms.Length, nbones);
            
            for (int i = 0; i < nbones; i++)
            {
                anim.pose[frame].transforms[i] = pose.transforms[i];
                skeleton.bones[i].local = pose.transforms[i];
            }
            return true;
        }

        public void Dispose()
        {
            System.Console.WriteLine("Viewer.Dispose");

            renderer2d.DiscardDeviceResources();
            renderer3d.Dispose();

            Utilities.Dispose(ref swapChain);
            Utilities.Dispose(ref factory1);
            Utilities.Dispose(ref device);
        }

        public hkaBone getSelectedBone()
        {
            return selected_bone;
        }

        public void SetStartFrame(int idx)
        {
            this.startFrame = idx;
        }
    }

    /// Undo / redo of a whole-animation edit (Layer > Add Additive Layer). Keeps its own copies, so
    /// later in-place edits of the live animation do not change what undo / redo bring back.
    class AnimationSnapshotCommand : ICommand
    {
        readonly Viewer viewer;
        readonly hkaAnimation before, after;

        public AnimationSnapshotCommand(Viewer viewer, hkaAnimation before, hkaAnimation after)
        {
            this.viewer = viewer;
            this.before = AnimOps.CloneAnimation(before);
            this.after = AnimOps.CloneAnimation(after);
        }

        public bool Execute() { return true; }
        public void Undo() { viewer.ReplaceAnimation(AnimOps.CloneAnimation(before)); }
        public void Redo() { viewer.ReplaceAnimation(AnimOps.CloneAnimation(after)); }
    }
}
