// InventoryPatches.cs - 背包整理(R) + 方向键移动物品
//
// 改动对象：scripts/sodada_hud.gd（背包 UI 与输入都在这里）
// 设计要点：
//  1) R 键复用：背包/箱子开着时 R = 整理，关着时仍然走玩家的换弹逻辑。
//     实现方式是只往 HUD 的 _unhandled_input 里插分支，不动 player 的 KEY_R。
//  2) 方向键移动光标；Shift + 方向键 才真正搬运物品（避免和浏览光标混淆）。
//     搬运不能直接用 player.move_item：它调 can_place 时没传 ignore 参数，
//     多格物品(2x2/1x2)会和自己占的格子判定重叠而移动失败。
//     这里先把物品从 grid 摘出来再判定，彻底绕开该缺陷。
//  3) 整理：先合并同类可叠物品，再按占用面积从大到小依次塞进第一个放得下的位置。
using System;
using System.Collections.Generic;
using System.Text;

namespace SchoolSimTrainer
{
    internal static class InventoryPatches
    {
        // 锚点：HUD _unhandled_input 里已有的 X 丢弃分支
        private const string InputAnchor =
            "\t\telif event.keycode == KEY_X:\r\n" +
            "\t\t\t_discard_selected_inventory()\r\n" +
            "\t\t\tget_viewport().set_input_as_handled()";

        private static readonly string InputRepl =
            "\t\telif event.keycode == KEY_X:\r\n" +
            "\t\t\t_discard_selected_inventory()\r\n" +
            "\t\t\tget_viewport().set_input_as_handled()\r\n" +
            "\t\telif event.keycode == KEY_R:\r\n" +
            "\t\t\t_trainer_sort_backpack()\r\n" +
            "\t\t\tget_viewport().set_input_as_handled()\r\n" +
            "\t\telif event.keycode == KEY_UP or event.keycode == KEY_DOWN or event.keycode == KEY_LEFT or event.keycode == KEY_RIGHT:\r\n" +
            "\t\t\t_trainer_move_cursor(event.keycode, event.shift_pressed)\r\n" +
            "\t\t\tget_viewport().set_input_as_handled()";

        // 追加到 sodada_hud.gd 末尾的实现。用 \n 拼接，GDScript 的引号一律写 \"
        private static readonly string Code = BuildCode();

