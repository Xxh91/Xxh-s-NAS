using ScreenGuard.Core;

namespace TeacherConsole;

/// <summary>
/// 「解锁方式」设置窗：每日口令 + U 盘物理密钥 + 应急热键。
/// 改完保存到本机，再由主界面的「下发课表 / 设置」推送到大屏。
/// </summary>
public sealed class UnlockSettingsForm : Form
{
    private readonly DailyPasswordRule _daily;
    private readonly UsbKeyConfig _usb;
    private readonly ClassIslandLinkConfig _ci;
    private readonly SecretUnlockConfig _secret;

    // 每日口令
    private readonly CheckBox _dailyEnabled = new();
    private readonly NumericUpDown _length = new();
    private readonly TextBox _weekdayDigits = new();
    private readonly NumericUpDown _minOccurrences = new();
    private readonly NumericUpDown _maxAttempts = new();
    private readonly TextBox _requiredPositions = new();
    private readonly CheckBox _acceptRemote = new();
    private readonly TextBox _promptHint = new();
    private readonly Label _preview = new();
    private readonly Label _sample = new();

    // U 盘
    private readonly CheckBox _usbEnabled = new();
    private readonly ComboBox _usbMatch = new();
    private readonly TextBox _usbSerials = new();
    private readonly TextBox _usbKeyFile = new();
    private readonly TextBox _usbKeyContent = new();
    private readonly CheckBox _usbUnlockOnInsert = new();
    private readonly CheckBox _usbLockOnRemove = new();
    private readonly CheckBox _usbIncludeFixed = new();

    // 应急
    private readonly TextBox _hotkey = new();
    private readonly TextBox _emergencyPassword = new();

    // ClassIsland 联动
    private readonly CheckBox _ciEnabled = new();
    private readonly CheckBox _ciUnlockOnClass = new();
    private readonly CheckBox _ciLockOnBreaking = new();
    private readonly CheckBox _ciLockOnAfterSchool = new();
    private readonly CheckBox _ciSuspendOwn = new();
    private readonly CheckBox _ciFallback = new();
    private readonly TextBox _ciProcess = new();

    // 秘密解锁序列
    private readonly CheckBox _secretEnabled = new();
    private readonly TextBox _secretSequence = new();
    private readonly Label _secretPreview = new();
    private readonly CheckBox _secretCtrl = new();
    private readonly CheckBox _secretAlt = new();
    private readonly CheckBox _secretShift = new();
    private readonly CheckBox _secretPassword = new();
    private readonly NumericUpDown _secretTimeout = new();

    public DailyPasswordRule DailyPassword { get; private set; }
    public UsbKeyConfig UsbKey { get; private set; }
    public string EmergencyHotkey { get; private set; }
    public string EmergencyPassword { get; private set; }
    public ClassIslandLinkConfig ClassIslandLink { get; private set; }
    public SecretUnlockConfig SecretUnlock { get; private set; }

    public UnlockSettingsForm(DailyPasswordRule daily, UsbKeyConfig usb, string? hotkey, string? emergencyPassword,
        ClassIslandLinkConfig? classIsland = null, SecretUnlockConfig? secret = null)
    {
        _daily = daily?.Clone() ?? new DailyPasswordRule();
        _usb = usb?.Clone() ?? new UsbKeyConfig();
        _ci = classIsland?.Clone() ?? new ClassIslandLinkConfig();
        _secret = secret?.Clone() ?? new SecretUnlockConfig();
        EmergencyHotkey = hotkey ?? "Ctrl+Shift+Alt+Win+M";
        EmergencyPassword = emergencyPassword ?? "";

        // 先给出与非空属性匹配的初值，用户点「确定」时再覆盖
        DailyPassword = _daily.Clone();
        UsbKey = _usb.Clone();
        ClassIslandLink = _ci.Clone();
        SecretUnlock = _secret.Clone();

        Text = "解锁方式设置（每日口令 / U 盘密钥 / 应急热键）";
        AutoScaleDimensions = new SizeF(7F, 17F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(920, 780);
        MinimumSize = new Size(820, 640);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Color.FromArgb(245, 247, 250);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(12),
        };
        _bottom = bottom;
        var btnCancel = DialogButton("取消", Color.FromArgb(120, 130, 140), false);
        btnCancel.DialogResult = DialogResult.Cancel;
        var btnOk = DialogButton("确定（保存到本机）", Color.FromArgb(0, 121, 107), true);
        btnOk.Click += (_, _) => Confirm();
        bottom.Controls.Add(btnCancel);
        bottom.Controls.Add(btnOk);

        // 用 TableLayoutPanel 而不是 FlowLayoutPanel：
        // FlowLayoutPanel 会让分组框按「内容首选宽度」收缩，里面的百分比列随之塌陷，
        // 右侧控件就会被裁掉。TableLayoutPanel 会把列宽撑满，行为才可控。
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            AutoScroll = true,
            Padding = new Padding(12),
            BackColor = Color.FromArgb(245, 247, 250),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (var i = 0; i < 5; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildDailyGroup(), 0, 0);
        root.Controls.Add(BuildUsbGroup(), 0, 1);
        root.Controls.Add(BuildClassIslandGroup(), 0, 2);
        root.Controls.Add(BuildSecretGroup(), 0, 3);
        root.Controls.Add(BuildEmergencyGroup(), 0, 4);

        Controls.Add(root);
        Controls.Add(bottom);
        CancelButton = btnCancel;

        _root = root;

        Load += (_, _) => { RefreshPreview(); RefreshSecretPreview(); FitToContent(); };
        Shown += (_, _) => { RefreshPreview(); RefreshSecretPreview(); FitToContent(); };
    }

