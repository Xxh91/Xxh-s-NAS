using System.Diagnostics;
using System.Drawing.Drawing2D;
using ScreenGuard.Core;
using Timer = System.Windows.Forms.Timer;

namespace BigScreenGuard;

/// <summary>大屏端托盘外壳。窗口被锁定时托盘被完全盖住，学生点不到。</summary>
public sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly GuardEngine _engine;
    private readonly Timer _refresh;
    private readonly Icon _iconLocked;
    private readonly Icon _iconIdle;

    public TrayContext(GuardConfig config, bool simulate)
    {
        _iconLocked = CreateIcon(Color.FromArgb(229, 57, 53));
        _iconIdle = CreateIcon(Color.FromArgb(67, 160, 71));

        _engine = new GuardEngine(config, simulate);
        _engine.StateChanged += RefreshTray;
        _engine.ShutdownRequested += () =>
        {
            try { _tray!.Visible = false; } catch { }
            try { _engine.Dispose(); } catch { }
            ExitThread();
        };

        _tray = new NotifyIcon
        {
            Icon = _iconIdle,
            Visible = true,
            Text = "学生端 · 教室大屏防误用保护",
            ContextMenuStrip = BuildMenu(simulate),
        };
        _tray.DoubleClick += (_, _) => ShowStatus();

        _refresh = new Timer { Interval = 2000 };
        _refresh.Tick += (_, _) => RefreshTray();
        _refresh.Start();

        _engine.Start();
        RefreshTray();

        _tray.ShowBalloonTip(4000, "学生端已在本机（教室大屏）启动",
            simulate
                ? "当前为【模拟模式】：只开启网络与调度，不会真的锁屏。"
                : $"{config.ScreenName}：下课将自动锁屏。\r\n老师电脑上的「教师端」可远程锁定 / 解锁本机。",
            ToolTipIcon.Info);
    }

    private ContextMenuStrip BuildMenu(bool simulate)
    {
        var menu = new ContextMenuStrip { Font = new Font("Microsoft YaHei UI", 9.5f) };

        // 身份标识：一眼看出这是装在教室大屏上的「学生端」
        var identity = new ToolStripMenuItem($"学生端 · 教室大屏（{Protocol.MachineName}）")
        {
            Enabled = false,
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
        };
        menu.Items.Add(identity);
        menu.Items.Add(new ToolStripSeparator());

        var status = new ToolStripMenuItem("查看状态 / 控制口令") { Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
        status.Click += (_, _) => ShowStatus();
        menu.Items.Add(status);
        menu.Items.Add(new ToolStripSeparator());

        // ---------- 解锁方式 ----------
        var unlockMenu = new ToolStripMenuItem("解锁方式");

        var dailyInfo = new ToolStripMenuItem("今天的口令规则") { Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
        dailyInfo.Click += (_, _) => ShowDailyPassword();
        unlockMenu.DropDownItems.Add(dailyInfo);

        var dailySample = new ToolStripMenuItem("给我一个今天能用的口令");
        dailySample.Click += (_, _) =>
        {
            var sample = _engine.DailyPasswordSample();
            MessageBox.Show(
                sample.Length > 0
                    ? $"今天可以输入下面任意一个符合条件的口令：\r\n\r\n        {sample}\r\n\r\n{sample}\r\n\r\n规则：{_engine.DailyPasswordDescription()}"
                    : "每日口令未启用。",
                "今日口令示例", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        unlockMenu.DropDownItems.Add(dailySample);

        unlockMenu.DropDownItems.Add(new ToolStripSeparator());

        var usbStatus = new ToolStripMenuItem("U 盘密钥状态");
        usbStatus.Click += (_, _) => MessageBox.Show(
            _engine.UsbKeyDescription(), "U 盘密钥", MessageBoxButtons.OK, MessageBoxIcon.Information);
        unlockMenu.DropDownItems.Add(usbStatus);

        // 动态列出当前插着的可移动磁盘，点一下就能登记为密钥
        var captureMenu = new ToolStripMenuItem("把当前 U 盘登记为解锁密钥");
        captureMenu.DropDownOpening += (_, _) => RebuildUsbCaptureMenu(captureMenu);
        unlockMenu.DropDownItems.Add(captureMenu);

        var usbToggle = new ToolStripMenuItem("启用 U 盘解锁") { CheckOnClick = true, Checked = _engine.Config.UsbKey.Enabled };
        usbToggle.CheckedChanged += (_, _) =>
        {
            _engine.Config.UsbKey.Enabled = usbToggle.Checked;
            _engine.UsbMonitor.Update(_engine.Config.UsbKey);
            _engine.UsbMonitor.RefreshPresence();
            _engine.SaveConfig();
            AppendTrayLog($"U 盘解锁已{(usbToggle.Checked ? "启用" : "停用")}");
        };
        unlockMenu.DropDownItems.Add(usbToggle);

        var usbClear = new ToolStripMenuItem("清除已登记的密钥");
        usbClear.Click += (_, _) =>
        {
            if (MessageBox.Show("确定要清除所有已登记的 U 盘密钥吗？\r\n清除后 U 盘解锁将不再生效。",
                    "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _engine.Config.UsbKey.VolumeSerials.Clear();
            _engine.Config.UsbKey.Enabled = false;
            _engine.UsbMonitor.Update(_engine.Config.UsbKey);
            _engine.SaveConfig();
            AppendTrayLog("已清除 U 盘密钥");
        };
        unlockMenu.DropDownItems.Add(usbClear);

        unlockMenu.DropDownItems.Add(new ToolStripSeparator());

        var ciStatus = new ToolStripMenuItem("ClassIsland 联动状态");
        ciStatus.Click += (_, _) =>
        {
            var link = _engine.ClassIsland;
            var extra = link.Config.Enabled && !link.IsConnected
                ? "\r\n\r\n排查建议：\r\n" +
                  "  · 确认这台电脑上已经安装并**正在运行** ClassIsland\r\n" +
                  "  · 联动只认本机，ClassIsland 装在别的机器上没用\r\n" +
                  "  · 如果 ClassIsland 刚启动，等几秒它会自动重连"
                : link.Config.Enabled
                    ? "\r\n\r\n现在「上课解锁、课间/放学锁定」由 ClassIsland 的课表驱动。"
                    : "\r\n\r\n启用方法：教师端「解锁方式设置」里打开 ClassIsland 联动并下发。";

            MessageBox.Show(link.Describe() + extra, "ClassIsland 联动", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        unlockMenu.DropDownItems.Add(ciStatus);

        var ciToggle = new ToolStripMenuItem("启用 ClassIsland 联动")
        {
            CheckOnClick = true,
            Checked = _engine.Config.ClassIslandLink.Enabled,
        };
        ciToggle.CheckedChanged += (_, _) =>
        {
            _engine.Config.ClassIslandLink.Enabled = ciToggle.Checked;
            _engine.ClassIsland.Update(_engine.Config.ClassIslandLink);
            _engine.SaveConfig();
            AppendTrayLog($"ClassIsland 联动已{(ciToggle.Checked ? "启用" : "停用")}");
        };
        unlockMenu.DropDownItems.Add(ciToggle);

        unlockMenu.DropDownItems.Add(new ToolStripSeparator());

        // ---- 秘密解锁序列（上上下下左左右右）----
        var secretStatus = new ToolStripMenuItem("秘密解锁序列状态");
        secretStatus.Click += (_, _) => MessageBox.Show(
            _engine.SecretUnlockDescription() +
            "\r\n\r\n默认序列：↑ ↑ ↓ ↓ ← → ← →\r\n" +
            "只有在锁屏界面（屏幕锁住）时按才有效。",
            "秘密解锁序列", MessageBoxButtons.OK, MessageBoxIcon.Information);
        unlockMenu.DropDownItems.Add(secretStatus);

        var secretToggle = new ToolStripMenuItem("启用秘密解锁序列（上上下下左左右右）")
        {
            CheckOnClick = true,
            Checked = _engine.Config.SecretUnlock.Enabled,
        };
        secretToggle.CheckedChanged += (_, _) =>
        {
            _engine.Config.SecretUnlock.Enabled = secretToggle.Checked;
            _engine.SaveConfig();
            AppendTrayLog($"秘密解锁序列已{(secretToggle.Checked ? "启用" : "停用")}");

            if (secretToggle.Checked && !_engine.Config.SecretUnlock.RequirePassword &&
                !_engine.Config.SecretUnlock.RequireCtrl &&
                !_engine.Config.SecretUnlock.RequireAlt &&
                !_engine.Config.SecretUnlock.RequireShift)
            {
                MessageBox.Show(
                    "已启用。现在的效果是：在锁屏界面上按 ↑ ↑ ↓ ↓ ← → ← → 就会直接解锁。\r\n\r\n" +
                    "⚠ 提醒：这是一串全世界都知道的按键（游戏里的 Konami Code）。\r\n" +
                    "   知道这个梗的学生按一遍就能进。\r\n\r\n" +
                    "想稳妥一点，去教师端「解锁方式设置」里二选一：\r\n" +
                    "   · 勾上「需要按住 Ctrl」——学生不会去试 Ctrl + 那串箭头\r\n" +
                    "   · 勾上「按完还要输口令」——多一道口令",
                    "已启用秘密解锁序列", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        unlockMenu.DropDownItems.Add(secretToggle);

        menu.Items.Add(unlockMenu);
        menu.Items.Add(new ToolStripSeparator());

        var lockNow = new ToolStripMenuItem("立即锁定大屏");
        lockNow.Click += (_, _) => _engine.Lock("托盘手动锁定", "teacher");
        menu.Items.Add(lockNow);

        var unlock = new ToolStripMenuItem("解除锁定（需口令）");
        unlock.Click += (_, _) =>
        {
            if (_engine.RequirePassword("验证后解除大屏锁定", allowExit: false, out _))
                _engine.Unlock("托盘口令解锁", "teacher");
        };
        menu.Items.Add(unlock);

        var schedulePreview = new ToolStripMenuItem("查看当前作息表");
        schedulePreview.Click += (_, _) => MessageBox.Show(
            ScheduleEngine.Summarize(_engine.Config.Timetable),
            "作息时间表", MessageBoxButtons.OK, MessageBoxIcon.Information);
        menu.Items.Add(schedulePreview);

        menu.Items.Add(new ToolStripSeparator());

        var openConfig = new ToolStripMenuItem("打开配置文件");
        openConfig.Click += (_, _) => OpenPath(AppPaths.GuardConfigFile);
        menu.Items.Add(openConfig);

        var openLog = new ToolStripMenuItem("查看运行日志");
        openLog.Click += (_, _) => OpenPath(AppPaths.LogDir);
        menu.Items.Add(openLog);

        var reload = new ToolStripMenuItem("重新加载配置");
        reload.Click += (_, _) =>
        {
            _engine.ReloadConfig();
            MessageBox.Show("配置已重新加载。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        menu.Items.Add(reload);

        var autoStart = new ToolStripMenuItem("开机自动运行")
        {
            CheckOnClick = true,
            Checked = AutoStart.IsEnabled,
        };
        autoStart.CheckedChanged += (_, _) =>
        {
            if (autoStart.Checked) AutoStart.Enable();
            else AutoStart.Disable();
        };
        menu.Items.Add(autoStart);

        var firewall = new ToolStripMenuItem("放行防火墙端口（需管理员）");
        firewall.Click += (_, _) =>
        {
            if (MessageBox.Show(
                    $"将添加两条 Windows 防火墙入站放行规则，" +
                    $"允许教师端通过 TCP {_engine.Config.ControlPort} / UDP {_engine.Config.DiscoveryPort} 连接本机。\r\n\r\n" +
                    "接下来会弹出 UAC 提权窗口，请点“是”。\r\n\r\n是否继续？",
                    "放行防火墙端口", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var ok = FirewallHelper.AddRules(_engine.Config.ControlPort, _engine.Config.DiscoveryPort);
            MessageBox.Show(ok ? "防火墙规则已添加，教师端现在可以连接本机了。" : "添加失败，请确认在 UAC 弹窗中点了“是”。",
                "提示", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        };
        menu.Items.Add(firewall);

        menu.Items.Add(new ToolStripSeparator());

        var quit = new ToolStripMenuItem("停止保护并退出");
        quit.Click += (_, _) =>
        {
            if (_engine.RequirePassword("验证后退出保护程序（大屏将不再自动锁定）", allowExit: true, out var exitChosen))
            {
                _ = exitChosen;
                _engine.RequestShutdown("托盘口令退出");
            }
        };
        menu.Items.Add(quit);

        if (simulate)
        {
            menu.Items.Add(new ToolStripSeparator());
            var sim = new ToolStripMenuItem("模拟模式（未真正锁屏）") { Enabled = false };
            menu.Items.Add(sim);
        }

        return menu;
    }

    private void ShowStatus()
    {
        var s = _engine.GetStatus();
        MessageBox.Show(
            $"这一端：学生端（装在教室大屏电脑上，学生面前那台）\r\n" +
            $"程序文件：{AppInfo.ExecutableName}\r\n" +
            $"老师电脑上应该装的是：{AppInfo.TeacherEndName}\r\n" +
            "──────────────────────────────\r\n" +
            $"教室名称：{s.Name}\r\n" +
            $"计算机：{s.Machine}\r\n" +
            $"当前状态：{(s.Locked ? "已锁定" : "未锁定")}\r\n" +
            $"状态说明：{s.Reason}\r\n" +
            $"当前节次：{s.CurrentPeriod}\r\n" +
            $"下一步：{s.NextEvent}\r\n" +
            $"下课自动锁屏：{(s.AutoLockOnClassEnd ? "已开启" : "已关闭")}\r\n" +
            $"课表：{(s.TimetableEnabled ? "已配置" : "未配置")}\r\n" +
            "──────────────────────────────\r\n" +
            $"控制口令（填进教师端）：{_engine.Config.ControlToken}\r\n" +
            $"应急热键：{s.EmergencyHotkey}\r\n" +
            $"控制端口：{_engine.Config.ControlPort}    发现端口：{_engine.Config.DiscoveryPort}\r\n" +
            $"配置文件：{s.ConfigPath}",
            "学生端（教室大屏）· 状态", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowDailyPassword()
    {
        var cfg = _engine.Config.DailyPassword;
        var text =
            $"今天的规则：\r\n        {_engine.DailyPasswordDescription()}\r\n\r\n" +
            $"一个合法的例子：\r\n        {_engine.DailyPasswordSample()}\r\n\r\n" +
            $"口令位数：{(cfg.Enabled ? cfg.Length : 0)}    每天最多试错：{(cfg.MaxAttemptsPerDay > 0 ? cfg.MaxAttemptsPerDay + " 次" : "不限制")}\r\n" +
            $"今天的剩余尝试次数：{(_engine.RemainingAttempts == int.MaxValue ? "不限制" : _engine.RemainingAttempts + " 次")}\r\n\r\n" +
            (cfg.Enabled
                ? "⚠ 这个规则只要求「包含」今天的星期数字，随机乱按也有不小概率通过。\r\n" +
                  "   它只是给老师用的便捷入口，真正的安全边界是 U 盘密钥和教师端固定口令。\r\n" +
                  "   想加强：在教师端把「至少出现次数」调到 3~4，或指定必须出现的位置。"
                : "每日口令当前未启用，只能用固定口令解锁。");

        MessageBox.Show(text, "今日口令规则", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>动态列出当前插着的可移动磁盘，让老师一键登记为密钥。</summary>
    private void RebuildUsbCaptureMenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();

        var drives = _engine.UsbMonitor.ScanNow();
        if (drives.Count == 0)
        {
            parent.DropDownItems.Add(new ToolStripMenuItem("（没有检测到可移动磁盘）") { Enabled = false });
            return;
        }

        foreach (var d in drives)
        {
            var label = $"{d.Root}  {d.Label}  序列号 {d.Serial}{(d.HasKeyFile ? "  [含密钥文件]" : "")}";
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) =>
            {
                if (!_engine.UsbMonitor.TryCapture(d.Root, out var message))
                {
                    MessageBox.Show(message, "登记失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _engine.UsbMonitor.Update(_engine.Config.UsbKey);
                _engine.UsbMonitor.RefreshPresence();
                _engine.SaveConfig();

                MessageBox.Show(
                    message + "\r\n\r\n以后插上这个 U 盘会自动解锁，拔掉会自动重新锁定。\r\n" +
                    "（如果只想登记、不想插着就解锁，可以在「U 盘密钥状态」里关掉对应开关，或到教师端改）",
                    "登记成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            parent.DropDownItems.Add(item);
        }
    }

    private static void AppendTrayLog(string message) => Log.Info("Tray", message);

    private void RefreshTray()
    {
        try
        {
            var locked = _engine.IsLocked;
            _tray.Icon = locked ? _iconLocked : _iconIdle;
            var text = $"学生端·大屏保护\r\n{(locked ? "已锁定" : "未锁定")} · {_engine.Config.ScreenName}";
            _tray.Text = text.Length > 63 ? text[..63] : text; // NotifyIcon.Text 上限 63 字符
        }
        catch { }
    }

    private static void OpenPath(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            else if (File.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else
                MessageBox.Show("文件不存在：\r\n" + path, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("打开失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static Icon CreateIcon(Color accent)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var shield = new SolidBrush(Color.FromArgb(230, 16, 34, 52));
            g.FillEllipse(shield, 1, 1, 30, 30);

            using var pen = new Pen(accent, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, 10, 7, 12, 12, 180, 180);

            using var body = new SolidBrush(accent);
            g.FillRectangle(body, 9, 15, 14, 11);
            using var key = new SolidBrush(Color.FromArgb(230, 16, 34, 52));
            g.FillEllipse(key, 14, 18, 4, 4);
        }

        var handle = bmp.GetHicon();
        using var temp = Icon.FromHandle(handle);
        return (Icon)temp.Clone();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _refresh.Stop(); _refresh.Dispose(); } catch { }
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { _engine.Dispose(); } catch { }
            try { _iconLocked.Dispose(); _iconIdle.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }
}
