using ScreenGuard.Core;
using Timer = System.Windows.Forms.Timer;

namespace BigScreenGuard;

/// <summary>
/// 锁屏画面预览：只显示锁定界面若干秒后自动退出。
/// 不装键盘钩子、不写注册表策略、不启动看门狗，用于部署前确认画面效果。
/// </summary>
public sealed class PreviewContext : ApplicationContext
{
    private readonly LockManager _locks;
    private readonly Timer _stop;
    private readonly Timer _reassert;

    public PreviewContext(GuardConfig config, int seconds)
    {
        _locks = new LockManager(config);
        _locks.Show();
        _locks.UpdateStatus(
            ScheduleEngine.DescribeCurrentPeriod(config, DateTime.Now),
            ScheduleEngine.DescribeNextEvent(config, DateTime.Now));

        _reassert = new Timer { Interval = 250 };
        _reassert.Tick += (_, _) => _locks.Reassert();
        _reassert.Start();

        _stop = new Timer { Interval = Math.Max(1, seconds) * 1000 };
        _stop.Tick += (_, _) => Exit();
        _stop.Start();
    }

    private void Exit()
    {
        try { _stop.Stop(); _stop.Dispose(); } catch { }
        try { _reassert.Stop(); _reassert.Dispose(); } catch { }
        try { _locks.Hide(); _locks.Dispose(); } catch { }
        KeyboardHook.ReleaseStuckModifiers();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Exit();
        base.Dispose(disposing);
    }
}
