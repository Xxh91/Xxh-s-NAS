# 我带过的最差一届 · 修改器（独立 EXE 版）

> 目标游戏：Steam《我带过的最差一届 / Worst Class Ever》(Demo, appid 5354030)
> 引擎：Unity 2022.3.62 (Mono) · 不修改游戏目录里任何文件

## 怎么用

1. 先启动游戏，进到主菜单（或直接进房间）。
2. 双击 `最差一届修改器.exe`。它会自己在 200ms 内挂上游戏进程（标题栏下面第一行写着 `连接：已连接（PID xxx）`）。
3. 主界面的「角色」会显示你现在是 **老师 / 学生**；老师项在学生身份下会自动变灰。
4. 勾选要用的功能即可，所有开关都是「实时轮询写入」，取消勾选/点「全部还原」就恢复原版数值。

需要管理员权限的情况：游戏若以更高权限运行（比如某些加速器启动），本工具要右键「以管理员身份运行」才抓得到进程。

## 关于「鼠标出不去游戏窗口」

游戏是第一人称，玩的时候会把光标夹在窗口里（Unity 的 `Cursor.lockState = Locked`，本质是系统级 `ClipCursor` + 隐藏光标）。
暂停菜单有时不会松开，所以光标既移不到副屏、也点不到桌面上的东西。这是游戏自己的行为，跟修改器无关。

三个解法：

1. **按 F11**（或在面板里点「解放鼠标」）——修改器从外部调 `ClipCursor(NULL)` + `ShowCursor`，直接把系统的裁剪矩形解掉。
2. 勾「持续解放鼠标」——游戏每帧重新夹的话，它每 0.2 秒解一次（代价：游戏内视角可能变灵敏，不用就关）。
3. `Alt+Tab` 切到别的窗口，Windows 会自己解除裁剪。

顺便：下面是全局热键，游戏在前台也能按，**完全不用碰鼠标**。

## 全局热键

| 热键 | 功能 |
| --- | --- |
| F2 | 无限能量 + 零冷却 开关 |
| F3 | 抓人 / 点名 / 突袭距离拉满 开关 |
| F4 | 课堂倒计时冻结 开关 |
| F5 | 机关次数无限 开关 |
| F6 | 免疫眩晕 / 无限体力 开关 |
| F7 | 隔空抓最近的学生 |
| F8 | 捣乱值 +9999 |
| F9 | 一键老师胜利 |
| F10 | **一键脱困**（学生被老师抓住时松脱） |
| F11 | **解放鼠标** |
| F12 / Ctrl+Alt+F12 | 显示 / 隐藏修改器窗口 |

- 某个 F 键被别的软件（截图、录屏、输入法）占用时，程序自动改用 `Ctrl+Alt+该键`，启动时面板底部会写明，`hotkey.log` 里也有逐键记录。本机实测 F12 被占，已自动落到 `Ctrl+Alt+F12`，其余 9 个都是直接 F 键。

## 学生脱困（F10 / 「一键脱困」）

被老师抓住（`BeCatchedComponent.catcher != null`）时，点「一键脱困」或按 F10，走两级逻辑：

1. **正规释放**：直接调游戏自己的 `SkillMessageHandler.OnStudentReleaseMessageRequest`，
   参数是「抓你的老师 UID + 你的 UID」——这正是游戏里老师松手时走的同一条路，
   会算一个合法落点、解除挂载、清掉被抓状态、并同步一次位置。
   - 你是**房主**时：全场生效，老师的界面也会立刻松开。
   - 你是**客户端**时：本机先生效（你自己能动、能跑）。
2. **兜底硬解**：万一正规流程被拒（比如那块地方没落点、或者被钉在惩戒柱上），就直接清
   `catcher`/`CapturingTeacherUID`、`Unit.ClearMountingPos(true,false)`、`FsmComponent.ForceExitState()`，
   本地强制恢复行动。

另外有 **「自动脱困」** 勾选框：每 0.2 秒检查一次，只要检测到被抓就立刻松脱——
相当于「老师抓不住我」，全程不用手动按。

> 注意：客户端强制脱困后，房主那边可能仍显示「抓着」，你往外跑会靠位置同步穿帮。
> 要完全同步地判成「松开了」，最好由房主本人用（这就是上面为什么优先走正规释放）。


## 关于界面大小

面板按系统缩放自动适配：在 200% 缩放的显示器上窗口约 1100×1750 像素，字体和控件一起放大（进程声明了 PerMonitorV2）。
如果换到别的缩放比例觉得不合适，改 `src\UI\MainForm.cs` 里 `_contentWidth = S(500)` 和 `int w = S(600)` 这两个数，重新 `build.ps1` 即可。

## 功能一览（v2 · 适配正式版 1.0）

> 正式版把 UID 从 `uint` 改成 `ulong`、调参搬进了 `cfg.GameSetting` / `ConfigManager`、
> 移动速度改成 `InputComponent.speedFac`，这一版全部跟着改了；面板状态栏会显示「版本：正式版 / Demo」。