    private readonly TableLayoutPanel _root;
    private readonly FlowLayoutPanel _bottom;

    /// <summary>
    /// 按内容的实际首选尺寸把窗口撑开。
    ///
    /// 不依赖 WinForms 的 AutoScaleMode 自动缩放 —— 那个在「ShowDialog 直接弹」的
    /// 场景下，遇到 200% DPI 时不一定生效，结果就是分组框被挤窄、右侧控件被裁掉。
    /// 这里直接量内容，撑到装得下为止（最高不超过屏幕可用区域，超出部分可滚动）。
    /// </summary>
    private void FitToContent()
    {
        try
        {
            var needW = 0;
            var needH = 0;
            foreach (Control g in _root.Controls)
            {
                var ps = g.GetPreferredSize(Size.Empty);
                needW = Math.Max(needW, ps.Width + g.Margin.Horizontal);
                needH += ps.Height + g.Margin.Vertical;
            }

            if (needW <= 0 || needH <= 0) return;

            var area = Screen.FromControl(this).WorkingArea;
            // 留出标题栏、任务栏和一点余量，保证窗口整块都在屏幕上；
            // 内容如果还是放不下，root 有 AutoScroll，下面的按钮栏始终可见。
            var maxW = area.Width - 140;
            var maxH = area.Height - 160;

            var want = new Size(
                Math.Min(needW + _root.Padding.Horizontal + SystemInformation.VerticalScrollBarWidth + 20, maxW),
                Math.Min(needH + _root.Padding.Vertical + _bottom.PreferredSize.Height + 24, maxH));

            var target = new Size(Math.Max(ClientSize.Width, want.Width), Math.Max(ClientSize.Height, want.Height));
            if (target != ClientSize) ClientSize = target;
        }
        catch { /* 撑不开也不影响功能，AutoScroll 还能滚 */ }
    }

    // ------------------------------------------------------------------

