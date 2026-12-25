// Game.cs - 游戏目录 / 进程检测 / 从 pck 读脚本
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace SchoolSimTrainer
{
    internal static class Game
    {
        public const string ExeName = "学校模拟器.exe";
        public const string ModPack = "patch_sodada.pck";
        public const string MainPack = "学校模拟器.pck";
        public const string OverridePack = "patch_zzz_trainer.pck";
        public const string TrainerDataFile = "trainer_sodada_data.gd";
        public const string TrainerPlayerFile = "trainer_sodada_player.gd";
        public const string TrainerTitleFile = "trainer_title_screen.gd";

        public static string DefaultDir()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string[] cands = new string[]
            {
                Path.Combine(desktop, "SchoolSim"),
                Path.Combine(desktop, "20FSSY-Simular-2"),
                "C:\\Users\\ray30\\Desktop\\SchoolSim"
            };
            for (int i = 0; i < cands.Length; i++)
            {
                if (!Directory.Exists(cands[i])) continue;
                if (File.Exists(Path.Combine(cands[i], ExeName)) || Directory.Exists(Path.Combine(cands[i], "packs")))
                    return cands[i];
            }
            return cands[0];
        }

        public static bool IsGameRunning(string gameDir)
        {
            try
            {
                string want = Path.Combine(gameDir, ExeName).ToLowerInvariant();
                string wantName = Path.GetFileNameWithoutExtension(ExeName);
                Process[] ps = Process.GetProcesses();
                for (int i = 0; i < ps.Length; i++)
                {
                    try
                    {
                        if (string.Equals(ps[i].ProcessName, wantName, StringComparison.OrdinalIgnoreCase))
                            return true;
                        string fn = ps[i].MainModule.FileName.ToLowerInvariant();
                        if (fn == want) return true;
                    }
                    catch { }
                    finally { try { ps[i].Dispose(); } catch { } }
                }
            }
            catch { }
            return false;
        }

        private static string UserDataRoot()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                Path.Combine("Godot", "app_userdata"));
        }

        /// <summary>user:// 存档目录（%APPDATA%\Godot\app_userdata\*\sodada_save.json）</summary>
        public static List<string> FindSaveFiles()
        {
            return FindUserFiles("sodada_save.json", false);
        }

        /// <summary>user:// 里的 settings.cfg（游戏自己的设置文件），取第一个。</summary>
        public static string FindSettingsFile()
        {
            List<string> all = FindUserFiles("settings.cfg", true);
            return all.Count > 0 ? all[0] : null;
        }

        private static List<string> FindUserFiles(string fileName, bool firstOnly)
        {
            List<string> found = new List<string>();
            try
            {
                string root = UserDataRoot();
                if (!Directory.Exists(root)) return found;
                string[] dirs = Directory.GetDirectories(root);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string f = Path.Combine(dirs[i], fileName);
                    if (!File.Exists(f)) continue;
                    found.Add(f);
                    if (firstOnly) return found;
                }
            }
            catch { }
            return found;
        }

        /// <summary>优先从 mod 包读取脚本，其次主包，最后 packs 目录（按文件名倒序）。</summary>
        public static byte[] ReadScript(string gameDir, string resPath, out string sourceName)
        {
            sourceName = "";
            List<string> packs = new List<string>();
            packs.Add(Path.Combine(gameDir, ModPack));
            packs.Add(Path.Combine(gameDir, MainPack));
            string packsDir = Path.Combine(gameDir, "packs");
            if (Directory.Exists(packsDir))
            {
                string[] fs = Directory.GetFiles(packsDir, "*.pck");
                Array.Sort(fs);
                Array.Reverse(fs);
                packs.AddRange(fs);
            }
            for (int i = 0; i < packs.Count; i++)
            {
                if (!File.Exists(packs[i])) continue;
                try
                {
                    using (PckPack p = PckPack.Open(packs[i]))
                    {
                        PckEntry e = p.Find(resPath);
                        if (e != null)
                        {
                            sourceName = Path.GetFileName(packs[i]);
                            return p.ReadAll(e);
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>按候选路径依次读取（游戏更新后脚本改名的兜底）。</summary>
        public static byte[] ReadFirstScript(string gameDir, out string sourceName, out string usedPath, params string[] resPaths)
        {
            for (int i = 0; i < resPaths.Length; i++)
            {
                byte[] b = ReadScript(gameDir, resPaths[i], out sourceName);
                if (b != null) { usedPath = resPaths[i]; return b; }
            }
            usedPath = null;
            sourceName = "";
            return null;
        }
    }
}
