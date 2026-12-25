using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// 锁屏状态下弹出的口令输入框。
///
/// 设计要点：
///   · 校验在框内完成，输错了直接提示重试，不用关掉重开；
///   · 失败提示**永远是通用的**，绝不显示「今天该含哪个数字」这类规则信息，
///     否则站在大屏前的学生一眼就把规律看穿了；
///   · 键盘钩子在锁屏时只拦 Win / Alt+Tab 等系统组合键，字母数字可以正常输入。
/// </summary>
public sealed class PasswordPrompt : Form
{
    public enum Choice
    {
        None,
        Unlock,
        Exit,
    }

    private readonly TextBox _text = new();
    private readonly Label _error = new();
    private readonly Func<string, string?>? _validator;

    public Choice Result { get; private set; } = Choice.None;
    public string EnteredPassword => _text.Text;

    /// <param name="subtitle">副标题，例如「请输入解锁口令」。</param>
    /// <param name="allowExit">是否提供「退出保护程序」按钮。</param>
    /// <param name="hint">老师自定义的提示语（默认不显示）。</param>
    /// <param name="validator">校验器：返回 null 表示通过，返回字符串表示错误提示。</param>
    public PasswordPrompt(string subtitle, bool allowExit, string? hint = null, Func<string, string?>? validator = null)
    {
        _validator = validator;

        Text = "教师验证";
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleDimensions = new SizeF(7F, 17F);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(600, 340);
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(16, 34, 52);
        DoubleBuffered = true;
        KeyPreview = true;

        var title = new Label
        {
            Text = "教师验证",
            Font = new Font("Microsoft YaHei UI", 20f, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(0, 22, ClientSize.Width, 40),
        };

        // 把今天的日期显示出来：锁屏界面本来就大字写着，这里再显示一次只是为了
        // 老师不用眯着眼看被对话框挡住的时钟，不涉及任何规则信息。
        var today = DateTime.Now;
        var sub = new Label
        {
            Text = subtitle + "\r\n" + today.ToString("yyyy年M月d日  dddd", new System.Globalization.CultureInfo("zh-CN")),
            Font = new Font("Microsoft YaHei UI", 10.5f),
            ForeColor = Color.FromArgb(170, 200, 225),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(0, 64, ClientSize.Width, 48),
        };

        _text.UseSystemPasswordChar = true;
        _text.Font = new Font("Consolas", 18f);
        _text.BorderStyle = BorderStyle.FixedSingle;
        _text.Bounds = new Rectangle(70, 126, ClientSize.Width - 140, 44);
        _text.BackColor = Color.FromArgb(8, 22, 36);
        _text.ForeColor = Color.White;
        _text.TextAlign = HorizontalAlignment.Center;

        _error.Text = "";
        _error.Font = new Font("Microsoft YaHei UI", 9.5f);
        _error.ForeColor = Color.FromArgb(255, 138, 128);
        _error.AutoSize = false;
        _error.TextAlign = ContentAlignment.MiddleCenter;
        _error.Bounds = new Rectangle(0, 176, ClientSize.Width, 26);

        Controls.AddRange(new Control[] { title, sub, _text, _error });

        var y = 206;
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var hintLabel = new Label
            {
                Text = hint,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(140, 165, 190),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(0, y, ClientSize.Width, 22),
            };
            Controls.Add(hintLabel);
            y += 26;
        }

        var ok = MakeButton("解除锁定", ClientSize.Width / 2 - 220, y, 140, Color.FromArgb(0, 137, 123));
        ok.Click += (_, _) => TryAccept(Choice.Unlock);

        var exit = MakeButton("退出程序", ClientSize.Width / 2 - 70, y, 140, Color.FromArgb(120, 45, 45));
        exit.Click += (_, _) => TryAccept(Choice.Exit);

        var cancel = MakeButton("取消", ClientSize.Width / 2 + 80, y, 140, Color.FromArgb(55, 71, 90));
        cancel.Click += (_, _) => { Result = Choice.None; DialogResult = DialogResult.Cancel; Close(); };

        Controls.Add(ok);
        Controls.Add(exit);
        Controls.Add(cancel);

        ClientSize = new Size(600, y + 74);

        Shown += (_, _) => _text.Focus();
        AcceptButton = ok;
        CancelButton = cancel;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { Result = Choice.None; Close(); } };
        _text.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TryAccept(Choice.Unlock); } };
    }

    private void TryAccept(Choice choice)
    {
        var input = _text.Text;

        if (input.Length == 0)
        {
            ShowError("请输入口令");
            return;
        }

        if (_validator is not null)
        {
            var message = _validator(input);
            if (!string.IsNullOrEmpty(message))
            {
                ShowError(message); // 通用提示，绝不泄漏口令规则
                return;
            }
        }

        Result = choice;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _text.SelectAll();
        _text.Focus();
    }

    private static Button MakeButton(string text, int x, int y, int w, Color back) => new()
    {
        Text = text,
        Bounds = new Rectangle(x, y, w, 42),
        FlatStyle = FlatStyle.Flat,
        BackColor = back,
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
        Cursor = Cursors.Hand,
        UseVisualStyleBackColor = false,
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(79, 195, 247), 2f);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    // 允许用鼠标拖动（窗口无边框）
    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084;
        base.WndProc(ref m);
        if (m.Msg == WM_NCHITTEST && m.Result == (IntPtr)1)
            m.Result = (IntPtr)2; // HTCAPTION
    }
}
