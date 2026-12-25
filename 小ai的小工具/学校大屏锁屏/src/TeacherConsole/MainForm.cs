using System.Text;
using ScreenGuard.Core;

namespace TeacherConsole;

/// <summary>教师端主界面。布局全部用 FlowLayoutPanel，保证 150% / 200% DPI 缩放也不重叠。</summary>
public sealed class MainForm : Form
{
    private readonly TeacherConfig _config;
    private readonly Dictionary<string, Device> _devices = new(StringComparer.OrdinalIgnoreCase);

    private readonly TextBox _tokenBox = new();
    private readonly TextBox _manualBox = new();
    private readonly ListView _list = new();
    private readonly TextBox _log = new();
    private readonly Label _status = new();
    private readonly System.Windows.Forms.Timer _autoScan = new();

    private readonly List<Button> _busyButtons = new();
    private Panel _rightPanel = null!;
    private FlowLayoutPanel _btnColumn = null!;
    private bool _busy;

    public MainForm(TeacherConfig config)
    {
        _config = config;

        Text = "教师端（装老师电脑） · 教室大屏控制台";
        MinimumSize = new Size(880, 560);
        // 只在代码里创建窗体时，必须显式给出“设计基准尺寸”，
        // WinForms 才会在 125% / 150% / 200% 缩放时把窗口和控件一起放大。
        AutoScaleDimensions = new SizeF(7F, 17F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(Math.Max(880, config.WindowWidth), Math.Max(560, config.WindowHeight));
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Color.FromArgb(245, 247, 250);

        BuildUi();
        LoadDevicesFromConfig();

        Shown += async (_, _) =>
        {
            AppendLog($"布局自检：窗口客户区 {ClientSize.Width}x{ClientSize.Height}，" +
                      $"右侧面板宽 {_rightPanel.Width}（客户区 {_rightPanel.ClientSize.Width}），" +
                      $"按钮宽 {(_btnColumn.Controls.Count > 0 ? _btnColumn.Controls[0].Width : 0)}，" +
                      $"缩放 {DeviceDpi} DPI");
            AppendLog("教师端已启动。正在扫描局域网内的大屏…");
            await ScanAsync();
            _autoScan.Interval = 5000;
            _autoScan.Tick += async (_, _) => await ScanAsync(silent: true);
            _autoScan.Start();
        };

        FormClosing += (_, _) =>
        {
            _config.WindowWidth = ClientSize.Width;
            _config.WindowHeight = ClientSize.Height;
            SaveConfig();
        };
    }

    // ------------------------------------------------------------------
    // 界面
    // ------------------------------------------------------------------

    private void BuildUi()
    {
        // ---------- 顶部身份横幅：一眼分清教师端 / 学生端 ----------
        // 用 Dock=Top + AutoSize，高度跟着字体走，不会在 150% / 200% 缩放下被裁掉一行
        var banner = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = Color.FromArgb(21, 101, 192),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 10f),
            Padding = new Padding(16, 8, 16, 8),
            Text =
                "这是【教师端】，装在老师的电脑上，用来远程锁定 / 解锁教室大屏。\r\n" +
                "教室大屏那台电脑上要装的是另一个文件：「学生端-教室大屏电脑.exe」——别弄反了。",
        };

