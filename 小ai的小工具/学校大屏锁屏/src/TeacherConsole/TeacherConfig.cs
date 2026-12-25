using ScreenGuard.Core;

namespace TeacherConsole;

/// <summary>教师端本地配置（存在 %ProgramData%\ClassScreenGuard\teacher.json）。</summary>
public sealed class TeacherConfig
{
    /// <summary>控制口令，必须与大屏端一致。</summary>
    public string ControlToken { get; set; } = "";

    public int DiscoveryPort { get; set; } = Protocol.DefaultDiscoveryPort;
    public int ControlPort { get; set; } = Protocol.DefaultControlPort;

    /// <summary>手动添加的大屏（自动发现失败时使用），格式 "192.168.1.23" 或 "192.168.1.23:18321"。</summary>
    public List<string> ManualDevices { get; set; } = new();

    /// <summary>本地编辑好的作息表 / 设置，用于向大屏下发。</summary>
    public Timetable Timetable { get; set; } = new();

    /// <summary>
    /// 要下发给大屏的设置。
    ///
    /// ⚠ 这里有个容易踩的坑：<see cref="SettingsPatch"/> 里凡是 <c>null</c> 的字段，
    /// 下发给大屏时会被**整个省略**，大屏端收到 null 就保持原样不动。
    ///
    /// 所以「每日口令 / U 盘密钥 / ClassIsland 联动」这三块**默认必须是 null**，
    /// 表示"我在教师端没配过，别动大屏上的"。
    /// 如果给它们预填一个空对象（比如 new UsbKeyConfig()），老师只要点一次
    /// 「下发」——哪怕只是发课表——就会把大屏上登记好的 U 盘密钥、
    /// 自定义的每日口令规则整个覆盖掉。
    ///
    /// 什么时候会变成非 null：
    ///   · 老师在「解锁方式设置」里点过确定（会填上他配置的内容）
    ///   · 点过「读取大屏设置」（会把大屏当前的配置拉回来）
    /// 这两种情况都是"我确实要管这一块"，下发就是对的。
    /// </summary>
    public SettingsPatch Settings { get; set; } = new()
    {
        AutoLockOnClassEnd = true,
        AutoUnlockOnClassStart = false,
        LockOutsidePeriods = false,
        BlockKeyboardShortcuts = true,
        EnforceSystemPolicies = true,
        LockOnStartup = true,
        EmergencyHotkey = "Ctrl+Shift+Alt+Win+M",

        // 以下三项刻意保持 null = 不下发、不动大屏上的现有配置
        DailyPassword = null,
        UsbKey = null,
        ClassIslandLink = null,
    };

    /// <summary>窗口位置记忆。</summary>
    public int WindowWidth { get; set; } = 1180;
    public int WindowHeight { get; set; } = 720;
}
