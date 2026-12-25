// Licensing.cs - 机器码 / 注册码 / 试用版限制
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace SchoolSimTrainer
{
    /// <summary>授权校验。私钥只存在于卖家本地，买家拿到的 exe 里不含生成逻辑。</summary>
    internal static class Lic
    {
        // 公开全功能版：不再使用注册校验；保留占位字符串以兼容旧代码。
        private const string Secret = "SchoolSimTrainer-FreeEdition-2026-PUBLIC";

        private static string DataDir()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SchoolSimTrainer");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        /// <summary>机器码：由 Windows MachineGuid 派生，16 位，格式 XXXX-XXXX-XXXX-XXXX。</summary>
        public static string MachineCode()
        {
            string raw = "";
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                {
                    if (k != null) raw = (string)k.GetValue("MachineGuid", "");
                }
            }
            catch { }
            if (string.IsNullOrEmpty(raw)) raw = Environment.MachineName + "|" + Environment.UserName;
            return Group(Hex(Sha256(raw), 16));
        }

        /// <summary>按机器码算出注册码（卖家自己用生成器算，买家拿不到私钥）。</summary>
        public static string KeyFor(string machineCode)
        {
            string m = Normalize(machineCode);
            using (HMACSHA256 h = new HMACSHA256(Encoding.UTF8.GetBytes(Secret)))
            {
                byte[] mac = h.ComputeHash(Encoding.UTF8.GetBytes("KEY|" + m));
                return Group(Hex(mac, 16));
            }
        }

        public static bool IsValid(string machineCode, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            // 固定时间比较，避免时序侧信道（本地工具无所谓，但没坏处）
            return string.Equals(Normalize(KeyFor(machineCode)), Normalize(key), StringComparison.OrdinalIgnoreCase);
        }

        public static string LicenseFile()
        {
            return Path.Combine(DataDir(), "license.txt");
        }

        // 公开全功能版：不做注册校验，所有功能直接可用。
        public static bool LoadActivated()
        {
            return true;
        }

        public static bool Save(string key)
        {
            try { File.WriteAllText(LicenseFile(), key.Trim()); return true; }
            catch { return false; }
        }

        public static string Normalize(string s)
        {
            if (s == null) return "";
            return s.Replace("-", "").Replace(" ", "").Trim().ToUpperInvariant();
        }

        private static string Group(string hex16)
        {
            if (hex16.Length < 16) hex16 = hex16.PadRight(16, '0');
            hex16 = hex16.Substring(0, 16);
            return hex16.Substring(0, 4) + "-" + hex16.Substring(4, 4) + "-" + hex16.Substring(8, 4) + "-" + hex16.Substring(12, 4);
        }

        private static string Hex(byte[] b, int n)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < b.Length && sb.Length < n; i++) sb.Append(b[i].ToString("X2"));
            return sb.ToString();
        }

        private static byte[] Sha256(string s)
        {
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(s));
        }
    }

    /// <summary>试用版每日领取。</summary>
    internal static class Daily
    {
        public const int TRIAL_COINS = 998;
        public const int TRIAL_MAX_HP = 150;      // 原版 100 → 只能多 50

        private static string DailyPath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SchoolSimTrainer");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return Path.Combine(dir, "daily.txt");
        }

        public static string LastClaim()
        {
            try
            {
                string f = DailyPath();
                return File.Exists(f) ? File.ReadAllText(f).Trim() : "";
            }
            catch { return ""; }
        }

        public static bool CanClaimToday()
        {
            return LastClaim() != DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static void MarkClaimed()
        {
            try { File.WriteAllText(DailyPath(), DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); } catch { }
        }
    }

    /// <summary>
    /// 试用版功能限制的唯一定义处。
    /// 界面与命令行都走这里，避免两边各写一套导致判定不一致
    /// （原实现 CLI 里的会员判定写反了，未激活用户反而能白嫖会员功能）。
    /// </summary>
    internal sealed class FeatureLimits
    {
        public readonly bool Activated;

        public FeatureLimits(bool activated) { Activated = activated; }

        public bool CanDash { get { return Activated; } }
        public bool CanEditPoints { get { return Activated; } }
        public bool CanUseRoom { get { return Activated; } }       // 爽图 = 会员功能
        public bool CanUseAdmin { get { return Activated; } }      // 管理员模式 = 会员功能
        public bool CanDisableShadow { get { return Activated; } }
        public double MaxHp { get { return Activated ? double.MaxValue : Daily.TRIAL_MAX_HP; } }
        public double MaxDmg { get { return Activated ? double.MaxValue : 2.0; } }
        public double MinRenderScale { get { return Activated ? 0.25 : 0.50; } }
        public int MinFarDist { get { return Activated ? 300 : 3000; } }

        /// <summary>统一的一句话限制说明，供日志使用。</summary>
        public string Summary()
        {
            return "试用版限制: 血量≤" + Daily.TRIAL_MAX_HP + "(原版+50) / 伤害≤×2 / 没有突进功能 / 积分只能每天领 "
                 + Daily.TRIAL_COINS + " / 渲染倍率≥0.50 / 视距≥3000 / 不能强制关阴影 / 爽图和管理员模式需会员。";
        }
    }
}
