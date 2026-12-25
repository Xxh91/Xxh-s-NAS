using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ScreenGuard.Core;

/// <summary>控制指令常量。</summary>
public static class Cmds
{
    public const string Lock = "lock";
    public const string Unlock = "unlock";
    public const string Toggle = "toggle";
    public const string Status = "status";
    public const string Ping = "ping";
    public const string SetSchedule = "setSchedule";
    public const string SetSettings = "setSettings";
    public const string Reload = "reload";
    public const string Shutdown = "shutdown";
    public const string RestartApp = "restartApp";
}

/// <summary>教师端 → 大屏端 的请求。</summary>
public sealed class GuardRequest
{
    public string Token { get; set; } = "";
    public string Cmd { get; set; } = Cmds.Status;

    /// <summary>下发作息表（setSchedule 时使用）。</summary>
    public Timetable? Timetable { get; set; }

    /// <summary>下发设置（setSettings 时使用，只覆盖非 null 字段）。</summary>
    public SettingsPatch? Settings { get; set; }
}

/// <summary>可远程修改的设置项，全部可空，null 表示“不改”。</summary>
public sealed class SettingsPatch
{
    public string? ScreenName { get; set; }
    public string? ControlToken { get; set; }
    public string? LockTitle { get; set; }
    public string? LockMessage { get; set; }
    public string? UnlockHint { get; set; }
    public string? FooterText { get; set; }
    public bool? AutoLockOnClassEnd { get; set; }
    public bool? AutoUnlockOnClassStart { get; set; }
    public bool? LockOutsidePeriods { get; set; }
    public bool? BlockKeyboardShortcuts { get; set; }
    public bool? EnforceSystemPolicies { get; set; }
    public bool? LockOnStartup { get; set; }
    public string? BackgroundColor { get; set; }
    public string? BackgroundColor2 { get; set; }
    public string? AccentColor { get; set; }

    public string? EmergencyHotkey { get; set; }
    public string? EmergencyPassword { get; set; }

    /// <summary>每日口令规则（整块替换）。</summary>
    public DailyPasswordRule? DailyPassword { get; set; }

    /// <summary>U 盘密钥配置（整块替换）。</summary>
    public UsbKeyConfig? UsbKey { get; set; }

    /// <summary>ClassIsland 联动配置（整块替换）。</summary>
    public ClassIslandLinkConfig? ClassIslandLink { get; set; }

    /// <summary>秘密解锁序列配置（整块替换）。</summary>
    public SecretUnlockConfig? SecretUnlock { get; set; }
}

/// <summary>大屏端状态。</summary>
public sealed class GuardStatus
{
    public string Name { get; set; } = "";
    public bool Locked { get; set; }

    /// <summary>锁屏原因：auto / manual / startup / teacher …</summary>
    public string Reason { get; set; } = "";
    public string Machine { get; set; } = "";
    public string Version { get; set; } = "";
    public string CurrentPeriod { get; set; } = "";
    public string NextEvent { get; set; } = "";
    public bool AutoLockOnClassEnd { get; set; }
    public bool TimetableEnabled { get; set; }
    public DateTime ServerTime { get; set; } = DateTime.Now;
    public string ConfigPath { get; set; } = "";

    /// <summary>今天的每日口令规则说明，例如「周五 → 6 位数字，至少含 1 个 5」。</summary>
    public string DailyPasswordInfo { get; set; } = "";

    /// <summary>U 盘密钥状态说明。</summary>
    public string UsbKeyInfo { get; set; } = "";

    /// <summary>应急解锁热键。</summary>
    public string EmergencyHotkey { get; set; } = "";

    /// <summary>ClassIsland 联动状态说明。</summary>
    public string ClassIslandInfo { get; set; } = "";

    /// <summary>秘密解锁序列状态说明。</summary>
    public string SecretUnlockInfo { get; set; } = "";

    /// <summary>
    /// 大屏当前生效的设置快照（口令类字段一律不回传，避免被网络嗅探）。
    /// 教师端「读取大屏设置」用的就是它。
    /// </summary>
    public SettingsPatch? Settings { get; set; }
}

/// <summary>大屏端 → 教师端 的应答。</summary>
public sealed class GuardResponse
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public GuardStatus? Status { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>UDP 广播发现。</summary>
public sealed class DiscoveryReply
{
    public string Magic { get; set; } = Protocol.DiscoveryReplyMagic;
    public string Kind { get; set; } = "bigscreen";
    public string Name { get; set; } = "";
    public int Port { get; set; }
    public bool Locked { get; set; }
    public string Version { get; set; } = "";
    public string Machine { get; set; } = "";
    public string Address { get; set; } = "";
}

public static class Protocol
{
    public const int DefaultControlPort = 18321;
    public const int DefaultDiscoveryPort = 18320;

    public const string DiscoveryRequestMagic = "SCREENGUARD_DISCOVER_V1";
    public const string DiscoveryReplyMagic = "SCREENGUARD_HERE_V1";

    public const string ProductVersion = "1.0.0";

    public static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public static string MachineName
    {
        get
        {
            try { return Environment.MachineName; } catch { return "PC"; }
        }
    }

    public static string LocalIPv4()
    {
        try
        {
            foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    return ip.ToString();
        }
        catch { }
        return "127.0.0.1";
    }
}
