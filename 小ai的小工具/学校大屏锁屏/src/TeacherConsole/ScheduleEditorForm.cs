using ScreenGuard.Core;

namespace TeacherConsole;

/// <summary>
/// 作息表 + 锁屏设置编辑器。老师在这里排课，然后一键下发到所有大屏。
/// 全部使用 TableLayoutPanel / FlowLayoutPanel 自动布局，适配任意 DPI 缩放。
/// </summary>
public sealed class ScheduleEditorForm : Form
{
    private readonly DataGridView _grid = new();
    private readonly CheckBox[] _weekdays = new CheckBox[7];
    private readonly TextBox _title = new();
    private readonly TextBox _message = new();
    private readonly TextBox _hint = new();

    private readonly CheckBox _autoLock = new();
    private readonly CheckBox _autoUnlock = new();
    private readonly CheckBox _strict = new();
    private readonly CheckBox _blockKeys = new();
    private readonly CheckBox _policies = new();
    private readonly CheckBox _lockOnStartup = new();

    public Timetable Timetable { get; private set; }
    public SettingsPatch Settings { get; private set; }

    public ScheduleEditorForm(Timetable timetable, SettingsPatch settings)
    {
        Timetable = timetable.Clone();
        Settings = Json.FromJson<SettingsPatch>(Json.ToJson(settings)) ?? new SettingsPatch();

        Text = "作息表与锁屏设置";
        AutoScaleDimensions = new SizeF(7F, 17F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(900, 730);
        MinimumSize = new Size(760, 620);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Color.FromArgb(245, 247, 250);

        // ---------- 底部按钮 ----------
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(12),
        };

        var btnCancel = DialogButton("取消", Color.FromArgb(120, 130, 140), bold: false);
        btnCancel.DialogResult = DialogResult.Cancel;
        var btnOk = DialogButton("确定（保存到本机）", Color.FromArgb(0, 121, 107), bold: true);
        btnOk.Click += (_, _) => Confirm();
        bottom.Controls.Add(btnCancel);
        bottom.Controls.Add(btnOk);

        // ---------- 根布局 ----------
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12),
            BackColor = Color.FromArgb(245, 247, 250),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildWeekdayGroup(), 0, 0);
        root.Controls.Add(BuildGridGroup(), 0, 1);
        root.Controls.Add(BuildTextGroup(), 0, 2);
        root.Controls.Add(BuildOptionGroup(), 0, 3);

        Controls.Add(root);
        Controls.Add(bottom);
        CancelButton = btnCancel;
    }

    // ------------------------------------------------------------------

    private GroupBox BuildWeekdayGroup()
    {
        var box = new GroupBox
        {
            Text = "上课日（只有勾选的星期才会自动锁屏）",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 10),
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(6, 2, 6, 6),
        };

        var names = new[] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };
        for (var i = 0; i < 7; i++)
        {
            _weekdays[i] = new CheckBox
            {
                Text = names[i],
                Tag = i + 1,
                AutoSize = true,
                Checked = Timetable.Weekdays.Contains(i + 1),
                Margin = new Padding(6, 4, 18, 4),
            };
            flow.Controls.Add(_weekdays[i]);
        }

        box.Controls.Add(flow);
        return box;
    }

    private GroupBox BuildGridGroup()
    {
        var box = new GroupBox
        {
            Text = "作息表（“结束时间”就是下课铃，到点自动锁屏）",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 10),
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(4),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = true;
        _grid.AllowUserToDeleteRows = true;
        _grid.RowHeadersWidth = 36;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.Margin = new Padding(0, 0, 10, 6);

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "节次名称", FillWeight = 34 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Start", HeaderText = "开始 HH:mm", FillWeight = 22 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "End", HeaderText = "结束（下课）HH:mm", FillWeight = 24 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Days", HeaderText = "星期(如 1,3,5，留空=上课日)", FillWeight = 30 });

        foreach (var p in Timetable.Ordered())
            _grid.Rows.Add(p.Name, p.Start, p.End, p.Days is { Count: > 0 } ? string.Join(",", p.Days) : "");

        if (_grid.Rows.Count == 0 || (_grid.Rows.Count == 1 && _grid.Rows[0].IsNewRow)) SeedDefaultPeriods();

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
        };

        var btnAdd = MiniButton("＋ 添加一节");
        btnAdd.Click += (_, _) => _grid.Rows.Add("", "", "", "");

        var btnDel = MiniButton("－ 删除选中");
        btnDel.Click += (_, _) =>
        {
            foreach (var row in _grid.SelectedRows.Cast<DataGridViewRow>().OrderByDescending(r => r.Index).ToList())
                if (!row.IsNewRow) _grid.Rows.Remove(row);
        };

        var btnTemplate = MiniButton("填入常用模板");
        btnTemplate.Click += (_, _) => SeedDefaultPeriods();

        var btnCopy = MiniButton("复制到剪贴板");
        btnCopy.Click += (_, _) => CopyPlainText();

        buttons.Controls.AddRange(new Control[] { btnAdd, btnDel, btnTemplate, btnCopy });

        var hint = new Label
        {
            Text = "示例：第 1 节 08:00 - 08:45，第 2 节 08:55 - 09:40 …\r\n" +
                   "到 08:45 这一刻所有大屏自动锁上，老师在教师端点「解除锁定」即可继续使用。",
            ForeColor = Color.FromArgb(110, 120, 130),
            AutoSize = true,
            Margin = new Padding(2, 2, 0, 0),
        };

        layout.Controls.Add(_grid, 0, 0);
        layout.Controls.Add(buttons, 1, 0);
        layout.Controls.Add(hint, 0, 1);
        layout.SetColumnSpan(hint, 2);

        box.Controls.Add(layout);
        return box;
    }

    private GroupBox BuildTextGroup()
    {
        var box = new GroupBox
        {
            Text = "锁屏界面文字",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 10),
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 2,
            Padding = new Padding(6, 4, 6, 6),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _title.Text = Settings.LockTitle ?? "屏幕已锁定";
        _title.Dock = DockStyle.Fill;
        _title.Margin = new Padding(0, 4, 16, 4);

        _hint.Text = Settings.UnlockHint ?? "请任课教师使用【教师端】解锁";
        _hint.Dock = DockStyle.Fill;
        _hint.Margin = new Padding(0, 4, 0, 4);

        _message.Multiline = true;
        _message.ScrollBars = ScrollBars.Vertical;
        _message.Height = 84;
        _message.Dock = DockStyle.Fill;
        _message.Text = Settings.LockMessage ?? "现在是下课时间，大屏已自动锁定。";
        _message.Margin = new Padding(0, 4, 0, 4);

        layout.Controls.Add(FieldLabel("大标题："), 0, 0);
        layout.Controls.Add(_title, 1, 0);
        layout.Controls.Add(FieldLabel("解屏提示："), 2, 0);
        layout.Controls.Add(_hint, 3, 0);
        layout.Controls.Add(FieldLabel("说明文字："), 0, 1);
        layout.Controls.Add(_message, 1, 1);
        layout.SetColumnSpan(_message, 3);

        box.Controls.Add(layout);
        return box;
    }

    private GroupBox BuildOptionGroup()
    {
        var box = new GroupBox
        {
            Text = "锁屏行为",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(10),
            Margin = new Padding(0),
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(6, 2, 6, 6),
        };

        _autoLock.Text = "下课自动锁屏";
        _autoLock.Checked = Settings.AutoLockOnClassEnd ?? true;
        _autoUnlock.Text = "上课自动解锁";
        _autoUnlock.Checked = Settings.AutoUnlockOnClassStart ?? false;
        _strict.Text = "严格模式（非上课时间保持锁定）";
        _strict.Checked = Settings.LockOutsidePeriods ?? false;
        _blockKeys.Text = "拦截 Win+D / Alt+Tab 等快捷键";
        _blockKeys.Checked = Settings.BlockKeyboardShortcuts ?? true;
        _policies.Text = "禁任务管理器 / 桌面右键等系统加固";
        _policies.Checked = Settings.EnforceSystemPolicies ?? true;
        _lockOnStartup.Text = "开机启动即锁定";
        _lockOnStartup.Checked = Settings.LockOnStartup ?? true;

        foreach (var cb in new[] { _autoLock, _autoUnlock, _strict, _blockKeys, _policies, _lockOnStartup })
        {
            cb.AutoSize = true;
            cb.Margin = new Padding(6, 6, 20, 6);
            flow.Controls.Add(cb);
        }

        box.Controls.Add(flow);
        return box;
    }

    // ------------------------------------------------------------------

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

    private static Button MiniButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(130, 32),
        Padding = new Padding(8, 0, 8, 0),
        Margin = new Padding(0, 0, 0, 8),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(84, 110, 122),
        ForeColor = Color.White,
        UseVisualStyleBackColor = false,
        Cursor = Cursors.Hand,
    };

    private void SeedDefaultPeriods()
    {
        _grid.Rows.Clear();
        foreach (var p in GuardConfig.CreateDefault().Timetable.Periods)
            _grid.Rows.Add(p.Name, p.Start, p.End, "");
    }

    private void CopyPlainText()
    {
        var sb = new System.Text.StringBuilder();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            sb.AppendLine($"{Cell(row, "Name")}\t{Cell(row, "Start")}\t{Cell(row, "End")}\t{Cell(row, "Days")}");
        }
        try
        {
            Clipboard.SetText(sb.ToString());
            MessageBox.Show("已复制到剪贴板，可直接粘贴到 Excel。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch { }
    }

    private static string Cell(DataGridViewRow row, string column) =>
        row.Cells[column].Value?.ToString()?.Trim() ?? "";

    private void Confirm()
    {
        var tt = new Timetable
        {
            Weekdays = _weekdays.Where(c => c.Checked).Select(c => (int)c.Tag!).OrderBy(x => x).ToList(),
        };

        var rowIndex = 0;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            rowIndex++;

            var name = Cell(row, "Name");
            var start = Cell(row, "Start");
            var end = Cell(row, "End");
            var days = Cell(row, "Days");

            if (name.Length == 0 && start.Length == 0 && end.Length == 0) continue;

            if (end.Length == 0)
            {
                Warn($"第 {rowIndex} 行没有填写“结束（下课）时间”，无法确定下课铃时刻。");
                return;
            }

            var endTime = Timetable.Parse(end);
            if (endTime is null)
            {
                Warn($"第 {rowIndex} 行的结束时间“{end}”格式不对，请用 08:45 这种写法。");
                return;
            }

            TimeOnly? startTime = null;
            if (start.Length > 0)
            {
                startTime = Timetable.Parse(start);
                if (startTime is null)
                {
                    Warn($"第 {rowIndex} 行的开始时间“{start}”格式不对，请用 08:00 这种写法。");
                    return;
                }
            }

            List<int>? dayList = null;
            if (days.Length > 0)
            {
                dayList = new List<int>();
                foreach (var part in days.Split(',', '，', '、', ' '))
                {
                    if (part.Trim().Length == 0) continue;
                    if (!int.TryParse(part.Trim(), out var d) || d is < 1 or > 7)
                    {
                        Warn($"第 {rowIndex} 行的星期“{days}”无效，只能是 1~7 的数字，如 1,3,5。");
                        return;
                    }
                    dayList.Add(d);
                }
            }

            tt.Periods.Add(new Period
            {
                Name = name.Length > 0 ? name : $"第 {rowIndex} 节",
                Start = startTime?.ToString("HH:mm") ?? "",
                End = endTime.Value.ToString("HH:mm"),
                Days = dayList,
            });
        }

        if (tt.Weekdays.Count == 0)
        {
            Warn("请至少勾选一个星期作为上课日。");
            return;
        }

        Timetable = tt;

        Settings.LockTitle = _title.Text.Trim();
        Settings.LockMessage = _message.Text.Replace("\n", "\r\n").Trim();
        Settings.UnlockHint = _hint.Text.Trim();
        Settings.AutoLockOnClassEnd = _autoLock.Checked;
        Settings.AutoUnlockOnClassStart = _autoUnlock.Checked;
        Settings.LockOutsidePeriods = _strict.Checked;
        Settings.BlockKeyboardShortcuts = _blockKeys.Checked;
        Settings.EnforceSystemPolicies = _policies.Checked;
        Settings.LockOnStartup = _lockOnStartup.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }

    private void Warn(string message) =>
        MessageBox.Show(message + "\r\n\r\n提示：单击单元格进入编辑，按 Enter 确认。",
            "请检查作息表", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
