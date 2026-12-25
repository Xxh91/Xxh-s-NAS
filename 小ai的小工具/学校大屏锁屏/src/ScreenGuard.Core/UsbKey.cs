using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenGuard.Core;

/// <summary>
/// 进程名匹配。
///
/// 为什么要单独抽出来：进程名匹配很容易写成全等，但实际软件经常有多个进程名。
/// 例如 ClassIsland 的启动器叫 <c>ClassIsland.exe</c>（它启动完就退出了），
/// 真正常驻的主进程却叫 <c>ClassIsland.Desktop.exe</c>。
/// 如果用全等匹配，就会永远认为「ClassIsland 没在运行」，联动根本不会去连接。
/// </summary>
public static class ProcessMatch
{
    /// <summary>
    /// 判断某个进程名是否符合给定的模式。
    /// 规则：忽略大小写，且允许候选名以模式开头（能匹配 ClassIsland / ClassIsland.Desktop 等）。
    /// </summary>
    public static bool NameMatches(string? candidate, string? pattern)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(pattern)) return false;

        var name = pattern.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0) return false;

        return candidate.Trim().StartsWith(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>在给定的进程名集合里找有没有匹配的。</summary>
    public static bool AnyMatches(IEnumerable<string> candidates, string? pattern) =>
        candidates.Any(c => NameMatches(c, pattern));
}

public enum UsbKeyMatch
{
    /// <summary>只认卷序列号（推荐：文件可以被拷走，卷序列号不能）。</summary>
    SerialOnly = 0,

    /// <summary>只认密钥文件。</summary>
    KeyFileOnly = 1,

    /// <summary>卷序列号或密钥文件，满足一个就算。</summary>
    SerialOrKeyFile = 2,

    /// <summary>卷序列号和密钥文件都必须满足（最严）。</summary>
    SerialAndKeyFile = 3,
}

/// <summary>
/// U 盘物理密钥：插上匹配的 U 盘 → 解锁；拔掉 → 重新锁定。
///
/// 这是本系统强度最高的一道门：学生复制不走 U 盘的卷序列号，
/// 也猜不到老师把 U 盘插在哪台机器上。
/// </summary>
public sealed class UsbKeyConfig
{
    public bool Enabled { get; set; } = false;

    public UsbKeyMatch Match { get; set; } = UsbKeyMatch.SerialOnly;

    /// <summary>允许解锁的 U 盘卷序列号（形如 1A2B-3C4D，不区分大小写）。可以登记多个。</summary>
    public List<string> VolumeSerials { get; set; } = new();

    /// <summary>密钥文件名（放在 U 盘根目录）。</summary>
    public string KeyFileName { get; set; } = "screenguard.key";

    /// <summary>密钥文件里要求的文本内容。留空 = 只要有这个文件就行。</summary>
    public string KeyFileContent { get; set; } = "";

    /// <summary>插上密钥 U 盘后自动解锁。</summary>
    public bool UnlockOnInsert { get; set; } = true;

    /// <summary>拔掉密钥 U 盘后自动重新锁定。</summary>
    public bool LockOnRemove { get; set; } = true;

    /// <summary>轮询间隔（毫秒）。太小会浪费 CPU，太大会感觉迟钝。</summary>
    public int PollIntervalMs { get; set; } = 1500;

    /// <summary>是否也把「固定磁盘」类型的分区当作候选（部分 U 盘/移动硬盘会被识别成固定磁盘）。</summary>
    public bool IncludeFixedDrives { get; set; } = false;

    public UsbKeyConfig Clone() => new()
    {
        Enabled = Enabled,
        Match = Match,
        VolumeSerials = new List<string>(VolumeSerials),
        KeyFileName = KeyFileName,
        KeyFileContent = KeyFileContent,
        UnlockOnInsert = UnlockOnInsert,
        LockOnRemove = LockOnRemove,
        PollIntervalMs = PollIntervalMs,
        IncludeFixedDrives = IncludeFixedDrives,
    };

    [JsonIgnore]
    public bool HasAnyKey => VolumeSerials.Count > 0 || !string.IsNullOrWhiteSpace(KeyFileName);
}

