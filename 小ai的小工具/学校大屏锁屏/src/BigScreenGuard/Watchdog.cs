using System.Diagnostics;

namespace BigScreenGuard;

/// <summary>
/// 看门狗：大屏端主进程被任务管理器结束 / 崩溃后，1 秒内把保护重新拉起来。
///
/// 主进程与看门狗互相守护：老师正常退出时会设置一个命名事件，
/// 两边收到信号后一起退出，不会出现“关不掉”的情况。
/// </summary>
public static class Watchdog
{
    public const string StopEventName = "ClassScreenGuard_Stop_v1";

    public static EventWaitHandle CreateStopEvent()
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
            return handle;
        }
        catch
        {
            return new EventWaitHandle(false, EventResetMode.ManualReset);
        }
    }

    /// <summary>看门狗进程的主体逻辑。</summary>
    public static int Run(int parentPid)
    {
        ScreenGuard.Core.AppPaths.EnsureCreated();
        ScreenGuard.Core.Log.Info("Watchdog", $"看门狗启动，守护 PID {parentPid}");

        EventWaitHandle? stopEvent = null;
        try { stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName); }
        catch { }

        var exePath = AppInfo.ExecutablePath;

        for (var i = 0; i < 24 * 60 * 60; i++) // 最多守 24 小时
        {
            if (stopEvent is not null && stopEvent.WaitOne(1000)) break;

            var alive = IsAlive(parentPid);
            if (alive) continue;

            ScreenGuard.Core.Log.Warn("Watchdog", "主进程已退出，正在重新拉起保护…");
            try
            {
                Process.Start(new ProcessStartInfo(exePath, "--relaunch")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = AppContext.BaseDirectory,
                });
            }
            catch (Exception ex)
            {
                ScreenGuard.Core.Log.Error("Watchdog", "重新拉起失败", ex);
            }
            break;
        }

        try { stopEvent?.Dispose(); } catch { }
        return 0;
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }
}