        private static string BuildCode()
        {
            string[] lines = new string[]
            {
                "",
                "",
                "# ==================== 修改器: 背包整理 / 方向键移动 ====================",
                "# R 键: 背包或战利品箱打开时整理背包(大件优先紧凑排列)",
                "# 方向键: 移动高亮光标;  Shift + 方向键: 把选中的物品朝那个方向搬一格",
                "var _trainer_cursor := Vector2i(-1, -1)",
                "",
                "# --- 光标 ---",
                "",
                "func _trainer_cursor_valid() -> bool:",
                "\treturn _trainer_cursor.x >= 0 and _trainer_cursor.y >= 0 and _trainer_cursor.x < GRID_W and _trainer_cursor.y < GRID_H",
                "",
                "func _trainer_selected_origin() -> Vector2i:",
                "\t## 当前选中物品的左上角格;没有选中返回 (-1,-1)",
                "\tif inv_selected.is_empty() or str(inv_selected.get(\"kind\", \"\")) != \"backpack\":",
                "\t\treturn Vector2i(-1, -1)",
                "\treturn inv_selected.get(\"origin\", Vector2i(-1, -1))",
                "",
                "func _trainer_sync_cursor_to_selection() -> void:",
                "\tvar origin := _trainer_selected_origin()",
                "\tif origin.x >= 0:",
                "\t\t_trainer_cursor = origin",
                "",
                "# --- 方向键: 移动光标 / 搬运物品 ---",
                "",
                "func _trainer_dir_of(key: int) -> Vector2i:",
                "\tif key == KEY_UP:",
                "\t\treturn Vector2i(0, -1)",
                "\tif key == KEY_DOWN:",
                "\t\treturn Vector2i(0, 1)",
                "\tif key == KEY_LEFT:",
                "\t\treturn Vector2i(-1, 0)",
                "\tif key == KEY_RIGHT:",
                "\t\treturn Vector2i(1, 0)",
                "\treturn Vector2i.ZERO",
                "",
                "func _trainer_move_cursor(key: int, shift: bool) -> void:",
                "\tif not backpack_open and not crate_open:",
                "\t\treturn",
                "\tif shift:",
                "\t\t_trainer_try_shift_move(key)",
                "\t\treturn",
                "\tvar d := _trainer_dir_of(key)",
                "\tif d == Vector2i.ZERO:",
                "\t\treturn",
                "\tif not _trainer_cursor_valid():",
                "\t\t_trainer_sync_cursor_to_selection()",
                "\tif not _trainer_cursor_valid():",
                "\t\t_trainer_cursor = Vector2i(0, 0)",
                "\tvar next := _trainer_cursor + d",
                "\tif next.x < 0 or next.y < 0 or next.x >= GRID_W or next.y >= GRID_H:",
                "\t\treturn",
                "\t_trainer_cursor = next",
                "\t_select_backpack_at(_trainer_cursor)",
                "",
                "func _trainer_try_shift_move(key: int) -> void:",
                "\t## Shift + 方向键: 把选中物品往该方向挪一格",
                "\tif not backpack_open:",
                "\t\tUiFeedback.notify(\"先按 E 打开背包\")",
                "\t\treturn",
                "\tvar origin := _trainer_selected_origin()",
                "\tif origin.x < 0:",
                "\t\tUiFeedback.notify(\"先用鼠标或方向键选中一个物品\")",
                "\t\treturn",
                "\tvar d := _trainer_dir_of(key)",
                "\tif d == Vector2i.ZERO:",
                "\t\treturn",
                "\tvar to := origin + d",
                "\tif to.x < 0 or to.y < 0 or to.x >= GRID_W or to.y >= GRID_H:",
                "\t\treturn",
                "\tif _trainer_move_item_safe(origin, to):",
                "\t\tinv_selected = {",
                "\t\t\t\"kind\": \"backpack\",",
                "\t\t\t\"origin\": to,",
                "\t\t\t\"id\": str(inv_selected.get(\"id\", \"\")),",
                "\t\t\t\"qty\": int(inv_selected.get(\"qty\", 1)),",
                "\t\t}",
                "\t\t_trainer_cursor = to",
                "\t\tif origin.y == 0 or to.y == 0:",
                "\t\t\tplayer.selected_slot = clampi(to.x, 0, 8)",
                "\t\t_update_backpack_grid()",
                "\t\t_update_quickbar()",
                "\t\tif player != null and player.has_method(\"_rebuild_held_item_visuals\"):",
                "\t\t\tplayer.call(\"_rebuild_held_item_visuals\")",
                "",
                "func _trainer_stackable(id: String) -> bool:",
                "\tvar item: Dictionary = SodadaData.get_item(id)",
                "\tvar t: String = str(item.get(\"type\", \"\"))",
                "\treturn t != \"weapon\" and t != \"armor\"",
                "",
                "func _trainer_move_item_safe(from_cell: Vector2i, to_cell: Vector2i) -> bool:",
                "\t## 搬运物品。不用 player.move_item 的原因见文件头注释。",
                "\tif player == null:",
                "\t\treturn false",
                "\tif from_cell == to_cell:",
                "\t\treturn false",
                "\tvar found: Dictionary = player._item_covering(from_cell)",
                "\tif found.is_empty():",
                "\t\treturn false",
                "\tvar origin: Vector2i = found.get(\"origin\", from_cell)",
                "\tvar entry: Dictionary = found.get(\"entry\", {})",
                "\tif entry.is_empty():",
                "\t\treturn false",
                "\tvar id: String = str(entry.get(\"id\", \"\"))",
                "\tif id.is_empty():",
                "\t\treturn false",
                "",
                "\tvar target_found: Dictionary = player._item_covering(to_cell)",
                "\tvar target_origin: Vector2i = target_found.get(\"origin\", Vector2i(-1, -1))",
                "",
                "\t# 目标还是自己占的格子 -> 不算移动",
                "\tif not target_found.is_empty() and target_origin == origin:",
                "\t\treturn false",
                "",
                "\t# 先把来源摘掉,这样 can_place 不会把自己算成障碍",
                "\tvar moved: Dictionary = player.remove_item_at(origin)",
                "\tif moved.is_empty():",
                "\t\treturn false",
                "",
                "\t# 目标格上有别的物品",
                "\tif not target_found.is_empty() and target_origin == to_cell:",
                "\t\tvar other: Dictionary = player.get_item_at(to_cell)",
                "\t\tif not other.is_empty():",
                "\t\t\tvar other_id: String = str(other.get(\"id\", \"\"))",
                "\t\t\t# 同类可叠 -> 合并数量",
                "\t\t\tif other_id == id and _trainer_stackable(id):",
                "\t\t\t\tplayer.grid[to_cell][\"qty\"] = int(other.get(\"qty\", 1)) + int(moved.get(\"qty\", 1))",
                "\t\t\t\treturn true",
                "\t\t\t# 否则尝试交换",
                "\t\t\tvar other_entry: Dictionary = player.remove_item_at(to_cell)",
                "\t\t\tif player.can_place(other_id, origin) and player.can_place(id, to_cell):",
                "\t\t\t\tplayer.grid[to_cell] = moved",
                "\t\t\t\tplayer.grid[origin] = other_entry",
                "\t\t\t\treturn true",
                "\t\t\t# 交换失败,原样放回",
                "\t\t\tplayer.grid[to_cell] = other_entry",
                "\t\t\tplayer.grid[origin] = moved",
                "\t\t\treturn false",
                "",
                "\t# 目标是空的 -> 直接放",
                "\tif player.can_place(id, to_cell):",
                "\t\tplayer.grid[to_cell] = moved",
                "\t\treturn true",
                "",
                "\t# 放不下,还原",
                "\tplayer.grid[origin] = moved",
                "\treturn false",
                "",
                "# --- R 键: 整理背包 ---",
                "",
                "func _trainer_top_left_items() -> Array:",
                "\t## 收集所有物品(按左上角去重),返回 [{id, qty, size}]",
                "\tvar items: Array = []",
                "\tfor cell in player.grid.keys():",
                "\t\tvar e: Dictionary = player.grid[cell]",
                "\t\tif e.is_empty():",
                "\t\t\tcontinue",
                "\t\tvar id: String = str(e.get(\"id\", \"\"))",
                "\t\tvar size: Vector2i = e.get(\"size\", Vector2i.ONE)",
                "\t\tvar is_top_left := true",
                "\t\tfor x in size.x:",
                "\t\t\tfor y in size.y:",
                "\t\t\t\tvar c: Vector2i = cell + Vector2i(x, y)",
                "\t\t\t\tif c != cell and str(player.get_item_at(c).get(\"id\", \"\")) == id:",
                "\t\t\t\t\tis_top_left = false",
                "\t\t\t\t\tbreak",
                "\t\t\tif not is_top_left:",
                "\t\t\t\tbreak",
                "\t\tif is_top_left:",
                "\t\t\titems.append({\"id\": id, \"qty\": int(e.get(\"qty\", 1)), \"size\": size})",
                "\treturn items",
                "",
                "func _trainer_merge_stackable(items: Array) -> Array:",
                "\t## 合并同类可叠物品,减少占用格数",
                "\tvar merged: Array = []",
                "\tfor it in items:",
                "\t\tvar id: String = str(it[\"id\"])",
                "\t\tvar placed := false",
                "\t\tif _trainer_stackable(id):",
                "\t\t\tfor m in merged:",
                "\t\t\t\tif str(m[\"id\"]) == id:",
                "\t\t\t\t\tm[\"qty\"] = int(m[\"qty\"]) + int(it[\"qty\"])",
                "\t\t\t\t\tplaced = true",
                "\t\t\t\t\tbreak",
                "\t\tif not placed:",
                "\t\t\tmerged.append({\"id\": id, \"qty\": int(it[\"qty\"]), \"size\": it[\"size\"]})",
                "\treturn merged",
                "",
                "func _trainer_sort_big_first(list: Array) -> void:",
                "\t## 面积大的排前面(能腾出最多连续空间);同面积按 id 稳定排序",
                "\tvar n := list.size()",
                "\tfor i in range(n):",
                "\t\tfor j in range(n - 1 - i):",
                "\t\t\tvar a: Dictionary = list[j]",
                "\t\t\tvar b: Dictionary = list[j + 1]",
                "\t\t\tvar aa: int = int(a[\"size\"].x) * int(a[\"size\"].y)",
                "\t\t\tvar bb: int = int(b[\"size\"].x) * int(b[\"size\"].y)",
                "\t\t\tif bb > aa or (bb == aa and str(b[\"id\"]) < str(a[\"id\"])):",
                "\t\t\t\tlist[j] = b",
                "\t\t\t\tlist[j + 1] = a",
                "",
                "func _trainer_find_spot(id: String, size: Vector2i) -> Vector2i:",
                "\t## 左到右、上到下找第一个放得下的位置;找不到返回 (-1,-1)",
                "\tfor y in range(0, GRID_H - int(size.y) + 1):",
                "\t\tfor x in range(0, GRID_W - int(size.x) + 1):",
                "\t\t\tif player.can_place(id, Vector2i(x, y)):",
                "\t\t\t\treturn Vector2i(x, y)",
                "\treturn Vector2i(-1, -1)",
                "",
                "func _trainer_sort_backpack() -> void:",
                "\tif player == null:",
                "\t\treturn",
                "\tif not backpack_open:",
                "\t\tUiFeedback.notify(\"先按 E 打开背包再整理\")",
                "\t\treturn",
                "\tvar items := _trainer_top_left_items()",
                "\tvar merged := _trainer_merge_stackable(items)",
                "\t_trainer_sort_big_first(merged)",
                "",
                "\t# 清空后逐件重放(按体积从大到小)",
                "\tplayer.grid.clear()",
                "\tvar leftover: Array = []",
                "\tfor it in merged:",
                "\t\tvar id: String = str(it[\"id\"])",
                "\t\tif id.is_empty():",
                "\t\t\tcontinue",
                "\t\tvar size: Vector2i = it[\"size\"]",
                "\t\tvar spot := _trainer_find_spot(id, size)",
                "\t\tif spot.x >= 0:",
                "\t\t\tplayer.grid[spot] = {\"id\": id, \"qty\": int(it[\"qty\"]), \"size\": size}",
                "\t\telse:",
                "\t\t\tleftover.append(it)",
                "",
                "\t# 安全网:绝不吞物品。理论上清空重放不会更差,但放不下的仍要找回位置。",
                "\tfor it in leftover:",
                "\t\tvar id2: String = str(it[\"id\"])",
                "\t\tvar size2: Vector2i = it[\"size\"]",
                "\t\tvar spot2 := _trainer_find_spot(id2, size2)",
                "\t\tif spot2.x >= 0:",
                "\t\t\tplayer.grid[spot2] = {\"id\": id2, \"qty\": int(it[\"qty\"]), \"size\": size2}",
                "\t\telse:",
                "\t\t\tplayer.auto_place(id2, int(it[\"qty\"]))",
                "",
                "\tinv_selected = {}",
                "\t_trainer_cursor = Vector2i(0, 0)",
                "\tif player.has_method(\"_rebuild_held_item_visuals\"):",
                "\t\tplayer.call(\"_rebuild_held_item_visuals\")",
                "\t_update_backpack_grid()",
                "\t_update_quickbar()",
                "\tUiFeedback.notify(\"背包已整理\")",
                ""
            };
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append(lines[i]);
                if (i < lines.Length - 1) sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>给 sodada_hud.gd 打上"R 整理 + 方向键移动"补丁。</summary>
        public static PatchOutcome PatchInventory(byte[] src, out string note)
        {
            note = "";
            byte[] data = src;
            int n = 0;

            // 幂等保护：已经打过就原样返回，避免重复插入变量/分支导致 GDScript 语法错误。
            // （真实场景：用户多次点"应用修改"，或补丁叠加在旧覆盖包之上。）
            if (Bytes.Find(src, "var _trainer_cursor", 0) >= 0)
            {
                note = "已存在背包整理代码，跳过";
                PatchOutcome skip = new PatchOutcome();
                skip.Data = src;
                skip.Count = 0;
                skip.Detail = note;
                return skip;
            }

            // 1) 把 R / 方向键分支插进 _unhandled_input
            List<string> tried = new List<string>();
            PatchOutcome input = Patch.ReplaceFirstMatch(data, InputRepl, tried, false, InputAnchor);
            if (input == null)
            {
                note = "没找到 HUD 的 X 丢弃分支（sodada_hud.gd 可能已改版），无法接管 R / 方向键";
                return null;
            }
            data = input.Data; n++;

            // 2) 追加实现（GDScript 用 LF 即可，保持与原文件一致）
            data = Patch.AppendText(data, Code);
            n++;

            note = "R 整理背包 + 方向键移动光标 + Shift+方向键搬运";
            PatchOutcome r = new PatchOutcome();
            r.Data = data;
            r.Count = n;
            r.Detail = note;
            return r;
        }
    }
}