/// <summary>枚举可移动磁盘并读取卷序列号。</summary>
public static class UsbKeyScanner
{
    public sealed record DriveInfoItem(string Root, string Label, string Serial, bool HasKeyFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformationW(
        string rootPathName,
        StringBuilder? volumeNameBuffer, int volumeNameSize,
        out uint volumeSerialNumber,
        out uint maximumComponentLength,
        out uint fileSystemFlags,
        StringBuilder? fileSystemNameBuffer, int fileSystemNameSize);

    /// <summary>把 32 位卷序列号格式化成 1A2B-3C4D 的形式。</summary>
    public static string FormatSerial(uint serial) =>
        $"{(serial >> 16) & 0xFFFF:X4}-{serial & 0xFFFF:X4}";

    public static uint ReadSerial(string root)
    {
        try
        {
            var path = root.EndsWith('\\') ? root : root + "\\";
            if (GetVolumeInformationW(path, null, 0, out var serial, out _, out _, null, 0))
                return serial;
        }
        catch { }
        return 0;
    }

    /// <summary>枚举当前插着的可移动磁盘。</summary>
    public static List<DriveInfoItem> Enumerate(bool includeFixed = false, string keyFileName = "screenguard.key")
    {
        var list = new List<DriveInfoItem>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType == DriveType.CDRom || drive.DriveType == DriveType.NoRootDirectory) continue;
                    if (drive.DriveType == DriveType.Network) continue;

                    var isRemovable = drive.DriveType == DriveType.Removable;
                    if (!isRemovable && !(includeFixed && drive.DriveType == DriveType.Fixed)) continue;
                    if (!drive.IsReady) continue;

                    var serial = ReadSerial(drive.RootDirectory.FullName);
                    if (serial == 0) continue;

                    var hasKeyFile = false;
                    if (!string.IsNullOrWhiteSpace(keyFileName))
                    {
                        try { hasKeyFile = File.Exists(Path.Combine(drive.RootDirectory.FullName, keyFileName)); }
                        catch { }
                    }

                    string label = "";
                    try { label = drive.VolumeLabel ?? ""; } catch { }

                    list.Add(new DriveInfoItem(
                        drive.RootDirectory.FullName,
                        label,
                        FormatSerial(serial),
                        hasKeyFile));
                }
                catch
                {
                    // 单个盘符读不到就跳过，绝不能因为一个坏盘让整个监控挂掉
                }
            }
        }
        catch { }
        return list;
    }

    /// <summary>判断某个磁盘是否满足密钥配置。</summary>
    public static bool Matches(DriveInfoItem drive, UsbKeyConfig cfg, out string how)
    {
        how = "";
        if (cfg is null || !cfg.Enabled) return false;

        var serialOk = cfg.VolumeSerials.Any(s =>
            string.Equals(Normalize(s), drive.Serial, StringComparison.OrdinalIgnoreCase));

        var fileOk = false;
        if (!string.IsNullOrWhiteSpace(cfg.KeyFileName) && drive.HasKeyFile)
        {
            if (string.IsNullOrWhiteSpace(cfg.KeyFileContent))
            {
                fileOk = true;
            }
            else
            {
                try
                {
                    var text = File.ReadAllText(Path.Combine(drive.Root, cfg.KeyFileName), Encoding.UTF8).Trim();
                    fileOk = string.Equals(text, cfg.KeyFileContent.Trim(), StringComparison.Ordinal);
                }
                catch { fileOk = false; }
            }
        }

        switch (cfg.Match)
        {
            case UsbKeyMatch.SerialOnly:
                if (serialOk) { how = "卷序列号"; return true; }
                return false;

            case UsbKeyMatch.KeyFileOnly:
                if (fileOk) { how = "密钥文件"; return true; }
                return false;

            case UsbKeyMatch.SerialOrKeyFile:
                if (serialOk) { how = "卷序列号"; return true; }
                if (fileOk) { how = "密钥文件"; return true; }
                return false;

            case UsbKeyMatch.SerialAndKeyFile:
                if (serialOk && fileOk) { how = "卷序列号 + 密钥文件"; return true; }
                return false;

            default:
                return false;
        }
    }

    private static string Normalize(string serial) => (serial ?? "").Trim().ToUpperInvariant();
}
