using Microsoft.Win32;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>开机自启动（写入当前用户的 Run 键，不需要管理员权限）。</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ClassScreenGuard";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) is string s && s.Length > 0;
            }
            catch { return false; }
        }
    }

    public static bool Enable()
    {
        try
        {
            var exe = AppInfo.ExecutablePath;
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (key is null) return false;
            key.SetValue(ValueName, $"\"{exe}\"", RegistryValueKind.String);
            Log.Info("AutoStart", "已设置开机自启：" + exe);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("AutoStart", "设置开机自启失败", ex);
            return false;
        }
    }

    public static bool Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            Log.Info("AutoStart", "已取消开机自启");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("AutoStart", "取消开机自启失败", ex);
            return false;
        }
    }
}
