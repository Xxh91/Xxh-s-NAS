// BuildOverridePack.cs - 生成覆盖包的核心流程（界面与命令行共用）
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SchoolSimTrainer
{
    /// <summary>一次"应用修改"要用到的全部选项。用对象代替 16 个布尔参数。</summary>
    internal sealed class PatchRequest
    {
        public string GameDir;
        public Action<string> Log = delegate { };

        // 战斗
        public bool DoHp; public double Hp = 500;
        public bool DoDmg; public double Dmg = 1.0;
        public bool DoDash; public double DashCd;

        // 窗口
        public bool DoCenter; public int WinW; public int WinH;

        // 画面（脚本侧）
        public bool DoScriptGfx; public double RenderScale = 1.5;
        public bool NoShadow; public int FarDist;

        // 会员功能
        public bool DoRoom;
        public bool DoAdmin;

        // 便利功能（免费）
        public bool DoInventory;

        public bool AnyScriptChange
        {
            get { return DoHp || DoDmg || DoDash || DoCenter || DoScriptGfx || DoRoom || DoAdmin || DoInventory; }
        }
    }

    internal static class Core
    {
        /// <summary>生成覆盖包。返回 true 表示确实写出了包。</summary>
        public static bool BuildOverridePack(PatchRequest req)
        {
            List<string> paths = new List<string>();
            List<byte[]> blobs = new List<byte[]>();
            string dir = req.GameDir;
            Action<string> log = req.Log;

            if (req.DoDmg && !AddDataScript(req, paths, blobs)) return false;
            if ((req.DoHp || req.DoDash || req.DoScriptGfx) && !AddPlayerScript(req, paths, blobs)) return false;
            if (req.DoCenter && !AddTitleScript(req, paths, blobs)) return false;
            if (req.DoScriptGfx && !AddGfxScripts(req, paths, blobs)) { /* 非致命 */ }
            if (req.DoAdmin) AddAdminScript(req, paths, blobs);
            if (req.DoRoom) AddRoomMapScript(req, paths, blobs);
            if (req.DoInventory) AddInventoryScript(req, paths, blobs);

            if (paths.Count == 0) { log("!! 没有生成任何补丁内容。"); return false; }

            string outPack = Path.Combine(dir, Game.OverridePack);

            // 保留包里已有的其他补丁：只覆盖本次新生成的那些条目，其余原样带回。
            // （否则每次只勾一项重写时，会把上次勾的血量/伤害/爽图等全部清掉。）
            int kept = MergeExisting(outPack, paths, blobs, log);

            try
            {
                PckWriter.Write(outPack, paths, blobs);
            }
            catch (Exception ex)
            {
                log("!! 写覆盖包失败: " + ex.Message);
                return false;
            }
            log("已生成覆盖包 " + Game.OverridePack + " (" + new FileInfo(outPack).Length + " 字节, " + paths.Count + " 个文件"
                + (kept > 0 ? "，其中保留旧补丁 " + kept + " 个" : "") + ")");
            return true;
        }

        /// <summary>
        /// 把已有覆盖包里"本次没有再生成"的条目搬到新列表后面。
        /// 返回保留的条目数。已有包损坏时静默跳过（当作全新包）。
        /// </summary>
        private static int MergeExisting(string outPack, List<string> paths, List<byte[]> blobs, Action<string> log)
        {
            if (!File.Exists(outPack)) return 0;
            int kept = 0;
            try
            {
                using (PckPack old = PckPack.Open(outPack))
                {
                    List<PckEntry> entries = old.Entries;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        PckEntry e = entries[i];
                        string res = "res://" + e.Path;
                        if (paths.Contains(res)) continue;   // 本次重新生成了，用新的
                        paths.Add(res);
                        blobs.Add(old.ReadAll(e));
                        kept++;
                    }
                }
            }
            catch (Exception ex)
            {
                log("提示: 旧覆盖包无法读取，将按全新包生成（" + ex.Message + "）");
                return 0;
            }
            return kept;
        }

        /// <summary>成对写入 remap + 目标脚本。</summary>
        private static void AddRemapped(List<string> paths, List<byte[]> blobs, string resScript, string actualFile, byte[] content)
        {
            paths.Add("res://" + resScript + ".remap");
            blobs.Add(Encoding.UTF8.GetBytes("[remap]\n\npath=\"res://" + actualFile + "\"\n"));
            paths.Add("res://" + actualFile);
            blobs.Add(content);
        }

        // ---------------------------------------------------------------- 武器数据
        private static bool AddDataScript(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            string srcName;
            byte[] raw = Game.ReadScript(req.GameDir, "res://scripts/sodada_data.gd", out srcName);
            if (raw == null) { req.Log("!! 找不到 sodada_data.gd（武器数据）"); return false; }
            req.Log("武器数据来源: " + srcName + " (" + raw.Length + " 字节)");

            PatchOutcome dmg = Mods.ScaleDmg(raw, req.Dmg);
            if (dmg == null || dmg.Count == 0) { req.Log("!! 未找到任何 \"dmg\" 字段，脚本可能已改版"); return false; }
            req.Log("伤害倍率 x" + req.Dmg.ToString(CultureInfo.InvariantCulture) + "，共 " + dmg.Count + " 项");

            PatchOutcome cn = Mods.EnsureClassName(dmg.Data, "TrainerSodadaData");
            if (cn == null) { req.Log("!! 注入 class_name 失败（脚本结构异常）"); return false; }

            AddRemapped(paths, blobs, "scripts/sodada_data.gd", "scripts/" + Game.TrainerDataFile, cn.Data);
            return true;
        }

        // ---------------------------------------------------------------- 玩家
        private static bool AddPlayerScript(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            string srcName;
            byte[] raw = Game.ReadScript(req.GameDir, "res://scripts/sodada_player.gd", out srcName);
            if (raw == null) { req.Log("!! 找不到 sodada_player.gd（玩家脚本）"); return false; }
            req.Log("玩家脚本来源: " + srcName + " (" + raw.Length + " 字节)");

            bool any = false;
            if (req.DoHp)
            {
                PatchOutcome hp = Mods.SetConst(raw, "MAX_HP", req.Hp);
                if (hp == null) { req.Log("!! 未找到 const MAX_HP，脚本可能已改版"); return false; }
                req.Log("血量上限: " + hp.Detail);
                raw = hp.Data; any = true;
            }
            if (req.DoDash)
            {
                PatchOutcome cd = Mods.SetConst(raw, "DASH_COOLDOWN", req.DashCd);
                if (cd == null) { req.Log("!! 未找到 const DASH_COOLDOWN，脚本可能已改版"); return false; }
                req.Log("突进冷却: " + cd.Detail + (req.DashCd <= 0.0 ? "（无时间限制，可连续突进）" : ""));
                raw = cd.Data; any = true;
            }
            if (req.DoScriptGfx && req.FarDist > 0)
            {
                PatchOutcome far = Mods.PatchCameraFar(raw, req.FarDist);
                if (far == null) req.Log("!! 未找到 camera.far 赋值语句，跳过视距优化");
                else { req.Log("视距: 8000 -> " + req.FarDist); raw = far.Data; any = true; }
            }
            if (!any) return true;

            PatchOutcome cn = Mods.EnsureClassName(raw, "TrainerSodadaPlayer");
            if (cn == null) { req.Log("!! 注入 class_name 失败（脚本结构异常）"); return false; }

            AddRemapped(paths, blobs, "scripts/sodada_player.gd", "scripts/" + Game.TrainerPlayerFile, cn.Data);
            return true;
        }

        // ---------------------------------------------------------------- 主界面（窗口居中）
        private static bool AddTitleScript(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            string srcName, usedPath;
            byte[] raw = Game.ReadFirstScript(req.GameDir, out srcName, out usedPath,
                "res://scripts/title_screen_src.gd", "res://scripts/title_screen.gd");
            if (raw == null) { req.Log("!! 找不到 title_screen 脚本"); return false; }
            req.Log("主界面脚本来源: " + srcName + " (" + raw.Length + " 字节)");

            PatchOutcome cw = Mods.PatchCenterWindow(raw, "TrainerTitleScreen", req.WinW, req.WinH);
            if (cw == null) { req.Log("!! 主界面脚本里找不到 _ready()，可能已改版"); return false; }
            req.Log("窗口居中: " + cw.Detail);

            PatchOutcome cn = Mods.EnsureClassName(cw.Data, "TrainerTitleScreen");
            if (cn == null) { req.Log("!! 注入 class_name 失败（脚本结构异常）"); return false; }

            AddRemapped(paths, blobs, "scripts/title_screen.gd", "scripts/" + Game.TrainerTitleFile, cn.Data);
            return true;
        }

        // ---------------------------------------------------------------- 画面（脚本侧）
        private static bool AddGfxScripts(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            // 1) 渲染倍率上限
            string srcName, usedPath;
            byte[] raw = Game.ReadFirstScript(req.GameDir, out srcName, out usedPath,
                "res://scripts/settings_src.gd", "res://scripts/settings.gd");
            if (raw == null) req.Log("!! 找不到 settings 脚本，跳过渲染倍率优化");
            else
            {
                req.Log("设置脚本来源: " + srcName + " (" + raw.Length + " 字节)");
                string note;
                PatchOutcome rs = Mods.PatchRenderScale(raw, req.RenderScale, out note);
                if (rs == null) req.Log("!! " + note);
                else
                {
                    req.Log(note);
                    PatchOutcome cn1 = Mods.EnsureClassName(rs.Data, "TrainerSettings");
                    if (cn1 == null) req.Log("!! 注入 class_name 失败，跳过渲染倍率优化");
                    else AddRemapped(paths, blobs, "scripts/settings.gd", "scripts/trainer_settings.gd", cn1.Data);
                }
            }

            // 2) 关闭重负载效果 + 爽图模式补丁
            if (req.NoShadow || req.DoRoom)
            {
                byte[] mr = Game.ReadScript(req.GameDir, "res://scripts/sodada_mode.gd", out srcName);
                if (mr == null) { req.Log("!! 找不到 sodada_mode.gd，跳过"); return false; }
                int n = 0;
                if (req.NoShadow)
                {
                    int hits;
                    PatchOutcome o = Mods.DisableHeavyEffects(mr, out hits);
                    if (o == null) req.Log("!! 没找到阴影/SSAO 语句，跳过");
                    else { mr = o.Data; n += hits; req.Log(o.Detail); }
                }
                if (req.DoRoom)
                {
                    PatchOutcome rm = Mods.PatchRoomMode(mr);
                    if (rm == null) req.Log("!! 爽图: 没找到注入点，sodada_mode.gd 可能已改版");
                    else { mr = rm.Data; n++; req.Log("爽图(房间地图): " + rm.Detail); }
                }
                if (n > 0)
                {
                    PatchOutcome cn2 = Mods.EnsureClassName(mr, "TrainerSodadaMode");
                    if (cn2 == null) req.Log("!! 注入 class_name 失败，跳过画面优化");
                    else AddRemapped(paths, blobs, "scripts/sodada_mode.gd", "scripts/trainer_sodada_mode.gd", cn2.Data);
                }
            }
            return true;
        }

        // ---------------------------------------------------------------- 管理员 / 指令补全
        private static bool AddAdminScript(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            string srcName;
            byte[] chat = Game.ReadScript(req.GameDir, "res://scripts/sodada_cmd_chat.gd", out srcName);
            if (chat == null) { req.Log("!! 找不到 sodada_cmd_chat.gd，管理员模式无法开启"); return false; }
            req.Log("指令脚本来源: " + srcName + " (" + chat.Length + " 字节)");

            PatchOutcome ad = Mods.PatchAdmin(chat);
            if (ad == null) { req.Log("!! 管理员: 没找到 admin_mode 声明，可能已改版"); return false; }
            req.Log("管理员模式: " + ad.Detail);

            PatchOutcome cn4 = Mods.EnsureClassName(ad.Data, "TrainerSodadaCmdChat");
            byte[] outChat = (cn4 != null) ? cn4.Data : ad.Data;
            AddRemapped(paths, blobs, "scripts/sodada_cmd_chat.gd", "scripts/trainer_sodada_cmd_chat.gd", outChat);
            return true;
        }

        // ---------------------------------------------------------------- 背包整理 / 方向键移动
        private static bool AddInventoryScript(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            string srcName;
            byte[] hud = Game.ReadScript(req.GameDir, "res://scripts/sodada_hud.gd", out srcName);
            if (hud == null) { req.Log("!! 找不到 sodada_hud.gd，背包整理无法加入"); return false; }
            req.Log("背包脚本来源: " + srcName + " (" + hud.Length + " 字节)");

            string note;
            PatchOutcome inv = InventoryPatches.PatchInventory(hud, out note);
            if (inv == null) { req.Log("!! 背包整理: " + note); return false; }
            req.Log("背包整理: " + note);

            PatchOutcome cn = Mods.EnsureClassName(inv.Data, "TrainerSodadaHud");
            byte[] outHud = (cn != null) ? cn.Data : inv.Data;
            AddRemapped(paths, blobs, "scripts/sodada_hud.gd", "scripts/trainer_sodada_hud.gd", outHud);
            return true;
        }

        // ---------------------------------------------------------------- 爽图地图条目
        private static bool AddRoomMapScript(PatchRequest req, List<string> paths, List<byte[]> blobs)
        {
            string srcName;
            byte[] mp = Game.ReadScript(req.GameDir, "res://scripts/sodada_maps.gd", out srcName);
            if (mp == null) { req.Log("!! 找不到 sodada_maps.gd，爽图无法加入"); return false; }
            req.Log("地图脚本来源: " + srcName + " (" + mp.Length + " 字节)");

            PatchOutcome rm2 = Mods.PatchRoomMap(mp);
            if (rm2 == null) { req.Log("!! 爽图: sodada_maps.gd 结构不对（找不到任何地图条目锚点），跳过"); return false; }
            req.Log("爽图: " + rm2.Detail);

            PatchOutcome cn3 = Mods.EnsureClassName(rm2.Data, "TrainerSodadaMaps");
            byte[] outMaps = (cn3 != null) ? cn3.Data : rm2.Data;
            AddRemapped(paths, blobs, "scripts/sodada_maps.gd", "scripts/trainer_sodada_maps.gd", outMaps);
            return true;
        }
    }
}
