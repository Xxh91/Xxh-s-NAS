using System;
using System.Runtime.InteropServices;

namespace WceTrainer
{
    /// <summary>
    /// 桌面层面的小工具：游戏用 Cursor.lockState = Locked（本质是 ClipCursor + 隐藏光标）抓住鼠标时，
    /// 从外部进程调 ClipCursor(NULL) 可以把「鼠标被限制在游戏窗口内」这个系统级裁剪矩形解掉。
    /// </summary>
    internal static class Desktop
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ClipCursor(IntPtr rect);

        [DllImport("user32.dll")]
        private static extern int ShowCursor(bool show);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);

        /// <summary>解除鼠标裁剪（相当于系统层面把光标放出游戏窗口）。</summary>
        public static bool ReleaseClip()
        {
            try { return ClipCursor(IntPtr.Zero); } catch { return false; }
        }

        /// <summary>顺便把光标显示出来（游戏可能把 ShowCursor 计数压到负数）。</summary>
        public static void ShowMouse()
        {
            try { for (int i = 0; i < 4; i++) ShowCursor(true); } catch { }
        }

        public static bool ForegroundBelongsTo(int processId)
        {
            try
            {
                int pid;
                GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                return pid == processId;
            }
            catch { return false; }
        }
    }
}
