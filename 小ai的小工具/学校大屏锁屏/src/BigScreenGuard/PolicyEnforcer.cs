using System.Security.Principal;
using Microsoft.Win32;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// 锁屏期间的“系统策略加固”。
///
/// 为什么需要它：
///   · Ctrl+Alt+Del 由内核（Winlogon）直接处理，用户态钩子拦不住，
///     所以只能把任务管理器、切换用户、注销入口关掉，让安全屏幕点不出东西来。
///   · 键盘钩子万一失效，NoWinKeys 还能再挡一层 Win 组合键。
///
/// 所有改动在解锁时都会<b>精确还原</b>：先备份原值，没有原值的键直接删除。
/// 即使进程崩溃，下次启动也会读取备份文件恢复现场。
/// </summary>
public sealed class PolicyEnforcer
{
    private const string SystemPolicyKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\System";
    private const string ExplorerPolicyKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    public sealed class Entry
    {
        public string Hive { get; set; } = "HKCU";
        public string SubKey { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Existed { get; set; }
        public int Value { get; set; }
    }

    public sealed class Backup
    {
        public DateTime SavedAt { get; set; } = DateTime.Now;
        public List<Entry> Entries { get; set; } = new();
    }

    private readonly object _gate = new();
    private List<Entry> _active = new();

    public bool Applied { get; private set; }
    public bool IsAdministrator { get; }

    public PolicyEnforcer()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            IsAdministrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { IsAdministrator = false; }
    }

    /// <summary>锁屏时调用。</summary>
    public void Apply(GuardConfig config)
    {
        if (!config.EnforceSystemPolicies || !config.Policies.Any) return;

        lock (_gate)
        {
            if (Applied) return;

            var entries = new List<Entry>();
            var targets = BuildTargets(config.Policies);

            foreach (var (hive, subKey, name) in targets)
            {
                if (hive == "HKLM" && !IsAdministrator) continue; // 非管理员写不了 HKLM，跳过
                if (!TryRead(hive, subKey, name, out var existed, out var oldValue)) continue;

                entries.Add(new Entry { Hive = hive, SubKey = subKey, Name = name, Existed = existed, Value = oldValue });
                if (!TryWrite(hive, subKey, name, 1))
                {
                    entries.RemoveAt(entries.Count - 1); // 没写成功就不该记录备份
                }
            }

            _active = entries;
            Applied = entries.Count > 0;

            if (Applied)
            {
                Json.TrySave(AppPaths.PolicyBackupFile, new Backup { Entries = entries });
                BroadcastSettingsChanged();
                Log.Info("Policy", $"已启用 {entries.Count} 项系统加固策略（管理员={IsAdministrator}）");
            }
            else
            {
                Log.Warn("Policy", "没有任何策略被成功写入（可能被组策略/权限限制）");
            }
        }
    }

    /// <summary>解锁时调用，精确还原。</summary>
    public void Restore()
    {
        lock (_gate)
        {
            if (_active.Count == 0)
            {
                Applied = false;
                return;
            }

            RestoreEntries(_active);
            _active = new List<Entry>();
            Applied = false;
            BroadcastSettingsChanged();
            Log.Info("Policy", "系统加固策略已还原");
        }
    }

    /// <summary>程序启动时调用：上一次异常退出可能留下了未还原的策略。</summary>
    public static void RecoverFromCrash()
    {
        try
        {
            if (!File.Exists(AppPaths.PolicyBackupFile)) return;
            var backup = Json.LoadOrCreate(AppPaths.PolicyBackupFile, () => new Backup());
            if (backup.Entries.Count > 0)
            {
                RestoreEntries(backup.Entries);
                Log.Warn("Policy", $"检测到上次未还原的策略，已恢复 {backup.Entries.Count} 项");
            }
            File.Delete(AppPaths.PolicyBackupFile);
        }
        catch (Exception ex)
        {
            Log.Error("Policy", "恢复策略失败", ex);
        }
    }

    /// <summary>检查当前系统里是否残留着本程序设置的策略。</summary>
    public static bool HasLeftoverPolicies() => File.Exists(AppPaths.PolicyBackupFile);

    private static void RestoreEntries(List<Entry> entries)
    {
        foreach (var e in entries)
        {
            try
            {
                using var key = OpenKey(e.Hive, e.SubKey, writable: true);
                if (key is null) continue;

                if (e.Existed) key.SetValue(e.Name, e.Value, RegistryValueKind.DWord);
                else key.DeleteValue(e.Name, throwOnMissingValue: false);
            }
            catch (Exception ex)
            {
                Log.Warn("Policy", $"还原 {e.Hive}\\{e.SubKey}\\{e.Name} 失败: {ex.Message}");
            }
        }
    }

    private static List<(string Hive, string SubKey, string Name)> BuildTargets(PolicySettings p)
    {
        var list = new List<(string, string, string)>();
        var hives = new[] { "HKCU", "HKLM" };

        foreach (var hive in hives)
        {
            if (p.DisableTaskManager) list.Add((hive, SystemPolicyKey, "DisableTaskMgr"));
            if (p.DisableLockWorkstation) list.Add((hive, SystemPolicyKey, "DisableLockWorkstation"));
            if (p.DisableChangePassword) list.Add((hive, SystemPolicyKey, "DisableChangePassword"));
            if (p.HideFastUserSwitching) list.Add((hive, SystemPolicyKey, "HideFastUserSwitching"));
            if (p.DisableWinKeys) list.Add((hive, ExplorerPolicyKey, "NoWinKeys"));
            if (p.DisableContextMenu) list.Add((hive, ExplorerPolicyKey, "NoViewContextMenu"));
        }

        // HKCU 优先：后写的 HKLM 会被组策略优先级覆盖，但先写哪个都能生效
        return list;
    }

    private static bool TryRead(string hive, string subKey, string name, out bool existed, out int value)
    {
        existed = false;
        value = 0;
        try
        {
            using var key = OpenKey(hive, subKey, writable: false);
            if (key is null) return true; // 打不开就当“不存在”，仍然尝试写入
            var raw = key.GetValue(name);
            if (raw is null) return true;
            existed = true;
            value = Convert.ToInt32(raw);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Policy", $"读取 {hive}\\{subKey}\\{name} 失败: {ex.Message}");
            return false;
        }
    }

    private static bool TryWrite(string hive, string subKey, string name, int value)
    {
        try
        {
            using var key = OpenKey(hive, subKey, writable: true);
            if (key is null) return false;
            key.SetValue(name, value, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Policy", $"写入 {hive}\\{subKey}\\{name} 失败: {ex.Message}");
            return false;
        }
    }

    private static RegistryKey? OpenKey(string hive, string subKey, bool writable)
    {
        if (hive == "HKLM")
            return writable
                ? Registry.LocalMachine.CreateSubKey(subKey)
                : Registry.LocalMachine.OpenSubKey(subKey, false);

        // HKCU 在只读时绝不创建键，避免留下空壳（写入时才 CreateSubKey）
        return writable
            ? Registry.CurrentUser.CreateSubKey(subKey)
            : Registry.CurrentUser.OpenSubKey(subKey, false);
    }

    /// <summary>通知资源管理器立即重新读取策略，否则注册表改了也不生效。</summary>
    private static void BroadcastSettingsChanged()
    {
        try
        {
            // WM_SETTINGCHANGE
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "Policy", 0x0002, 2000, out _);
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);
}