| 分类 | 功能 | 原理 |
| --- | --- | --- |
| 通用 | 移动速度倍率 1.00–4.00 | 正式版写 `InputComponent.speedFac`（本地角色专用乘数）；Demo 退回 `PlayerSetting.studentMoveSpeed` |
| 通用 | 跳跃力倍率 1.00–3.00 | 写 `InputComponent.jumpForceFac` |
| 通用 | 免疫眩晕 / 脚滑 / 粉笔硬直 | 每帧把 `TeacherStunComponent / StudentStunComponent` 的硬控计时清零 |
| 通用 | 无限体力 / 蜡烛容量 | 把 `PlayerAttributesData.currentStamina / currentCandleWax` 顶满 |
| 老师 | 无限技能能量 + 技能零冷却 | 写 `currentSkillEnergy=100`、`DebugInfiniteEnergy=true`、`skillCoolDown=0` |
| 老师 | 右键技能零冷却 ★新 | 写 `SkillComponent.debugRightSkillNoCooldown`（正式版新增调试开关，橡皮擦/武器不再冷却） |
| 老师 | 抓人 / 点名 / 突袭距离拉满 | 正式版写 `cfg.GameSetting.TeacherArrestDistance=999`（经 `ConfigManager.get_GameSetting()` 拿到实例） |
| 老师 | 课堂倒计时冻结 | 正式版直接用官方开关 `DebugPauseCountdown=true`，同时把 `classTimeCount` 顶回 600 秒 |
| 老师 | 捣乱值冻结 ★新 | 写 `ClassroomManager.DebugFreezeTrickCount=true`，学生永远攒不满目标分 |
| 老师 | 老师不疲劳 ★新 | 每帧把 `TeacherExhaustionComponent.exhausted` 压回 false |
| 老师 | 机关次数无限 | 每帧写 `ClassroomManager.MechanismUses = 9`（要房主才有效） |
| 学生 | 药水常驻 ★新（隐身 / 加速 / 缩小） | 写 `RoleData.NetData` 里的 `IsInvisible` + `InvisibilityPotionEndsAt` / `SpeedPotion.EndsAt` / `ShrinkPotionEndsAt`，把到期时间顶到 1e9 |
| 学生 | 一键脱困 / 自动脱困 | 走 `OnStudentReleaseMessageRequest`（正式版消息体是 u64×4 + u32 = 40 字节）；失败则清 `catcher` + `ClearMountingPos` + `ForceExitState` 本地硬解 |
| 一键 | 隔空抓最近的学生 | 写 `SkillComponent._skillTargetUnit` + 技能号 3，再远程调用 `DealArrestEffect()`，服务端不校验距离 |
| 一键 | 全班点名 | 对每个真人学生远程调用 `DealCallEffect()`（技能号 1） |
| 一键 | 捣乱值 +100 / +9999 | 远程调用 `AddTrickCount(ulong, float, bool)`（正式版多一个参数，传 false 保持原始数值） |
| 一键 | 老师胜利（房主） | 远程调用 `ClassroomManager.ClassEnd(true)` |

## 还没做（正式版新增系统，欢迎点名加）

- 无人机（`DroneComponent / PlayerDroneComponent`）、电击枪（`TaserComponent.spent`）
- 考试（`ExamPaperComponent`，服务端写卷校验较严）
- 小游戏刷分：GoldMiner / Tetris / Breakout / Snake（积分都在各自 `*Game` 类里）
- 房间规则强制（`RoomRuleDataManager`）、校车/宿舍/厕所/火锅等新场景机关


## 已知限制

- **学生赢 / 老师赢这类结算要看网络权威**：`AddTrickCount` 和 `ClassEnd` 都是按游戏原本逻辑执行的——房主进程里直接生效；客户端会正常发消息给房主，房主校验通过才生效。
- 「课堂倒计时冻结」只在本机生效（房主改最稳）。
- 「机关次数无限」是房主项，客户端改了会被房主的广播覆盖。
- Demo 版单人不能按铃上课（游戏要求 ≥2 名真人），想验证上课相关功能需要开个房间让朋友进来。
- 游戏更新后类/字段名变化会让解析失败，工具会直接报「字段解析失败」，不会乱写内存。

## 从源码构建

```powershell
# 在项目目录里运行
dotnet build -c Release
# 产物：bin\Release\最差一届修改器.exe（单文件，无依赖，x64）
```

- `src\Core\` 远程内存读写 + x64 跳板（远程函数调用）
- `src\Mono\MonoBridge.cs` 用游戏自带的 mono-2.0-bdwgc.dll 解析类、字段偏移、方法指针，并支持 `mono_runtime_invoke`
- `src\Game\GameModel.cs` 本作的字段表与作弊实现
- `src\UI\MainForm.cs` WinForms 面板
- `probe\` 命令行自检工具（打印类/字段/实例解析结果，并做一次安全的远程调用测试）

## 故障排查

- 面板一直「未连接」：游戏没启动，或游戏权限高于本工具。
- 「字段解析失败：xxx」：游戏版本变过，需要按新版本的类结构改 `GameModel.cs`。
- `startup-error.txt` 只会在启动异常时出现在 exe 旁边（正常情况下不会生成任何文件）。
- 想先确认解析对不对：跑 `probe\probe.exe`，它会把类/偏移/实例/一次安全远程调用全打出来，不改任何数据。
