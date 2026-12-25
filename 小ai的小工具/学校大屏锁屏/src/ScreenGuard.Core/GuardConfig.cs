using System.Text.Json.Serialization;

namespace ScreenGuard.Core;

/// <summary>锁屏期间写入的系统策略（防止学生用任务管理器 / 注销 / 桌面右键绕过）。</summary>
public sealed class PolicySettings
{
    /// <summary>禁用任务管理器。</summary>
    public bool DisableTaskManager { get; set; } = true;

    /// <summary>禁用 Win+L 锁屏（防止锁屏后走别的入口）。</summary>
    public bool DisableLockWorkstation { get; set; } = true;

    /// <summary>禁用修改密码。</summary>
    public bool DisableChangePassword { get; set; } = true;

    /// <summary>隐藏快速用户切换。</summary>
    public bool HideFastUserSwitching { get; set; } = true;

    /// <summary>禁用 Windows 徽标键的所有组合（Win+D / Win+R / Win+E …）。</summary>
    public bool DisableWinKeys { get; set; } = true;

    /// <summary>禁用桌面/资源管理器的右键菜单（防止“显示设置”“个性化”）。</summary>
    public bool DisableContextMenu { get; set; } = true;

    [JsonIgnore]
    public bool Any =>
        DisableTaskManager || DisableLockWorkstation || DisableChangePassword ||
        HideFastUserSwitching || DisableWinKeys || DisableContextMenu;
}

/// <summary>
/// 与 ClassIsland（教室大屏常用的开源课表工具）联动。
///
/// ClassIsland 官方提供 IPC 跨进程接口，内置四个事件：
///   onClass                  上课
///   onBreakingTime           课间休息
///   onAfterSchool            放学
///   currentTimeStateChanged  时间点状态变化
///
/// 开了联动之后，「上课解锁、下课锁屏」用的是 ClassIsland 自己的课表，
/// 老师临时调课、临时换课，锁定行为会跟着一起变，比我们本地的作息表更准。
/// </summary>
public sealed class ClassIslandLinkConfig
{
    /// <summary>是否启用 ClassIsland 联动。</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>收到「上课」事件时自动解锁。</summary>
    public bool UnlockOnClass { get; set; } = true;

    /// <summary>收到「课间休息」事件时自动锁定。</summary>
    public bool LockOnBreakingTime { get; set; } = true;

    /// <summary>收到「放学」事件时自动锁定。</summary>
    public bool LockOnAfterSchool { get; set; } = true;

    /// <summary>
    /// 联动已连接时，停用本机的作息表调度（避免两套规则打架）。
    /// ClassIsland 说了算，本机作息表只作为连不上时的备份。
    /// </summary>
    public bool SuspendOwnTimetable { get; set; } = true;

    /// <summary>连不上 ClassIsland 时，回退到本机的作息表。</summary>
    public bool FallbackToOwnTimetable { get; set; } = true;

    /// <summary>断线后的重连间隔（毫秒）。</summary>
    public int ReconnectIntervalMs { get; set; } = 5000;

    /// <summary>ClassIsland 的进程名（不含 .exe），用来判断它有没有在运行。</summary>
    public string ProcessName { get; set; } = "ClassIsland";

    public ClassIslandLinkConfig Clone() => new()
    {
        Enabled = Enabled,
        UnlockOnClass = UnlockOnClass,
        LockOnBreakingTime = LockOnBreakingTime,
        LockOnAfterSchool = LockOnAfterSchool,
        SuspendOwnTimetable = SuspendOwnTimetable,
        FallbackToOwnTimetable = FallbackToOwnTimetable,
        ReconnectIntervalMs = ReconnectIntervalMs,
        ProcessName = ProcessName,
    };
}

/// <summary>大屏端（学生机）配置。</summary>
public sealed class GuardConfig
{
    /// <summary>大屏名称，教师端列表中显示的就是它。建议写成“高三(1)班”。</summary>
    public string ScreenName { get; set; } = "教室大屏";

    /// <summary>TCP 控制端口。</summary>
    public int ControlPort { get; set; } = Protocol.DefaultControlPort;

    /// <summary>UDP 自动发现端口。</summary>
    public int DiscoveryPort { get; set; } = Protocol.DefaultDiscoveryPort;

    /// <summary>控制口令。教师端必须填写相同口令才能锁定/解锁。首次运行自动生成。</summary>
    public string ControlToken { get; set; } = "";

    /// <summary>启动即锁屏（配合开机自启，学生开机后无法使用）。</summary>
    public bool LockOnStartup { get; set; } = true;

    /// <summary>下课自动锁屏。</summary>
    public bool AutoLockOnClassEnd { get; set; } = true;

    /// <summary>上课自动解锁。默认关闭：下课锁上后由老师用教师端解锁。</summary>
    public bool AutoUnlockOnClassStart { get; set; } = false;

