// PatchTypes.cs - 补丁结果模型 + 统一的"多锚点兜底"替换助手
using System;
using System.Collections.Generic;
using System.Text;

namespace SchoolSimTrainer
{
    /// <summary>一次补丁的结果：新数据 + 命中次数 + 人话描述。</summary>
    internal class PatchOutcome
    {
        public byte[] Data;
        public int Count;
        public string Detail = "";

        public bool Changed { get { return Data != null && Count > 0; } }
    }

    /// <summary>
    /// 补丁原语。所有 Replace 都要求"命中且唯一"，避免改到不该改的地方。
    /// 找不到时返回 null 并给出可读原因，绝不写出半个坏包。
    /// </summary>
    internal static class Patch
    {
        /// <summary>精确替换一次（ASCII 锚点）。命中 0 次或多次都返回 null。</summary>
        public static PatchOutcome ReplaceOnce(byte[] src, string find, string repl)
        {
            return ReplaceOnceBytes(src, find, repl, false, false);
        }

        /// <summary>精确替换一次（UTF-8 锚点，允许中文）。</summary>
        public static PatchOutcome ReplaceOnceU(byte[] src, string find, string repl)
        {
            return ReplaceOnceBytes(src, find, repl, true, false);
        }

        /// <summary>替换所有命中（用于 dmg 这类批量字段）。</summary>
        public static PatchOutcome ReplaceAll(byte[] src, string find, string repl)
        {
            return ReplaceOnceBytes(src, find, repl, false, true);
        }

        private static PatchOutcome ReplaceOnceBytes(byte[] src, string find, string repl, bool utf8, bool all)
        {
            if (src == null || string.IsNullOrEmpty(find)) return null;
            Encoding enc = utf8 ? Encoding.UTF8 : Encoding.ASCII;
            byte[] fb = enc.GetBytes(find);
            int first = Bytes.Find(src, fb, 0);
            if (first < 0) return null;
            if (!all && Bytes.Find(src, fb, first + 1) >= 0) return null; // 锚点不唯一，拒绝改

            PatchOutcome r = new PatchOutcome();
            byte[] rb = utf8 ? Encoding.UTF8.GetBytes(repl) : Encoding.ASCII.GetBytes(repl);
            if (!all)
            {
                r.Data = Bytes.Splice(src, first, fb.Length, rb);
                r.Count = 1;
            }
            else
            {
                byte[] data = src;
                int pos = 0, n = 0;
                while (true)
                {
                    int idx = Bytes.Find(data, fb, pos);
                    if (idx < 0) break;
                    data = Bytes.Splice(data, idx, fb.Length, rb);
                    pos = idx + rb.Length;
                    n++;
                }
                r.Data = data;
                r.Count = n;
            }
            r.Detail = find + " -> " + repl;
            return r;
        }

        /// <summary>
        /// 多锚点兜底：按顺序尝试每个候选锚点，用第一个命中的。
        /// 全部失败返回 null，并把尝试过的锚点写进 <paramref name="tried"/> 方便报错。
        /// </summary>
        public static PatchOutcome ReplaceFirstMatch(byte[] src, string repl, List<string> tried,
                                                     bool utf8, params string[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                PatchOutcome o = utf8 ? ReplaceOnceU(src, candidates[i], repl) : ReplaceOnce(src, candidates[i], repl);
                if (o != null)
                {
                    o.Detail = candidates[i] + " -> " + repl;
                    return o;
                }
                if (tried != null) tried.Add(candidates[i]);
            }
            return null;
        }

        /// <summary>原地追加一段文本（GDScript 辅助函数等）。</summary>
        public static byte[] AppendText(byte[] src, string text)
        {
            return Bytes.Append(src, Encoding.UTF8.GetBytes(text));
        }
    }
}
