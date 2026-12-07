using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SharpDX;

namespace hkxPoser
{
    /// One furniture marker (BSFurnitureMarkerNode "FRN"): where an actor is placed when using the furniture.
    public class FurnitureMarker
    {
        public Vector3 Offset;
        public float Heading;     // radians, Skyrim convention: clockwise seen from above, 0 = facing +Y
        public ushort AnimType;   // 1 sit, 2 sleep, 4 lean
        public ushort Entry;      // entry points (front, left, right, behind, up)

        public string Kind
        {
            get
            {
                switch (AnimType) { case 1: return "sit"; case 2: return "sleep"; case 4: return "lean"; default: return "type" + AnimType; }
            }
        }

        public override string ToString()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} ({1:0.#}, {2:0.#}, {3:0.#}) {4:0}°",
                Kind, Offset.X, Offset.Y, Offset.Z, MathUtil.RadiansToDegrees(Heading));
        }

        /// Maps the marker's own space (actor space: origin at the actor's root, +Y = facing) into the mesh's space.
        /// Only X/Y of the offset are used: the marker's Z is the seat / mattress height, but sit and sleep
        /// animations are authored with the root on the floor (chair sits: pelvis ~ 40 over the root; vanilla
        /// bed sleeps: pelvis ~ 52 with the mattress at 37), so the actor root stays at the furniture's floor.
        public Matrix ActorToMesh()
        {
            // row vectors: rotate actor +Y to (sin h, cos h), then move to the offset
            return Matrix.RotationZ(-Heading) * Matrix.Translation(Offset.X, Offset.Y, 0);
        }
    }

    /// Static (unskinned) geometry and furniture markers of a Skyrim SE / VR .nif (version 20.2.0.7, BSTriShape),
    /// flattened into one triangle list in the nif's root space. Skinned shapes, collision and hidden shapes are skipped.
    public class StaticNif
    {
        public readonly List<Vector3> Triangles = new List<Vector3>(); // 3 vertices per triangle
        public readonly List<FurnitureMarker> Markers = new List<FurnitureMarker>();
        public readonly List<string> Shapes = new List<string>();
        public readonly List<string> Skipped = new List<string>();
        public Vector3 Min = new Vector3(float.MaxValue), Max = new Vector3(float.MinValue);

        uint userVersion2;
        string[] blockTypes;
        ushort[] blockTypeOf;
        byte[][] blocks;
        string[] strings;

        static readonly HashSet<string> NodeTypes = new HashSet<string>
        {
            "NiNode", "BSFadeNode", "BSLeafAnimNode", "BSMultiBoundNode", "BSOrderedNode", "BSTreeNode", "NiBillboardNode",
            "BSBlastNode", "BSDamageStage", "BSDebrisNode", "BSMasterParticleSystem", "BSValueNode", "NiSwitchNode", "NiLODNode",
            "BSRangeNode",
        };
        static readonly HashSet<string> ShapeTypes = new HashSet<string>
        {
            "BSTriShape", "BSLODTriShape", "BSMeshLODTriShape", "BSDynamicTriShape",
        };

        public static StaticNif Load(string path)
        {
            return Load(File.ReadAllBytes(path), path);
        }

        public static StaticNif Load(byte[] data, string name)
        {
            var nif = new StaticNif();
            using (var r = new BinaryReader(new MemoryStream(data), Encoding.GetEncoding(1252)))
                nif.Read(r, name);
            return nif;
        }

        void Read(BinaryReader r, string name)
        {
            var line = new StringBuilder();
            for (int c; (c = r.ReadByte()) != '\n';) line.Append((char)c);
            uint version = r.ReadUInt32();
            if (version != 0x14020007)
                throw new InvalidDataException(string.Format("{0}: nif version 0x{1:X8} not supported (Skyrim SE/VR meshes only)", name, version));
            r.ReadByte(); // endian
            r.ReadUInt32(); // user version
            uint numBlocks = r.ReadUInt32();
            userVersion2 = r.ReadUInt32();
            if (userVersion2 < 100)
                throw new InvalidDataException(string.Format("{0}: Skyrim LE (Oldrim) mesh; convert it to SE first (e.g. Cathedral Assets Optimizer)", name));
            for (int i = 0; i < 3; i++) r.ReadBytes(r.ReadByte()); // creator, export info
            if (userVersion2 == 130) r.ReadBytes(r.ReadByte());

            blockTypes = new string[r.ReadUInt16()];
            for (int i = 0; i < blockTypes.Length; i++) blockTypes[i] = new string(r.ReadChars(r.ReadInt32()));
            blockTypeOf = new ushort[numBlocks];
            for (int i = 0; i < numBlocks; i++) blockTypeOf[i] = (ushort)(r.ReadUInt16() & 0x7FFF);
            var sizes = new uint[numBlocks];
            for (int i = 0; i < numBlocks; i++) sizes[i] = r.ReadUInt32();
            strings = new string[r.ReadUInt32()];
            r.ReadUInt32(); // max length
            for (int i = 0; i < strings.Length; i++) strings[i] = new string(r.ReadChars(r.ReadInt32()));
            uint groups = r.ReadUInt32();
            for (int i = 0; i < groups; i++) r.ReadUInt32();

            blocks = new byte[numBlocks][];
            for (int i = 0; i < numBlocks; i++) blocks[i] = r.ReadBytes((int)sizes[i]);

            var roots = new List<int>();
            if (r.BaseStream.Position + 4 <= r.BaseStream.Length)
            {
                uint n = r.ReadUInt32();
                for (int i = 0; i < n && r.BaseStream.Position + 4 <= r.BaseStream.Length; i++) roots.Add(r.ReadInt32());
            }
            if (roots.Count == 0) roots.Add(0);

            var visited = new HashSet<int>();
            foreach (int root in roots)
                Visit(root, Matrix.Identity, visited);
        }

        string TypeOf(int block) { return blockTypes[blockTypeOf[block]]; }
        string Str(int idx) { return idx >= 0 && idx < strings.Length ? strings[idx] : ""; }

        class AvObject
        {
            public string Name;
            public int[] Extra;
            public uint Flags;
            public Matrix Local;
        }

        AvObject ReadAvObject(BinaryReader r)
        {
            var o = new AvObject();
            o.Name = Str(r.ReadInt32());
            o.Extra = new int[r.ReadUInt32()];
            for (int i = 0; i < o.Extra.Length; i++) o.Extra[i] = r.ReadInt32();
            r.ReadInt32(); // controller
            o.Flags = r.ReadUInt32();
            var t = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            var m = Matrix.Identity;
            m.M11 = r.ReadSingle(); m.M12 = r.ReadSingle(); m.M13 = r.ReadSingle();
            m.M21 = r.ReadSingle(); m.M22 = r.ReadSingle(); m.M23 = r.ReadSingle();
            m.M31 = r.ReadSingle(); m.M32 = r.ReadSingle(); m.M33 = r.ReadSingle();
            float s = r.ReadSingle();
            r.ReadInt32(); // collision
            // same convention as the skeleton loader (nif.cs): row vectors, v' = v * R * s + t
            o.Local = Matrix.Scaling(s) * m * Matrix.Translation(t);
            return o;
        }

        void Visit(int block, Matrix parent, HashSet<int> visited)
        {
            if (block < 0 || block >= blocks.Length || !visited.Add(block))
                return;
            string type = TypeOf(block);
            if (NodeTypes.Contains(type))
                VisitNode(block, type, parent, visited);
            else if (ShapeTypes.Contains(type))
                ReadShape(block, type, parent);
        }

        void VisitNode(int block, string type, Matrix parent, HashSet<int> visited)
        {
            using (var r = new BinaryReader(new MemoryStream(blocks[block])))
            {
                AvObject o = ReadAvObject(r);
                Matrix world = o.Local * parent;
                foreach (int e in o.Extra)
                    ReadExtra(e, world);
                if ((o.Flags & 1) != 0) // hidden
                    return;
                var children = new int[r.ReadUInt32()];
                for (int i = 0; i < children.Length; i++) children[i] = r.ReadInt32();
                // switch / LOD nodes show one child at a time: take the first
                if (type == "NiSwitchNode" || type == "NiLODNode")
                    children = children.Take(1).ToArray();
                foreach (int c in children)
                    Visit(c, world, visited);
            }
        }

        void ReadExtra(int block, Matrix world)
        {
            if (block < 0 || block >= blocks.Length) return;
            string type = TypeOf(block);
            if (type != "BSFurnitureMarkerNode" && type != "BSFurnitureMarker") return;
            using (var r = new BinaryReader(new MemoryStream(blocks[block])))
            {
                r.ReadInt32(); // name
                uint n = r.ReadUInt32();
                for (int i = 0; i < n; i++)
                {
                    var off = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    float heading = r.ReadSingle();
                    ushort anim = r.ReadUInt16();
                    ushort entry = r.ReadUInt16();
                    Markers.Add(new FurnitureMarker
                    {
                        Offset = Vector3.TransformCoordinate(off, world),
                        Heading = heading,
                        AnimType = anim,
                        Entry = entry,
                    });
                }
            }
        }

        static float Half(ushort h)
        {
            int sign = (h >> 15) & 1, exp = (h >> 10) & 0x1F, mant = h & 0x3FF;
            float v;
            if (exp == 0) v = mant / 1024f * (float)Math.Pow(2, -14);
            else if (exp == 31) v = float.PositiveInfinity;
            else v = (1 + mant / 1024f) * (float)Math.Pow(2, exp - 15);
            return sign != 0 ? -v : v;
        }

        void ReadShape(int block, string type, Matrix parent)
        {
            using (var r = new BinaryReader(new MemoryStream(blocks[block])))
            {
                AvObject o = ReadAvObject(r);
                string label = string.IsNullOrEmpty(o.Name) ? type + " #" + block : o.Name;
                if ((o.Flags & 1) != 0) { Skipped.Add(label + " (hidden)"); return; }
                if (o.Name.IndexOf("marker", StringComparison.OrdinalIgnoreCase) >= 0) { Skipped.Add(label + " (editor marker)"); return; }

                r.ReadBytes(16); // bounding sphere
                int skin = r.ReadInt32();
                r.ReadInt32(); r.ReadInt32(); // shader, alpha
                ulong desc = r.ReadUInt64();
                int numTris = r.ReadUInt16();
                int numVerts = r.ReadUInt16();
                uint dataSize = r.ReadUInt32();
                if (skin >= 0 || dataSize == 0) { Skipped.Add(label + " (skinned)"); return; }

                int stride = (int)(desc & 0xF) * 4;
                uint attrs = (uint)(desc >> 44);
                bool hasVertex = (attrs & 0x001) != 0;
                // Skyrim SE / VR (BSVER 100) always stores positions as floats; the half / full flag is Fallout 4's
                bool full = userVersion2 < 130 || (attrs & 0x400) != 0;
                if (!hasVertex || stride == 0) { Skipped.Add(label + " (no positions)"); return; }

                Matrix world = o.Local * parent;
                var pos = new Vector3[numVerts];
                byte[] vdata = r.ReadBytes(stride * numVerts);
                for (int i = 0; i < numVerts; i++)
                {
                    int b = i * stride;
                    Vector3 v = full
                        ? new Vector3(BitConverter.ToSingle(vdata, b), BitConverter.ToSingle(vdata, b + 4), BitConverter.ToSingle(vdata, b + 8))
                        : new Vector3(Half(BitConverter.ToUInt16(vdata, b)), Half(BitConverter.ToUInt16(vdata, b + 2)), Half(BitConverter.ToUInt16(vdata, b + 4)));
                    pos[i] = Vector3.TransformCoordinate(v, world);
                }
                for (int i = 0; i < numTris; i++)
                {
                    int a = r.ReadUInt16(), b = r.ReadUInt16(), c = r.ReadUInt16();
                    if (a >= numVerts || b >= numVerts || c >= numVerts) continue;
                    Add(pos[a]); Add(pos[b]); Add(pos[c]);
                }
                Shapes.Add(string.Format("{0} ({1} triangles)", label, numTris));
            }
        }

        void Add(Vector3 v)
        {
            Triangles.Add(v);
            Min = Vector3.Min(Min, v);
            Max = Vector3.Max(Max, v);
        }
    }
}
