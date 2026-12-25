// Bytes.cs - 字节级查找 / 替换原语
// 目标框架 .NET Framework 4.x  /  语言级别 C# 5 (in-box csc.exe)
using System;
using System.Text;

namespace SchoolSimTrainer
{
    /// <summary>字节级查找与替换。补丁全程在 byte[] 上做，保证未命中的区域一字节不变。</summary>
    internal static class Bytes
    {
        public static int Find(byte[] hay, string asciiNeedle, int start)
        {
            return Find(hay, Encoding.ASCII.GetBytes(asciiNeedle), start);
        }

        public static int Find(byte[] hay, byte[] needle, int start)
        {
            if (hay == null || needle == null || needle.Length == 0) return -1;
            int last = hay.Length - needle.Length;
            for (int i = Math.Max(0, start); i <= last; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        /// <summary>命中次数（用于"多锚点兜底"判断某个锚点唯一可用）。</summary>
        public static int CountOccurrences(byte[] hay, byte[] needle)
        {
            if (hay == null || needle == null || needle.Length == 0) return 0;
            int n = 0, pos = 0;
            while (true)
            {
                int idx = Find(hay, needle, pos);
                if (idx < 0) break;
                n++;
                pos = idx + needle.Length;
            }
            return n;
        }

        public static byte[] Splice(byte[] src, int start, int len, byte[] repl)
        {
            byte[] outp = new byte[src.Length - len + repl.Length];
            Array.Copy(src, 0, outp, 0, start);
            Array.Copy(repl, 0, outp, start, repl.Length);
            Array.Copy(src, start + len, outp, start + repl.Length, src.Length - start - len);
            return outp;
        }

        /// <summary>在指定位置插入（len 传 0 即可）。</summary>
        public static byte[] Insert(byte[] src, int at, byte[] data)
        {
            return Splice(src, at, 0, data);
        }

        /// <summary>追加到末尾。</summary>
        public static byte[] Append(byte[] src, byte[] data)
        {
            return Splice(src, src.Length, 0, data);
        }

        public static string Slice(byte[] src, int start, int len)
        {
            return Encoding.UTF8.GetString(src, start, len);
        }

        /// <summary>把一段文本按 CRLF / LF 归一化输出，供 GDScript 补丁使用。</summary>
        public static string NormalizeNewlines(string s, bool crlf)
        {
            string t = s.Replace("\r\n", "\n").Replace("\r", "\n");
            return crlf ? t.Replace("\n", "\r\n") : t;
        }
    }
}
