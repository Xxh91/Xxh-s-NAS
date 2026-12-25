using System.Diagnostics;
using System.Security.Principal;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// 防火墙放行规则。
///
/// 大屏端要监听 TCP/UDP 端口供教师端连接，Windows 防火墙默认会拦截并弹出
/// “Windows 安全中心”提示。如果老师没留意点了“取消”，教师端就永远连不上大屏。
/// 这里用 netsh 显式加两条入站放行规则，一劳永逸。
/// </summary>
public static class FirewallHelper
{
    private const string TcpRuleName = "ClassScreenGuard Control (TCP)";
    private const string UdpRuleName = "ClassScreenGuard Discovery (UDP)";

    public static bool IsAdministrator
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    public static string BuildCommands(int tcpPort, int udpPort) =>
        $"netsh advfirewall firewall delete rule name=\"{TcpRuleName}\" >nul 2>&1 & " +
        $"netsh advfirewall firewall delete rule name=\"{UdpRuleName}\" >nul 2>&1 & " +
        $"netsh advfirewall firewall add rule name=\"{TcpRuleName}\" dir=in action=allow protocol=TCP localport={tcpPort} profile=any & " +
        $"netsh advfirewall firewall add rule name=\"{UdpRuleName}\" dir=in action=allow protocol=UDP localport={udpPort} profile=any";

    /// <summary>添加放行规则。非管理员时会弹出 UAC 提权窗口。</summary>
    public static bool AddRules(int tcpPort, int udpPort)
    {
        var commands = BuildCommands(tcpPort, udpPort);
        try
        {
            if (IsAdministrator)
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c " + commands)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var p = Process.Start(psi);
                p?.WaitForExit(20000);
                var ok = p?.ExitCode == 0;
                Log.Info("Firewall", ok ? "已写入防火墙放行规则" : $"防火墙规则写入返回码 {p?.ExitCode}");
                return ok;
            }

            // 需要提权：UAC 弹窗只出现这一次
            var psiElevated = new ProcessStartInfo("cmd.exe", "/c " + commands)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var proc = Process.Start(psiElevated);
            proc?.WaitForExit(60000);
            Log.Info("Firewall", "已通过提权写入防火墙放行规则");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Firewall", "写入防火墙规则失败（可能用户取消了 UAC）: " + ex.Message);
            return false;
        }
    }

    public static bool RemoveRules()
    {
        var commands =
            $"netsh advfirewall firewall delete rule name=\"{TcpRuleName}\" & " +
            $"netsh advfirewall firewall delete rule name=\"{UdpRuleName}\"";
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c " + commands)
            {
                UseShellExecute = true,
                Verb = IsAdministrator ? "" : "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(30000);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Firewall", "删除防火墙规则失败: " + ex.Message);
            return false;
        }
    }
}
