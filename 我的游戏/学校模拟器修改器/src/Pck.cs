// Pck.cs - Godot 4.x (.pck / PCK format v3) reader + writer
// Written for .NET Framework 4.x / C# 5 (compiles with the in-box csc.exe).
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SchoolSimTrainer
{
    public class PckEntry
    {
        public string Path;
        public long Offset;      // relative to FileBase
        public long Size;
        public byte[] Md5;
        public uint Flags;
        public long Abs;         // Offset + FileBase

        public string Md5Hex
        {
            get
            {
                if (Md5 == null) return "";
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < Md5.Length; i++) sb.Append(Md5[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }

    public class PckPack : IDisposable
    {
        public const uint MAGIC = 0x43504447; // "GDPC"

        public string FileName;
        public int Format;
        public int VerMajor, VerMinor, VerPatch;
        public uint PackFlags;
        public long FileBase;
        public long DirOffset;
        public List<PckEntry> Entries = new List<PckEntry>();

        private FileStream _fs;

        public string GodotVersion
        {
            get { return VerMajor + "." + VerMinor + "." + VerPatch; }
        }

        public static PckPack Open(string path)
        {
            PckPack p = new PckPack();
            p.FileName = path;
            p._fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            BinaryReader br = new BinaryReader(p._fs);
            uint magic = br.ReadUInt32();
            if (magic != MAGIC) throw new Exception("不是 PCK 文件 (magic=0x" + magic.ToString("X8") + ")");
            p.Format = br.ReadInt32();
            p.VerMajor = br.ReadInt32();
            p.VerMinor = br.ReadInt32();
            p.VerPatch = br.ReadInt32();
            p.PackFlags = br.ReadUInt32();
            p.FileBase = br.ReadInt64();       // u64
            if (p.Format >= 3) p.DirOffset = br.ReadInt64();

            p._fs.Position = p.DirOffset;
            uint count = br.ReadUInt32();
            for (uint i = 0; i < count; i++)
            {
                uint plen = br.ReadUInt32();
                if (plen > 65536) throw new Exception("目录损坏: 路径长度异常 " + plen);
                byte[] raw = br.ReadBytes((int)plen);
                PckEntry e = new PckEntry();
                e.Path = Encoding.UTF8.GetString(raw).TrimEnd('\0');
                e.Offset = br.ReadInt64();
                e.Size = br.ReadInt64();
                e.Md5 = br.ReadBytes(16);
                e.Flags = br.ReadUInt32();
                e.Abs = e.Offset + p.FileBase;
                p.Entries.Add(e);
            }
            return p;
        }

        public PckEntry Find(string resPath)
        {
            string want = Normalize(resPath);
            for (int i = 0; i < Entries.Count; i++)
                if (string.Equals(Entries[i].Path, want, StringComparison.Ordinal)) return Entries[i];
            return null;
        }

        /// <summary>Pack directories store paths without the "res://" prefix.</summary>
        public static string Normalize(string resPath)
        {
            string p = resPath.Replace('\\', '/');
            if (p.StartsWith("res://")) p = p.Substring(6);
            return p;
        }

        public byte[] ReadAll(PckEntry e)
        {
            byte[] buf = new byte[e.Size];
            _fs.Position = e.Abs;
            int done = 0;
            while (done < buf.Length)
            {
                int n = _fs.Read(buf, done, buf.Length - done);
                if (n <= 0) break;
                done += n;
            }
            return buf;
        }

        public byte[] ReadText(string resPath, out bool found)
        {
            PckEntry e = Find(resPath);
            found = e != null;
            if (e == null) return null;
            return ReadAll(e);
        }

        public void Dispose()
        {
            if (_fs != null) { _fs.Close(); _fs = null; }
        }
    }

    public static class PckWriter
    {
        /// <summary>
        /// Writes a Godot 4 PCK (format v3) containing the given res:// files.
        /// File order is preserved; duplicate res paths keep the last content.
        /// </summary>
        public static void Write(string outPath, List<string> resPaths, List<byte[]> contents)
        {
            if (resPaths.Count != contents.Count) throw new ArgumentException("resPaths/contents 数量不一致");

            List<string> paths = new List<string>();
            List<byte[]> data = new List<byte[]>();
            for (int i = 0; i < resPaths.Count; i++)
            {
                string rp = PckPack.Normalize(resPaths[i]);
                int existing = paths.IndexOf(rp);
                if (existing >= 0) { data[existing] = contents[i]; continue; }
                paths.Add(rp);
                data.Add(contents[i]);
            }

            string dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write);
            try
            {
                BinaryWriter bw = new BinaryWriter(fs);

                // ---- header (112 bytes) ----
                bw.Write(PckPack.MAGIC);   // u32 magic
                bw.Write((int)3);          // u32 format version
                bw.Write((int)4);          // u32 godot major
                bw.Write((int)6);          // u32 godot minor
                bw.Write((int)2);          // u32 godot patch
                bw.Write((uint)2);         // u32 pack flags (relative file base)
                bw.Write((long)112);       // u64 file base = header size
                bw.Write((long)0);         // u64 directory offset (patched later)
                // 18 * u32 reserved, so magic..reserved == exactly 112 bytes
                for (int i = 0; i < 18; i++) bw.Write((uint)0);

                // ---- file data ----
                long[] offsets = new long[paths.Count];
                byte[][] md5s = new byte[paths.Count][];
                MD5 md5 = MD5.Create();
                for (int i = 0; i < paths.Count; i++)
                {
                    offsets[i] = fs.Position - 112;
                    bw.Write(data[i]);
                    md5s[i] = md5.ComputeHash(data[i]);
                }

                // ---- directory ----
                long dirOffset = fs.Position;
                bw.Write((uint)paths.Count);
                for (int i = 0; i < paths.Count; i++)
                {
                    byte[] pb = Encoding.UTF8.GetBytes(paths[i]);
                    int padded = ((pb.Length + 3) / 4) * 4;
                    bw.Write((uint)padded);
                    bw.Write(pb);
                    for (int k = pb.Length; k < padded; k++) bw.Write((byte)0);
                    bw.Write(offsets[i]);
                    bw.Write((long)data[i].Length);
                    bw.Write(md5s[i]);
                    bw.Write((uint)0);
                }

                // ---- patch directory offset into the header ----
                fs.Position = 32;
                bw.Write(dirOffset);
                bw.Flush();
            }
            finally
            {
                fs.Close();
            }
        }

        public static void WriteText(string outPath, List<string> resPaths, List<string> texts)
        {
            List<byte[]> blobs = new List<byte[]>();
            for (int i = 0; i < texts.Count; i++) blobs.Add(Encoding.UTF8.GetBytes(texts[i]));
            Write(outPath, resPaths, blobs);
        }
    }
}
