using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// 全局低级键盘钩子（WH_KEYBOARD_LL）。
///
/// 这是“按了 Win+D 也退不出锁定界面”的关键：
/// 钩子回调发生在系统把按键分发给 Shell(explorer) 之前，
/// 只要在回调里返回 1，Explorer 就永远收不到 Win 键，
/// Win+D / Win+E / Win+R / Win+Tab 全部失效。
///
/// 注意：Ctrl+Alt+Del 由内核直接处理，任何用户态钩子都无法拦截，
/// 必须靠系统策略 + 立即回锁来兜底（见 PolicyEnforcer / GuardEngine）。
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int VK_TAB = 0x09;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;
    private const int VK_F4 = 0x73;
    private const int VK_F11 = 0x7A;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_APPS = 0x5D;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private readonly LowLevelKeyboardProc _proc; // 必须保持引用，否则会被 GC 回收导致钩子失效
    private IntPtr _hook = IntPtr.Zero;
    private readonly int _hookThreadId;

    /// <summary>
    /// 我们自己追踪 Win 键的按下状态。
    ///
    /// 为什么不能只靠 GetAsyncKeyState：
    /// Win 键的按下事件被我们在钩子里吞掉了，异步键状态未必会置位，
    /// 而应急热键 Ctrl+Shift+Alt+Win+M 又必须能识别出 Win 是按下的。
    /// 所以在回调里自己记一份，最可靠。
    /// </summary>
    private volatile bool _winDown;

    /// <summary>是否处于拦截状态。false 时钩子仍在（用于紧急热键），但所有按键放行。</summary>
    public bool Blocking { get; set; }

    /// <summary>是否允许紧急解锁热键。</summary>
    public bool EmergencyEnabled { get; set; }

    /// <summary>紧急热键的键码（0 表示未配置）。</summary>
    public int EmergencyVirtualKey { get; set; }

    /// <summary>紧急热键要求按下的修饰键。</summary>
    public HotkeyModifiers EmergencyModifiers { get; set; }

    /// <summary>钩子是否已成功安装。</summary>
    public bool Installed => _hook != IntPtr.Zero;

    /// <summary>被拦截的按键次数（仅统计，避免在回调里做耗时 IO）。</summary>
    public long BlockedCount;

    /// <summary>在 UI 线程触发（回调本身运行在安装钩子的线程，即 UI 线程）。</summary>
    public event Action? EmergencyHotkeyPressed;

    /// <summary>在 UI 线程触发。</summary>
    public event Action<string>? PanicKeysPressed;

    /// <summary>秘密解锁序列（上上下下左左右右）被按对时触发。只在锁定期间生效。</summary>
    public event Action? SecretUnlocked;

    // ---- 秘密解锁序列 ----

    private SecretSequenceMatcher? _secretMatcher;
    private SecretUnlockConfig _secretConfig = new();

    /// <summary>是否启用秘密解锁序列。由 GuardEngine 在锁定时打开、解锁时关掉。</summary>
    public bool SecretEnabled { get; set; }

    /// <summary>装载/更新秘密解锁序列配置。注意：绝不在这里动 Locking 状态。</summary>
    public void ConfigureSecret(SecretUnlockConfig? config)
    {
        _secretConfig = config?.Clone() ?? new SecretUnlockConfig();
        var pattern = _secretConfig.ParsePattern();
        _secretMatcher = _secretConfig.IsUsable ? new SecretSequenceMatcher(pattern) : null;
        if (_secretMatcher is null) SecretEnabled = false;
    }

    /// <summary>修饰键（Ctrl/Alt/Shift/Win 及其左右版本）。这些键不进序列窗口。</summary>
    private static bool IsModifierKey(int vk) =>
        vk is 0x10 or 0x11 or 0x12          // Shift / Ctrl / Alt
           or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5  // 左右版本
           or VK_LWIN or VK_RWIN;

    private bool SecretModifiersSatisfied()
    {
        if (_secretConfig.RequireCtrl && !Down(VK_CONTROL)) return false;
        if (_secretConfig.RequireAlt && !Down(VK_MENU)) return false;
        if (_secretConfig.RequireShift && !Down(VK_SHIFT)) return false;
        return true;
    }

    public KeyboardHook()
    {
        _proc = Callback;
        _hookThreadId = Environment.CurrentManagedThreadId;
    }

    public bool Install()
    {
        if (_hook != IntPtr.Zero) return true;
        try
        {
            var module = GetModuleHandleW(null);
            _hook = SetWindowsHookExW(WH_KEYBOARD_LL, _proc, module, 0);
            if (_hook == IntPtr.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                ScreenGuard.Core.Log.Error("Hook", $"安装键盘钩子失败，Win32 错误码 {err}");
                return false;
            }
            ScreenGuard.Core.Log.Info("Hook", "全局键盘钩子已安装");
            ReleaseStuckModifiers();
            return true;
        }
        catch (Exception ex)
        {
            ScreenGuard.Core.Log.Error("Hook", "安装键盘钩子异常", ex);
            return false;
        }
    }

    public void Uninstall()
    {
        if (_hook == IntPtr.Zero) return;
        try { UnhookWindowsHookEx(_hook); } catch { }
        _hook = IntPtr.Zero;
        ScreenGuard.Core.Log.Info("Hook", "全局键盘钩子已卸载");
    }

    /// <summary>钩子被系统摘掉（回调超时等）后重新装上。</summary>
    public void EnsureInstalled()
    {
        if (_hook == IntPtr.Zero) Install();
    }

    /// <summary>把可能卡住的 Win / Alt 键“松开”，避免解除锁定后开始菜单自己弹出来。</summary>
    public static void ReleaseStuckModifiers()
    {
        const uint KEYEVENTF_KEYUP = 0x0002;
        foreach (var vk in new byte[] { VK_LWIN, VK_RWIN, VK_MENU, VK_CONTROL, VK_SHIFT })
        {
            try { keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero); } catch { }
        }
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // 回调必须极快：这里只做位运算和 GetAsyncKeyState，绝不做 IO / 打日志。
        if (nCode < 0) return CallNextHookEx(_hook, nCode, wParam, lParam);

        try
        {
            var msg = wParam.ToInt32();
            var isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            var isUp = msg is WM_KEYUP or WM_SYSKEYUP;
            if (!isDown && !isUp) return CallNextHookEx(_hook, nCode, wParam, lParam);

            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var vk = (int)data.vkCode;

            // ---- 先记录 Win 键状态（即使它会被我们吞掉） ----
            if (vk is VK_LWIN or VK_RWIN) _winDown = isDown;

            // ---- 秘密解锁序列（上上下下左左右右）----
            // 只在锁定期间启用。修饰键不喂进窗口（按住的 Ctrl 会连发，会把序列冲乱）。
            if (SecretEnabled && _secretMatcher is not null && isDown && !IsModifierKey(vk))
            {
                if (SecretModifiersSatisfied())
                {
                    if (_secretMatcher.Feed(vk, DateTime.UtcNow, _secretConfig.TimeoutMs))
                    {
                        // 同样绝不能在这里做耗时操作，交给 GuardEngine 异步处理
                        try { SecretUnlocked?.Invoke(); } catch { }
                        return (IntPtr)1;
                    }
                }
                else
                {
                    _secretMatcher.Reset(); // 没按住要求的修饰键，序列作废
                }
            }

            // ---- 紧急解锁热键优先判断 ----
            if (EmergencyEnabled && isDown && EmergencyVirtualKey != 0 && vk == EmergencyVirtualKey &&
                ModifiersDown(EmergencyModifiers))
            {
                Interlocked.Increment(ref _panic);
                // 注意：这里绝不能同步执行任何耗时操作（包括弹窗）。
                // 钩子回调被阻塞超过系统阈值，Windows 会直接把钩子摘掉，
                // 那锁定界面就形同虚设了。交给 GuardEngine 用 BeginInvoke 异步处理。
                try { EmergencyHotkeyPressed?.Invoke(); } catch { }
                return (IntPtr)1; // 吞掉，避免这个字母被送到别的窗口
            }

            // ---- 紧急“解卡”组合键：Ctrl+Alt+Shift+F12，防止钩子异常导致键盘全废 ----
            if (isDown && vk == 0x7B /*F12*/ && ModifiersDown(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift))
            {
                try { PanicKeysPressed?.Invoke("Ctrl+Alt+Shift+F12"); } catch { }
                return (IntPtr)1;
            }

            if (!Blocking) return CallNextHookEx(_hook, nCode, wParam, lParam);

            if (ShouldBlock(vk))
            {
                Interlocked.Increment(ref BlockedCount);
                return (IntPtr)1;
            }
        }
        catch
        {
            // 任何异常都放行，绝不能让钩子把整台电脑的键盘卡死。
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private long _panic;

    public long EmergencyHotkeyCount => Interlocked.Read(ref _panic);

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private bool ModifiersDown(HotkeyModifiers mods)
    {
        if (mods.HasFlag(HotkeyModifiers.Ctrl) && !Down(VK_CONTROL)) return false;
        if (mods.HasFlag(HotkeyModifiers.Alt) && !Down(VK_MENU)) return false;
        if (mods.HasFlag(HotkeyModifiers.Shift) && !Down(VK_SHIFT)) return false;
        // Win 用自己记录的状态兜底：它的按下事件被我们吞了，异步键状态不可靠
        if (mods.HasFlag(HotkeyModifiers.Win) && !_winDown && !Down(VK_LWIN) && !Down(VK_RWIN)) return false;
        return true;
    }

    private static bool ShouldBlock(int vk)
    {
        // 1) Windows 徽标键：直接掐断源头，Win+D / Win+E / Win+R / Win+Tab / Win+L 全部失效。
        if (vk is VK_LWIN or VK_RWIN) return true;

        // 2) 菜单键（键盘右侧右键菜单键）
        if (vk == VK_APPS) return true;

        var alt = Down(VK_MENU);
        var ctrl = Down(VK_CONTROL);
        var shift = Down(VK_SHIFT);

        switch (vk)
        {
            // Alt+Tab 切换窗口 / Ctrl+Tab
            case VK_TAB:
                return alt || ctrl;

            // Alt+Esc 轮换窗口、Ctrl+Esc 开始菜单、Ctrl+Shift+Esc 任务管理器
            case VK_ESCAPE:
                return alt || ctrl || shift;

            // Alt+F4 关闭窗口
            case VK_F4:
                return alt;

            // Alt+Space 窗口系统菜单（可以“最小化”）
            case VK_SPACE:
                return alt;

            // F11 全屏切换
            case VK_F11:
                return true;
        }

        return false;
    }

    public void Dispose() => Uninstall();
}
