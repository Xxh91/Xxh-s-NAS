using System.Runtime.InteropServices;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>管理所有显示器上的锁定窗口，并持续把它们按在最前面。</summary>
public sealed class LockManager : IDisposable
{
    private const int SW_RESTORE = 9;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private readonly List<LockWindow> _windows = new();
    private GuardConfig _config;
    private string _screenSignature = "";
    private DateTime _lastFullCheck = DateTime.MinValue;
    private bool _disposed;

    public LockManager(GuardConfig config) => _config = config;

    public bool IsShown { get; private set; }
    public IReadOnlyList<LockWindow> Windows => _windows;

    public void UpdateConfig(GuardConfig config)
    {
        _config = config;
        foreach (var w in _windows) w.UpdateStatusText("", "");
    }

    public void Show()
    {
        if (_disposed) return;
        EnsureWindows();
        foreach (var w in _windows)
        {
            if (!w.Visible) w.Show();
            if (w.WindowState != FormWindowState.Normal) w.WindowState = FormWindowState.Normal;
        }
        IsShown = true;
        Reassert(forceActivate: true);
    }

    public void Hide()
    {
        IsShown = false;
        foreach (var w in _windows)
        {
            try
            {
                w.AllowClose = true;
                w.Hide();
            }
            catch { }
        }
        KeyboardHook.ReleaseStuckModifiers();
    }

    public void UpdateStatus(string period, string nextEvent)
    {
        foreach (var w in _windows) w.UpdateStatusText(period, nextEvent);
    }

    private void EnsureWindows()
    {
        var screens = Screen.AllScreens;

        // 快速路径：显示器数量没变就不用每次做字符串拼接比较
        if (_windows.Count == screens.Length && _windows.Count > 0 && _screenSignature.Length > 0 &&
            DateTime.UtcNow - _lastFullCheck < TimeSpan.FromSeconds(3))
        {
            return;
        }

        _lastFullCheck = DateTime.UtcNow;
        var signature = string.Join("|", screens.Select(s => $"{s.DeviceName}:{s.Bounds}"));

        if (_windows.Count > 0 && signature == _screenSignature)
        {
            for (var i = 0; i < _windows.Count && i < screens.Length; i++)
                _windows[i].SetScreen(screens[i], screens[i].Primary || i == 0);
            return;
        }

        DestroyWindows();
        _screenSignature = signature;

        foreach (var screen in screens)
        {
            var w = new LockWindow(_config, screen, screen.Primary);
            _windows.Add(w);
        }

        Log.Info("Lock", $"已为 {_windows.Count} 块显示器创建锁定窗口，签名 {signature}");
    }

    /// <summary>
    /// 周期性把锁定窗口重新压到最前。
    /// 这是“推不出锁定界面”的最后一道保险：即使某个窗口短暂失去置顶，也会在 250ms 内回来。
    /// </summary>
    public void Reassert(bool forceActivate = false)
    {
        if (_disposed || !IsShown || _windows.Count == 0) return;

        EnsureWindows();

        var foreground = GetForegroundWindow();
        var anyOwned = false;
        LockWindow? primary = null;

        foreach (var w in _windows)
        {
            if (w.IsDisposed) continue;
            var handle = w.Handle;
            if (handle == IntPtr.Zero) continue;

            if (w.WindowState != FormWindowState.Normal) w.WindowState = FormWindowState.Normal;
            if (!IsWindowVisible(handle) && w.Visible) ShowWindow(handle, SW_RESTORE);

            SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);

            if (w.TargetScreen.Primary) primary = w;
            if (handle == foreground) anyOwned = true;
        }

        primary ??= _windows[0];

        if ((!anyOwned || forceActivate) && !primary.IsDisposed && primary.Handle != IntPtr.Zero)
        {
            try
            {
                SetForegroundWindow(primary.Handle);
                SetWindowPos(primary.Handle, HWND_TOPMOST, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            catch { }
        }
    }

    private void DestroyWindows()
    {
        foreach (var w in _windows)
        {
            try
            {
                w.AllowClose = true;
                w.Hide();
                w.Close();
                w.Dispose();
            }
            catch { }
        }
        _windows.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DestroyWindows();
        _config = null!;
    }
}