        // ---------- 顶部工具条（自动布局，不写死坐标） ----------
        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.White,
            Padding = new Padding(14, 10, 14, 10),
        };

        var row1 = NewRow();
        _tokenBox.Font = new Font("Consolas", 10.5f);
        _tokenBox.Text = _config.ControlToken;
        _tokenBox.Width = 200;
        _tokenBox.Margin = new Padding(0, 3, 8, 0);

        var btnSaveToken = ToolButton("保存口令", Color.FromArgb(0, 121, 107));
        btnSaveToken.Click += (_, _) =>
        {
            _config.ControlToken = _tokenBox.Text.Trim();
            SaveConfig();
            AppendLog("控制口令已保存到本机配置。");
            RefreshStatusBar();
        };

        var btnScan = ToolButton("扫描大屏", Color.FromArgb(25, 118, 210));
        btnScan.Click += async (_, _) => await ScanAsync();

        row1.Controls.AddRange(new Control[]
        {
            RowLabel("控制口令："), _tokenBox, btnSaveToken, btnScan,
        });

        var row2 = NewRow();
        _manualBox.Font = new Font("Consolas", 10.5f);
        _manualBox.Text = Protocol.LocalIPv4();
        _manualBox.Width = 160;
        _manualBox.Margin = new Padding(0, 3, 8, 0);

        var btnAdd = ToolButton("添加", Color.FromArgb(84, 110, 122));
        btnAdd.Click += (_, _) => AddManual(_manualBox.Text);

        var btnRemove = ToolButton("移除选中", Color.FromArgb(84, 110, 122));
        btnRemove.Click += (_, _) => RemoveSelected();

        var btnSelectAll = ToolButton("全选", Color.FromArgb(84, 110, 122));
        btnSelectAll.Click += (_, _) => SetAllChecked(true);

        var btnSelectNone = ToolButton("全不选", Color.FromArgb(84, 110, 122));
        btnSelectNone.Click += (_, _) => SetAllChecked(false);

        row2.Controls.AddRange(new Control[]
        {
            RowLabel("手动添加 IP："), _manualBox, btnAdd, btnRemove, btnSelectAll, btnSelectNone,
        });

        top.Controls.Add(row1);
        top.Controls.Add(row2);

        // ---------- 右侧操作区 ----------
        var right = new Panel { Dock = DockStyle.Right, Width = 236, BackColor = Color.White, Padding = new Padding(12, 12, 12, 12) };
        _rightPanel = right;

        var btnLock = ActionButton("锁 定 大 屏", Color.FromArgb(198, 40, 40), big: true);
        var btnUnlock = ActionButton("解 除 锁 定", Color.FromArgb(46, 125, 50), big: true);
        var btnRefresh = ActionButton("刷新状态", Color.FromArgb(25, 118, 210));
        var btnSchedule = ActionButton("编辑课表与设置", Color.FromArgb(84, 110, 122));
        var btnUnlockCfg = ActionButton("解锁方式设置…", Color.FromArgb(106, 27, 154));
        var btnPush = ActionButton("下发课表 / 设置", Color.FromArgb(230, 126, 34));
        var btnReadBack = ActionButton("读取大屏设置", Color.FromArgb(84, 110, 122));
        var btnLog = ActionButton("打开日志文件夹", Color.FromArgb(120, 130, 140));

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(0),
        };
        flow.Controls.AddRange(new Control[]
        {
            btnLock, btnUnlock, btnRefresh, btnSchedule, btnUnlockCfg, btnPush, btnReadBack, btnLog,
        });
        _btnColumn = flow;

        // 右侧面板宽度由按钮“自己算出来的最合适宽度”决定，
        // 完全不依赖设计期像素，也不依赖 DPI 缩放比例，任何缩放下都不会裁切文字。
        void FitButtons()
        {
            if (flow.Controls.Count == 0) return;

            var need = 0;
            foreach (Control c in flow.Controls)
                if (c is Button b) need = Math.Max(need, b.PreferredSize.Width);

            if (need <= 0) return;

            var target = Math.Min(
                need + right.Padding.Horizontal + SystemInformation.VerticalScrollBarWidth + 6,
                Math.Max(260, ClientSize.Width / 3));

            if (right.Width != target) right.Width = target;
        }

        flow.Layout += (_, _) => FitButtons();
        flow.HandleCreated += (_, _) => FitButtons();
        right.Layout += (_, _) => FitButtons();
        Shown += (_, _) => FitButtons();

        right.Controls.Add(flow);

        // ---------- 中部列表 + 底部日志 ----------
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 360,
            BackColor = Color.FromArgb(220, 225, 230),
        };

        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.GridLines = true;
        _list.CheckBoxes = true;
        _list.HideSelection = false;
        _list.Dock = DockStyle.Fill;
        _list.Font = new Font("Microsoft YaHei UI", 10f);
        _list.Columns.Add("大屏名称", 180);
        _list.Columns.Add("IP 地址", 120);
        _list.Columns.Add("状态", 100);
        _list.Columns.Add("当前节次", 110);
        _list.Columns.Add("下一步", 170);
        _list.Columns.Add("今日口令规则", 230);
        _list.Columns.Add("U 盘密钥", 130);

        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Dock = DockStyle.Fill;
        _log.BackColor = Color.FromArgb(30, 34, 40);
        _log.ForeColor = Color.FromArgb(200, 220, 235);
        _log.Font = new Font("Consolas", 9.5f);
        _log.BorderStyle = BorderStyle.None;

        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_log);
        split.Panel2MinSize = 80;

        _status.Dock = DockStyle.Bottom;
        _status.AutoSize = true;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(14, 5, 14, 5);
        _status.BackColor = Color.FromArgb(230, 235, 240);
        _status.AutoEllipsis = true;
        _status.Text = "就绪";

        Controls.Add(split);
        Controls.Add(right);
        Controls.Add(top);
        Controls.Add(banner);
        Controls.Add(_status);

        // ---------- 事件 ----------
        btnLock.Click += async (_, _) => await SendToTargetsAsync(Cmds.Lock, "锁定");
        btnUnlock.Click += async (_, _) => await SendToTargetsAsync(Cmds.Unlock, "解锁");
        btnRefresh.Click += async (_, _) => await RefreshStatusAsync();
        btnSchedule.Click += (_, _) => EditSchedule();
        btnUnlockCfg.Click += (_, _) => EditUnlockSettings();
        btnPush.Click += async (_, _) => await PushAsync();
        btnReadBack.Click += async (_, _) => await ReadBackAsync();
        btnLog.Click += (_, _) => OpenLogFolder();

        _list.DoubleClick += async (_, _) => await RefreshStatusAsync(_list.SelectedItems.Count > 0 ? SelectedDevices() : null);

        _busyButtons.AddRange(new[] { btnLock, btnUnlock, btnRefresh, btnSchedule, btnUnlockCfg, btnPush, btnReadBack, btnScan });
    }

    private static FlowLayoutPanel NewRow() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        WrapContents = false,
        FlowDirection = FlowDirection.LeftToRight,
        Margin = new Padding(0, 0, 0, 6),
        Padding = new Padding(0),
    };

    private static Label RowLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(0, 8, 4, 0),
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static Button ToolButton(string text, Color back) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(0, 28),
        Padding = new Padding(12, 0, 12, 0),
        Margin = new Padding(0, 3, 8, 0),
        FlatStyle = FlatStyle.Flat,
        BackColor = back,
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", 9.5f),
        Cursor = Cursors.Hand,
        UseVisualStyleBackColor = false,
    };

    private static Button ActionButton(string text, Color back, bool big = false) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(150, big ? 50 : 34),
        Padding = new Padding(16, 0, 16, 0),
        Margin = new Padding(0, 0, 0, 8),
        FlatStyle = FlatStyle.Flat,
        BackColor = back,
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", big ? 12f : 10f, big ? FontStyle.Bold : FontStyle.Regular),
        Cursor = Cursors.Hand,
        UseVisualStyleBackColor = false,
        TextAlign = ContentAlignment.MiddleCenter,
    };

    // ------------------------------------------------------------------
    // 设备列表
    // ------------------------------------------------------------------

    private void LoadDevicesFromConfig()
    {
        foreach (var item in _config.ManualDevices) AddManual(item, quiet: true);
        RefreshList();
    }

    private Device? FindByAddress(string address, int port) =>
        _devices.Values.FirstOrDefault(d =>
            string.Equals(d.Address, address, StringComparison.OrdinalIgnoreCase) && d.Port == port);

    private void AddManual(string text, bool quiet = false)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;

        var address = text;
        var port = _config.ControlPort;
        var idx = text.LastIndexOf(':');
        if (idx > 0 && int.TryParse(text[(idx + 1)..], out var p)) { address = text[..idx]; port = p; }

        if (FindByAddress(address, port) is { } existing)
        {
            if (!quiet) AppendLog($"已存在：{existing.Endpoint}");
            return;
        }

        var id = $"a:{address}:{port}";
        _devices[id] = new Device { Id = id, Address = address, Port = port, Name = $"(手动) {address}", Manual = true };

        if (!_config.ManualDevices.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            _config.ManualDevices.Add(text);
            SaveConfig();
        }

        RefreshList();
        if (!quiet) AppendLog($"已手动添加 {address}:{port}，正在探测…");
    }

    private void RemoveSelected()
    {
        var targets = SelectedDevices().ToList();
        if (targets.Count == 0) { AppendLog("请先选中要移除的行。"); return; }

        foreach (var d in targets)
        {
            _devices.Remove(d.Key);
            _config.ManualDevices.RemoveAll(m =>
                string.Equals(m, d.Address, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m, d.Endpoint, StringComparison.OrdinalIgnoreCase));
        }
        SaveConfig();
        RefreshList();
        AppendLog($"已移除 {targets.Count} 台设备。");
    }

    private Device[] SelectedDevices() =>
        _list.SelectedItems.Cast<ListViewItem>()
             .Select(i => i.Tag as Device)
             .Where(d => d is not null)
             .Cast<Device>()
             .ToArray();

    /// <summary>勾选的大屏；没有勾选就退回当前选中行。</summary>
    private List<Device> TargetDevices()
    {
        var checkedDevices = _list.Items.Cast<ListViewItem>()
            .Where(i => i.Checked)
            .Select(i => i.Tag as Device)
            .Where(d => d is not null)
            .Cast<Device>()
            .ToList();

        return checkedDevices.Count > 0 ? checkedDevices : SelectedDevices().ToList();
    }

    private void SetAllChecked(bool value)
    {
        foreach (ListViewItem item in _list.Items) item.Checked = value;
    }

    private void RefreshList()
    {
        var checkedKeys = _list.Items.Cast<ListViewItem>()
            .Where(i => i.Checked)
            .Select(i => (i.Tag as Device)?.Key)
            .Where(k => k is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _list.BeginUpdate();
        _list.Items.Clear();

        foreach (var d in _devices.Values.OrderBy(d => d.Name, StringComparer.CurrentCulture))
        {
            var item = new ListViewItem(new[]
            {
                d.Name,
                d.Address + (d.Port == Protocol.DefaultControlPort ? "" : ":" + d.Port),
                d.StateText,
                d.CurrentPeriod,
                d.NextEvent,
                d.DailyPasswordInfo,
                d.UsbKeyInfo.Split('\r', '\n').FirstOrDefault() ?? "",
            })
            {
                Tag = d,
                Checked = checkedKeys.Count == 0 || checkedKeys.Contains(d.Key),
            };

            if (!d.Online) item.ForeColor = Color.FromArgb(130, 130, 130);
            else if (d.Locked) { item.BackColor = Color.FromArgb(255, 235, 235); item.ForeColor = Color.FromArgb(150, 30, 30); }
            else { item.BackColor = Color.FromArgb(235, 250, 238); item.ForeColor = Color.FromArgb(25, 105, 45); }

            _list.Items.Add(item);
        }

        _list.EndUpdate();
        RefreshStatusBar();
    }

    private void RefreshStatusBar()
    {
        var online = _devices.Values.Count(d => d.Online);
        var locked = _devices.Values.Count(d => d.Online && d.Locked);
        _status.Text =
            $"共 {_devices.Count} 台大屏　在线 {online} 台　已锁定 {locked} 台　|　" +
            $"本机 IP {Protocol.LocalIPv4()}　|　口令{(string.IsNullOrEmpty(_config.ControlToken) ? "未设置（无法控制）" : "已设置")}　|　" +
            "勾选多台可批量操作，不勾选则只操作选中行";
    }

    // ------------------------------------------------------------------
    // 网络操作
    // ------------------------------------------------------------------

    private async Task ScanAsync(bool silent = false)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            var found = await DiscoveryClient.ScanAsync(_config.DiscoveryPort, silent ? 600 : 1200);
            var distinctMachines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var reply in found)
            {
                var device = UpsertFromDiscovery(reply);
                distinctMachines.Add(device.Key);
            }

            RefreshList();
            if (!silent)
                AppendLog($"扫描完成：收到 {found.Count} 条广播应答，去重后共 {distinctMachines.Count} 台大屏在线。");

            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            AppendLog("扫描失败：" + ex.Message);
        }
        finally { SetBusy(false); }
    }

    /// <summary>
    /// 把一条发现应答并入设备表。
    /// 关键点：同一台大屏可能有多个网卡，会从不同源 IP 回应同一个广播，
    /// 因此有计算机名时按“计算机名 + 端口”合并成一条记录。
    /// </summary>
    private Device UpsertFromDiscovery(DiscoveryReply reply)
    {
        var port = reply.Port > 0 ? reply.Port : _config.ControlPort;
        var machine = (reply.Machine ?? "").Trim();
        var addrId = $"a:{reply.Address}:{port}";
        var stableId = machine.Length > 0 ? $"m:{machine.ToLowerInvariant()}:{port}" : addrId;

        Device? dev = null;
        if (_devices.TryGetValue(stableId, out var byStable)) dev = byStable;
        else if (!string.Equals(stableId, addrId, StringComparison.OrdinalIgnoreCase) &&
                 _devices.TryGetValue(addrId, out var byAddr)) dev = byAddr;

        if (dev is null)
        {
            dev = new Device { Address = reply.Address, Port = port };
            AppendLog($"发现大屏：{reply.Name} @ {reply.Address}:{port}");
        }

        // 重新挂到稳定键上，顺手清掉旧的地址键，避免同一台机器留下多条记录
        _devices.Remove(addrId);
        _devices.Remove(stableId);

        dev.Id = stableId;
        dev.Address = reply.Address;
        dev.Port = port;
        dev.Name = reply.Name;
        dev.Machine = machine;
        dev.Version = reply.Version;
        dev.Locked = reply.Locked;
        dev.Online = true;
        dev.LastError = "";
        dev.LastSeen = DateTime.Now;

        _devices[stableId] = dev;
        return dev;
    }

    private async Task RefreshStatusAsync(IReadOnlyList<Device>? only = null)
    {
        var targets = (only ?? _devices.Values.ToList()).ToList();
        if (targets.Count == 0) return;

        foreach (var d in targets)
        {
            var reply = await ControlClient.SendAsync(d.Address,
                new GuardRequest { Token = _config.ControlToken, Cmd = Cmds.Status },
                d.Port, 2000);
            d.Apply(reply);
        }

        RefreshList();
    }

    private async Task SendToTargetsAsync(string cmd, string actionName)
    {
        var targets = TargetDevices();
        if (targets.Count == 0) { AppendLog("没有可操作的大屏，请先勾选或选中一行。"); return; }
        if (_config.ControlToken.Length == 0) { AppendLog("请先填写并保存控制口令。"); return; }

        SetBusy(true);
        var ok = 0;
        try
        {
            foreach (var d in targets)
            {
                var reply = await ControlClient.SendAsync(d.Address,
                    new GuardRequest { Token = _config.ControlToken, Cmd = cmd }, d.Port, 3000);
                d.Apply(reply);
                if (reply.Ok) { ok++; AppendLog($"【{actionName}】{d.Name} ({d.Endpoint}) → {reply.Message}"); }
                else AppendLog($"【{actionName}】{d.Name} ({d.Endpoint}) 失败：{reply.Error}");
            }
            RefreshList();
            _status.Text = $"{actionName}完成：成功 {ok}/{targets.Count} 台";
        }
        catch (Exception ex)
        {
            AppendLog($"{actionName}异常：" + ex.Message);
        }
        finally { SetBusy(false); }
    }

    private async Task PushAsync()
    {
        var targets = TargetDevices();
        if (targets.Count == 0) { AppendLog("没有可操作的大屏，请先勾选或选中一行。"); return; }
        if (_config.ControlToken.Length == 0) { AppendLog("请先填写并保存控制口令。"); return; }

        if (_config.Timetable.Periods.Count == 0)
        {
            var r = MessageBox.Show("本地还没有编辑作息表，是否仍然下发“设置”（锁屏文字 / 开关）？",
                "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
        }

        SetBusy(true);
        var ok = 0;
        try
        {
            foreach (var d in targets)
            {
                if (_config.Timetable.Periods.Count > 0)
                {
                    var r1 = await ControlClient.SendAsync(d.Address, new GuardRequest
                    {
                        Token = _config.ControlToken,
                        Cmd = Cmds.SetSchedule,
                        Timetable = _config.Timetable,
                    }, d.Port, 4000);
                    AppendLog(r1.Ok
                        ? $"【下发课表】{d.Name} → {r1.Message}"
                        : $"【下发课表】{d.Name} 失败：{r1.Error}");
                    if (!r1.Ok) continue;
                }

                var r2 = await ControlClient.SendAsync(d.Address, new GuardRequest
                {
                    Token = _config.ControlToken,
                    Cmd = Cmds.SetSettings,
                    Settings = _config.Settings,
                }, d.Port, 4000);
                AppendLog(r2.Ok
                    ? $"【下发设置】{d.Name} → {r2.Message}"
                    : $"【下发设置】{d.Name} 失败：{r2.Error}");
                if (r2.Ok) ok++;
            }
            await RefreshStatusAsync(targets);
            _status.Text = $"下发完成：成功 {ok}/{targets.Count} 台";
        }
        catch (Exception ex)
        {
            AppendLog("下发异常：" + ex.Message);
        }
        finally { SetBusy(false); }
    }

    // ------------------------------------------------------------------
    // 从大屏读回设置
    // ------------------------------------------------------------------

    /// <summary>从大屏读回当前设置，载入本机编辑器。</summary>
    private async Task ReadBackAsync()
    {
        var targets = TargetDevices();
        if (targets.Count == 0) { AppendLog("没有可操作的大屏，请先勾选或选中一行。"); return; }

        SetBusy(true);
        try
        {
            Device? donor = null;
            var ok = 0;

            foreach (var d in targets)
            {
                var reply = await ControlClient.SendAsync(d.Address,
                    new GuardRequest { Token = _config.ControlToken, Cmd = Cmds.Status }, d.Port, 3000);
                d.Apply(reply);

                if (!reply.Ok) { AppendLog($"【读取设置】{d.Name} 失败：{reply.Error}"); continue; }

                ok++;
                AppendLog($"【读取设置】{d.Name}（{d.Endpoint}）");
                AppendLog($"    今日口令规则：{d.DailyPasswordInfo}");
                foreach (var line in d.UsbKeyInfo.Split('\r', '\n', StringSplitOptions.RemoveEmptyEntries))
                    AppendLog("    " + line);
                AppendLog($"    应急热键：{d.EmergencyHotkey}");

                if (donor is null && d.Settings is not null) donor = d;
            }

            if (donor?.Settings is not null)
            {
                AdoptSettings(donor.Settings);
                SaveConfig();
                AppendLog($"已把「{donor.Name}」的设置载入本机编辑器（共读取 {ok} 台大屏）。");
                AppendLog("注意：口令类字段不会通过局域网回传，仍是本机保存的值。");
            }
            else if (ok > 0)
            {
                AppendLog("大屏没有返回设置快照（可能是旧版本），只更新了状态。");
            }

            RefreshList();
        }
        catch (Exception ex)
        {
            AppendLog("读取设置异常：" + ex.Message);
        }
        finally { SetBusy(false); }
    }

    /// <summary>把大屏回传的设置快照合并进本机编辑器（口令字段一律不动）。</summary>
    private void AdoptSettings(SettingsPatch src)
    {
        var s = _config.Settings;

        s.LockTitle = src.LockTitle ?? s.LockTitle;
        s.LockMessage = src.LockMessage ?? s.LockMessage;
        s.UnlockHint = src.UnlockHint ?? s.UnlockHint;
        s.FooterText = src.FooterText ?? s.FooterText;
        s.AutoLockOnClassEnd = src.AutoLockOnClassEnd ?? s.AutoLockOnClassEnd;
        s.AutoUnlockOnClassStart = src.AutoUnlockOnClassStart ?? s.AutoUnlockOnClassStart;
        s.LockOutsidePeriods = src.LockOutsidePeriods ?? s.LockOutsidePeriods;
        s.BlockKeyboardShortcuts = src.BlockKeyboardShortcuts ?? s.BlockKeyboardShortcuts;
        s.EnforceSystemPolicies = src.EnforceSystemPolicies ?? s.EnforceSystemPolicies;
        s.LockOnStartup = src.LockOnStartup ?? s.LockOnStartup;
        s.BackgroundColor = src.BackgroundColor ?? s.BackgroundColor;
        s.BackgroundColor2 = src.BackgroundColor2 ?? s.BackgroundColor2;
        s.AccentColor = src.AccentColor ?? s.AccentColor;
        s.EmergencyHotkey = src.EmergencyHotkey ?? s.EmergencyHotkey;
        if (src.DailyPassword is not null) s.DailyPassword = src.DailyPassword;
        if (src.UsbKey is not null) s.UsbKey = src.UsbKey;
        if (src.SecretUnlock is not null) s.SecretUnlock = src.SecretUnlock;
    }

    // ------------------------------------------------------------------
    // 解锁方式（每日口令 / U 盘密钥 / 应急热键）
    // ------------------------------------------------------------------

    private void EditUnlockSettings()
    {
        var s = _config.Settings;
        s.DailyPassword ??= new DailyPasswordRule();
        s.UsbKey ??= new UsbKeyConfig();
        s.SecretUnlock ??= new SecretUnlockConfig();

        using var dlg = new UnlockSettingsForm(s.DailyPassword, s.UsbKey, s.EmergencyHotkey, s.EmergencyPassword,
            s.ClassIslandLink, s.SecretUnlock);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        s.DailyPassword = dlg.DailyPassword;
        s.UsbKey = dlg.UsbKey;
        s.ClassIslandLink = dlg.ClassIslandLink;
        s.SecretUnlock = dlg.SecretUnlock;
        s.EmergencyHotkey = dlg.EmergencyHotkey;
        s.EmergencyPassword = dlg.EmergencyPassword;
        SaveConfig();

        AppendLog("解锁方式已保存到本机：");
        AppendLog("    今日口令规则：" + DailyPasswordRules.Describe(DateTime.Now, dlg.DailyPassword));
        AppendLog("    U 盘密钥：" + (dlg.UsbKey.Enabled
            ? $"已启用（{dlg.UsbKey.Match}，已登记 {dlg.UsbKey.VolumeSerials.Count} 个序列号）"
            : "未启用"));
        AppendLog("    ClassIsland 联动：" + (dlg.ClassIslandLink.Enabled
            ? $"已启用（上课→{(dlg.ClassIslandLink.UnlockOnClass ? "解锁" : "不动")}，" +
              $"课间→{(dlg.ClassIslandLink.LockOnBreakingTime ? "锁定" : "不动")}，" +
              $"放学→{(dlg.ClassIslandLink.LockOnAfterSchool ? "锁定" : "不动")}）"
            : "未启用"));
        AppendLog("    应急热键：" + dlg.EmergencyHotkey);
        AppendLog("    秘密解锁序列：" + (_config.Settings.SecretUnlock?.Enabled == true
            ? $"{dlg.SecretUnlock.Describe()}" +
              (dlg.SecretUnlock.RequirePassword ? "（按完还要输口令）" : "（按完直接解锁）")
            : "未启用"));
        AppendLog("点【下发课表 / 设置】推送到大屏。");
    }

    // ------------------------------------------------------------------
    // 课表编辑
    // ------------------------------------------------------------------

    private void EditSchedule()
    {
        using var editor = new ScheduleEditorForm(_config.Timetable, _config.Settings);
        if (editor.ShowDialog(this) != DialogResult.OK) return;

        _config.Timetable = editor.Timetable;
        _config.Settings = editor.Settings;
        SaveConfig();
        AppendLog($"课表已保存到本机（{_config.Timetable.Periods.Count} 节），" +
                  $"上课日：{string.Join("、", _config.Timetable.Weekdays.Select(ScheduleEngine.WeekdayName))}。" +
                  "点击【下发课表 / 设置】推送到大屏。");
    }

    // ------------------------------------------------------------------
    // 杂项
    // ------------------------------------------------------------------

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var b in _busyButtons) b.Enabled = !busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    private void AppendLog(string message)
    {
        if (InvokeRequired) { BeginInvoke(() => AppendLog(message)); return; }

        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        var text = _log.TextLength > 200_000 ? _log.Text[^120_000..] : _log.Text;

        _log.Text = text + line + Environment.NewLine;
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private void SaveConfig()
    {
        try { Json.TrySave(AppPaths.TeacherConfigFile, _config); }
        catch (Exception ex) { AppendLog("保存配置失败：" + ex.Message); }
    }

    private void OpenLogFolder()
    {
        try
        {
            AppPaths.EnsureCreated();
            if (!Directory.Exists(AppPaths.LogDir)) Directory.CreateDirectory(AppPaths.LogDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogDir}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("打开失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
