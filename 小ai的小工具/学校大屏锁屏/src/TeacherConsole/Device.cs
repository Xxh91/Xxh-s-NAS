using ScreenGuard.Core;

namespace TeacherConsole;

/// <summary>教师端列表里的一台大屏。</summary>
public sealed class Device
{
    /// <summary>
    /// 稳定标识。有计算机名时用 <c>m:计算机名:端口</c>，
    /// 这样同一台大屏插了多张网卡、从不同源地址回应时也只会有一条记录；
    /// 还没探测到计算机名的手动条目用 <c>a:IP:端口</c>。
    /// </summary>
    public string Id { get; set; } = "";

    public string Address { get; set; } = "";
    public int Port { get; set; } = Protocol.DefaultControlPort;
    public string Name { get; set; } = "(未知)";
    public string Machine { get; set; } = "";
    public string Version { get; set; } = "";
    public bool Locked { get; set; }
    public bool Online { get; set; }
    public bool Manual { get; set; }
    public string CurrentPeriod { get; set; } = "";
    public string NextEvent { get; set; } = "";
    public string Reason { get; set; } = "";
    public string LastError { get; set; } = "";
    public string DailyPasswordInfo { get; set; } = "";
    public string UsbKeyInfo { get; set; } = "";
    public string EmergencyHotkey { get; set; } = "";
    public SettingsPatch? Settings { get; set; }
    public DateTime LastSeen { get; set; } = DateTime.MinValue;

    public string Key => Id.Length > 0 ? Id : $"{Address}:{Port}";
    public string Endpoint => $"{Address}:{Port}";

    public string StateText => !Online
        ? (string.IsNullOrEmpty(LastError) ? "离线" : "离线：" + LastError)
        : Locked ? "已锁定" : "已解锁";

    public void Apply(GuardResponse response)
    {
        if (!response.Ok)
        {
            Online = false;
            LastError = response.Error ?? "未知错误";
            return;
        }

        if (response.Status is { } s)
        {
            Name = s.Name;
            Locked = s.Locked;
            Machine = s.Machine;
            Version = s.Version;
            CurrentPeriod = s.CurrentPeriod;
            NextEvent = s.NextEvent;
            Reason = s.Reason;
            DailyPasswordInfo = s.DailyPasswordInfo;
            UsbKeyInfo = s.UsbKeyInfo;
            EmergencyHotkey = s.EmergencyHotkey;
            if (s.Settings is not null) Settings = s.Settings;
        }

        Online = true;
        LastError = "";
        LastSeen = DateTime.Now;
    }
}