    /// <summary>严格模式：只要不在上课时间段内就保持锁定（重启后依然生效）。开启后老师手动解锁会受“临时解锁时长”限制。</summary>
    public bool LockOutsidePeriods { get; set; } = false;

    /// <summary>严格模式下，老师手动解锁可维持的分钟数。</summary>
    public int ManualUnlockGraceMinutes { get; set; } = 15;

    /// <summary>拦截键盘快捷键（Win+D / Alt+Tab / Alt+F4 / Ctrl+Esc / F11 …）。</summary>
    public bool BlockKeyboardShortcuts { get; set; } = true;

    /// <summary>锁屏期间写入系统策略加固。解锁后自动还原。</summary>
    public bool EnforceSystemPolicies { get; set; } = true;

    /// <summary>锁屏时隐藏鼠标指针。</summary>
    public bool HideCursor { get; set; } = true;

    /// <summary>看门狗：进程被结束或异常退出后自动重启并重新锁屏。</summary>
    public bool EnableWatchdog { get; set; } = true;

    /// <summary>允许在大屏上用紧急热键 + 口令解锁（默认 Ctrl+Shift+Alt+Win+M）。</summary>
    public string EmergencyHotkey { get; set; } = "Ctrl+Shift+Alt+Win+M";

    /// <summary>紧急解锁口令。留空则使用 ControlToken。</summary>
    public string EmergencyPassword { get; set; } = "";

    /// <summary>按星期变化的每日口令规则。</summary>
    public DailyPasswordRule DailyPassword { get; set; } = new();

    /// <summary>U 盘物理密钥：插上解锁、拔掉重锁。</summary>
    public UsbKeyConfig UsbKey { get; set; } = new();

    /// <summary>与 ClassIsland 课表工具的联动。</summary>
    public ClassIslandLinkConfig ClassIslandLink { get; set; } = new();

    /// <summary>秘密解锁序列（上上下下左左右右）—— 老师用的兜底后门。</summary>
    public SecretUnlockConfig SecretUnlock { get; set; } = new();

    // ---- 锁屏界面文案 ----

    public string LockTitle { get; set; } = "屏幕已锁定";

    public string LockMessage { get; set; } = "现在是下课时间，为了下一节课的正常使用，\r\n大屏已自动锁定。";

    public string UnlockHint { get; set; } = "请任课教师使用【教师端】解锁";

    public string FooterText { get; set; } = "教室大屏防误用系统";

    /// <summary>背景主色（#RRGGBB）。</summary>
    public string BackgroundColor { get; set; } = "#0B1B2B";

    /// <summary>背景副色，用于渐变。</summary>
    public string BackgroundColor2 { get; set; } = "#123A5A";

    public string AccentColor { get; set; } = "#4FC3F7";

    // ---- 子配置 ----

    public Timetable Timetable { get; set; } = new();

    public PolicySettings Policies { get; set; } = new();

    [JsonIgnore]
    public string EffectiveEmergencyPassword =>
        string.IsNullOrWhiteSpace(EmergencyPassword) ? ControlToken : EmergencyPassword;

    public static GuardConfig CreateDefault()
    {
        var cfg = new GuardConfig
        {
            ControlToken = Token.NewSecret(),
            Timetable = new Timetable
            {
                Weekdays = new List<int> { 1, 2, 3, 4, 5 },
                Periods = new List<Period>
                {
                    new() { Name = "第 1 节", Start = "08:00", End = "08:45" },
                    new() { Name = "第 2 节", Start = "08:55", End = "09:40" },
                    new() { Name = "第 3 节", Start = "10:00", End = "10:45" },
                    new() { Name = "第 4 节", Start = "10:55", End = "11:40" },
                    new() { Name = "第 5 节", Start = "14:00", End = "14:45" },
                    new() { Name = "第 6 节", Start = "14:55", End = "15:40" },
                    new() { Name = "第 7 节", Start = "16:00", End = "16:45" },
                    new() { Name = "第 8 节", Start = "16:55", End = "17:40" },
                },
            },
        };
        return cfg;
    }

    public GuardConfig Clone() => Json.FromJson<GuardConfig>(Json.ToJson(this)) ?? new GuardConfig();

    /// <summary>
    /// 校验一条解锁口令（锁屏界面上的验证框用）。
    /// 通过条件：命中「每日口令规则」 或 命中固定的应急口令/控制口令。
    /// </summary>
    public bool CheckUnlockPassword(string? input, DateTime now, out string why)
    {
        why = "";

        if (DailyPasswordRules.IsValid(input, now, DailyPassword, out var dailyReason))
        {
            why = "每日口令";
            return true;
        }

        if (Token.Matches(EffectiveEmergencyPassword, input))
        {
            why = "固定口令";
            return true;
        }

        why = dailyReason;
        return false;
    }
}