    private GroupBox BuildDailyGroup()
    {
        var box = NewGroup("每日口令（按星期变化，学生偷看到的昨天的口令今天就作废）");

        var grid = NewGrid(4);
        grid.ColumnStyles.Clear();
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _dailyEnabled.Text = "启用每日口令";
        _dailyEnabled.Checked = _daily.Enabled;
        _dailyEnabled.AutoSize = true;
        _dailyEnabled.Margin = new Padding(0, 6, 0, 6);
        _dailyEnabled.CheckedChanged += (_, _) => RefreshPreview();
        grid.Controls.Add(_dailyEnabled, 0, 0);
        grid.SetColumnSpan(_dailyEnabled, 4);

        _length.Minimum = 3; _length.Maximum = 16; _length.Value = Math.Clamp(_daily.Length, 3, 16);
        _length.Width = 70;
        _length.ValueChanged += (_, _) => RefreshPreview();

        _weekdayDigits.Text = _daily.WeekdayDigits;
        _weekdayDigits.Width = 140;
        _weekdayDigits.Font = new Font("Consolas", 10.5f);
        _weekdayDigits.TextChanged += (_, _) => RefreshPreview();

        grid.Controls.Add(FieldLabel("口令位数："), 0, 1);
        grid.Controls.Add(_length, 1, 1);
        grid.Controls.Add(FieldLabel("周一~周日对应数字："), 2, 1);
        grid.Controls.Add(_weekdayDigits, 3, 1);

        _minOccurrences.Minimum = 1; _minOccurrences.Maximum = 16; _minOccurrences.Value = Math.Clamp(_daily.MinOccurrences, 1, 16);
        _minOccurrences.Width = 70;
        _minOccurrences.ValueChanged += (_, _) => RefreshPreview();

        _maxAttempts.Minimum = 0; _maxAttempts.Maximum = 9999; _maxAttempts.Value = Math.Clamp(_daily.MaxAttemptsPerDay, 0, 9999);
        _maxAttempts.Width = 70;

        grid.Controls.Add(FieldLabel("至少出现次数："), 0, 2);
        grid.Controls.Add(_minOccurrences, 1, 2);
        grid.Controls.Add(FieldLabel("每天最多试错次数(0=不限)："), 2, 2);
        grid.Controls.Add(_maxAttempts, 3, 2);

        _requiredPositions.Text = string.Join(",", _daily.RequiredPositions);
        _requiredPositions.Width = 140;
        _requiredPositions.Font = new Font("Consolas", 10.5f);
        _requiredPositions.TextChanged += (_, _) => RefreshPreview();

        _acceptRemote.Text = "也允许教师端用每日口令远程控制";
        _acceptRemote.Checked = _daily.AcceptForRemoteControl;
        _acceptRemote.AutoSize = true;

        grid.Controls.Add(FieldLabel("必须出现的位置(留空=任意)："), 0, 3);
        grid.Controls.Add(_requiredPositions, 1, 3);
        grid.Controls.Add(_acceptRemote, 2, 3);
        grid.SetColumnSpan(_acceptRemote, 2);

        _promptHint.Text = _daily.PromptHint;
        _promptHint.Dock = DockStyle.Fill;
        grid.Controls.Add(FieldLabel("验证框提示语(建议留空)："), 0, 4);
        grid.Controls.Add(_promptHint, 1, 4);
        grid.SetColumnSpan(_promptHint, 3);

        _preview.AutoSize = true;
        _preview.ForeColor = Color.FromArgb(21, 101, 192);
        _preview.Margin = new Padding(0, 8, 0, 2);
        grid.Controls.Add(_preview, 0, 5);
        grid.SetColumnSpan(_preview, 4);

        var sampleRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        _sample.AutoSize = true;
        _sample.ForeColor = Color.FromArgb(46, 125, 50);
        _sample.Font = new Font("Consolas", 11f, FontStyle.Bold);
        var btnSample = new Button
        {
            Text = "换一个示例",
            AutoSize = true,
            Margin = new Padding(10, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(84, 110, 122),
            ForeColor = Color.White,
            UseVisualStyleBackColor = false,
        };
        btnSample.Click += (_, _) => RefreshPreview();
        sampleRow.Controls.Add(_sample);
        sampleRow.Controls.Add(btnSample);
        grid.Controls.Add(sampleRow, 0, 6);
        grid.SetColumnSpan(sampleRow, 4);

        var note = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(780, 0),
            ForeColor = Color.FromArgb(200, 90, 40),
            Margin = new Padding(0, 6, 0, 0),
            Text = "⚠ 安全提醒：默认规则只要求「包含」今天的星期数字，随机乱按也有不小概率通过。\r\n" +
                   "     它是给老师用的便捷入口，真正的安全边界是 U 盘密钥和教师端固定口令。\r\n" +
                   "     想加强：把「至少出现次数」调到 3~4，或填「必须出现的位置」（例如 1 表示第 1 位必须是）。",
        };
        grid.Controls.Add(note, 0, 7);
        grid.SetColumnSpan(note, 4);

        box.Controls.Add(grid);
        return box;
    }

