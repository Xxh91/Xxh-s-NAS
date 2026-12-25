using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>某一块显示器上的全屏锁定窗口。</summary>
public sealed class LockWindow : Form
{
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_SIZE = 0xF000;
    private const int SC_MOVE = 0xF010;
    private const int SC_MINIMIZE = 0xF020;
    private const int SC_MAXIMIZE = 0xF030;
    private const int SC_CLOSE = 0xF060;
    private const int SC_RESTORE = 0xF120;
    private const int WM_CLOSE = 0x0010;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;

    private readonly GuardConfig _config;
    private readonly bool _isPrimary;

    private readonly Color _bg1;
    private readonly Color _bg2;
    private readonly Color _accent;

    private System.Windows.Forms.Timer? _clock;
    private string _periodText = "";
    private string _nextEventText = "";

    /// <summary>只有内部流程可以真正关闭窗口，Alt+F4 / 任务管理器关闭一律无效。</summary>
    public bool AllowClose { get; set; }

    public static readonly Cursor InvisibleCursor = CreateInvisibleCursor();

    public LockWindow(GuardConfig config, Screen screen, bool isPrimary)
    {
        _config = config;
        _isPrimary = isPrimary;
        _bg1 = ParseColor(config.BackgroundColor, Color.FromArgb(11, 27, 43));
        _bg2 = ParseColor(config.BackgroundColor2, Color.FromArgb(18, 58, 90));
        _accent = ParseColor(config.AccentColor, Color.FromArgb(79, 195, 247));

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = _bg1;
        Text = config.LockTitle;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

        Bounds = screen.Bounds;
        Cursor = config.HideCursor ? InvisibleCursor : Cursors.Default;

        _clock = new System.Windows.Forms.Timer { Interval = 1000 };
        _clock.Tick += (_, _) => Invalidate();
        _clock.Start();
    }

    public Screen TargetScreen { get; private set; } = Screen.PrimaryScreen!;

    public void SetScreen(Screen screen, bool isPrimary)
    {
        TargetScreen = screen;
        if (Bounds != screen.Bounds) Bounds = screen.Bounds;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_TOPMOST：永远在最前；WS_EX_TOOLWINDOW：不出现在 Alt+Tab 列表里
            cp.ExStyle |= 0x00000008 | 0x00000080;
            return cp;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        WindowState = FormWindowState.Normal;
        Bounds = TargetScreen.Bounds;
    }

