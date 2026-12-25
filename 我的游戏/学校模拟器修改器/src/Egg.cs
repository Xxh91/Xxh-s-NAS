// Egg.cs - 彩蛋（恶作剧）模块 v2
// 完全独立于修改器主流程；改动游戏文件的代码不依赖这里。
//
// 演出流程：
//   隐藏热区 → 「★ 彩蛋」→ 提示窗（关不掉）→ 确认
//     → 资源管理器窗口风暴（同时最多 20 个，关一个补一个）
//     → 15 秒后 故障转场 → 假蓝屏（进度 0→100 + 抖动 + 噪点 + 二维码）
//     → 假重启 → 假关机 → 淡出收场
//
// 出口：Ctrl+左键 / A→S→D / 连按三次 Esc / 2 分钟兜底 / 任务管理器
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SchoolSimTrainer
{
    /// <summary>资源管理器窗口的枚举 / 置顶 / 关闭。</summary>
    internal static class Egg
    {
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] private static extern bool GetClassName(IntPtr hWnd, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);

        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        private const uint WM_CLOSE = 0x0010;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;

        private static string[] _paths;

        /// <summary>当前所有资源管理器文件夹窗口。</summary>
        public static List<IntPtr> Folders()
        {
            List<IntPtr> r = new List<IntPtr>();
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    StringBuilder sb = new StringBuilder(96);
                    GetClassName(h, sb, 96);
                    if (sb.ToString() == "CabinetWClass") r.Add(h);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return r;
        }

        /// <summary>关掉"彩蛋开始之后才出现"的文件夹窗口（用户原本开的窗口不动）。</summary>
        public static int CloseNewFolders(List<IntPtr> before)
        {
            int n = 0;
            List<IntPtr> now = Folders();
            for (int i = 0; i < now.Count; i++)
            {
                if (before.Contains(now[i])) continue;
                try { if (PostMessage(now[i], WM_CLOSE, IntPtr.Zero, IntPtr.Zero)) n++; }
                catch { }
            }
            return n;
        }

        /// <summary>把资源管理器窗口钉在最上层（跨进程可以做到）。</summary>
        public static void PinTopMost(IntPtr h)
        {
            try { SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); } catch { }
        }

        /// <summary>模拟"按住 Ctrl + 左键点一下"（自检用）。</summary>
        public static void CtrlClick()
        {
            keybd_event(0x11, 0, 0, IntPtr.Zero);            // Ctrl down
            System.Threading.Thread.Sleep(60);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, IntPtr.Zero);
            System.Threading.Thread.Sleep(60);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, IntPtr.Zero);
            System.Threading.Thread.Sleep(60);
            keybd_event(0x11, 0, 2, IntPtr.Zero);            // Ctrl up
        }

        /// <summary>模拟按一下某个键（自检用）。</summary>
        public static void Tap(byte vk)
        {
            keybd_event(vk, 0, 0, IntPtr.Zero);
            keybd_event(vk, 0, 2, IntPtr.Zero);
        }

        /// <summary>弹窗用的几个目录（只算一次，别每次弹窗都重建）。</summary>
        public static string[] Paths()
        {
            if (_paths != null) return _paths;
            List<string> ps = new List<string>();
            ps.Add("C:\\");
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (Directory.Exists(desk)) ps.Add(desk);
            ps.Add("C:\\Windows");
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            if (Directory.Exists(docs)) ps.Add(docs);
            if (Directory.Exists("D:\\")) ps.Add("D:\\");
            if (Directory.Exists("E:\\")) ps.Add("E:\\");
            _paths = ps.ToArray();
            return _paths;
        }
    }

    internal enum BsodStage
    {
        Progress = 0,     // 收集错误信息（进度条）
        Restarting = 1,   // 正在重新启动
        Shutdown = 2      // 正在关机（黑屏）
    }

    /// <summary>假蓝屏的绘制。背景（含文字/二维码）只画一次缓存成位图，每帧只贴图 + 画动态部分。</summary>
    internal static class BsodArt
    {
        public static readonly Color Blue = Color.FromArgb(0, 120, 212);
        private static readonly Color Ink = Color.FromArgb(255, 255, 255);

        internal struct BsodLayout
        {
            public int Left, Top, SadPx, BodyPx, SmallPx, Gap;
            public int TextTop, PctTop, QrX, QrY, QrSize, InfoX, InfoY;
        }

        public static BsodLayout LayoutOf(Size s)
        {
            BsodLayout l = new BsodLayout();
            int w = Math.Max(s.Width, 320);
            int h = Math.Max(s.Height, 240);
            l.Left = (int)(w * 0.085);
            l.Top = (int)(h * 0.130);
            l.SadPx = (int)(h * 0.098);
            l.BodyPx = (int)(h * 0.0295);
            l.SmallPx = (int)(h * 0.0202);
            l.Gap = (int)(l.BodyPx * 1.62);
            l.TextTop = l.Top + (int)(l.SadPx * 1.18);
            l.PctTop = l.TextTop + l.Gap * 2 + (int)(l.BodyPx * 0.55);

            int qr = (int)(h * 0.115);
            qr -= qr % 25;                       // 25×25 模块，整除才不糊
            if (qr < 50) qr = 50;
            l.QrSize = qr;
            l.QrX = l.Left;
            l.QrY = l.PctTop + (int)(l.BodyPx * 1.9);
            if (l.QrY + qr > (int)(h * 0.94)) l.QrY = (int)(h * 0.94) - qr;
            if (l.QrY < l.PctTop + l.BodyPx) l.QrY = l.PctTop + l.BodyPx;
            l.InfoX = l.QrX + qr + (int)(w * 0.0145);
            l.InfoY = l.QrY + (int)(l.SmallPx * 0.4);
            return l;
        }

        /// <summary>静态层：纯蓝底 + 标题 / 说明 / 二维码 / 停止代码。</summary>
        public static Bitmap BuildBackground(Size s, string stopCode)
        {
            int w = Math.Max(s.Width, 1), h = Math.Max(s.Height, 1);
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(Blue);

                BsodLayout l = LayoutOf(s);
                using (Font fSad = FontOf("Segoe UI Light", l.SadPx, FontStyle.Regular))
                using (Font fBody = FontOf("Microsoft YaHei UI", l.BodyPx, FontStyle.Regular))
                using (Font fSmall = FontOf("Microsoft YaHei UI", l.SmallPx, FontStyle.Regular))
                using (SolidBrush br = new SolidBrush(Ink))
                {
                    g.DrawString(":(", fSad, br, l.Left, l.Top - (int)(l.SadPx * 0.20));
                    g.DrawString("你的电脑遇到问题，需要重新启动。", fBody, br, l.Left, l.TextTop);
                    g.DrawString("我们只收集某些错误信息，然后为你重新启动。", fBody, br, l.Left, l.TextTop + l.Gap);

                    DrawQr(g, new Rectangle(l.QrX, l.QrY, l.QrSize, l.QrSize), 20260914);

                    int step = (int)(l.SmallPx * 1.75);
                    g.DrawString("如需详细信息，请访问 https://www.windows.com/stopcode", fSmall, br, l.InfoX, l.InfoY);
                    g.DrawString("如果致电支持人员，请提供以下信息:", fSmall, br, l.InfoX, l.InfoY + step);
                    g.DrawString("停止代码: " + stopCode, fSmall, br, l.InfoX, l.InfoY + step * 2);
                }
            }
            return bmp;
        }

        /// <summary>画一帧：静态层 + 动态的百分比 / 转圈 / 抖动 / 故障噪点。</summary>
        public static void DrawFrame(Graphics g, Size s, Bitmap bg, BsodStage stage, int pct,
                                     int spin, int shakeX, int shakeY, bool noise, Random rng)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            if (stage == BsodStage.Progress)
            {
                g.Clear(Blue);
                if (shakeX != 0 || shakeY != 0) g.TranslateTransform(shakeX, shakeY);
                if (bg != null) g.DrawImageUnscaled(bg, 0, 0);
                g.ResetTransform();

                BsodLayout l = LayoutOf(s);
                using (Font fBody = FontOf("Microsoft YaHei UI", l.BodyPx, FontStyle.Regular))
                using (SolidBrush br = new SolidBrush(Ink))
                    g.DrawString(pct.ToString(CultureInfo.InvariantCulture) + "% 完成", fBody, br, l.Left, l.PctTop);
            }
            else if (stage == BsodStage.Restarting)
            {
                g.Clear(Blue);
                DrawSpinnerScene(g, s, spin, "正在重新启动", Color.White);
            }
            else
            {
                g.Clear(Color.Black);
                DrawSpinnerScene(g, s, spin, "正在关机", Color.FromArgb(232, 232, 232));
            }
            if (noise) DrawNoise(g, s, rng);
        }

        private static void DrawSpinnerScene(Graphics g, Size s, int spin, string text, Color c)
        {
            int cx = s.Width / 2;
            int cy = (int)(s.Height * 0.46);
            int r = (int)(Math.Min(s.Width, s.Height) * 0.028);
            if (r < 18) r = 18;
            int dot = Math.Max(4, r / 4);

            for (int i = 0; i < 8; i++)
            {
                double a = (Math.PI * 2 * i) / 8.0 - Math.PI / 2;
                int k = ((i - spin) % 8 + 8) % 8;          // 拖尾：越靠后越暗
                int alpha = 40 + (int)(210.0 * (8 - k) / 8.0);
                int x = cx + (int)(Math.Cos(a) * r) - dot / 2;
                int y = cy + (int)(Math.Sin(a) * r) - dot / 2;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, c)))
                    g.FillEllipse(b, x, y, dot, dot);
            }

            using (Font f = FontOf("Microsoft YaHei UI", (int)(s.Height * 0.0235), FontStyle.Regular))
            using (SolidBrush br = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                g.DrawString(text, f, br,
                    new RectangleF(0, cy + r + s.Height * 0.032f, s.Width, s.Height * 0.06f), sf);
            }
        }

        /// <summary>故障噪点：几条白色错位横带 + 稀疏彩点，模仿信号撕裂。</summary>
        private static void DrawNoise(Graphics g, Size s, Random rr)
        {
            int bands = 5;
            for (int i = 0; i < bands; i++)
            {
                int y = rr.Next(s.Height);
                int hh = rr.Next(2, Math.Max(4, s.Height / 55));
                int a = rr.Next(26, 64);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, 255, 255, 255)))
                    g.FillRectangle(b, 0, y, s.Width, hh);
            }
            int n = Math.Max(50, (s.Width * s.Height) / 24000);
            for (int i = 0; i < n; i++)
            {
                int x = rr.Next(s.Width), y = rr.Next(s.Height);
                int ww = rr.Next(1, 5), hh = rr.Next(1, 3);
                int kind = rr.Next(3);
                Color c;
                if (kind == 0) c = Color.FromArgb(rr.Next(20, 80), 255, 255, 255);
                else if (kind == 1) c = Color.FromArgb(rr.Next(20, 80), 0, 0, 0);
                else c = Color.FromArgb(rr.Next(14, 46), 0, 255, 255);
                using (SolidBrush b = new SolidBrush(c))
                    g.FillRectangle(b, x, y, ww, hh);
            }
        }

        /// <summary>假二维码：保留三个定位角 + 时序线，其余用固定种子填充，看起来像真的。</summary>
        private static void DrawQr(Graphics g, Rectangle r, int seed)
        {
            const int N = 25;
            int cell = Math.Max(1, r.Width / N);
            int size = cell * N;
            bool[,] m = new bool[N, N];

            for (int i = 0; i < 7; i++)
            {
                for (int j = 0; j < 7; j++)
                {
                    bool on = i == 0 || i == 6 || j == 0 || j == 6 || (i >= 2 && i <= 4 && j >= 2 && j <= 4);
                    m[i, j] = on;                 // 左上
                    m[N - 7 + i, j] = on;         // 右上
                    m[i, N - 7 + j] = on;         // 左下
                }
            }
            for (int i = 8; i < N - 8; i++)
            {
                m[i, 6] = (i % 2 == 0);
                m[6, i] = (i % 2 == 0);
            }

            Random rr = new Random(seed);
            for (int i = 0; i < N; i++)
            {
                for (int j = 0; j < N; j++)
                {
                    if (IsQrFixed(i, j, N)) continue;
                    m[i, j] = rr.Next(100) < 47;
                }
            }

            using (SolidBrush wb = new SolidBrush(Color.White))
            using (SolidBrush bb = new SolidBrush(Color.Black))
            {
                g.FillRectangle(wb, r.X, r.Y, size, size);
                for (int i = 0; i < N; i++)
                    for (int j = 0; j < N; j++)
                        if (m[i, j]) g.FillRectangle(bb, r.X + i * cell, r.Y + j * cell, cell, cell);
            }
        }

        private static bool IsQrFixed(int i, int j, int n)
        {
            bool a = i <= 7 && j <= 7;
            bool b = i >= n - 8 && j <= 7;
            bool c = i <= 7 && j >= n - 8;
            bool timing = i == 6 || j == 6;
            return a || b || c || timing;
        }

        private static Font FontOf(string name, int px, FontStyle style)
        {
            int size = Math.Max(px, 6);
            try { return new Font(name, size, style, GraphicsUnit.Pixel); }
            catch { return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Pixel); }
        }
    }

    /// <summary>假蓝屏（纯绘制，不是真崩）。出口：A→S→D / 连按三次 Esc / 2 分钟兜底。</summary>
    internal class BsodForm : Form
    {
        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private delegate IntPtr LowLevelProc(int code, IntPtr wParam, IntPtr lParam);

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int VK_A = 0x41, VK_S = 0x53, VK_D = 0x44, VK_ESCAPE = 0x1B;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;

        /// <summary>进度时间表：秒 → 百分比。故意做成走走停停，比线性增长更像真的。</summary>
        private static readonly double[] StepAt = { 0, 0.9, 1.9, 3.2, 4.6, 6.0, 7.4, 8.8, 10.1, 11.2, 12.2, 13.2, 14.0, 14.8, 15.4, 16.0, 16.6, 17.2, 17.8, 18.3 };
        private static readonly int[] StepPct = { 0, 1, 3, 6, 10, 15, 21, 28, 36, 45, 55, 64, 72, 79, 85, 90, 94, 97, 99, 100 };

        private static readonly string[] Codes = { "CRITICAL_PROCESS_DIED", "SYSTEM_SERVICE_EXCEPTION", "IRQL_NOT_LESS_OR_EQUAL" };

        public static string PickStopCode()
        {
            return Codes[new Random().Next(Codes.Length)];
        }

        private readonly Action _onExit;
        private readonly string _stopCode;
        private readonly Random _rng = new Random(20260914);
        private readonly Random _fx = new Random(97531);
        private readonly Timer _tick;
        private readonly Timer _fallback;
        private readonly Timer _fade;

        private Bitmap _bg;
        private Size _bgSize;
        private int _pct, _stage, _stageTicks, _spin, _shake, _noise, _sx, _sy;
        private double _clock;
        private int _seq, _escCount, _escAt;
        private bool _allowClose, _closing, _cursorHidden;

        private IntPtr _hook = IntPtr.Zero;
        private LowLevelProc _proc;      // 必须保留引用，否则会被 GC 回收导致崩溃

        public BsodForm(Screen sc) : this(sc, null, null) { }

        public BsodForm(Screen sc, Action onExit) : this(sc, onExit, null) { }

        public BsodForm(Screen sc, Action onExit, string stopCode)
        {
            _onExit = onExit;
            _stopCode = string.IsNullOrEmpty(stopCode)
                ? Codes[Math.Abs((sc != null ? sc.Bounds.X + sc.Bounds.Y : 0) + 7) % Codes.Length]
                : stopCode;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            if (sc != null) Bounds = sc.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = BsodArt.Blue;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Default;

            _tick = new Timer();
            _tick.Interval = 60;
            _tick.Tick += OnTick;

            _fallback = new Timer();
            _fallback.Interval = 120000;   // 兜底：2 分钟自动退出
            _fallback.Tick += delegate { AllowAndClose(); };

            _fade = new Timer();
            _fade.Interval = 15;
            _fade.Tick += delegate
            {
                try { Opacity -= 0.07; } catch { }
                if (Opacity <= 0.02) { _fade.Stop(); AllowAndClose(); }
            };

            try
            {
                _proc = new LowLevelProc(HookCallback);
                _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 生命周期

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureBackground();
            try
            {
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            catch { }
            try { Cursor.Hide(); _cursorHidden = true; } catch { }
            try { SystemSounds.Hand.Play(); } catch { }    // 和真的崩溃提示音一样
            _shake = 8;
            _noise = 7;
            _tick.Start();
            _fallback.Start();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated) EnsureBackground();
        }

        private void EnsureBackground()
        {
            Size s = ClientSize;
            if (s.Width < 2 || s.Height < 2) return;
            if (_bg != null && _bgSize == s) return;
            try
            {
                Bitmap nb = BsodArt.BuildBackground(s, _stopCode);
                if (_bg != null) _bg.Dispose();
                _bg = nb;
                _bgSize = s;
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason != CloseReason.ApplicationExitCall)
                e.Cancel = true;   // Alt+F4 / 点X / 系统菜单关闭 全部无效
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; } } catch { }
            try { _tick.Stop(); _tick.Dispose(); } catch { }
            try { _fallback.Stop(); _fallback.Dispose(); } catch { }
            try { _fade.Stop(); _fade.Dispose(); } catch { }
            try { if (_bg != null) { _bg.Dispose(); _bg = null; } } catch { }
            try { if (_cursorHidden) { Cursor.Show(); _cursorHidden = false; } } catch { }
            try { if (_onExit != null) _onExit(); } catch { }
            base.OnFormClosed(e);
        }

        /// <summary>唯一合法的关闭方式（出口键 / 兜底计时 / 主人键）。</summary>
        public void AllowAndClose()
        {
            if (_closing) return;
            _closing = true;
            _allowClose = true;
            try { Close(); } catch { }
        }

        // ---------------------------------------------------------------- 动画

        private void OnTick(object sender, EventArgs e)
        {
            if (_closing) return;
            _clock += 0.06;
            bool dirty = false;

            if (_stage == (int)BsodStage.Progress)
            {
                int np = PctAt(_clock);
                if (np != _pct) { _pct = np; dirty = true; }

                if (_shake > 0)
                {
                    _shake--;
                    _sx = _rng.Next(-7, 8);
                    _sy = _rng.Next(-7, 8);
                    if (_shake == 0) { _sx = 0; _sy = 0; }
                    dirty = true;
                }
                if (_noise > 0) { _noise--; dirty = true; }

                if (_pct >= 100)
                {
                    _stageTicks++;
                    if (_stageTicks > 26)       // 100% 停 1.5 秒再"重启"
                    {
                        _stage = (int)BsodStage.Restarting;
                        _stageTicks = 0;
                        _spin = 0;
                        dirty = true;
                    }
                }
                else _stageTicks = 0;
            }
            else if (_stage == (int)BsodStage.Restarting)
            {
                _stageTicks++;
                _spin = _stageTicks / 4;
                if (_stageTicks > 100)          // 6 秒
                {
                    _stage = (int)BsodStage.Shutdown;
                    _stageTicks = 0;
                    _spin = 0;
                    _noise = 0;
                    _sx = 0; _sy = 0;
                }
                dirty = true;
            }
            else if (_stage == (int)BsodStage.Shutdown)
            {
                _stageTicks++;
                _spin = _stageTicks / 4;
                if (_stageTicks > 58)           // 3.5 秒后淡出收场
                {
                    _stage = 3;
                    _tick.Stop();
                    _fade.Start();
                    return;
                }
                dirty = true;
            }

            if (dirty) Invalidate();
        }

        private static int PctAt(double t)
        {
            for (int i = StepAt.Length - 1; i >= 0; i--)
                if (t >= StepAt[i]) return StepPct[i];
            return 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            BsodStage st = (BsodStage)(_stage > 2 ? 2 : _stage);
            try
            {
                BsodArt.DrawFrame(e.Graphics, ClientSize, _bg, st, _pct, _spin, _sx, _sy, _noise > 0, _fx);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 出口

        private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && wParam.ToInt32() == WM_KEYDOWN)
                {
                    int vk = Marshal.ReadInt32(lParam);
                    if (vk == VK_ESCAPE)
                    {
                        int now = Environment.TickCount;
                        if (now - _escAt > 1600) _escCount = 0;
                        _escAt = now;
                        if (++_escCount >= 3) { _escCount = 0; SafeClose(); }
                    }
                    else if (vk == VK_A) _seq = 1;
                    else if (vk == VK_S && _seq == 1) _seq = 2;
                    else if (vk == VK_D && _seq == 2) { _seq = 0; SafeClose(); }
                    else _seq = 0;
                }
            }
            catch { }
            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        private void SafeClose()
        {
            try
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)AllowAndClose);
            }
            catch { }
        }
    }

    /// <summary>彩蛋窗口：点一下 → 轰炸资源管理器 → 15 秒后故障转场 → 假蓝屏 → 假重启 → 收场。</summary>
    internal class EggForm : Form
    {
        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

        private delegate IntPtr LowLevelProc(int code, IntPtr wParam, IntPtr lParam);

        private const int WH_MOUSE_LL = 14;
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int VK_A = 0x41, VK_S = 0x53, VK_D = 0x44;
        private const int VK_CONTROL = 0x11, VK_ESCAPE = 0x1B;

        /// <summary>同时存活的资源管理器窗口上限：只弹 20 个（多了会把机器拖卡）。</summary>
        private const int EGG_MAX_WINDOWS = 20;
        /// <summary>整个彩蛋最多弹多少次（防止对方反复关闭时无限刷）。</summary>
        private const int EGG_MAX_SPAWN = 90;

        private readonly Timer _spam = new Timer();
        private readonly Timer _hydra = new Timer();
        private readonly Timer _pin = new Timer();
        private readonly Timer _boom = new Timer();
        private readonly Timer _intro = new Timer();

        private IntPtr _mhook = IntPtr.Zero;
        private IntPtr _khook = IntPtr.Zero;
        private LowLevelProc _mproc;
        private LowLevelProc _kproc;
        private List<IntPtr> _before = new List<IntPtr>();
        private readonly List<BsodForm> _bsod = new List<BsodForm>();

        private int _spawned;
        private int _n;
        private int _kseq, _escCount, _escAt;
        private bool _fired, _stopped, _closing;

        public EggForm()
        {
            Text = "提示";
            ClientSize = new Size(300, 132);
            FormBorderStyle = FormBorderStyle.None;   // 没有标题栏/关闭按钮
            ShowInTaskbar = false;                    // 任务栏也关不掉
            TopMost = true;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(246, 247, 250);
            DoubleBuffered = true;
            Opacity = 0;                              // 入场淡入，别"啪"一下跳出来

            Label t = new Label();
            t.Text = "点击下方";
            t.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Regular);
            t.ForeColor = Color.FromArgb(40, 42, 48);
            t.TextAlign = ContentAlignment.MiddleCenter;
            t.Location = new Point(10, 26);
            t.Size = new Size(280, 34);
            Controls.Add(t);

            // 两个按钮都叫"确认"，点哪个都会触发
            AddConfirm(16);
            AddConfirm(156);

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (!_closing) e.Cancel = true;
            };
            FormClosed += delegate { Stop(); };

            try
            {
                _mproc = new LowLevelProc(MouseHook);
                _mhook = SetWindowsHookEx(WH_MOUSE_LL, _mproc, GetModuleHandle(null), 0);
            }
            catch { }
            try
            {
                _kproc = new LowLevelProc(KeyHook);
                _khook = SetWindowsHookEx(WH_KEYBOARD_LL, _kproc, GetModuleHandle(null), 0);
            }
            catch { }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW：窗口有个软阴影，没那么像野窗口
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _intro.Interval = 15;
            _intro.Tick += delegate
            {
                try { Opacity += 0.09; } catch { _intro.Stop(); }
                if (Opacity >= 0.99) { Opacity = 1; _intro.Stop(); }
            };
            _intro.Start();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            try { Region = RoundedRegion(ClientSize, 10); } catch { }
        }

        private static Region RoundedRegion(Size s, int r)
        {
            GraphicsPath p = new GraphicsPath();
            int d = r * 2;
            p.AddArc(0, 0, d, d, 180, 90);
            p.AddArc(s.Width - d - 1, 0, d, d, 270, 90);
            p.AddArc(s.Width - d - 1, s.Height - d - 1, d, d, 0, 90);
            p.AddArc(0, s.Height - d - 1, d, d, 90, 90);
            p.CloseFigure();
            return new Region(p);
        }

        private void AddConfirm(int left)
        {
            Button ok = new Button();
            ok.Text = "确认";
            ok.Location = new Point(left, 82);
            ok.Size = new Size(128, 34);
            ok.Click += delegate { Fire(); };
            Controls.Add(ok);
        }

        // ---------------------------------------------------------------- 演出

        private void Fire()
        {
            if (_fired) return;
            _fired = true;
            _before = Egg.Folders();
            _spawned = 0;
            _n = 0;

            _spam.Interval = 100;
            _spam.Tick += delegate
            {
                if (NewCount() >= EGG_MAX_WINDOWS || _spawned >= EGG_MAX_SPAWN) { _spam.Stop(); return; }
                SpawnOne();
            };
            _spam.Start();

            // 关一个补一个：让资源管理器窗口永远关不干净（存活数仍锁在 20 个）
            _hydra.Interval = 400;
            _hydra.Tick += delegate
            {
                int alive = NewCount();
                if (alive >= EGG_MAX_WINDOWS) return;
                int need = EGG_MAX_WINDOWS - alive;
                if (need > 5) need = 5;
                for (int i = 0; i < need && _spawned < EGG_MAX_SPAWN; i++) SpawnOne();
            };
            _hydra.Start();

            _pin.Interval = 250;
            _pin.Tick += delegate { PinAll(); };
            _pin.Start();

            _boom.Interval = 15000;
            _boom.Tick += delegate { _boom.Stop(); ShowBsod(); };
            _boom.Start();

            try { Hide(); } catch { }
        }

        private void ShowBsod()
        {
            _spam.Stop();
            _pin.Stop();
            _hydra.Stop();      // 蓝屏之后窗口全在底下，不用再补了，省得抢焦点

            try
            {
                Screen[] screens = Screen.AllScreens;
                string code = BsodForm.PickStopCode();
                for (int i = 0; i < screens.Length; i++)
                {
                    BsodForm f = new BsodForm(screens[i], delegate { BossClose(); }, code);
                    _bsod.Add(f);
                    f.Show();
                }
                if (_bsod.Count > 0) _bsod[0].Activate();
            }
            catch { }
        }

        private int NewCount()
        {
            int c = Egg.Folders().Count - _before.Count;
            return c < 0 ? 0 : c;
        }

        private void SpawnOne()
        {
            try
            {
                string[] ps = Egg.Paths();
                Process.Start("explorer.exe", "\"" + ps[_n % ps.Length] + "\"");
                _n++;
                _spawned++;
            }
            catch { }
        }

        private void PinAll()
        {
            try
            {
                List<IntPtr> cur = Egg.Folders();
                for (int i = 0; i < cur.Count; i++)
                    if (!_before.Contains(cur[i])) Egg.PinTopMost(cur[i]);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 出口

        private IntPtr KeyHook(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && wParam.ToInt32() == WM_KEYDOWN)
                {
                    int vk = Marshal.ReadInt32(lParam);
                    if (vk == VK_ESCAPE)
                    {
                        int now = Environment.TickCount;
                        if (now - _escAt > 1600) _escCount = 0;
                        _escAt = now;
                        if (++_escCount >= 3) { _escCount = 0; BossClose(); }
                    }
                    else if (vk == VK_A) _kseq = 1;
                    else if (vk == VK_S && _kseq == 1) _kseq = 2;
                    else if (vk == VK_D && _kseq == 2) { _kseq = 0; BossClose(); }
                    else _kseq = 0;
                }
            }
            catch { }
            return CallNextHookEx(_khook, code, wParam, lParam);
        }

        private IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && wParam.ToInt32() == WM_LBUTTONDOWN)
                {
                    if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0)
                        BossClose();
                }
            }
            catch { }
            return CallNextHookEx(_mhook, code, wParam, lParam);
        }

        /// <summary>唯一出口：Ctrl+左键 / A→S→D / 连按三次 Esc。</summary>
        private void BossClose()
        {
            if (_closing) return;
            _closing = true;
            Stop();
            try { Close(); } catch { }
        }

        private void Stop()
        {
            if (_stopped) return;
            _stopped = true;
            try { _spam.Stop(); _hydra.Stop(); _pin.Stop(); _boom.Stop(); _intro.Stop(); } catch { }
            try { if (_mhook != IntPtr.Zero) { UnhookWindowsHookEx(_mhook); _mhook = IntPtr.Zero; } } catch { }
            try { if (_khook != IntPtr.Zero) { UnhookWindowsHookEx(_khook); _khook = IntPtr.Zero; } } catch { }
            for (int i = 0; i < _bsod.Count; i++)
            {
                try { if (!_bsod[i].IsDisposed) _bsod[i].AllowAndClose(); } catch { }
            }
            _bsod.Clear();
            try { Egg.CloseNewFolders(_before); } catch { }
        }
    }
}
