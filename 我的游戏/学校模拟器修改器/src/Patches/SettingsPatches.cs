// SettingsPatches.cs - settings.cfg 与本地存档的读写
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SchoolSimTrainer
{
    internal static class ModsSettings
    {
        /// <summary>读 settings.cfg 里的某个键。</summary>
        public static string GetSetting(string cfgPath, string key)
        {
            try
            {
                if (cfgPath == null || !File.Exists(cfgPath)) return null;
                string[] lines = File.ReadAllLines(cfgPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i].Trim();
                    if (l.StartsWith(key + "=")) return l.Substring(key.Length + 1).Trim();
                }
            }
            catch { }
            return null;
        }

        /// <summary>批量改写 settings.cfg（先备份一次）。</summary>
        public static bool ApplyGameSettings(string cfgPath, List<string> keys, List<string> values, out string msg)
        {
            msg = "";
            if (cfgPath == null || !File.Exists(cfgPath)) { msg = "没找到 settings.cfg"; return false; }
            string text = File.ReadAllText(cfgPath);
            Backup(cfgPath);
            int n = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                string pat = "(?m)^" + Regex.Escape(keys[i]) + "=[^\\r\\n]*";
                string rep = keys[i] + "=" + values[i];
                string t2 = Regex.Replace(text, pat, rep, RegexOptions.None);
                if (t2 != text) { text = t2; n++; }
            }
            if (n == 0) { msg = "没有需要改的项"; return false; }
            try
            {
                File.WriteAllText(cfgPath, text, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                msg = "写入失败: " + ex.Message;
                return false;
            }
            msg = "已写入 " + n + " 项画面设置（重启游戏生效）";
            return true;
        }

        /// <summary>把窗口分辨率写进 settings.cfg。</summary>
        public static bool SetGameResolution(string cfgPath, int w, int h, out string msg)
        {
            msg = "没找到 settings.cfg";
            if (cfgPath == null || !File.Exists(cfgPath)) return false;
            string text = File.ReadAllText(cfgPath);
            Backup(cfgPath);
            bool changed = false;
            if (w > 0)
            {
                string a = Regex.Replace(text, "resolution_width=[0-9]+", "resolution_width=" + w, RegexOptions.None);
                if (a != text) { text = a; changed = true; }
            }
            if (h > 0)
            {
                string b = Regex.Replace(text, "resolution_height=[0-9]+", "resolution_height=" + h, RegexOptions.None);
                if (b != text) { text = b; changed = true; }
            }
            if (!changed) { msg = "分辨率未找到或未变化"; return false; }
            try
            {
                File.WriteAllText(cfgPath, text, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                msg = "写入失败: " + ex.Message;
                return false;
            }
            msg = "窗口分辨率 -> " + w + "x" + h + "（重启游戏生效）";
            return true;
        }

        /// <summary>首次修改前备份为 .trainer_bak（已存在则不覆盖，保留最初的原始版本）。</summary>
        private static void Backup(string path)
        {
            string bak = path + ".trainer_bak";
            if (File.Exists(bak)) return;
            try { File.Copy(path, bak, true); } catch { }
        }

        // ================================================================ 存档积分

        /// <summary>
        /// 存档里的 "points": n。
        /// 只认顶层字段：要求 points 出现在 '{' 或 ',' 之后，避免误改嵌套对象/字符串里的同名键
        /// （原实现只找第一个 "points":，遇到嵌套就会写错位置）。
        /// </summary>
        public static bool SetSavePoints(string savePath, long points, out string msg)
        {
            msg = "";
            byte[] src;
            try { src = File.ReadAllBytes(savePath); }
            catch (Exception ex) { msg = "读取存档失败: " + ex.Message; return false; }

            byte[] needle = Encoding.ASCII.GetBytes("\"points\":");
            int idx = -1, search = 0;
            while (true)
            {
                int hit = Bytes.Find(src, needle, search);
                if (hit < 0) break;
                // 往前找最近的非空白字符，必须是 '{' 或 ',' 才算顶层字段
                int k = hit - 1;
                while (k >= 0 && (src[k] == (byte)' ' || src[k] == (byte)'\t' || src[k] == (byte)'\r' || src[k] == (byte)'\n')) k--;
                if (k >= 0 && (src[k] == (byte)'{' || src[k] == (byte)',')) { idx = hit; break; }
                search = hit + needle.Length;
            }
            if (idx < 0) { msg = "存档里没找到顶层 points 字段"; return false; }

            int p = idx + needle.Length;
            while (p < src.Length && (src[p] == (byte)' ' || src[p] == (byte)'\t')) p++;
            int e = p;
            if (e < src.Length && src[e] == (byte)'-') e++;
            while (e < src.Length && src[e] >= (byte)'0' && src[e] <= (byte)'9') e++;
            if (e == p) { msg = "points 字段格式异常"; return false; }

            string old = Encoding.ASCII.GetString(src, p, e - p);
            // 幂等：已经是目标值就不动文件（避免无意义重写）
            long oldV;
            if (long.TryParse(old, NumberStyles.Integer, CultureInfo.InvariantCulture, out oldV) && oldV == points)
            {
                msg = "积分已经是 " + points + "，无需修改";
                return false;
            }

            Backup(savePath);
            byte[] outp = Bytes.Splice(src, p, e - p, Encoding.ASCII.GetBytes(points.ToString(CultureInfo.InvariantCulture)));
            try { File.WriteAllBytes(savePath, outp); }
            catch (Exception ex) { msg = "写入存档失败: " + ex.Message; return false; }
            msg = "积分 " + old + " -> " + points;
            return true;
        }

        /// <summary>读出存档里的积分，失败返回 -1。</summary>
        public static long ReadPoints(string path)
        {
            try
            {
                string t = File.ReadAllText(path);
                Match m = Regex.Match(t, "\"points\"\\s*:\\s*(-?[0-9]+)");
                long v;
                if (m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            }
            catch { }
            return -1;
        }
    }
}
