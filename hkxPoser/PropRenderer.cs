using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;

using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;

namespace hkxPoser
{
    /// Draws the floor grid and the scene's reference objects after the body:
    /// plain colours, faces shaded by their normal, see-through props drawn far to near without depth writes.
    public class PropRenderer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PropConstants
        {
            public Matrix World;
            public Vector4 Color;
            public Vector4 Options;
        }

        readonly Device device;
        readonly Buffer cbCamera;
        readonly Buffer cbProp;
        readonly VertexShader vs;
        readonly PixelShader ps;
        readonly InputLayout layout;
        readonly RasterizerState noCull;
        readonly DepthStencilState depthNoWrite;

        class LineSet
        {
            public Buffer Vb;
            public int Count;
            public Vector4 Color;
        }
        readonly List<LineSet> grid = new List<LineSet>();

        class PropMesh
        {
            public Prop Prop;
            public Buffer Vb;
            public int Count;
            public Vector3 Center;
        }
        readonly List<PropMesh> meshes = new List<PropMesh>();
        int builtVersion = -1;
        Scene builtScene;

        /// Grid half size (units) and spacing: lines every 35 (half a metre), stronger every 70 (1 m).
        public const float GridExtent = 280f;

        public PropRenderer(Device device, string shaderPath, Buffer cbCamera)
        {
            this.device = device;
            this.cbCamera = cbCamera;
            using (var bytecode = ShaderBytecode.CompileFromFile(shaderPath, "VS", "vs_4_0"))
            {
                vs = new VertexShader(device, bytecode);
                using (var signature = ShaderSignature.GetInputSignature(bytecode))
                    layout = new InputLayout(device, signature, new[] { new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0) });
            }
            using (var bytecode = ShaderBytecode.CompileFromFile(shaderPath, "PS", "ps_4_0"))
                ps = new PixelShader(device, bytecode);

            cbProp = new Buffer(device, Utilities.SizeOf<PropConstants>(), ResourceUsage.Default, BindFlags.ConstantBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);

            var rs = RasterizerStateDescription.Default();
            rs.CullMode = CullMode.None;
            rs.IsAntialiasedLineEnabled = true;
            noCull = new RasterizerState(device, rs);

            var ds = DepthStencilStateDescription.Default();
            ds.DepthWriteMask = DepthWriteMask.Zero;
            depthNoWrite = new DepthStencilState(device, ds);

            BuildGrid();
        }

        void BuildGrid()
        {
            var minor = new List<Vector3>();
            var major = new List<Vector3>();
            float e = GridExtent;
            for (float x = -e; x <= e + 0.01f; x += 35f)
            {
                bool big = Math.Abs(x % 70f) < 0.01f;
                if (Math.Abs(x) < 0.01f) continue; // axes drawn separately
                var list = big ? major : minor;
                list.Add(new Vector3(x, -e, 0)); list.Add(new Vector3(x, e, 0));
                list.Add(new Vector3(-e, x, 0)); list.Add(new Vector3(e, x, 0));
            }
            // across the origin: X axis (left-right) and Y axis behind the character
            var axisX = new List<Vector3> { new Vector3(-e, 0, 0), new Vector3(e, 0, 0), new Vector3(0, -e, 0), new Vector3(0, 0, 0) };
            // forward (+Y): where the character faces
            var forward = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(0, e, 0), new Vector3(0, 70, 0), new Vector3(-6, 60, 0), new Vector3(0, 70, 0), new Vector3(6, 60, 0) };

            grid.Add(Lines(minor, new Vector4(0.45f, 0.45f, 0.45f, 0.35f)));
            grid.Add(Lines(major, new Vector4(0.35f, 0.35f, 0.35f, 0.70f)));
            grid.Add(Lines(axisX, new Vector4(0.75f, 0.25f, 0.25f, 0.85f)));
            grid.Add(Lines(forward, new Vector4(0.20f, 0.60f, 0.25f, 0.95f)));
        }

        LineSet Lines(List<Vector3> points, Vector4 color)
        {
            return new LineSet { Vb = Buffer.Create(device, BindFlags.VertexBuffer, points.ToArray()), Count = points.Count, Color = color };
        }

        void Rebuild(Scene scene)
        {
            foreach (var m in meshes) m.Vb.Dispose();
            meshes.Clear();
            foreach (Prop p in scene.Props)
            {
                List<Vector3> tris = scene.WorldTriangles(p);
                if (tris.Count < 3) continue;
                Vector3 min = tris[0], max = tris[0];
                foreach (var v in tris) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
                meshes.Add(new PropMesh { Prop = p, Vb = Buffer.Create(device, BindFlags.VertexBuffer, tris.ToArray()), Count = tris.Count, Center = (min + max) / 2 });
            }
            builtScene = scene;
            builtVersion = scene.Version;
        }

        void Set(DeviceContext context, Matrix world, Vector4 color, bool shaded)
        {
            var c = new PropConstants { World = world, Color = color, Options = new Vector4(shaded ? 1 : 0, 0, 0, 0) };
            context.UpdateSubresource(ref c, cbProp);
        }

        public void Render(DeviceContext context, Scene scene, ref Matrix wvp)
        {
            if (!ReferenceEquals(scene, builtScene) || scene.Version != builtVersion)
                Rebuild(scene);
            if (!scene.Floor && meshes.Count == 0)
                return;

            context.InputAssembler.InputLayout = layout;
            context.VertexShader.Set(vs);
            context.PixelShader.Set(ps);
            context.VertexShader.SetConstantBuffer(0, cbCamera);
            context.VertexShader.SetConstantBuffer(3, cbProp);
            context.PixelShader.SetConstantBuffer(3, cbProp);
            context.Rasterizer.State = noCull;

            if (scene.Floor)
            {
                context.OutputMerger.SetDepthStencilState(depthNoWrite);
                context.InputAssembler.PrimitiveTopology = PrimitiveTopology.LineList;
                foreach (LineSet l in grid)
                {
                    Set(context, Matrix.Identity, l.Color, false);
                    context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(l.Vb, Utilities.SizeOf<Vector3>(), 0));
                    context.Draw(l.Count, 0);
                }
            }

            context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            // solid props first (with depth), then see-through ones from far to near (no depth writes)
            Matrix m = wvp;
            var visible = meshes.Where(x => x.Prop.Visible).ToList();
            foreach (PropMesh pm in visible.Where(x => x.Prop.Opacity >= 0.99f))
                Draw(context, pm, null);
            var clear = visible.Where(x => x.Prop.Opacity < 0.99f)
                .OrderByDescending(x => Vector3.Transform(x.Center, m).W).ToList();
            foreach (PropMesh pm in clear)
                Draw(context, pm, depthNoWrite);

            context.OutputMerger.SetDepthStencilState(null);
        }

        void Draw(DeviceContext context, PropMesh pm, DepthStencilState depth)
        {
            context.OutputMerger.SetDepthStencilState(depth);
            Color3 c = pm.Prop.Color;
            Set(context, Matrix.Identity, new Vector4(c.Red, c.Green, c.Blue, Math.Max(0.05f, Math.Min(1f, pm.Prop.Opacity))), true);
            context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(pm.Vb, Utilities.SizeOf<Vector3>(), 0));
            context.Draw(pm.Count, 0);
        }

        public void Dispose()
        {
            foreach (var m in meshes) m.Vb.Dispose();
            meshes.Clear();
            foreach (var l in grid) l.Vb.Dispose();
            grid.Clear();
            depthNoWrite.Dispose();
            noCull.Dispose();
            cbProp.Dispose();
            layout.Dispose();
            ps.Dispose();
            vs.Dispose();
        }
    }
}