    private GroupBox BuildUsbGroup()
    {
        var box = NewGroup("U 盘物理密钥（插上自动解锁，拔掉自动重新锁定）");

        var grid = NewGrid(2);
        grid.ColumnStyles.Clear();
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _usbEnabled.Text = "启用 U 盘解锁";
        _usbEnabled.Checked = _usb.Enabled;
        _usbEnabled.AutoSize = true;

        _usbMatch.DropDownStyle = ComboBoxStyle.DropDownList;
        _usbMatch.Items.AddRange(new object[]
        {
            "只认卷序列号（推荐）",
            "只认密钥文件",
            "卷序列号或密钥文件",
            "卷序列号且密钥文件",
        });
        _usbMatch.SelectedIndex = (int)_usb.Match;
        _usbMatch.Width = 260;

        _usbSerials.Multiline = true;
        _usbSerials.Height = 78;
        _usbSerials.Dock = DockStyle.Fill;
        _usbSerials.Font = new Font("Consolas", 10.5f);
        _usbSerials.ScrollBars = ScrollBars.Vertical;
        _usbSerials.Text = string.Join("\r\n", _usb.VolumeSerials);

        _usbKeyFile.Text = _usb.KeyFileName;
        _usbKeyFile.Width = 220;

        _usbKeyContent.Text = _usb.KeyFileContent;
        _usbKeyContent.Width = 220;

        _usbUnlockOnInsert.Text = "插入后自动解锁";
        _usbUnlockOnInsert.Checked = _usb.UnlockOnInsert;
        _usbUnlockOnInsert.AutoSize = true;

        _usbLockOnRemove.Text = "拔掉后自动重新锁定";
        _usbLockOnRemove.Checked = _usb.LockOnRemove;
        _usbLockOnRemove.AutoSize = true;

        _usbIncludeFixed.Text = "也识别被当成「固定磁盘」的 U 盘/移动硬盘";
        _usbIncludeFixed.Checked = _usb.IncludeFixedDrives;
        _usbIncludeFixed.AutoSize = true;

        var row1 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        row1.Controls.Add(_usbEnabled);
        row1.Controls.Add(FieldLabel("   匹配方式："));
        row1.Controls.Add(_usbMatch);

        grid.Controls.Add(row1, 0, 0);
        grid.SetColumnSpan(row1, 2);

        grid.Controls.Add(FieldLabel("已登记的卷序列号\r\n(每行一个)："), 0, 1);
        grid.Controls.Add(_usbSerials, 1, 1);

        var row2 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 0) };
        row2.Controls.Add(FieldLabel("密钥文件名："));
        row2.Controls.Add(_usbKeyFile);
        row2.Controls.Add(FieldLabel("    文件内容(可留空)："));
        row2.Controls.Add(_usbKeyContent);
        grid.Controls.Add(row2, 0, 2);
        grid.SetColumnSpan(row2, 2);

        var row3 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 4, 0, 0) };
        row3.Controls.Add(_usbUnlockOnInsert);
        row3.Controls.Add(_usbLockOnRemove);
        row3.Controls.Add(_usbIncludeFixed);
        grid.Controls.Add(row3, 0, 3);
        grid.SetColumnSpan(row3, 2);

        var note = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(780, 0),
            ForeColor = Color.FromArgb(110, 120, 130),
            Margin = new Padding(0, 8, 0, 0),
            Text = "卷序列号怎么拿到：把 U 盘插到教室大屏电脑上，右键托盘图标 →\r\n" +
                   "「解锁方式」→「把当前 U 盘登记为解锁密钥」，然后点上面的「确定」时大屏会自动上报，\r\n" +
                   "也可以直接照抄大屏上显示的序列号填到这里。",
        };
        grid.Controls.Add(note, 0, 4);
        grid.SetColumnSpan(note, 2);

        box.Controls.Add(grid);
        return box;
    }

    private GroupBox BuildClassIslandGroup()
    {
        var box = NewGroup("ClassIsland 联动（上课自动解锁、下课自动锁屏，跟着 ClassIsland 的课表走）");

        var grid = NewGrid(2);
        grid.ColumnStyles.Clear();
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _ciEnabled.Text = "启用 ClassIsland 联动";
        _ciEnabled.Checked = _ci.Enabled;
        _ciEnabled.AutoSize = true;

        _ciProcess.Text = _ci.ProcessName;
        _ciProcess.Width = 180;
        _ciProcess.Font = new Font("Consolas", 10.5f);

        _ciUnlockOnClass.Text = "收到「上课」事件 → 自动解锁";
        _ciUnlockOnClass.Checked = _ci.UnlockOnClass;
        _ciUnlockOnClass.AutoSize = true;

        _ciLockOnBreaking.Text = "收到「课间休息」事件 → 自动锁定";
        _ciLockOnBreaking.Checked = _ci.LockOnBreakingTime;
        _ciLockOnBreaking.AutoSize = true;

        _ciLockOnAfterSchool.Text = "收到「放学」事件 → 自动锁定";
        _ciLockOnAfterSchool.Checked = _ci.LockOnAfterSchool;
        _ciLockOnAfterSchool.AutoSize = true;

        _ciSuspendOwn.Text = "联动连接时，停用本机作息表（避免两套规则打架）";
        _ciSuspendOwn.Checked = _ci.SuspendOwnTimetable;
        _ciSuspendOwn.AutoSize = true;

        _ciFallback.Text = "连不上 ClassIsland 时，回退到本机作息表";
        _ciFallback.Checked = _ci.FallbackToOwnTimetable;
        _ciFallback.AutoSize = true;

        var row0 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        row0.Controls.Add(_ciEnabled);
        row0.Controls.Add(FieldLabel("     进程名："));
        row0.Controls.Add(_ciProcess);
        row0.Controls.Add(FieldLabel(".exe"));

        var row1 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 4, 0, 0) };
        row1.Controls.Add(_ciUnlockOnClass);
        row1.Controls.Add(_ciLockOnBreaking);
        row1.Controls.Add(_ciLockOnAfterSchool);

        var row2 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 4, 0, 0) };
        row2.Controls.Add(_ciSuspendOwn);

        var row3 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 4, 0, 0) };
        row3.Controls.Add(_ciFallback);

        grid.Controls.Add(row0, 0, 0);
        grid.SetColumnSpan(row0, 2);
        grid.Controls.Add(row1, 0, 1);
        grid.SetColumnSpan(row1, 2);
        grid.Controls.Add(row2, 0, 2);
        grid.SetColumnSpan(row2, 2);
        grid.Controls.Add(row3, 0, 3);
        grid.SetColumnSpan(row3, 2);

        var note = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(780, 0),
            ForeColor = Color.FromArgb(110, 120, 130),
            Margin = new Padding(0, 8, 0, 0),
            Text = "ClassIsland 是教室大屏上常用的开源课表工具，它官方提供了 IPC 接口，内置\n" +
                   "「上课 / 课间休息 / 放学」三个事件（命名管道 ClassIsland.IPC.v2.Server）。\n" +
                   "开了这个联动，锁屏就不再按我们自己的作息表走，而是跟着 ClassIsland 的课表走 ——\n" +
                   "老师临时调课、换课，锁定行为会一起变，比手填作息表准。\n" +
                   "\n" +
                   "前提：ClassIsland 必须**装在这台大屏上并且正在运行**。装在别的机器上无效。\n" +
                   "想确认联没连上：在大屏上右键托盘小锁图标 →「解锁方式」→「ClassIsland 联动状态」。",
        };
        grid.Controls.Add(note, 0, 4);
        grid.SetColumnSpan(note, 2);

        box.Controls.Add(grid);
        return box;
    }

    private GroupBox BuildSecretGroup()
    {
        var box = NewGroup("秘密解锁序列（在锁屏界面上按一串按键直接解锁）");

        var grid = NewGrid(2);
        grid.ColumnStyles.Clear();
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _secretEnabled.Text = "启用秘密解锁序列";
        _secretEnabled.Checked = _secret.Enabled;
        _secretEnabled.AutoSize = true;
        _secretEnabled.CheckedChanged += (_, _) => RefreshSecretPreview();

        _secretSequence.Text = _secret.Sequence;
        _secretSequence.Width = 340;
        _secretSequence.Font = new Font("Consolas", 10.5f);
        _secretSequence.TextChanged += (_, _) => RefreshSecretPreview();

        _secretCtrl.Text = "需要按住 Ctrl";
        _secretCtrl.Checked = _secret.RequireCtrl;
        _secretCtrl.AutoSize = true;
        _secretAlt.Text = "Alt";
        _secretAlt.Checked = _secret.RequireAlt;
        _secretAlt.AutoSize = true;
        _secretShift.Text = "Shift";
        _secretShift.Checked = _secret.RequireShift;
        _secretShift.AutoSize = true;

        _secretPassword.Text = "按完还要输口令（更安全）";
        _secretPassword.Checked = _secret.RequirePassword;
        _secretPassword.AutoSize = true;

        _secretTimeout.Minimum = 0;
        _secretTimeout.Maximum = 60000;
        _secretTimeout.Increment = 1000;
        _secretTimeout.Value = Math.Clamp(_secret.TimeoutMs, 0, 60000);
        _secretTimeout.Width = 90;

        _secretPreview.AutoSize = true;
        _secretPreview.ForeColor = Color.FromArgb(21, 101, 192);
        _secretPreview.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        _secretPreview.Margin = new Padding(0, 8, 0, 2);

        var row0 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        row0.Controls.Add(_secretEnabled);
        row0.Controls.Add(FieldLabel("     按键序列："));
        row0.Controls.Add(_secretSequence);

        var row1 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 6, 0, 0) };
        row1.Controls.Add(FieldLabel("必须同时按住："));
        row1.Controls.Add(_secretCtrl);
        row1.Controls.Add(_secretAlt);
        row1.Controls.Add(_secretShift);
        row1.Controls.Add(FieldLabel("     整串要在"));
        row1.Controls.Add(_secretTimeout);
        row1.Controls.Add(FieldLabel("毫秒内按完（0=不限时）"));

        var row2 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 6, 0, 0) };
        row2.Controls.Add(_secretPassword);

        grid.Controls.Add(row0, 0, 0);
        grid.SetColumnSpan(row0, 2);
        grid.Controls.Add(row1, 0, 1);
        grid.SetColumnSpan(row1, 2);
        grid.Controls.Add(row2, 0, 2);
        grid.SetColumnSpan(row2, 2);
        grid.Controls.Add(_secretPreview, 0, 3);
        grid.SetColumnSpan(_secretPreview, 2);

        var note = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(780, 0),
            ForeColor = Color.FromArgb(200, 90, 40),
            Margin = new Padding(0, 8, 0, 0),
            Text = "⚠ 请务必知道这一点：默认序列 ↑ ↑ ↓ ↓ ← → ← → 就是游戏里的 Konami Code，\r\n" +
                   "   全世界都知道。不加任何条件的话，知道这个梗的学生在锁屏上按一遍就能进系统。\r\n" +
                   "\r\n" +
                   "   建议至少二选一：\r\n" +
                   "     · 勾上「需要按住 Ctrl」—— 学生基本不会去试 Ctrl + 那串箭头\r\n" +
                   "     · 勾上「按完还要输口令」—— 就算按对了还得过口令这一关\r\n" +
                   "\r\n" +
                   "序列写法：箭头可以直接写 ↑↑↓↓←→←→，也可以写 Up,Up,Down,Down,Left,Right,Left,Right；\r\n" +
                   "也支持字母、数字、F1~F24，例如 Ctrl 情况下写 A,A,B,B。",
        };
        grid.Controls.Add(note, 0, 4);
        grid.SetColumnSpan(note, 2);

        box.Controls.Add(grid);
        return box;
    }

    private void RefreshSecretPreview()
    {
        var pattern = SecretSequence.Parse(_secretSequence.Text);
        var text = SecretSequence.Describe(pattern);

        if (pattern.Length < 2)
        {
            _secretPreview.ForeColor = Color.FromArgb(198, 40, 40);
            _secretPreview.Text = "序列预览：无法识别（至少要 2 个按键），当前配置不会生效";
            return;
        }

        var mods = new List<string>();
        if (_secretCtrl.Checked) mods.Add("Ctrl");
        if (_secretAlt.Checked) mods.Add("Alt");
        if (_secretShift.Checked) mods.Add("Shift");
        var prefix = mods.Count > 0 ? string.Join(" + ", mods) + " + " : "";

        _secretPreview.ForeColor = Color.FromArgb(21, 101, 192);
        _secretPreview.Text = $"序列预览：{prefix}{text}　（{pattern.Length} 个按键）";
    }

    private GroupBox BuildEmergencyGroup()    {
        var box = NewGroup("应急解锁");

        var grid = NewGrid(2);
        grid.ColumnStyles.Clear();
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _hotkey.Text = EmergencyHotkey;
        _hotkey.Dock = DockStyle.Fill;
        _hotkey.Font = new Font("Consolas", 10.5f);

        _emergencyPassword.Text = EmergencyPassword;
        _emergencyPassword.Dock = DockStyle.Fill;
        _emergencyPassword.Font = new Font("Consolas", 10.5f);
        _emergencyPassword.UseSystemPasswordChar = true;

        grid.Controls.Add(FieldLabel("应急热键："), 0, 0);
        grid.Controls.Add(_hotkey, 1, 0);
        grid.Controls.Add(FieldLabel("固定应急口令(留空=用控制口令)："), 0, 1);
        grid.Controls.Add(_emergencyPassword, 1, 1);

        var note = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(780, 0),
            ForeColor = Color.FromArgb(110, 120, 130),
            Margin = new Padding(0, 8, 0, 0),
            Text = "格式示例：Ctrl+Shift+Alt+Win+M 、Ctrl+Alt+U 、Ctrl+Shift+F9\r\n" +
                   "支持 Ctrl / Alt / Shift / Win 四个修饰键 + 一个字母、数字或 F1~F24。\r\n" +
                   "锁屏时按这个组合会弹出验证框，输入「今天的每日口令」或「固定应急口令」即可解锁。",
        };
        grid.Controls.Add(note, 0, 2);
        grid.SetColumnSpan(note, 2);

        box.Controls.Add(grid);
        return box;
    }

    // ------------------------------------------------------------------

    private void RefreshPreview()
    {
        var rule = ReadDailyRule();
        if (!rule.Enabled)
        {
            _preview.Text = "今天的规则：每日口令未启用（只能用固定口令解锁）";
            _sample.Text = "";
            return;
        }

        _preview.Text = "今天的规则：" + DailyPasswordRules.Describe(DateTime.Now, rule);
        _sample.Text = "示例：" + DailyPasswordRules.SampleFor(DateTime.Now, rule);
    }

    private DailyPasswordRule ReadDailyRule()
    {
        var positions = new List<int>();
        foreach (var part in _requiredPositions.Text.Split(',', '，', '、', ' ', ';', '；'))
        {
            if (part.Trim().Length == 0) continue;
            if (int.TryParse(part.Trim(), out var p) && p >= 1) positions.Add(p);
        }

        var digits = _weekdayDigits.Text.Trim();
        if (digits.Length != 7) digits = "1234567";

        return new DailyPasswordRule
        {
            Enabled = _dailyEnabled.Checked,
            Length = (int)_length.Value,
            WeekdayDigits = digits,
            MinOccurrences = (int)_minOccurrences.Value,
            RequiredPositions = positions,
            MaxAttemptsPerDay = (int)_maxAttempts.Value,
            AcceptForRemoteControl = _acceptRemote.Checked,
            PromptHint = _promptHint.Text.Trim(),
        };
    }

    private void Confirm()
    {
        var rule = ReadDailyRule();
        if (_weekdayDigits.Text.Trim().Length != 7)
        {
            Warn("\"周一~周日对应数字\"必须正好 7 个字符，例如 1234567（周一=1 … 周日=7）。");
            return;
        }

        var maxPos = rule.Length;
        var bad = rule.RequiredPositions.FirstOrDefault(p => p > maxPos);
        if (bad != 0)
        {
            Warn($"\"必须出现的位置\"里的 {bad} 超出了口令位数 {maxPos}。");
            return;
        }

        if (rule.RequiredPositions.Count > rule.Length)
        {
            Warn("必须出现的位置个数不能超过口令位数。");
            return;
        }

        // 如果要求「必须出现的位置」的数量已经够，最少出现次数可以自动放宽，避免自相矛盾
        if (rule.RequiredPositions.Count > rule.MinOccurrences)
            rule.MinOccurrences = rule.RequiredPositions.Count;

        DailyPassword = rule;

        UsbKey = new UsbKeyConfig
        {
            Enabled = _usbEnabled.Checked,
            Match = (UsbKeyMatch)Math.Clamp(_usbMatch.SelectedIndex, 0, 3),
            VolumeSerials = _usbSerials.Text
                .Split(new[] { '\r', '\n', ',', '，', ';', '；', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim().ToUpperInvariant())
                .Where(s => s.Length > 0)
                .Distinct()
                .ToList(),
            KeyFileName = _usbKeyFile.Text.Trim(),
            KeyFileContent = _usbKeyContent.Text.Trim(),
            UnlockOnInsert = _usbUnlockOnInsert.Checked,
            LockOnRemove = _usbLockOnRemove.Checked,
            IncludeFixedDrives = _usbIncludeFixed.Checked,
            PollIntervalMs = _usb.PollIntervalMs,
        };

        if (UsbKey.Match is UsbKeyMatch.SerialOnly or UsbKeyMatch.SerialOrKeyFile or UsbKeyMatch.SerialAndKeyFile
            && UsbKey.VolumeSerials.Count == 0
            && UsbKey.Match != UsbKeyMatch.SerialOrKeyFile
            && UsbKey.Match != UsbKeyMatch.KeyFileOnly)
        {
            Warn("匹配方式里用到了卷序列号，但一个序列号都没填。\r\n" +
                 "请先在教室大屏上点托盘菜单「把当前 U 盘登记为解锁密钥」，或手动填上序列号。");
            return;
        }

        if (UsbKey.Enabled && UsbKey.Match == UsbKeyMatch.KeyFileOnly && string.IsNullOrWhiteSpace(UsbKey.KeyFileName))
        {
            Warn("匹配方式选了「只认密钥文件」，但密钥文件名是空的。");
            return;
        }

        var hotkey = _hotkey.Text.Trim();
        var (vk, _) = ScreenGuard.Core.HotkeyParser.Parse(hotkey);
        if (hotkey.Length > 0 && vk == 0)
        {
            Warn($"应急热键「{hotkey}」无法识别。\r\n示例：Ctrl+Shift+Alt+Win+M、Ctrl+Alt+U、Ctrl+Shift+F9");
            return;
        }

        EmergencyHotkey = hotkey;
        EmergencyPassword = _emergencyPassword.Text;

        var processName = _ciProcess.Text.Trim();
        if (_ciEnabled.Checked && processName.Length == 0)
        {
            Warn("启用了 ClassIsland 联动，但进程名是空的。默认应该是 ClassIsland。");
            return;
        }

        ClassIslandLink = new ClassIslandLinkConfig
        {
            Enabled = _ciEnabled.Checked,
            UnlockOnClass = _ciUnlockOnClass.Checked,
            LockOnBreakingTime = _ciLockOnBreaking.Checked,
            LockOnAfterSchool = _ciLockOnAfterSchool.Checked,
            SuspendOwnTimetable = _ciSuspendOwn.Checked,
            FallbackToOwnTimetable = _ciFallback.Checked,
            ProcessName = processName.Length > 0 ? processName : "ClassIsland",
            ReconnectIntervalMs = _ci.ReconnectIntervalMs,
        };

        var secretPattern = SecretSequence.Parse(_secretSequence.Text);
        if (_secretEnabled.Checked && secretPattern.Length < 2)
        {
            Warn("启用了秘密解锁序列，但当前序列无法识别（至少要 2 个按键）。\r\n\r\n" +
                 "正确写法举例：\r\n" +
                 "    ↑↑↓↓←→←→\r\n" +
                 "    Up,Up,Down,Down,Left,Right,Left,Right");
            return;
        }

        SecretUnlock = new SecretUnlockConfig
        {
            Enabled = _secretEnabled.Checked,
            Sequence = _secretSequence.Text.Trim(),
            RequireCtrl = _secretCtrl.Checked,
            RequireAlt = _secretAlt.Checked,
            RequireShift = _secretShift.Checked,
            RequirePassword = _secretPassword.Checked,
            TimeoutMs = (int)_secretTimeout.Value,
        };

        DialogResult = DialogResult.OK;
        Close();
    }

    private void Warn(string message) =>
        MessageBox.Show(message, "请检查设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static GroupBox NewGroup(string title) => new()
    {
        Text = title,
        Dock = DockStyle.Fill,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Color.White,
        Padding = new Padding(10),
        Margin = new Padding(0, 0, 0, 10),
    };

    private static TableLayoutPanel NewGrid(int columns) => new()
    {
        ColumnCount = columns,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Padding = new Padding(6, 4, 6, 6),
    };

    private static Label FieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(0, 8, 6, 4),
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static Button DialogButton(string text, Color back, bool bold) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(110, 36),
        Padding = new Padding(14, 0, 14, 0),
        Margin = new Padding(8, 0, 0, 0),
        FlatStyle = FlatStyle.Flat,
        BackColor = back,
        ForeColor = Color.White,
        Font = new Font(Control.DefaultFont.FontFamily, 10f, bold ? FontStyle.Bold : FontStyle.Regular),
        UseVisualStyleBackColor = false,
        Cursor = Cursors.Hand,
    };
}
