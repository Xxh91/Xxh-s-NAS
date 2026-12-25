// ScriptPatches.cs - 针对游戏 GDScript 的具体补丁
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SchoolSimTrainer
{
    internal static class Mods
    {
        // ================================================================ 数值常量

        /// <summary>把 const 某常量的数值改掉（字节级，保持其余内容原样）。</summary>
        public static PatchOutcome SetConst(byte[] src, string constName, double value)
        {
            if (src == null) return null;
            string prefix = "const " + constName + " := ";
            int idx = Bytes.Find(src, prefix, 0);
            if (idx < 0) return null;
            int p = idx + prefix.Length;
            while (p < src.Length && (src[p] == (byte)' ' || src[p] == (byte)'\t')) p++;
            int e = p;
            while (e < src.Length && ((src[e] >= (byte)'0' && src[e] <= (byte)'9') || src[e] == (byte)'.')) e++;
            if (e == p) return null;
            string token = Encoding.ASCII.GetString(src, p, e - p);
            string repl = Fmt(token, value);
            PatchOutcome r = new PatchOutcome();
            r.Data = Bytes.Splice(src, p, e - p, Encoding.ASCII.GetBytes(repl));
            r.Count = 1;
            r.Detail = constName + " " + token + " -> " + repl;
            return r;
        }

        /// <summary>把 ITEMS 里所有 "dmg": x 的伤害乘上倍率。</summary>
        public static PatchOutcome ScaleDmg(byte[] src, double mult)
        {
            byte[] needle = Encoding.ASCII.GetBytes("\"dmg\":");
            PatchOutcome r = new PatchOutcome();
            r.Data = src;
            int pos = 0;
            List<string> pairs = new List<string>();
            while (true)
            {
                int idx = Bytes.Find(r.Data, needle, pos);
                if (idx < 0) break;
                int p = idx + needle.Length;
                while (p < r.Data.Length && (r.Data[p] == (byte)' ' || r.Data[p] == (byte)'\t')) p++;
                int e = p;
                while (e < r.Data.Length && ((r.Data[e] >= (byte)'0' && r.Data[e] <= (byte)'9') || r.Data[e] == (byte)'.')) e++;
                string token = Encoding.ASCII.GetString(r.Data, p, e - p);
                double v;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) { pos = e; continue; }
                string repl = Fmt(token, v * mult);
                r.Data = Bytes.Splice(r.Data, p, e - p, Encoding.ASCII.GetBytes(repl));
                pairs.Add(token + "->" + repl);
                pos = p + repl.Length;
            }
            r.Count = pairs.Count;
            r.Detail = string.Join(", ", pairs.ToArray());
            return r;
        }

        private static string Fmt(string original, double value)
        {
            int dot = original.IndexOf('.');
            if (dot < 0) return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
            int dec = original.Length - dot - 1;
            if (dec <= 0) dec = 1;
            if (dec > 6) dec = 6;
            return value.ToString("F" + dec, CultureInfo.InvariantCulture);
        }

        // ================================================================ class_name 注入

        /// <summary>
        /// 给 remap 目标脚本补一个唯一的 class_name。
        /// 关键点：GDScript 要求 class_name 必须紧跟在 extends 之后，不能插在它前面，
        /// 否则整个脚本解析失败（覆盖包一装游戏就进不去）。
        /// 所以这里显式定位 extends 行，插到它后面；已有 class_name 则跳过。
        /// </summary>
        public static PatchOutcome EnsureClassName(byte[] src, string className)
        {
            PatchOutcome r = new PatchOutcome();
            r.Data = src;
            r.Count = 0;
            if (Bytes.Find(src, "class_name ", 0) >= 0) { r.Detail = "已存在 class_name，跳过"; return r; }

            int insertAt = FindAfterExtendsLine(src);
            if (insertAt < 0) return null;   // 连 extends 都没有：结构不对，宁可失败

            r.Data = Bytes.Insert(src, insertAt, Encoding.ASCII.GetBytes("class_name " + className + "\n"));
            r.Count = 1;
            r.Detail = "class_name " + className;
            return r;
        }

        /// <summary>
        /// 返回"extends 行结束之后"的插入点（包含行尾换行）。
        /// 找不到 extends 时返回 -1。
        /// </summary>
        private static int FindAfterExtendsLine(byte[] src)
        {
            int ext = Bytes.Find(src, "extends ", 0);
            if (ext < 0) return -1;
            // extends 必须出现在文件头部（前面只有注释/空行/class_name），避免匹配到正文里的字符串
            if (!OnlyTriviaBefore(src, ext)) return -1;
            int nl = Bytes.Find(src, "\n", ext);
            if (nl < 0) return src.Length;   // 文件只有一行 extends
            return nl + 1;
        }

        /// <summary>检查 [0, end) 区间是否只有空白与注释。</summary>
        private static bool OnlyTriviaBefore(byte[] src, int end)
        {
            for (int i = 0; i < end; i++)
            {
                byte b = src[i];
                if (b == (byte)' ' || b == (byte)'\t' || b == (byte)'\r' || b == (byte)'\n') continue;
                return false;   // 出现实质内容说明 extends 不在文件头
            }
            return true;
        }

        // ================================================================ 渲染倍率（修复锚点）

        /// <summary>
        /// 限制 3D 渲染分辨率上限。
        /// 原版锚点写成 float(QUALITY_RENDER_SCALES[quality])，但实际游戏脚本是
        /// QUALITY_RENDER_SCALES[quality]（没有 float 包裹），导致原实现永远匹配失败。
        /// 这里按"先精确后宽松"的顺序多锚点兜底。
        /// </summary>
        public static PatchOutcome PatchRenderScale(byte[] src, double renderScale, out string note)
        {
            string value = renderScale.ToString("F2", CultureInfo.InvariantCulture);
            string repl = "root.scaling_3d_scale = minf(float(QUALITY_RENDER_SCALES[quality]), " + value + ")";
            List<string> tried = new List<string>();
            PatchOutcome o = Patch.ReplaceFirstMatch(src, repl, tried, false,
                "root.scaling_3d_scale = float(QUALITY_RENDER_SCALES[quality])",
                "root.scaling_3d_scale = QUALITY_RENDER_SCALES[quality]",
                "root.scaling_3d_scale = float(QUALITY_RENDER_SCALES[int(graphics_quality)])",
                "root.scaling_3d_scale = QUALITY_RENDER_SCALES[int(graphics_quality)]");
            note = (o == null)
                ? ("未找到 scaling_3d_scale 赋值语句，已尝试 " + tried.Count + " 种锚点")
                : ("3D 渲染倍率上限 " + value + "（原版低画质 0.60）");
            return o;
        }

        /// <summary>视距：把 camera.far 改小。</summary>
        public static PatchOutcome PatchCameraFar(byte[] src, int farDist)
        {
            string v = farDist.ToString(CultureInfo.InvariantCulture) + ".0";
            List<string> tried = new List<string>();
            return Patch.ReplaceFirstMatch(src, "camera.far = " + v, tried, false,
                "camera.far = 8000.0",
                "camera.far = 8000",
                "camera.far = 4000.0");
        }

        // ================================================================ 窗口居中

        /// <summary>在 title_screen 的 _ready() 里注入窗口居中（winW/winH 传 0 = 只居中不改尺寸）。</summary>
        public static PatchOutcome PatchCenterWindow(byte[] src, string className, int winW, int winH)
        {
            if (Bytes.Find(src, "_trainer_center_window", 0) >= 0)
            {
                PatchOutcome skip = new PatchOutcome();
                skip.Data = src;
                skip.Count = 0;
                skip.Detail = "已存在居中代码，跳过";
                return skip;
            }
            bool resize = winW > 0 && winH > 0;

            List<string> tried = new List<string>();
            int idx = Bytes.Find(src, "func _ready()", 0);
            if (idx < 0) { tried.Add("func _ready()"); idx = Bytes.Find(src, "func _ready (", 0); }
            if (idx < 0) { tried.Add("func _ready ("); return null; }
            int nl = Bytes.Find(src, "\n", idx);
            if (nl < 0) return null;

            byte[] data = Bytes.Insert(src, nl + 1,
                Encoding.ASCII.GetBytes("\t_trainer_center_window.call_deferred()\n\t_trainer_center_later()\n"));

            data = Patch.AppendText(data, BuildCenterWindowCode(resize, winW, winH));

            PatchOutcome r = new PatchOutcome();
            r.Data = data;
            r.Count = 1;
            r.Detail = resize ? ("已在 _ready() 注入窗口居中（窗口 " + winW + "x" + winH + "）")
                              : "已在 _ready() 注入窗口居中（只居中不改尺寸）";
            return r;
        }

        private static string BuildCenterWindowCode(bool resize, int winW, int winH)
        {
            StringBuilder fn = new StringBuilder();
            fn.Append("\n\n## 回到主界面时把窗口摆到屏幕正中；分几次执行，避免被游戏稍后应用分辨率覆盖。\n");
            fn.Append("func _trainer_center_later() -> void:\n");
            fn.Append("\tawait get_tree().create_timer(0.8).timeout\n");
            fn.Append("\t_trainer_center_window()\n");
            fn.Append("\tawait get_tree().create_timer(1.4).timeout\n");
            fn.Append("\t_trainer_center_window()\n");
            fn.Append("\n");
            fn.Append("func _trainer_center_window() -> void:\n");
            fn.Append("\tif DisplayServer.get_name() == \"headless\":\n");
            fn.Append("\t\treturn\n");
            if (resize)
            {
                fn.Append("\tif DisplayServer.window_get_mode() != DisplayServer.WINDOW_MODE_WINDOWED:\n");
                fn.Append("\t\tDisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_WINDOWED)\n");
                fn.Append("\tDisplayServer.window_set_size(Vector2i(" + winW + ", " + winH + "))\n");
            }
            fn.Append("\tvar _scr := DisplayServer.window_get_current_screen()\n");
            fn.Append("\tif _scr < 0:\n");
            fn.Append("\t\t_scr = 0\n");
            fn.Append("\tvar _rect := DisplayServer.screen_get_usable_rect(_scr)\n");
            fn.Append("\tif _rect.size.x <= 0 or _rect.size.y <= 0:\n");
            fn.Append("\t\t_rect = Rect2i(Vector2i.ZERO, DisplayServer.screen_get_size(_scr))\n");
            fn.Append("\tif _rect.size.x <= 0 or _rect.size.y <= 0:\n");
            fn.Append("\t\treturn\n");
            fn.Append(resize ? ("\tvar _win := Vector2i(" + winW + ", " + winH + ")\n")
                             : "\tvar _win := DisplayServer.window_get_size()\n");
            fn.Append("\tvar _x := _rect.position.x + maxi(0, (_rect.size.x - _win.x) / 2)\n");
            fn.Append("\tvar _y := _rect.position.y + maxi(0, (_rect.size.y - _win.y) / 2)\n");
            fn.Append("\tDisplayServer.window_set_position(Vector2i(_x, _y))\n");
            return fn.ToString();
        }

        // ================================================================ 爽图

        private const string RoomMapEntry =
            "\t\"shuangtu\": {\n" +
            "\t\t\"id\": \"shuangtu\",\n" +
            "\t\t\"name\": \"爽图\",\n" +
            "\t\t\"desc\": \"一个小房间：没有敌人，所有高价值物品都摆在里面\",\n" +
            "\t\t\"type\": \"room\",\n" +
            "\t\t\"scene_path\": \"\",\n" +
            "\t\t\"spawn_fallback\": Vector3(0, 1.6, -7.0),\n" +
            "\t\t\"ground_level\": 0.0,\n" +
            "\t\t\"area_min\": Vector2(-9, -9),\n" +
            "\t\t\"area_max\": Vector2(9, 9),\n" +
            "\t\t\"room_w\": 20.0,\n" +
            "\t\t\"room_d\": 20.0,\n" +
            "\t\t\"room_h\": 5.0,\n" +
            "\t\t\"bot_count\": 0,\n" +
            "\t\t\"item_count\": 0,\n" +
            "\t\t\"crate_count\": 0,\n" +
            "\t\t\"loiter_count\": 0,\n" +
            "\t\t\"password_crate\": Vector3(0.0, -999.0, 0.0),\n" +
            "\t\t\"hostile_missile_max\": 0,\n" +
            "\t\t\"ambient_tint\": Color(1.0, 1.0, 1.0),\n" +
            "\t},\n";

        /// <summary>往 sodada_maps.gd 里加"爽图"，并让它出现在地图选择列表。</summary>
        public static PatchOutcome PatchRoomMap(byte[] src)
        {
            // 插入点：任意一个已知地图条目之前。多锚点兜底，避免游戏加/删地图后失效。
            List<string> tried = new List<string>();
            int idx = -1;
            string[] anchors = new string[] { "\t\"air\": {", "\t\"xisanqi\": {", "\t\"city\": {", "\t\"campus\": {" };
            for (int i = 0; i < anchors.Length; i++)
            {
                idx = Bytes.Find(src, anchors[i], 0);
                if (idx >= 0) break;
                tried.Add(anchors[i]);
            }
            if (idx < 0) return null;

            byte[] data = Bytes.Insert(src, idx, Encoding.UTF8.GetBytes(RoomMapEntry));
            int n = 1;

            // 地图选择列表：多锚点兜底
            PatchOutcome lm = Patch.ReplaceFirstMatch(data,
                "return [\"shuangtu\", \"campus\", \"city\", \"xisanqi\"]", tried, false,
                "return [\"campus\", \"city\", \"xisanqi\"]",
                "return [\"campus\", \"city\", \"xisanqi\", \"air\"]");
            if (lm != null) { data = lm.Data; n++; }

            // 副本不能再用同名全局类(会报 Class hides a global script class)
            PatchOutcome cls = Patch.ReplaceOnce(data, "class_name SodadaMaps", "class_name TrainerSodadaMaps");
            if (cls != null) { data = cls.Data; n++; }

            PatchOutcome r = new PatchOutcome();
            r.Data = data; r.Count = n;
            r.Detail = "爽图地图条目 + 地图选择列表" + (tried.Count > 0 ? "（回退锚点）" : "");
            return r;
        }

        private const string RoomHelpers =
            "\n\n## ===== 修改器追加：爽图（小房间 / 无敌人 / 全高价值物资 / 房内撤离线）=====\n" +
            "func _setup_trainer_room() -> void:\n" +
            "\t_ground_level = 0.0\n" +
            "\tvar w := float(_map_cfg.get(\"room_w\", 20.0))\n" +
            "\tvar d := float(_map_cfg.get(\"room_d\", 20.0))\n" +
            "\tvar h := float(_map_cfg.get(\"room_h\", 5.0))\n" +
            "\tvar root := Node3D.new()\n" +
            "\troot.name = \"TrainerRoom\"\n" +
            "\tadd_child(root)\n" +
            "\tvar floor_mat := StandardMaterial3D.new()\n" +
            "\tfloor_mat.albedo_color = Color(0.58, 0.61, 0.66)\n" +
            "\tvar wall_mat := StandardMaterial3D.new()\n" +
            "\twall_mat.albedo_color = Color(0.80, 0.81, 0.84)\n" +
            "\t_add_trainer_box(root, Vector3(0, -0.25, 0), Vector3(w, 0.5, d), floor_mat)\n" +
            "\t_add_trainer_box(root, Vector3(0, h + 0.25, 0), Vector3(w, 0.5, d), wall_mat)\n" +
            "\t_add_trainer_box(root, Vector3(0, h * 0.5, -d * 0.5), Vector3(w, h, 0.5), wall_mat)\n" +
            "\t_add_trainer_box(root, Vector3(0, h * 0.5, d * 0.5), Vector3(w, h, 0.5), wall_mat)\n" +
            "\t_add_trainer_box(root, Vector3(-w * 0.5, h * 0.5, 0), Vector3(0.5, h, d), wall_mat)\n" +
            "\t_add_trainer_box(root, Vector3(w * 0.5, h * 0.5, 0), Vector3(0.5, h, d), wall_mat)\n" +
            "\tfor i in 4:\n" +
            "\t\tvar lamp := OmniLight3D.new()\n" +
            "\t\tlamp.light_energy = 1.5\n" +
            "\t\tlamp.omni_range = maxf(w, d)\n" +
            "\t\tlamp.position = Vector3((-0.25 + 0.5 * (i % 2)) * w, h - 0.7, (-0.25 + 0.5 * int(i / 2)) * d)\n" +
            "\t\troot.add_child(lamp)\n" +
            "\tvar sun := DirectionalLight3D.new()\n" +
            "\tsun.name = \"Sun\"\n" +
            "\tsun.light_energy = 0.65\n" +
            "\tsun.rotation_degrees = Vector3(-58, 28, 0)\n" +
            "\tadd_child(sun)\n" +
            "\t_sun = sun\n" +
            "\t_apply_sun_shadows(false)\n" +
            "\n" +
            "func _add_trainer_box(parent: Node3D, pos: Vector3, size: Vector3, mat: Material) -> void:\n" +
            "\tvar body := StaticBody3D.new()\n" +
            "\tbody.collision_layer = 1\n" +
            "\tbody.collision_mask = 0\n" +
            "\tbody.position = pos\n" +
            "\tvar cs := CollisionShape3D.new()\n" +
            "\tvar box := BoxShape3D.new()\n" +
            "\tbox.size = size\n" +
            "\tcs.shape = box\n" +
            "\tbody.add_child(cs)\n" +
            "\tvar mi := MeshInstance3D.new()\n" +
            "\tvar bm := BoxMesh.new()\n" +
            "\tbm.size = size\n" +
            "\tmi.mesh = bm\n" +
            "\tmi.material_override = mat\n" +
            "\tmi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF\n" +
            "\tbody.add_child(mi)\n" +
            "\tparent.add_child(body)\n" +
            "\n" +
            "func _spawn_trainer_loot() -> void:\n" +
            "\t## 把全部高价值物品各刷一份，排成网格\n" +
            "\tvar ids: Array = []\n" +
            "\tfor id in SodadaData.ITEMS.keys():\n" +
            "\t\tvar it: Dictionary = SodadaData.ITEMS[id]\n" +
            "\t\tif str(it.get(\"type\", \"\")) == \"valuable\":\n" +
            "\t\t\tids.append(str(id))\n" +
            "\tids.sort()\n" +
            "\tvar per := 6\n" +
            "\tvar gap := 2.4\n" +
            "\tvar x0 := -float(per - 1) * gap * 0.5\n" +
            "\tvar z0 := -float(int(ids.size() / per)) * gap * 0.5 + 1.5\n" +
            "\tfor i in ids.size():\n" +
            "\t\tvar col := i % per\n" +
            "\t\tvar row := int(i / per)\n" +
            "\t\tvar pos := Vector3(x0 + col * gap, _ground_level + 0.55, z0 + row * gap)\n" +
            "\t\tvar node := SodadaLoot.make_item_pickup(str(ids[i]), pos, self)\n" +
            "\t\t_tag_loot(node)\n" +
            "\t\tif (i % 6) == 0:\n" +
            "\t\t\tawait get_tree().process_frame\n";

        /// <summary>往 sodada_mode.gd 里加房间地图分支、禁增援、全高价值物资、房内撤离线。</summary>
        public static PatchOutcome PatchRoomMode(byte[] src)
        {
            byte[] data = src;
            int n = 0;
            List<string> missing = new List<string>();

            // 1) _setup_map 增加 room 分支（必需）
            PatchOutcome a = Patch.ReplaceOnce(data,
                "\tif str(_map_cfg.get(\"type\", \"\")) == \"empty_sky\" or _air_combat:\r\n\t\t_setup_sky_arena()\r\n\t\treturn",
                "\tif str(_map_cfg.get(\"type\", \"\")) == \"room\":\r\n\t\t_setup_trainer_room()\r\n\t\treturn\r\n" +
                "\tif str(_map_cfg.get(\"type\", \"\")) == \"empty_sky\" or _air_combat:\r\n\t\t_setup_sky_arena()\r\n\t\treturn");
            if (a == null) return null;   // 关键锚点缺失：整个爽图功能放弃，不写坏包
            data = a.Data; n++;

            // 2) 爽图不刷增援（可选，缺失只记日志）
            PatchOutcome b = Patch.ReplaceOnce(data,
                "if not _challenge_active and not _late_bot_wave_done and _match_elapsed >= LATE_BOT_ELAPSED:",
                "if not _challenge_active and not _late_bot_wave_done and str(_map_cfg.get(\"type\", \"\")) != \"room\" and _match_elapsed >= LATE_BOT_ELAPSED:");
            if (b != null) { data = b.Data; n++; } else missing.Add("禁增援");

            // 3) 物资：爽图刷全高价值
            PatchOutcome c = Patch.ReplaceOnce(data,
                "func _spawn_items_spread() -> void:\r\n\tvar placed := 0",
                "func _spawn_items_spread() -> void:\r\n\tif str(_map_cfg.get(\"type\", \"\")) == \"room\":\r\n\t\tawait _spawn_trainer_loot()\r\n\t\treturn\r\n\tvar placed := 0");
            if (c != null) { data = c.Data; n++; } else missing.Add("物资生成");

            // 4) 房内撤离线
            PatchOutcome d = Patch.ReplaceOnce(data,
                "func _spawn_extraction_points() -> void:\r\n\tif _air_combat:\r\n\t\treturn",
                "func _spawn_extraction_points() -> void:\r\n\tif _air_combat:\r\n\t\treturn\r\n" +
                "\tif str(_map_cfg.get(\"type\", \"\")) == \"room\":\r\n\t\textract_points.clear()\r\n" +
                "\t\textract_points.append(_make_extract_gate(Vector3(-6.0, 0.0, 8.0), Vector3(6.0, 0.0, 8.0)))\r\n\t\treturn");
            if (d != null) { data = d.Data; n++; } else missing.Add("撤离线生成");

            // 5) 撤离判定
            PatchOutcome e = Patch.ReplaceOnce(data,
                "\tvar crossed := false\r\n" +
                "\tfor gate in EXTRACT_GATES:\r\n" +
                "\t\tif _segments_intersect_xz(_extract_last_pos, now, gate[0], gate[1]):\r\n" +
                "\t\t\tcrossed = true\r\n" +
                "\t\t\tbreak\r\n" +
                "\t_extract_last_pos = now\r\n" +
                "\tif crossed:\r\n" +
                "\t\t_succeed_evacuation()",
                "\tvar crossed := false\r\n" +
                "\tif str(_map_cfg.get(\"type\", \"\")) == \"room\":\r\n" +
                "\t\tcrossed = _segments_intersect_xz(_extract_last_pos, now, Vector3(-6.0, 0.0, 8.0), Vector3(6.0, 0.0, 8.0))\r\n" +
                "\telse:\r\n" +
                "\t\tfor gate in EXTRACT_GATES:\r\n" +
                "\t\t\tif _segments_intersect_xz(_extract_last_pos, now, gate[0], gate[1]):\r\n" +
                "\t\t\t\tcrossed = true\r\n" +
                "\t\t\t\tbreak\r\n" +
                "\t_extract_last_pos = now\r\n" +
                "\tif crossed:\r\n" +
                "\t\t_succeed_evacuation()");
            if (e != null) { data = e.Data; n++; } else missing.Add("撤离判定");

            // 6) 靠近撤离线的提示
            PatchOutcome f = Patch.ReplaceOnce(data,
                "func _near_extract_gate(max_d: float) -> bool:\r\n" +
                "\tif player == null or not is_instance_valid(player):\r\n" +
                "\t\treturn false\r\n" +
                "\tvar p: Vector3 = player.global_position\r\n" +
                "\tfor gate in EXTRACT_GATES:",
                "func _near_extract_gate(max_d: float) -> bool:\r\n" +
                "\tif player == null or not is_instance_valid(player):\r\n" +
                "\t\treturn false\r\n" +
                "\tvar p: Vector3 = player.global_position\r\n" +
                "\tif str(_map_cfg.get(\"type\", \"\")) == \"room\":\r\n" +
                "\t\treturn _point_dist_to_segment_xz(p, Vector3(-6.0, 0.0, 8.0), Vector3(6.0, 0.0, 8.0)) <= max_d\r\n" +
                "\tfor gate in EXTRACT_GATES:");
            if (f != null) { data = f.Data; n++; } else missing.Add("撤离提示");

            // 7) 进图优化
            PatchOutcome g = Patch.ReplaceOnce(data,
                "\tif _air_combat or str(_map_cfg.get(\"type\", \"\")) == \"empty_sky\":\r\n\t\treturn",
                "\tif _air_combat or str(_map_cfg.get(\"type\", \"\")) == \"empty_sky\" or str(_map_cfg.get(\"type\", \"\")) == \"room\":\r\n\t\treturn");
            if (g != null) { data = g.Data; n++; } else missing.Add("地面优化");

            PatchOutcome h = Patch.ReplaceOnce(data,
                "\tif hud and hud.minimap and hud.minimap.has_method(\"rebuild_building_footprints\"):\r\n\t\thud.minimap.rebuild_building_footprints()",
                "\tif str(_map_cfg.get(\"type\", \"\")) != \"room\" and hud and hud.minimap and hud.minimap.has_method(\"rebuild_building_footprints\"):\r\n\t\thud.minimap.rebuild_building_footprints()");
            if (h != null) { data = h.Data; n++; } else missing.Add("小地图优化");

            // 8) 追加房间与物资生成代码
            data = Patch.AppendText(data, RoomHelpers);

            PatchOutcome r = new PatchOutcome();
            r.Data = data;
            r.Count = n;
            r.Detail = "房间/无增援/全高价值物资/撤离线+判定+提示/进图优化 (" + n + "/8 处替换"
                     + (missing.Count > 0 ? "，缺: " + string.Join("/", missing.ToArray()) : "") + ")";
            return r;
        }

        // ================================================================ 管理员 / 指令补全

        private const string AC_CODE = @"# ==================== 修改器: MC 风格指令补全 / 历史 ====================
# Tab 补全（连按循环候选）、Shift+Tab 反向、↑↓ 翻历史。纯本地 UI 逻辑，不影响联机。
func _cmd_names() -> Array:
	return [
		""help"", ""h"", ""admin"", ""status"", ""st"", ""hp"", ""time"", ""t"", ""pos"", ""xyz"",
		""map"", ""bots"", ""ai"", ""score"", ""vs"", ""extract"", ""ex"", ""evac"", ""clear"", ""cls"",
		""fps"", ""keys"", ""binds"", ""value"", ""val"", ""online"", ""net"", ""say"",
		""heal"", ""god"", ""give"", ""settime"", ""goto"", ""tp"", ""killbots"", ""ammo"", ""win"", ""fail"",
	]

func _arg_pool(head: String) -> Array:
	match head:
		""give"":
			var ids: Array = SodadaData.ITEMS.keys()
			ids.sort()
			return ids
		""god"":
			return [""on"", ""off""]
		""admin"":
			return [""off""]
	return []

func _reset_ac() -> void:
	_ac_pool = []
	_ac_index = -1
	_ac_applied = """"
	_hist_index = -1
	_hist_draft = """"

func _autocomplete(forward: bool) -> void:
	if chat_input == null:
		return
	var text: String = chat_input.text
	if not text.begins_with(""/""):
		return
	if _ac_pool.size() > 0 and text == _ac_applied:
		var n: int = _ac_pool.size()
		_ac_index = (_ac_index + (1 if forward else -1) + n) % n
	else:
		_prepare_ac(text)
		if _ac_pool.is_empty():
			return
		_ac_index = 0 if forward else _ac_pool.size() - 1
		if _ac_pool.size() > 1:
			var shown: Array = []
			for i in range(mini(12, _ac_pool.size())):
				shown.append(str(_ac_pool[i]))
			var line: String = ""Tab 候选(%d): %s"" % [_ac_pool.size(), "" "".join(shown)]
			if _ac_pool.size() > 12:
				line += "" …""
			_add_system(line)
	_apply_ac()

func _prepare_ac(text: String) -> void:
	_ac_pool = []
	_ac_base = """"
	_ac_applied = """"
	var body: String = text.substr(1)
	var sp: int = body.find("" "")
	if sp < 0:
		var pref: String = body.to_lower()
		var pool: Array = []
		for cname in _cmd_names():
			if str(cname).begins_with(pref):
				pool.append(str(cname))
		pool.sort()
		_ac_pool = pool
		_ac_base = ""/""
	else:
		var head: String = body.substr(0, sp).to_lower()
		var cut: int = body.rfind("" "")
		var last_token: String = body.substr(cut + 1)
		var pool2: Array = []
		for cand in _arg_pool(head):
			if str(cand).begins_with(last_token):
				pool2.append(str(cand))
		pool2.sort()
		_ac_pool = pool2
		_ac_base = ""/"" + body.substr(0, cut + 1)

func _apply_ac() -> void:
	if _ac_pool.is_empty():
		return
	var cand: String = str(_ac_pool[_ac_index])
	var suffix: String = """" if _ac_pool.size() > 1 else "" ""
	chat_input.text = _ac_base + cand + suffix
	chat_input.caret_column = chat_input.text.length()
	_ac_applied = chat_input.text

func _push_history(text: String) -> void:
	if text == """":
		return
	if _hist.size() > 0 and str(_hist[_hist.size() - 1]) == text:
		_hist_index = -1
		return
	_hist.append(text)
	while _hist.size() > 50:
		_hist.pop_front()
	_hist_index = -1

func _history_move(dir: int) -> void:
	if _hist.is_empty() or chat_input == null:
		return
	if _hist_index < 0:
		if dir > 0:
			return
		_hist_draft = chat_input.text
		_hist_index = _hist.size() - 1
	else:
		var ni: int = _hist_index + dir
		if ni < 0:
			_hist_index = -1
		elif ni >= _hist.size():
			return
		else:
			_hist_index = ni
	var out: String = _hist_draft if _hist_index < 0 else str(_hist[_hist_index])
	chat_input.text = out
	chat_input.caret_column = out.length()
	_ac_pool = []
	_ac_index = -1
	_ac_applied = """"
";

        private const string AC_VARS =
            "\r\n# --- 修改器: 指令补全 / 历史状态 ---\r\n" +
            "var _ac_pool: Array = []\r\n" +
            "var _ac_index := -1\r\n" +
            "var _ac_applied := \"\"\r\n" +
            "var _ac_base := \"\"\r\n" +
            "var _hist: Array = []\r\n" +
            "var _hist_index := -1\r\n" +
            "var _hist_draft := \"\"";

        private static byte[] AcCodeBytes()
        {
            return Encoding.UTF8.GetBytes("\r\n" + Bytes.NormalizeNewlines(AC_CODE, true));
        }

        /// <summary>免密码管理员 + MC 风格指令输入（Tab 循环候选 / Shift+Tab 反向 / 上下键翻历史）。</summary>
        public static PatchOutcome PatchAdmin(byte[] src)
        {
            byte[] data = src;
            List<string> ok = new List<string>();
            List<string> missing = new List<string>();

            PatchOutcome a = Patch.ReplaceOnce(data, "var admin_mode := false", "var admin_mode := true" + AC_VARS);
            if (a == null) return null;    // 关键锚点，缺了就整体放弃
            data = a.Data; ok.Add("admin免密码");

            // 键盘接管：Tab / Shift+Tab / 上下键（插在原有的 Esc/Enter 判断之前）
            PatchOutcome b = Patch.ReplaceOnce(data,
                "\tif event is InputEventKey and event.pressed and not event.echo:\r\n\t\tif event.keycode == KEY_ESCAPE:",
                "\tif event is InputEventKey and event.pressed and not event.echo:\r\n" +
                "\t\tif event.keycode == KEY_TAB:\r\n" +
                "\t\t\t_autocomplete(not event.shift_pressed)\r\n" +
                "\t\t\tget_viewport().set_input_as_handled()\r\n" +
                "\t\t\treturn\r\n" +
                "\t\tif event.keycode == KEY_UP:\r\n" +
                "\t\t\t_history_move(-1)\r\n" +
                "\t\t\tget_viewport().set_input_as_handled()\r\n" +
                "\t\t\treturn\r\n" +
                "\t\tif event.keycode == KEY_DOWN:\r\n" +
                "\t\t\t_history_move(1)\r\n" +
                "\t\t\tget_viewport().set_input_as_handled()\r\n" +
                "\t\t\treturn\r\n" +
                "\t\tif event.keycode == KEY_ESCAPE:");
            if (b != null) { data = b.Data; ok.Add("Tab键接管"); } else missing.Add("Tab键接管");

            PatchOutcome d = Patch.ReplaceOnce(data,
                "\tchat_input.text = \"\"\r\n\tif text.begins_with(\"/\"):",
                "\t_push_history(text)\r\n\tchat_input.text = \"\"\r\n\tif text.begins_with(\"/\"):");
            if (d != null) { data = d.Data; ok.Add("历史记录"); } else missing.Add("历史记录");

            PatchOutcome e = Patch.ReplaceOnce(data,
                "\t\tInput.set_mouse_mode(Input.MOUSE_MODE_VISIBLE)\r\n\t\tif chat_input:",
                "\t\tInput.set_mouse_mode(Input.MOUSE_MODE_VISIBLE)\r\n\t\t_reset_ac()\r\n\t\tif chat_input:");
            if (e != null) { data = e.Data; ok.Add("打开重置"); } else missing.Add("打开重置");

            PatchOutcome c = Patch.ReplaceOnceU(data,
                "输入消息或 /指令…  (Enter 发送 / 滚轮翻记录 / Esc 取消)",
                "输入消息或 /指令…  (Enter 发送 / Tab 补全 / ↑↓ 历史 / Esc 取消)");
            if (c != null) { data = c.Data; ok.Add("输入框提示"); }

            PatchOutcome f = Patch.ReplaceOnceU(data,
                "\t_add_system(\"输入框: 按 C 打开, 输入后回车执行\")",
                "\t_add_system(\"输入框: 按 C 打开, 输入后回车执行\")\r\n" +
                "\t_add_system(\"Tab 补全指令/物品id(连按换候选), Shift+Tab 反向, 上下键翻历史\")");
            if (f != null) { data = f.Data; ok.Add("help提示"); }

            // 追加补全实现（只在 Tab 键接管成功时才有意义，否则函数没人调用但仍合法）
            data = Bytes.Append(data, AcCodeBytes());
            ok.Add("补全实现");

            PatchOutcome r = new PatchOutcome();
            r.Data = data;
            r.Count = ok.Count;
            r.Detail = "admin_mode=true + " + string.Join(" + ", ok.ToArray())
                     + (missing.Count > 0 ? "（缺: " + string.Join("/", missing.ToArray()) + "）" : "");
            return r;
        }

        // ================================================================ 重负载效果

        /// <summary>关闭阳光阴影 / SSAO / SSR。</summary>
        public static PatchOutcome DisableHeavyEffects(byte[] src, out int hits)
        {
            byte[] data = src;
            hits = 0;
            PatchOutcome o1 = Patch.ReplaceOnce(data, "sun.shadow_enabled = enabled", "sun.shadow_enabled = false");
            if (o1 != null) { data = o1.Data; hits++; }
            PatchOutcome o2 = Patch.ReplaceOnce(data, "_env.ssao_enabled = true", "_env.ssao_enabled = false");
            if (o2 != null) { data = o2.Data; hits++; }
            PatchOutcome o3 = Patch.ReplaceOnce(data, "_env.ssr_enabled = true", "_env.ssr_enabled = false");
            if (o3 != null) { data = o3.Data; hits++; }
            if (hits == 0) return null;
            PatchOutcome r = new PatchOutcome();
            r.Data = data;
            r.Count = hits;
            r.Detail = "关闭 " + hits + " 项重负载效果（阳光阴影 / SSAO / SSR）";
            return r;
        }
    }
}