    protected override bool ShowWithoutActivation => false;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_CLOSE) return;                      // 忽略关闭
        if (m.Msg == WM_NCLBUTTONDBLCLK) return;
        if (m.Msg == WM_SYSCOMMAND)
        {
            var cmd = m.WParam.ToInt32() & 0xFFF0;
            if (cmd is SC_CLOSE or SC_MINIMIZE or SC_MAXIMIZE or SC_RESTORE or SC_MOVE or SC_SIZE) return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            return;
        }
        _clock?.Stop();
        _clock?.Dispose();
        _clock = null;
        base.OnFormClosing(e);
    }

    // 锁定窗口不接受任何输入，也绝不交出焦点
    protected override void OnKeyDown(KeyEventArgs e) { e.Handled = true; e.SuppressKeyPress = true; }
    protected override void OnKeyUp(KeyEventArgs e) { e.Handled = true; e.SuppressKeyPress = true; }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => true;

    public void UpdateStatusText(string period, string nextEvent)
    {
        _periodText = period;
        _nextEventText = nextEvent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var rect = ClientRectangle;
        if (rect.Width <= 0 || rect.Height <= 0) return;

        using (var brush = new LinearGradientBrush(rect, _bg1, _bg2, LinearGradientMode.ForwardDiagonal))
            g.FillRectangle(brush, rect);

        // 顶部/底部的柔和光带
        DrawGlow(g, rect);

        var s = Math.Min(rect.Width, rect.Height) / 100f;
        var unit = rect.Height / 100f;

        using var titleFont = new Font("Microsoft YaHei UI", Math.Max(18f, unit * 6.2f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var msgFont = new Font("Microsoft YaHei UI", Math.Max(12f, unit * 3.1f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var clockFont = new Font("Microsoft YaHei UI", Math.Max(24f, unit * 9.5f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var smallFont = new Font("Microsoft YaHei UI", Math.Max(10f, unit * 2.1f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var accentBrush = new SolidBrush(_accent);
        using var whiteBrush = new SolidBrush(Color.White);
        using var softBrush = new SolidBrush(Color.FromArgb(190, 255, 255, 255));
        using var dimBrush = new SolidBrush(Color.FromArgb(130, 255, 255, 255));

        float y = rect.Height * 0.11f;

        // ---- 挂锁图标 ----
        float lockW = rect.Width * 0.055f;
        float lockH = lockW * 1.25f;
        var lockRect = new RectangleF(rect.Width / 2f - lockW / 2f, y, lockW, lockH);
        DrawPadlock(g, lockRect, _accent, _bg1);
        y += lockH + unit * 5.5f;

        // ---- 标题 ----
        DrawCentered(g, _config.LockTitle, titleFont, whiteBrush, rect.Width, ref y);

        y += unit * 3.0f;

        // ---- 大时钟 ----
        var now = DateTime.Now;
        DrawCentered(g, now.ToString("HH:mm"), clockFont, accentBrush, rect.Width, ref y);
        y += unit * 0.5f;
        DrawCentered(g, now.ToString("yyyy年M月d日  dddd", new System.Globalization.CultureInfo("zh-CN")),
            smallFont, dimBrush, rect.Width, ref y);

        y += unit * 6.0f;

        // ---- 说明文字 ----
        foreach (var line in _config.LockMessage.Replace("\r\n", "\n").Split('\n'))
            DrawCentered(g, line, msgFont, softBrush, rect.Width, ref y);

        y += unit * 4.0f;

        // ---- 状态行 ----
        if (!string.IsNullOrWhiteSpace(_periodText))
            DrawCentered(g, "当前：" + _periodText, smallFont, dimBrush, rect.Width, ref y);
        if (!string.IsNullOrWhiteSpace(_nextEventText))
            DrawCentered(g, "下一步：" + _nextEventText, smallFont, dimBrush, rect.Width, ref y);

        // ---- 底部提示 ----
        var footerY = rect.Height - unit * 9.5f;
        var hintRect = new RectangleF(rect.Width * 0.5f - rect.Width * 0.24f, footerY, rect.Width * 0.48f, unit * 5.2f);
        using (var path = RoundedRect(hintRect, unit * 1.2f))
        using (var pen = new Pen(Color.FromArgb(90, _accent), Math.Max(1f, unit * 0.22f)))
            g.DrawPath(pen, path);
        using (var hintFont = new Font("Microsoft YaHei UI", Math.Max(11f, unit * 2.6f), FontStyle.Bold, GraphicsUnit.Pixel))
        {
            var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(_config.UnlockHint, hintFont, accentBrush, hintRect, fmt);
        }

        using (var footerFont = new Font("Microsoft YaHei UI", Math.Max(9f, unit * 1.7f), FontStyle.Regular, GraphicsUnit.Pixel))
        {
            var fmt = new StringFormat { Alignment = StringAlignment.Center };
            var r = new RectangleF(0, rect.Height - unit * 3.0f, rect.Width, unit * 2.2f);
            g.DrawString($"{_config.FooterText}  ·  {_config.ScreenName}  ·  {Protocol.MachineName}", footerFont, dimBrush, r, fmt);
        }
    }

    private void DrawGlow(Graphics g, Rectangle rect)
    {
        try
        {
            using var b = new LinearGradientBrush(
                new Rectangle(0, 0, rect.Width, (int)Math.Max(1, rect.Height * 0.18f)),
                Color.FromArgb(70, _accent), Color.FromArgb(0, _accent), LinearGradientMode.Vertical);
            g.FillRectangle(b, new Rectangle(0, 0, rect.Width, (int)Math.Max(1, rect.Height * 0.18f)));
        }
        catch { }
    }

    private static void DrawCentered(Graphics g, string text, Font font, Brush brush, int width, ref float y)
    {
        var size = g.MeasureString(text, font, new PointF(0, 0), StringFormat.GenericTypographic);
        var x = (width - size.Width) / 2f;
        g.DrawString(text, font, brush, x, y, StringFormat.GenericTypographic);
        y += size.Height;
    }

    private static void DrawPadlock(Graphics g, RectangleF body, Color color, Color keyholeColor)
    {
        var w = body.Width;
        var h = body.Height * 0.64f;
        var bodyRect = new RectangleF(body.X, body.Y + body.Height - h, w, h);

        using var pen = new Pen(color, Math.Max(2f, w * 0.135f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        var shackle = new RectangleF(body.X + w * 0.19f, body.Y, w * 0.62f, body.Height * 0.72f);
        g.DrawArc(pen, shackle, 180f, 180f);

        using var brush = new SolidBrush(color);
        using var path = RoundedRect(bodyRect, w * 0.18f);
        g.FillPath(brush, path);

        using var keyhole = new SolidBrush(keyholeColor);
        var kr = w * 0.15f;
        g.FillEllipse(keyhole, bodyRect.X + w / 2f - kr / 2f, bodyRect.Y + h * 0.24f, kr, kr);
        using var stem = new SolidBrush(keyholeColor);
        g.FillRectangle(stem, bodyRect.X + w / 2f - kr * 0.22f, bodyRect.Y + h * 0.24f + kr * 0.65f, kr * 0.44f, h * 0.26f);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(1f, radius * 2);
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex))
            {
                var c = ColorTranslator.FromHtml(hex.Trim());
                if (c.A == 0) c = Color.FromArgb(255, c);
                return c;
            }
        }
        catch { }
        return fallback;
    }

    private static Cursor CreateInvisibleCursor()
    {
        try
        {
            using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
                g.Clear(Color.FromArgb(1, 0, 0, 0));
            var handle = bmp.GetHicon();
            return new Cursor(handle); // 进程生命期内一直使用，无需 DestroyIcon
        }
        catch
        {
            return Cursors.Default;
        }
    }
}
