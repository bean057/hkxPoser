using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace hkxPoser
{
    /// Read-only Bethesda archive (.bsa) reader: Skyrim LE (v104, zlib) and SE / VR (v105, LZ4 frame).
    /// Used to pull vanilla furniture meshes out of "Skyrim - Meshes0/1.bsa" for the prop view.
    public class BsaArchive
    {
        public class Entry
        {
            public string Path;      // lower case, backslashes: meshes\furniture\chair01.nif
            public uint Size;        // stored size (low 30 bits)
            public bool Compressed;
            public uint Offset;
        }

        public string FilePath { get; private set; }
        public uint Version { get; private set; }
        public readonly List<Entry> Entries = new List<Entry>();
        bool embedNames;

        const uint FlagDirNames = 0x1, FlagFileNames = 0x2, FlagCompressed = 0x4, FlagEmbedNames = 0x100;

        public static BsaArchive Open(string path)
        {
            var bsa = new BsaArchive { FilePath = path };
            using (var r = new BinaryReader(File.OpenRead(path), Encoding.GetEncoding(1252)))
                bsa.ReadIndex(r);
            return bsa;
        }

        void ReadIndex(BinaryReader r)
        {
            if (r.ReadUInt32() != 0x00415342) // "BSA\0"
                throw new InvalidDataException(FilePath + " is not a BSA archive");
            Version = r.ReadUInt32();
            if (Version != 103 && Version != 104 && Version != 105)
                throw new InvalidDataException(string.Format("{0}: BSA version {1} not supported", FilePath, Version));
            uint folderOffset = r.ReadUInt32();
            uint flags = r.ReadUInt32();
            uint folderCount = r.ReadUInt32();
            uint fileCount = r.ReadUInt32();
            r.ReadUInt32(); // total folder name length
            uint fileNameLength = r.ReadUInt32();
            r.ReadUInt32(); // file flags + padding
            if ((flags & FlagDirNames) == 0 || (flags & FlagFileNames) == 0)
                throw new InvalidDataException(FilePath + ": archive without names is not supported");
            bool compressedDefault = (flags & FlagCompressed) != 0;
            embedNames = Version >= 104 && (flags & FlagEmbedNames) != 0;

            r.BaseStream.Position = folderOffset;
            var counts = new uint[folderCount];
            for (int i = 0; i < folderCount; i++)
            {
                r.ReadUInt64();
                counts[i] = r.ReadUInt32();
                if (Version == 105) { r.ReadUInt32(); r.ReadUInt64(); }
                else r.ReadUInt32();
            }

            var folderOf = new List<string>();
            for (int i = 0; i < folderCount; i++)
            {
                int len = r.ReadByte();
                string folder = new string(r.ReadChars(len)).TrimEnd('\0');
                for (int j = 0; j < counts[i]; j++)
                {
                    r.ReadUInt64();
                    uint size = r.ReadUInt32();
                    uint offset = r.ReadUInt32();
                    bool toggle = (size & 0x40000000) != 0;
                    Entries.Add(new Entry
                    {
                        Size = size & 0x3FFFFFFF,
                        Compressed = compressedDefault != toggle,
                        Offset = offset,
                    });
                    folderOf.Add(folder);
                }
            }

            byte[] names = r.ReadBytes((int)fileNameLength);
            int pos = 0;
            for (int i = 0; i < Entries.Count; i++)
            {
                int end = Array.IndexOf(names, (byte)0, pos);
                if (end < 0) end = names.Length;
                string name = Encoding.GetEncoding(1252).GetString(names, pos, end - pos);
                pos = end + 1;
                Entries[i].Path = (folderOf[i] + "\\" + name).ToLowerInvariant();
            }
        }

        public Entry Find(string path)
        {
            string key = Normalize(path);
            return Entries.FirstOrDefault(e => e.Path == key);
        }

        public static string Normalize(string path)
        {
            return path.Replace('/', '\\').TrimStart('\\').ToLowerInvariant();
        }

        public byte[] Read(Entry e)
        {
            using (var r = new BinaryReader(File.OpenRead(FilePath)))
            {
                r.BaseStream.Position = e.Offset;
                uint size = e.Size;
                if (embedNames)
                {
                    int len = r.ReadByte();
                    r.ReadBytes(len);
                    size -= (uint)(len + 1);
                }
                if (!e.Compressed)
                    return r.ReadBytes((int)size);

                uint original = r.ReadUInt32();
                byte[] packed = r.ReadBytes((int)size - 4);
                return Version == 105 ? Lz4Frame.Decode(packed, (int)original) : Inflate(packed, (int)original);
            }
        }

        static byte[] Inflate(byte[] zlib, int original)
        {
            // zlib = 2-byte header + deflate stream + adler32
            using (var ms = new MemoryStream(zlib, 2, zlib.Length - 2))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            {
                var output = new byte[original];
                int read = 0;
                while (read < original)
                {
                    int n = ds.Read(output, read, original - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read != original) throw new InvalidDataException("zlib data truncated");
                return output;
            }
        }

        /// The vanilla mesh archives of a game Data folder, in load order (later ones win).
        public static List<string> MeshArchives(string dataDir)
        {
            return Directory.GetFiles(dataDir, "*.bsa")
                .Where(f =>
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    return n.StartsWith("skyrim - meshes") || n.StartsWith("skyrim_vr - main") || n == "skyrim - patch.bsa"
                        || n == "dawnguard.bsa" || n == "hearthfires.bsa" || n == "dragonborn.bsa" || n == "update.bsa";
                })
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// Skyrim Data folders that exist on this machine (VR first, then SE), from the registry and Steam's default place.
        public static List<string> FindGameDataDirs()
        {
            var dirs = new List<string>();
            foreach (string game in new[] { "Skyrim VR", "Skyrim Special Edition" })
            {
                foreach (string root in new[] { @"SOFTWARE\WOW6432Node\Bethesda Softworks\", @"SOFTWARE\Bethesda Softworks\" })
                {
                    try
                    {
                        using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(root + game))
                        {
                            string p = key?.GetValue("Installed Path") as string;
                            if (!string.IsNullOrEmpty(p)) dirs.Add(Path.Combine(p, "Data"));
                        }
                    }
                    catch { }
                }
            }
            dirs.Add(@"C:\Program Files (x86)\Steam\steamapps\common\SkyrimVR\Data");
            dirs.Add(@"C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition\Data");
            return dirs.Where(Directory.Exists).Select(d => Path.GetFullPath(d).TrimEnd('\\'))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// LZ4 frame format decoder (only what BSA v105 needs: no dictionary, checksums skipped).
    public static class Lz4Frame
    {
        public static byte[] Decode(byte[] src, int originalSize)
        {
            int p = 0;
            if (BitConverter.ToUInt32(src, 0) != 0x184D2204)
                throw new InvalidDataException("not an LZ4 frame");
            p = 4;
            byte flg = src[p++];
            p++; // BD
            if ((flg & 0x08) != 0) p += 8; // content size
            if ((flg & 0x01) != 0) p += 4; // dictionary id
            p++; // header checksum
            bool blockChecksum = (flg & 0x10) != 0;

            var dst = new byte[originalSize];
            int d = 0;
            while (p + 4 <= src.Length)
            {
                uint blockSize = BitConverter.ToUInt32(src, p);
                p += 4;
                if (blockSize == 0) break;
                bool raw = (blockSize & 0x80000000) != 0;
                int len = (int)(blockSize & 0x7FFFFFFF);
                if (raw)
                {
                    Buffer.BlockCopy(src, p, dst, d, len);
                    d += len;
                }
                else
                    d = DecodeBlock(src, p, len, dst, d);
                p += len;
                if (blockChecksum) p += 4;
            }
            if (d != originalSize) throw new InvalidDataException("LZ4 data truncated");
            return dst;
        }

        static int DecodeBlock(byte[] src, int p, int len, byte[] dst, int d)
        {
            int end = p + len;
            while (p < end)
            {
                int token = src[p++];
                int lit = token >> 4;
                if (lit == 15)
                {
                    int b;
                    do { b = src[p++]; lit += b; } while (b == 255);
                }
                Buffer.BlockCopy(src, p, dst, d, lit);
                p += lit;
                d += lit;
                if (p >= end) break; // last sequence has literals only

                int offset = src[p] | (src[p + 1] << 8);
                p += 2;
                int match = token & 15;
                if (match == 15)
                {
                    int b;
                    do { b = src[p++]; match += b; } while (b == 255);
                }
                match += 4;
                int from = d - offset;
                if (from < 0) throw new InvalidDataException("bad LZ4 offset");
                for (int i = 0; i < match; i++)
                    dst[d++] = dst[from + i];
            }
            return d;
        }
    }
}
