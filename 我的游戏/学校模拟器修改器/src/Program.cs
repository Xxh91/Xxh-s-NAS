// Program.cs - 入口：GUI / 命令行 / 自检工具
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SchoolSimTrainer
{
    internal static class Program
    {
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length >= 1)
            {
                string cmd = args[0].ToLowerInvariant();
                if (cmd == "--mcid") { DumpMachineCode(); return; }
                if (cmd == "--lic") { DumpLicense(); return; }
                if (cmd == "--eggtest") { EggSelfTest(); return; }
#if SELFTEST
                if (cmd == "--selftest")
                {
                    string ex = args.Length >= 2 ? args[1] : null;
                    string od = args.Length >= 3 ? args[2] : Path.GetTempPath();
                    Environment.ExitCode = SelfTest.Run(ex, od);
                    return;
                }
#endif
                if (cmd == "--cli" && args.Length >= 2) { RunCli(args); return; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrainerForm());
        }

        private static void DumpMachineCode()
        {
            string mc = Lic.MachineCode();
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "schoolsim_trainer_mcid.txt"), mc + "\r\n", Encoding.UTF8);
            MessageBox.Show("本机机器码:\r\n\r\n" + mc + "\r\n\r\n（复制这一串发给作者换注册码）", "机器码",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static void DumpLicense()
        {
            string mc = Lic.MachineCode();
            string f = Lic.LicenseFile();
            string k = File.Exists(f) ? File.ReadAllText(f).Trim() : "(文件不存在)";
            StringBuilder d = new StringBuilder();
            d.AppendLine("机器码      = " + mc);
            d.AppendLine("授权文件    = " + f);
            d.AppendLine("文件里的码  = " + k);
            d.AppendLine("按机器码算的= " + Lic.KeyFor(mc));
            d.AppendLine("校验结果    = " + Lic.IsValid(mc, k));
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "schoolsim_trainer_lic.txt"), d.ToString(), Encoding.UTF8);
        }

        /// <summary>彩蛋组件自检：弹 5 个资源管理器 → 假蓝屏 → 验证各种关闭方式。</summary>
        private static void EggSelfTest()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                List<IntPtr> before = Egg.Folders();
                sb.AppendLine("测试前已有文件夹窗口 = " + before.Count);
                for (int i = 0; i < 5; i++)
                {
                    try { Process.Start("explorer.exe", "\"C:\\\\\""); } catch { }
                    System.Threading.Thread.Sleep(160);
                }
                System.Threading.Thread.Sleep(900);
                sb.AppendLine("弹出后文件夹窗口 = " + Egg.Folders().Count);

                BsodForm bf = new BsodForm(Screen.PrimaryScreen);
                bf.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(2000);
                IntPtr ch = IntPtr.Zero;
                EnumWindows(delegate(IntPtr h, IntPtr l) { return true; }, IntPtr.Zero);
                try { ch = bf.Handle; } catch { }
                PostMessage(ch, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
                System.Threading.Thread.Sleep(600);
                Application.DoEvents();
                sb.AppendLine("WM_CLOSE(相当于Alt+F4) 后蓝屏还活着 = " + (!bf.IsDisposed));

                Egg.Tap(0x41); System.Threading.Thread.Sleep(180);
                Egg.Tap(0x53); System.Threading.Thread.Sleep(180);
                Egg.Tap(0x44); System.Threading.Thread.Sleep(700);
                Application.DoEvents();
                sb.AppendLine("按 A→S→D 后蓝屏是否已关闭 = " + bf.IsDisposed);
                if (!bf.IsDisposed) { bf.AllowAndClose(); Application.DoEvents(); }

                EggForm ef = new EggForm();
                ef.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(400);
                PostMessage(ef.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
                System.Threading.Thread.Sleep(500);
                Application.DoEvents();
                sb.AppendLine("WM_CLOSE 后彩蛋对话框还活着 = " + (!ef.IsDisposed));

                Egg.Tap(0x41); System.Threading.Thread.Sleep(150);
                Egg.Tap(0x53); System.Threading.Thread.Sleep(150);
                Egg.Tap(0x44); System.Threading.Thread.Sleep(600);
                Application.DoEvents();
                sb.AppendLine("轰炸前(仅彩蛋窗口)按 A→S→D 是否已收场 = " + ef.IsDisposed);
                if (!ef.IsDisposed) { try { ef.Dispose(); } catch { } }

                EggForm ef2 = new EggForm();
                ef2.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(400);
                Egg.CtrlClick();
                System.Threading.Thread.Sleep(600);
                Application.DoEvents();
                sb.AppendLine("Ctrl+左键 后彩蛋对话框是否已关闭 = " + ef2.IsDisposed);
                sb.AppendLine("彩蛋对话框有标题栏/关闭按钮 = " + (ef2.FormBorderStyle != FormBorderStyle.None));
                try { if (!ef2.IsDisposed) ef2.Dispose(); } catch { }
                Application.DoEvents();

                int closed = Egg.CloseNewFolders(before);
                System.Threading.Thread.Sleep(600);
                sb.AppendLine("已自动关闭本次弹出的窗口 = " + closed);
                sb.AppendLine("剩余文件夹窗口 = " + Egg.Folders().Count);
            }
            catch (Exception ex) { sb.AppendLine("ERROR: " + ex.ToString()); }
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "schoolsim_eggtest.txt"), sb.ToString(), Encoding.UTF8);
        }

        // ================================================================ 命令行模式

        /// <summary>把所有 raw 参数解析成"键 -> 值"，两种写法都支持。</summary>
        private sealed class CliOptions
        {
            private readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public CliOptions(string[] args)
            {
                bool named = args.Length > 2 && args[2].IndexOf('=') > 0;
                if (named)
                {
                    for (int i = 2; i < args.Length; i++)
                    {
                        int eq = args[i].IndexOf('=');
                        if (eq <= 0) continue;
                        _map[args[i].Substring(0, eq).Trim()] = args[i].Substring(eq + 1).Trim();
                    }
                    return;
                }
                // 位置形式: <血量|-> <伤害|-> <积分|-> [突进|->] [居中|->] [宽|-] [高|-]
                string[] keys = new string[] { "hp", "dmg", "points", "dash", "center", "winw", "winh" };
                for (int i = 0; i < keys.Length; i++)
                    if (args.Length > 2 + i) _map[keys[i]] = args[2 + i];
            }

            /// <summary>取字符串值；未提供返回 null。</summary>
            public string S(string k)
            {
                string v;
                if (!_map.TryGetValue(k, out v)) return null;
                return v;
            }

            public bool Has(string k) { return _map.ContainsKey(k) && _map[k] != "-"; }

            public bool Flag(string k)
            {
                string v = S(k);
                if (v == null) return false;
                v = v.ToLowerInvariant();
                return v == "1" || v == "on" || v == "true";
            }

            public double D(string k, double def)
            {
                string v = S(k);
                double d;
                if (v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                return def;
            }

            public int I(string k, int def)
            {
                string v = S(k);
                int d;
                if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out d)) return d;
                return def;
            }
        }

        /// <summary>
        /// 命令行模式（供脚本/批处理调用）:
        ///   exe --cli &lt;游戏目录&gt; hp=5000 dmg=10 dash=0 center=1 fps=0.45 ...
        /// </summary>
        private static void RunCli(string[] args)
        {
            StringBuilder sb = new StringBuilder();
            Action<string> log = delegate(string s) { sb.AppendLine(s); };
            try
            {
                string dir = args[1];
                CliOptions o = new CliOptions(args);
                bool activated = Lic.LoadActivated();
                FeatureLimits lim = new FeatureLimits(activated);

                log("游戏目录  : " + dir);
                log("目录存在  : " + Directory.Exists(dir));
                log("游戏运行中: " + Game.IsGameRunning(dir));
                log("授权状态  : 全功能版");

                PatchRequest req = new PatchRequest();
                req.GameDir = dir;
                req.Log = log;

                // ---- 战斗 ----
                if (o.Has("hp"))
                {
                    req.DoHp = true;
                    req.Hp = o.D("hp", 500);
                    if (req.Hp > lim.MaxHp) { req.Hp = lim.MaxHp; log("试用版限制: 血量上限按 " + lim.MaxHp + " 处理（原版+50）"); }
                }
                if (o.Has("dmg"))
                {
                    req.DoDmg = true;
                    req.Dmg = o.D("dmg", 1.0);
                    if (req.Dmg > lim.MaxDmg) { req.Dmg = lim.MaxDmg; log("未激活限制: 伤害倍率按 ×2 处理"); }
                }
                if (o.Has("dash"))
                {
                    if (lim.CanDash) { req.DoDash = true; req.DashCd = o.D("dash", 0); }
                    else log("试用版不提供突进功能，已跳过");
                }
                if (o.Flag("center"))
                {
                    req.DoCenter = true;
                    req.WinW = o.I("winw", 0);
                    req.WinH = o.I("winh", 0);
                }

                // ---- 画面（脚本侧）----
                bool wantFps = o.Has("fps") || o.Has("shadow") || o.Has("far");
                if (wantFps)
                {
                    req.DoScriptGfx = true;
                    req.RenderScale = o.Has("fps") ? o.D("fps", 0.45) : 1.5;
                    if (req.RenderScale < lim.MinRenderScale)
                    {
                        req.RenderScale = lim.MinRenderScale;
                        log("未激活限制: 渲染倍率按 0.50 处理");
                    }
                    req.FarDist = o.Has("far") ? o.I("far", 2000) : 2000;
                    if (req.FarDist < lim.MinFarDist)
                    {
                        req.FarDist = lim.MinFarDist;
                        log("未激活限制: 视距按 3000 处理");
                    }
                    // shadow 显式给了就按给的走；没给则默认随 fps 一起关
                    req.NoShadow = o.S("shadow") != null ? o.Flag("shadow") : o.Has("fps");
                    if (req.NoShadow && !lim.CanDisableShadow)
                    {
                        req.NoShadow = false;
                        log("未激活限制: 不能强制关阴影，已跳过");
                    }
                }

                // ---- 会员功能（原先这里的判定写反了，未激活用户反而能白嫖）----
                if (o.Flag("room"))
                {
                    if (lim.CanUseRoom) { req.DoRoom = true; log("爽图: 会在游戏的地图选择里新增一张小房间地图"); }
                    else log("未激活限制: 爽图是会员功能，已跳过");
                }
                if (o.Flag("admin"))
                {
                    if (lim.CanUseAdmin) { req.DoAdmin = true; log("管理员模式: 进游戏按 C 打开指令栏，管理员命令免密码"); }
                    else log("未激活限制: 管理员模式是会员功能，已跳过");
                }

                // ---- 便利功能（免费）----
                if (o.Flag("sort") || o.Flag("inventory"))
                {
                    req.DoInventory = true;
                    log("背包整理: R 一键整理，方向键移动高亮，Shift+方向键搬运物品");
                }

                if (!Directory.Exists(dir)) log("!! 游戏目录不存在，跳过脚本修改");
                else if (req.AnyScriptChange)
                {
                    if (Game.IsGameRunning(dir)) log("!! 游戏正在运行，脚本修改可能被覆盖");
                    Core.BuildOverridePack(req);
                }

                // ---- 画面设置（settings.cfg）----
                ApplyCliGfxSettings(o, log);

                // ---- 每日金币 / 积分 ----
                if (o.Flag("daily")) ClaimDaily(lim, log);
                if (o.Has("points"))
                {
                    if (!lim.CanEditPoints)
                        log("试用版不能直接改积分，只能用 daily=1 每天领 " + Daily.TRIAL_COINS + " 金币；会员版不受限");
                    else WriteCliPoints(o.D("points", 0), log);
                }

                // ---- 窗口分辨率 ----
                if (o.Has("resw") || o.Has("resh"))
                {
                    string rmsg;
                    if (ModsSettings.SetGameResolution(Game.FindSettingsFile(), o.I("resw", 0), o.I("resh", 0), out rmsg))
                        log("设置窗口分辨率: " + rmsg);
                    else log("!! 窗口分辨率: " + rmsg);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("ERROR: " + ex.ToString());
            }

            string outFile = Path.Combine(Path.GetTempPath(), "schoolsim_trainer_cli.log");
            try { File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8); } catch { }
            // 注意：target=winexe 没有控制台，写 Console 会抛异常，这里不再尝试
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "修改器日志.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static void ApplyCliGfxSettings(CliOptions o, Action<string> log)
        {
            List<string> k = new List<string>();
            List<string> v = new List<string>();
            Action<string, string> put = delegate(string key, string val)
            {
                if (val != null && val != "-") { k.Add(key); v.Add(val); }
            };
            put("graphics_quality", Alias(o, "quality"));
            put("enhanced_lighting", Alias(o, "enhanced"));
            put("ray_tracing_pack", Alias(o, "raytrace"));
            put("low_clouds", Alias(o, "lowclouds"));
            put("sunset_mode", Alias(o, "sunset"));
            put("fov", Alias(o, "fov"));
            put("ui_scale", Alias(o, "uiscale"));
            if (k.Count == 0) return;

            string gmsg;
            if (ModsSettings.ApplyGameSettings(Game.FindSettingsFile(), k, v, out gmsg)) log("画面设置: " + gmsg);
            else log("画面设置: " + gmsg);
        }

        private static string Alias(CliOptions o, string key)
        {
            return o.Has(key) ? o.S(key) : null;
        }

        private static void ClaimDaily(FeatureLimits lim, Action<string> log)
        {
            if (!Daily.CanClaimToday())
            {
                log("每日金币: 今天已经领过了，明天再来（每天 " + Daily.TRIAL_COINS + " 金币）");
                return;
            }
            List<string> sv = Game.FindSaveFiles();
            if (sv.Count == 0) { log("!! 每日金币: 没找到存档"); return; }
            for (int i = 0; i < sv.Count; i++)
            {
                long cur = ModsSettings.ReadPoints(sv[i]);
                if (cur < 0) cur = 0;
                string dmsg;
                if (ModsSettings.SetSavePoints(sv[i], cur + Daily.TRIAL_COINS, out dmsg))
                {
                    log("每日金币 +" + Daily.TRIAL_COINS + ": " + dmsg);
                    Daily.MarkClaimed();
                }
                else log("!! 每日金币失败: " + dmsg);
            }
        }

        private static void WriteCliPoints(double pts, Action<string> log)
        {
            List<string> saves = Game.FindSaveFiles();
            if (saves.Count == 0) { log("!! 未找到 sodada_save.json"); return; }
            for (int i = 0; i < saves.Count; i++)
            {
                string msg;
                bool ok = ModsSettings.SetSavePoints(saves[i], (long)pts, out msg);
                log((ok ? "存档 " : "!! 存档 ") + saves[i] + " : " + msg);
            }
        }
    }
}
