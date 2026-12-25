using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text;

namespace UsbBench;

public sealed class MainForm : Form
{
    private ComboBox _driveBox;
    private CheckBox _quickBox;
    private Button _startBtn;
    private Button _saveBtn;
    private Button _copyBtn;
    private ProgressBar _bar;
    private Label _status;
    private RichTextBox _out;
    private Panel _scorePanel;
    private Label _scoreLabel;
    private Label _gradeLabel;
    private Label _commentLabel;
    private ListView _dimList;

    private List<DriveTarget> _targets = new();
    private CancellationTokenSource _cts;
    private BenchReport _lastReport;

    public MainForm()
    {
        Text = "U 盘性能评测工具  —  读写速度 · 从夯到拉";
        MinimumSize = new Size(880, 640);
        Size = new Size(1020, 760);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(24, 27, 34);
        ForeColor = Color.FromArgb(226, 232, 240);
        DoubleBuffered = true;

        BuildUi();
        RefreshDrives();
    }

    // ------------------------------------------------------------------ UI

    private void BuildUi()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.FromArgb(31, 35, 44), Padding = new Padding(14, 12, 14, 10) };

        var lblDrive = new Label { Text = "目标盘:", AutoSize = true, Location = new Point(16, 20), ForeColor = Color.FromArgb(148, 163, 184) };
        _driveBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(74, 16),
            Width = 430,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(45, 51, 63),
            ForeColor = Color.White
        };

        var refresh = new Button { Text = "刷新", Location = new Point(512, 15), Size = new Size(58, 26), FlatStyle = FlatStyle.Flat };
        refresh.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
        refresh.Click += (s, e) => RefreshDrives();

        _quickBox = new CheckBox { Text = "快速模式", Location = new Point(584, 18), AutoSize = true, Checked = true, ForeColor = Color.FromArgb(203, 213, 225) };
        var tip = new Label { Text = "(快速≈40秒，完整≈2-3分钟)", AutoSize = true, Location = new Point(680, 19), ForeColor = Color.FromArgb(100, 116, 139) };

        _startBtn = new Button
        {
            Text = "开始评测",
            Location = new Point(74, 48),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(24, 8, 24, 8),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold)
        };
        _startBtn.FlatAppearance.BorderSize = 0;
        _startBtn.Click += (s, e) => OnStartStop();

        _saveBtn = new Button { Text = "导出报告", Location = new Point(236, 48), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 7, 14, 7), Enabled = false, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(51, 65, 85), ForeColor = Color.White };
        _saveBtn.FlatAppearance.BorderSize = 0;
        _saveBtn.Click += (s, e) => SaveReport();

        _copyBtn = new Button { Text = "复制结果", Location = new Point(360, 48), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 7, 14, 7), Enabled = false, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(51, 65, 85), ForeColor = Color.White };
        _copyBtn.FlatAppearance.BorderSize = 0;
        _copyBtn.Click += (s, e) => { if (_lastReport != null) { try { Clipboard.SetText(Report.ToText(_lastReport)); _status.Text = "已复制到剪贴板"; } catch { } } };

        top.Controls.AddRange(new Control[] { lblDrive, _driveBox, refresh, _quickBox, tip, _startBtn, _saveBtn, _copyBtn });

        // ---- 左侧评分卡 ----
        var left = new Panel { Dock = DockStyle.Left, Width = 404, Padding = new Padding(14, 12, 6, 12), BackColor = Color.FromArgb(24, 27, 34) };

        _scorePanel = new Panel { Dock = DockStyle.Top, Height = 206, BackColor = Color.FromArgb(31, 35, 44), Padding = new Padding(14) };
        // 用 TableLayoutPanel 排版：绝对坐标在高 DPI 缩放下会互相压字
        var scoreGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        scoreGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        scoreGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        scoreGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scoreGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scoreGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var scoreCap = new Label { Text = "综合评分", ForeColor = Color.FromArgb(100, 116, 139), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 0, 0, 0) };
        _scoreLabel = new Label { Text = "--", Font = new Font("Segoe UI", 26f, FontStyle.Bold), ForeColor = Color.FromArgb(100, 116, 139), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) };
        _gradeLabel = new Label { Text = "等待评测", Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold), ForeColor = Color.FromArgb(148, 163, 184), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 10, 0, 0) };
        _commentLabel = new Label { Text = "选择目标盘后点击「开始评测」。\r\n程序会写入临时文件测试真实读写速度，\r\n测试结束后自动清理临时文件。", ForeColor = Color.FromArgb(148, 163, 184), AutoSize = false, Dock = DockStyle.Fill, Margin = new Padding(2, 6, 0, 0) };


        scoreGrid.Controls.Add(scoreCap, 0, 0);
        scoreGrid.SetColumnSpan(scoreCap, 2);
        scoreGrid.Controls.Add(_scoreLabel, 0, 1);
        scoreGrid.Controls.Add(_gradeLabel, 1, 1);
        scoreGrid.Controls.Add(_commentLabel, 0, 2);
        scoreGrid.SetColumnSpan(_commentLabel, 2);
        _scorePanel.Controls.Add(scoreGrid);
        _dimList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BackColor = Color.FromArgb(31, 35, 44),
            ForeColor = Color.FromArgb(226, 232, 240),
            BorderStyle = BorderStyle.None,
            OwnerDraw = true
        };
        _dimList.Columns.Add("项目", 100);
        _dimList.Columns.Add("实测", 112);
        _dimList.Columns.Add("得分", 58);
        _dimList.Columns.Add("", 70);
        _dimList.DrawColumnHeader += (s, e) =>
        {
            using var b = new SolidBrush(Color.FromArgb(45, 51, 63));
            e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Font, e.Bounds, Color.FromArgb(148, 163, 184),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.LeftAndRightPadding);
        };
        _dimList.DrawItem += (s, e) => { };
        _dimList.DrawSubItem += DimList_DrawSubItem;

        var spacer = new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Color.FromArgb(24, 27, 34) };
        left.Controls.Add(_dimList);
        left.Controls.Add(spacer);
        left.Controls.Add(_scorePanel);

        // ---- 右侧日志 ----
        _out = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BackColor = Color.FromArgb(17, 19, 25),
            ForeColor = Color.FromArgb(203, 213, 225),
            BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 9.5f),
            WordWrap = false,
            ScrollBars = RichTextBoxScrollBars.Both,
            DetectUrls = false
        };
        var rightWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 12, 14, 12), BackColor = Color.FromArgb(24, 27, 34) };
        rightWrap.Controls.Add(_out);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Color.FromArgb(31, 35, 44), Padding = new Padding(14, 8, 14, 10) };
        _bar = new ProgressBar { Dock = DockStyle.Top, Height = 14, Style = ProgressBarStyle.Continuous };
        _status = new Label { Text = "就绪", Dock = DockStyle.Bottom, Height = 24, ForeColor = Color.FromArgb(148, 163, 184), TextAlign = ContentAlignment.MiddleLeft };
        bottom.Controls.Add(_status);
        bottom.Controls.Add(_bar);

        Controls.Add(rightWrap);
        Controls.Add(left);
        Controls.Add(bottom);
        Controls.Add(top);
    }

    private void DimList_DrawSubItem(object sender, DrawListViewSubItemEventArgs e)
    {
        var bg = e.Item.Selected ? Color.FromArgb(45, 51, 63) : Color.FromArgb(31, 35, 44);
        using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);

        var d = e.Item.Tag as Dimension;
        var color = Color.FromArgb(226, 232, 240);
        string text = e.SubItem.Text;

        if (e.ColumnIndex == 3 && d != null)
        {
            int x = e.Bounds.X + 8, w = e.Bounds.Width - 16;
            int y = e.Bounds.Y + (e.Bounds.Height - 8) / 2;
            using (var back = new SolidBrush(Color.FromArgb(45, 51, 63)))
                e.Graphics.FillRectangle(back, x, y, w, 8);
            using (var fg = new SolidBrush(ScoreColor(d.Score)))
                e.Graphics.FillRectangle(fg, x, y, Math.Max(2, (int)(w * Math.Clamp(d.Score, 0, 100) / 100.0)), 8);
            return;
        }
        if (e.ColumnIndex == 2 && d != null)
        {
            color = ScoreColor(d.Score);
            text = $"{d.Score:0}";
        }
        else if (e.ColumnIndex == 1 && d != null && d.WarnBelow > 0 && d.Value < d.WarnBelow)
        {
            color = Color.FromArgb(248, 113, 113);
        }
        else if (e.ColumnIndex == 2 && d != null && d.WarnBelow < 0 && d.Score < 45)
        {
            color = Color.FromArgb(248, 113, 113);
        }

        TextRenderer.DrawText(e.Graphics, text, e.Item.Font ?? Font, e.Bounds, color,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.LeftAndRightPadding | TextFormatFlags.NoPrefix);
    }

    private static Color ScoreColor(double s)
    {
        if (s >= 88) return Color.FromArgb(16, 185, 129);
        if (s >= 75) return Color.FromArgb(34, 197, 94);
        if (s >= 62) return Color.FromArgb(132, 204, 22);
        if (s >= 50) return Color.FromArgb(234, 179, 8);
        if (s >= 38) return Color.FromArgb(249, 115, 22);
        if (s >= 25) return Color.FromArgb(244, 63, 94);
        return Color.FromArgb(153, 27, 27);
    }

    // ------------------------------------------------------------- 驱动器

    private void RefreshDrives()
    {
        _targets = DriveScanner.Scan();
        _driveBox.Items.Clear();
        foreach (var t in _targets)
        {
            string free = $"{t.FreeBytes / 1073741824.0:0.0}G 可用";
            string tag = t.Removable ? "[可移动]" : "[本地]";
            _driveBox.Items.Add($"{tag} {t.Letter}:  {t.Label}  ·  {t.TotalBytes / 1073741824.0:0.0} GB  ·  {free}  ·  {t.FileSystem}");
        }
        // 优先选中可移动磁盘
        int idx = _targets.FindIndex(t => t.Removable);
        if (idx < 0) idx = 0;
        if (_driveBox.Items.Count > 0) _driveBox.SelectedIndex = idx;
        _status.Text = $"发现 {_targets.Count} 个可测磁盘";
    }

    // --------------------------------------------------------------- 执行

    private async void OnStartStop()
    {
        if (_cts != null && _startBtn.Text == "停止")
        {
            _cts.Cancel();
            _startBtn.Enabled = false;
            _status.Text = "正在中止…";
            return;
        }

        int i = _driveBox.SelectedIndex;
        if (i < 0 || i >= _targets.Count) { MessageBox.Show("请先选择一个磁盘。", "提示"); return; }
        var target = _targets[i];

        if (target.FreeBytes < 200L * 1024 * 1024)
        {
            MessageBox.Show("该磁盘可用空间不足 200 MB，无法进行测试。", "空间不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!string.IsNullOrEmpty(target.FileSystem) &&
            !target.FileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase) &&
            !target.FileSystem.Equals("exFAT", StringComparison.OrdinalIgnoreCase) &&
            !target.FileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase) &&
            !target.FileSystem.Equals("FAT", StringComparison.OrdinalIgnoreCase) &&
            !target.FileSystem.Equals("ReFS", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show($"不支持在 {target.FileSystem} 文件系统上测试。", "不支持", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool quick = _quickBox.Checked;
        var plan = Runner.MakePlan(target.FreeBytes, quick);
        long need = (long)plan.SeqSizeMB * 1024 * 1024 + (long)plan.RandFileMB * 1024 * 1024 * 2 + 64L * 1024 * 1024;
        if (target.FreeBytes < need)
        {
            MessageBox.Show($"可用空间不足，测试大约需要 {need / 1048576} MB 空闲空间。", "空间不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DriveScanner.ResolveBus(target, out _, out _, out _);

        if (MessageBox.Show(
            $"将在 {target.Letter}: 上写入临时测试文件(约 {plan.SeqSizeMB / 1024.0:0.0} GB 峰值，测试完自动删除)。\n" +
            $"{(target.Removable ? "" : "注意：这是本地磁盘，不是可移动设备。\n")}" +
            "测试期间会大量占用该磁盘的 IO，请勿同时拷贝文件。是否继续？",
            "确认开始评测", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return;

        _cts = new CancellationTokenSource();
        _startBtn.Text = "停止";
        _saveBtn.Enabled = false;
        _copyBtn.Enabled = false;
        _out.Clear();
        _bar.Value = 0;
        _dimList.Items.Clear();
        _scoreLabel.Text = "--";
        _gradeLabel.Text = "测试中…";
        _gradeLabel.ForeColor = Color.FromArgb(148, 163, 184);
        _commentLabel.Text = "正在测量真实读写速度…";
        _lastReport = null;

        var progress = new Progress<(int pct, string msg)>(p =>
        {
            _bar.Value = Math.Clamp(p.pct, 0, 100);
            _status.Text = p.msg;
        });
        var logger = new Progress<string>(AppendLog);

        var runner = new Runner((pct, msg) => ((IProgress<(int, string)>)progress).Report((pct, msg)), m => ((IProgress<string>)logger).Report(m));

        var report = await Task.Run(() => runner.Run(target, plan, quick));

        _lastReport = report;
        _bar.Value = report.Verdict != null ? 100 : _bar.Value;
        _startBtn.Text = "开始评测";
        _startBtn.Enabled = true;
        _saveBtn.Enabled = report.Verdict != null;
        _copyBtn.Enabled = report.Verdict != null;
        _status.Text = report.Verdict != null ? "评测完成" : "评测未完成";

        if (report.Verdict != null) ShowVerdict(report);
    }

    private void ShowVerdict(BenchReport rep)
    {
        var v = rep.Verdict;
        _scoreLabel.Text = $"{v.Total:0.0}";
        _scoreLabel.ForeColor = Color.FromArgb(v.Color);
        _gradeLabel.Text = $"{v.Emoji} {v.Title}";
        _gradeLabel.ForeColor = Color.FromArgb(v.Color);
        _commentLabel.Text = v.Comment;

        _dimList.BeginUpdate();
        _dimList.Items.Clear();
        foreach (var d in v.Dimensions)
        {
            var it = new ListViewItem(d.Name);
            it.SubItems.Add(d.ValueText);
            it.SubItems.Add($"{d.Score:0}");
            it.Tag = d;
            it.ToolTipText = d.Detail;
            _dimList.Items.Add(it);
        }
        _dimList.EndUpdate();

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("══════════════════ 评测结论 ══════════════════");
        sb.AppendLine($"  {v.Emoji}  {v.Title}    综合评分 {v.Total:0.0} / 100");
        sb.AppendLine($"  {v.Comment}");
        if (v.Highlights.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("  优点:");
            foreach (var h in v.Highlights) sb.AppendLine("    + " + h);
        }
        if (v.Warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("  注意:");
            foreach (var w in v.Warnings) sb.AppendLine("    ! " + w);
        }
        sb.AppendLine("═════════════════════════════════════════════");
        AppendLog(sb.ToString());
    }

    private void AppendLog(string line)
    {
        if (_out.IsDisposed) return;
        if (_out.InvokeRequired) { _out.BeginInvoke(new Action<string>(AppendLog), line); return; }
        _out.SelectionStart = _out.TextLength;
        _out.SelectionLength = 0;
        Color c = Color.FromArgb(203, 213, 225);
        if (line.StartsWith("[")) c = Color.FromArgb(125, 211, 252);
        else if (line.Contains("评测结论") || line.Contains("═")) c = Color.FromArgb(250, 204, 21);
        else if (line.TrimStart().StartsWith("+")) c = Color.FromArgb(52, 211, 153);
        else if (line.TrimStart().StartsWith("!")) c = Color.FromArgb(248, 113, 113);
        else if (line.Contains("失败") || line.Contains("中止")) c = Color.FromArgb(248, 113, 113);
        _out.SelectionColor = c;
        _out.AppendText(line + Environment.NewLine);
        _out.SelectionColor = _out.ForeColor;
        _out.ScrollToCaret();
    }

    private void SaveReport()
    {
        if (_lastReport == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*",
            FileName = $"U盘评测_{_lastReport.Target.Letter}_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dlg.FileName, Report.ToText(_lastReport), Encoding.UTF8);
            _status.Text = "报告已保存: " + dlg.FileName;
        }
        catch (Exception ex) { MessageBox.Show("保存失败: " + ex.Message, "错误"); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_cts != null && _startBtn.Text == "停止")
        {
            if (MessageBox.Show("评测正在进行，确定要退出吗？", "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _cts?.Cancel();
        }
        base.OnFormClosing(e);
    }
}
