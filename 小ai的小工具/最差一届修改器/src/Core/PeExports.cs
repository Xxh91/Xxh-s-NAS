using System;
using System.Collections.Generic;
using System.IO;

namespace NahTrainer.Core
{
    /// <summary>
    /// 从磁盘上的原生 DLL 读取导出表，把导出名映射到 RVA。
    /// 因为我们不能在本进程里执行游戏自带的 mono，只能在目标进程里远程调用，
    /// 所以需要自己按 RVA 定位函数地址。
    /// </summary>
    internal sealed class PeExports
    {
        private readonly Dictionary<string, uint> _map =
            new Dictionary<string, uint>(StringComparer.Ordinal);

        public string FilePath { get; private set; }

        public static PeExports Load(string path)
        {
            var pe = new PeExports { FilePath = path };

            // 用 FileShare.ReadWrite 打开，避免游戏正在运行导致占用
            byte[] data;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                data = ms.ToArray();
            }

            pe.Parse(data);
            return pe;
        }

        public bool TryGet(string name, out uint rva) => _map.TryGetValue(name, out rva);

        public IEnumerable<string> Names => _map.Keys;

        private void Parse(byte[] d)
        {
            if (ReadU32(d, 0) != 0x00905A4D) throw new BadImageFormatException("不是有效的 PE 文件: " + FilePath);

            int peOff = (int)ReadU32(d, 0x3C);
            if (ReadU32(d, peOff) != 0x00004550) throw new BadImageFormatException("PE 签名无效");

            int coff = peOff + 4;
            int numSections = ReadU16(d, coff + 2);
            int optSize = ReadU16(d, coff + 16);
            int opt = coff + 20;

            ushort magic = ReadU16(d, opt);
            bool pe32Plus = magic == 0x20B;
            if (!pe32Plus) throw new BadImageFormatException("仅支持 64 位 DLL");

            // DataDirectory[0] = Export Table
            int dd = opt + (pe32Plus ? 112 : 96);
            uint exportRva = ReadU32(d, dd);
            uint exportSize = ReadU32(d, dd + 4);
            if (exportRva == 0 || exportSize == 0) return;

            int secTable = opt + optSize;
            var sections = new List<(uint va, uint vsize, uint raw)>(numSections);
            for (int i = 0; i < numSections; i++)
            {
                int s = secTable + i * 40;
                uint vsize = ReadU32(d, s + 8);
                uint va = ReadU32(d, s + 12);
                uint rawSize = ReadU32(d, s + 16);
                uint raw = ReadU32(d, s + 20);
                sections.Add((va, Math.Max(vsize, rawSize), raw));
            }

            int expOff = RvaToOffset(sections, exportRva);
            if (expOff < 0) return;

            uint numNames = ReadU32(d, expOff + 24);
            uint addrFuncs = ReadU32(d, expOff + 28);
            uint addrNames = ReadU32(d, expOff + 32);
            uint addrOrds = ReadU32(d, expOff + 36);

            int funcsOff = RvaToOffset(sections, addrFuncs);
            int namesOff = RvaToOffset(sections, addrNames);
            int ordsOff = RvaToOffset(sections, addrOrds);
            if (funcsOff < 0 || namesOff < 0 || ordsOff < 0) return;

            for (uint i = 0; i < numNames; i++)
            {
                uint nameRva = ReadU32(d, namesOff + (int)i * 4);
                int nameOff = RvaToOffset(sections, nameRva);
                if (nameOff < 0) continue;

                string name = ReadCString(d, nameOff);
                ushort ord = ReadU16(d, ordsOff + (int)i * 2);
                uint funcRva = ReadU32(d, funcsOff + ord * 4);
                if (funcRva == 0) continue;

                _map[name] = funcRva;
            }
        }

        private static int RvaToOffset(List<(uint va, uint vsize, uint raw)> sections, uint rva)
        {
            foreach (var s in sections)
            {
                if (rva >= s.va && rva < s.va + s.vsize)
                    return (int)(s.raw + (rva - s.va));
            }
            return -1;
        }

        private static string ReadCString(byte[] d, int off)
        {
            int end = off;
            while (end < d.Length && d[end] != 0) end++;
            return System.Text.Encoding.ASCII.GetString(d, off, end - off);
        }

        private static ushort ReadU16(byte[] d, int o) => (ushort)(d[o] | (d[o + 1] << 8));

        private static uint ReadU32(byte[] d, int o) =>
            (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24));
    }
}
