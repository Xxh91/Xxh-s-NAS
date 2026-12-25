using System.Diagnostics;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// 大屏端的大脑：状态机 + 调度 + 网络控制 + 加固。
/// 所有会碰到窗口的操作都通过 RunOnUi 回到 UI 线程执行。
/// </summary>
public sealed class GuardEngine : IDisposable
{
    private readonly Control _dispatcher = new();
    private readonly KeyboardHook _hook = new();
    private readonly LockManager _locks;
    private readonly PolicyEnforcer _policies = new();
    private readonly UsbKeyMonitor _usb = new();
    private readonly ClassIslandLink _classIsland = new();

    private GuardConfig _config;
    private ControlServer? _server;
    private DiscoveryServer? _discovery;
    private System.Windows.Forms.Timer? _scheduleTimer;
    private System.Windows.Forms.Timer? _guardTimer;

    private DateTime _lastScheduleScan = DateTime.Now;
    private DateTime _manualUnlockUntil = DateTime.MinValue;
    private Process? _watchdog;
    private EventWaitHandle _stopEvent = null!;
    private DateTime _lastWatchdogCheck = DateTime.MinValue;
    private bool _promptOpen;
    private bool _disposed;

    public GuardEngine(GuardConfig config, bool simulate = false)
    {
        _config = config;
        Simulate = simulate;
        _locks = new LockManager(config);
        _ = _dispatcher.Handle; // 在 UI 线程上强制创建句柄，供跨线程 Invoke 使用

        _hook.EmergencyHotkeyPressed += () => PostToUi(OnEmergencyHotkey);
        _hook.PanicKeysPressed += keys => PostToUi(() => Log.Warn("Hook", $"收到解卡组合键 {keys}，已放行所有按键"));

        _usb.KeyInserted += OnUsbKeyInserted;
        _usb.KeyRemoved += OnUsbKeyRemoved;
        _usb.Update(_config.UsbKey);

        // ClassIsland 联动：IPC 回调在后台线程，这里用 PostToUi 回到 UI 线程再动窗口
        _classIsland.ClassStarted += _ => PostToUi(OnClassIslandClass);
        _classIsland.BreakingTimeStarted += _ => PostToUi(OnClassIslandBreakingTime);
        _classIsland.AfterSchool += _ => PostToUi(OnClassIslandAfterSchool);

        _hook.SecretUnlocked += () => PostToUi(OnSecretUnlocked);

        ApplyHotkeyConfig();
    }

    public bool IsLocked { get; private set; }

    /// <summary>模拟模式：只跑网络 / 调度 / 状态，不真的锁屏、不改注册表。用于调试和演示。</summary>
    public bool Simulate { get; }

    public string LastReason { get; private set; } = "";
    public string LastSource { get; private set; } = "";
    public DateTime LastChange { get; private set; } = DateTime.Now;
    public GuardConfig Config => _config;

    public event Action? StateChanged;

    /// <summary>关闭保护程序（老师验证通过后调用）。</summary>
    public event Action? ShutdownRequested;

    // ------------------------------------------------------------------
    // 启动 / 停止
    // ------------------------------------------------------------------

    public void Start()
    {
        RunOnUi(() =>
        {
            _stopEvent = Watchdog.CreateStopEvent();
            try { _stopEvent.Reset(); } catch { }

            _hook.Blocking = false;
            _hook.Install();

            _server = new ControlServer(_config.ControlPort, HandleRequest)
            {
                CurrentToken = () => _config.ControlToken,
                Validate = ValidateControlToken,
            };
            try { _server.Start(); }
            catch (Exception ex) { Log.Error("Engine", $"控制服务启动失败（端口 {_config.ControlPort} 可能被占用）", ex); }

            _discovery = new DiscoveryServer(_config.DiscoveryPort, BuildDiscoveryReply);
            try { _discovery.Start(); }
            catch (Exception ex) { Log.Error("Engine", $"发现服务启动失败（端口 {_config.DiscoveryPort} 可能被占用）", ex); }

            // U 盘密钥监控（插上解锁 / 拔掉重锁）
            _usb.Update(_config.UsbKey);
            if (_config.UsbKey.Enabled)
                Log.Info("Engine", $"U 盘密钥已启用：匹配方式={_config.UsbKey.Match}，已登记 {_config.UsbKey.VolumeSerials.Count} 个序列号");

            // ClassIsland 联动（上课解锁 / 课间、放学锁定）
            _classIsland.Start(_config.ClassIslandLink);

            _scheduleTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _scheduleTimer.Tick += (_, _) => OnScheduleTick();
            _scheduleTimer.Start();

            _guardTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _guardTimer.Tick += (_, _) => OnGuardTick();
            _guardTimer.Start();

            _lastScheduleScan = DateTime.Now;
            Log.Info("Engine", $"大屏端已启动：{_config.ScreenName} @ {Protocol.MachineName}");

            if (_config.LockOnStartup)
                Lock("开机 / 启动保护", "startup");

            StartWatchdogIfNeeded();
        });
    }

    private void ApplyHotkeyConfig()
    {
        var (vk, mods) = HotkeyParser.Parse(_config.EmergencyHotkey);
        _hook.EmergencyVirtualKey = vk;
        _hook.EmergencyModifiers = mods;
        _hook.EmergencyEnabled = vk != 0;

        // 秘密解锁序列（上上下下左左右右）
        _hook.ConfigureSecret(_config.SecretUnlock);
    }

    /// <summary>只有锁定期间才让秘密序列生效，避免平时误触。</summary>
    private void SyncSecretSequence()
    {
        _hook.SecretEnabled = IsLocked && !Simulate && _config.SecretUnlock.IsUsable;
    }

    private void StartWatchdogIfNeeded()
    {
        if (!_config.EnableWatchdog || Simulate) return;
        if (_watchdog is { HasExited: false }) return;

        try
        {
            var exe = AppInfo.ExecutablePath;
            var psi = new ProcessStartInfo(exe, $"--watchdog {Environment.ProcessId}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            _watchdog = Process.Start(psi);
            Log.Info("Engine", $"看门狗已启动 PID={_watchdog?.Id}");
        }
        catch (Exception ex)
        {
            Log.Warn("Engine", "看门狗启动失败: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    // 定时器
    // ------------------------------------------------------------------

    private void OnScheduleTick()
    {
        var now = DateTime.Now;
        var last = _lastScheduleScan;
        _lastScheduleScan = now;

        var gap = now - last;
        if (gap < TimeSpan.Zero) return; // 系统时间被往回改，忽略这一拍

        try
        {
            if (gap > TimeSpan.FromMinutes(5))
            {
                HandleResumeAfterGap(now);
            }
            else if (UseOwnTimetable)
            {
                foreach (var ev in ScheduleEngine.EventsBetween(_config, last, now))
                {
                    if (ev.Action == AutoAction.Lock) Lock(ev.Reason, "auto");
                    else if (ev.Action == AutoAction.Unlock) Unlock(ev.Reason, "auto");
                }
            }

            // 严格模式：不在上课时间内就保持锁定
            if (UseOwnTimetable && !IsLocked && ScheduleEngine.StrictShouldLock(_config, now) && now >= _manualUnlockUntil)
                Lock("非上课时间，保持锁定（严格模式）", "auto");

            RefreshLockText(now);
        }
        catch (Exception ex)
        {
            Log.Error("Engine", "作息调度异常", ex);
        }
    }

    /// <summary>休眠 / 断电 / 长时间无响应之后恢复：默认重新锁定，宁可多锁也不能漏锁。</summary>
    private void HandleResumeAfterGap(DateTime now)
    {
        Log.Warn("Engine", "检测到长时间中断（休眠/关机/时钟跳变），重新评估锁定状态");

        var inPeriod = _config.Timetable.PeriodAt(now) is not null;
        if (inPeriod && _config.AutoUnlockOnClassStart)
        {
            Unlock("恢复后正处于上课时间，自动解锁", "auto");
            return;
        }

        if (_config.AutoLockOnClassEnd || _config.LockOnStartup)
            Lock("系统休眠/中断恢复后重新锁定", "auto");
    }

    private void OnGuardTick()
    {
        if (_disposed) return;

        try
        {
            _hook.EnsureInstalled();

            if (IsLocked && !_promptOpen)
                _locks.Reassert();

            if (DateTime.Now - _lastWatchdogCheck > TimeSpan.FromSeconds(10))
            {
                _lastWatchdogCheck = DateTime.Now;
                StartWatchdogIfNeeded();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Engine", "护栏定时器异常", ex);
        }
    }

    private void RefreshLockText(DateTime now)
    {
        if (!IsLocked) return;
        _locks.UpdateStatus(
            ScheduleEngine.DescribeCurrentPeriod(_config, now),
            ScheduleEngine.DescribeNextEvent(_config, now));
    }

    // ------------------------------------------------------------------
    // 锁定 / 解锁
    // ------------------------------------------------------------------

    /// <summary>
    /// 本机作息表是否生效。
    ///
    /// 规则：
    ///   · ClassIsland 联动已连上且要求「联动时停用本机作息表」→ 本机作息表不生效（ClassIsland 说了算）
    ///   · ClassIsland 联动开着但没连上，且明确要求「不回退」→ 本机作息表也不生效
    ///   · 其它情况 → 本机作息表正常生效
    /// </summary>
    private bool UseOwnTimetable
    {
        get
        {
            var link = _config.ClassIslandLink;
            if (!link.Enabled) return true;
            if (_classIsland.IsConnected && link.SuspendOwnTimetable) return false;
            if (!_classIsland.IsConnected && !link.FallbackToOwnTimetable) return false;
            return true;
        }
    }

    /// <summary>ClassIsland 推送「上课」→ 自动解锁。</summary>
    private void OnClassIslandClass()    {
        if (!_config.ClassIslandLink.Enabled || !_config.ClassIslandLink.UnlockOnClass) return;
        Unlock("ClassIsland：上课", "classisland");
    }

    /// <summary>ClassIsland 推送「课间休息」→ 自动锁定。</summary>
    private void OnClassIslandBreakingTime()
    {
        if (!_config.ClassIslandLink.Enabled || !_config.ClassIslandLink.LockOnBreakingTime) return;
        Lock("ClassIsland：课间休息", "classisland");
    }

    /// <summary>ClassIsland 推送「放学」→ 自动锁定。</summary>
    private void OnClassIslandAfterSchool()
    {
        if (!_config.ClassIslandLink.Enabled || !_config.ClassIslandLink.LockOnAfterSchool) return;
        Lock("ClassIsland：放学", "classisland");
    }

    /// <summary>
    /// 秘密解锁序列（上上下下左左右右）被按对。
    /// 默认直接解锁；如果配置了「还要求口令」，则再弹一次验证框。
    /// </summary>
    private void OnSecretUnlocked()
    {
        var cfg = _config.SecretUnlock;
        if (!cfg.Enabled || !cfg.IsUsable) return;

        Log.Info("Unlock", $"秘密解锁序列匹配成功（{cfg.Describe()}）");

        if (!cfg.RequirePassword)
        {
            Unlock("秘密解锁序列", "secret");
            return;
        }

        if (_promptOpen) return;
        _promptOpen = true;
        try
        {
            var prompt = new PasswordPrompt(
                "序列正确，请再输入解锁口令",
                allowExit: true,
                hint: _config.DailyPassword.PromptHint,
                validator: ValidateLocalPassword)
            {
                Owner = _locks.Windows.FirstOrDefault(w => !w.IsDisposed),
            };

            if (prompt.ShowDialog() != DialogResult.OK) return;

            if (prompt.Result == PasswordPrompt.Choice.Unlock)
                Unlock("秘密序列 + 口令解锁", "secret");
            else if (prompt.Result == PasswordPrompt.Choice.Exit)
                RequestShutdown("教师在本机退出保护程序");
        }
        finally
        {
            _promptOpen = false;
        }
    }

    public void Lock(string reason, string source)
    {
        RunOnUi(() =>
        {
            if (_disposed) return;
            var wasLocked = IsLocked;
            IsLocked = true;
            LastReason = reason;
            LastSource = source;
            LastChange = DateTime.Now;

            _hook.Blocking = _config.BlockKeyboardShortcuts && !Simulate;
            _hook.EnsureInstalled();
            SyncSecretSequence();   // 锁定期间才让秘密序列生效

            if (Simulate)
            {
                if (!wasLocked)
                {
                    Log.Info("Engine", $"[模拟] 已锁定（{source}）：{reason}");
                    StateChanged?.Invoke();
                }
                return;
            }

            if (_config.EnforceSystemPolicies) _policies.Apply(_config);

            _locks.UpdateConfig(_config);
            _locks.Show();
            RefreshLockText(DateTime.Now);

            if (!wasLocked)
            {
                Log.Info("Engine", $"已锁定（{source}）：{reason}");
                StateChanged?.Invoke();
            }
        });
    }

    public void Unlock(string reason, string source)
    {
        RunOnUi(() =>
        {
            if (_disposed) return;
            var wasLocked = IsLocked;
            IsLocked = false;
            LastReason = reason;
            LastSource = source;
            LastChange = DateTime.Now;

            _hook.Blocking = false;
            SyncSecretSequence();   // 解锁后关掉秘密序列，避免平时误触
            if (!Simulate)
            {
                _locks.Hide();
                _policies.Restore();
            }
            KeyboardHook.ReleaseStuckModifiers();

            // 严格模式下老师手动解锁要有一个宽限期，否则下一个 tick 就会被重新锁上
            if (_config.LockOutsidePeriods)
            {
                var minutes = _config.ManualUnlockGraceMinutes;
                _manualUnlockUntil = minutes > 0
                    ? DateTime.Now.AddMinutes(minutes)
                    : NextPeriodStart(DateTime.Now) ?? DateTime.Now.AddMinutes(5);
            }
            else
            {
                _manualUnlockUntil = DateTime.MinValue;
            }

            if (wasLocked)
            {
                Log.Info("Engine", $"已解锁（{source}）：{reason}");
                StateChanged?.Invoke();
            }
        });
    }

    private DateTime? NextPeriodStart(DateTime now)
    {
        var events = ScheduleEngine.EventsBetween(_config, now, now.AddDays(2));
        foreach (var ev in events)
            if (ev.Action == AutoAction.Unlock) return ev.Time;
        return null;
    }

    // ------------------------------------------------------------------
    // 网络控制
    // ------------------------------------------------------------------

    private DiscoveryReply BuildDiscoveryReply() => new()
    {
        Name = _config.ScreenName,
        Port = _config.ControlPort,
        Locked = IsLocked,
        Version = Protocol.ProductVersion,
        Machine = Protocol.MachineName,
        Address = Protocol.LocalIPv4(),
    };

    private GuardResponse HandleRequest(GuardRequest request)
    {
        switch (request.Cmd)
        {
            case Cmds.Ping:
                return Ok("在线");

            case Cmds.Status:
                return Ok("状态已返回");

            case Cmds.Lock:
                Lock("教师端远程锁定", "teacher");
                return Ok("已锁定大屏");

            case Cmds.Unlock:
                Unlock("教师端远程解锁", "teacher");
                return Ok("已解除锁定");

            case Cmds.Toggle:
                if (IsLocked) { Unlock("教师端远程解锁", "teacher"); return Ok("已解除锁定"); }
                Lock("教师端远程锁定", "teacher");
                return Ok("已锁定大屏");

            case Cmds.SetSchedule:
                if (request.Timetable is null) return Fail("缺少作息表数据");
                RunOnUi(() =>
                {
                    _config.Timetable = request.Timetable.Clone();
                    SaveConfig();
                    RefreshLockText(DateTime.Now);
                });
                Log.Info("Engine", "已接收教师端下发的作息表");
                return Ok($"作息表已更新（{request.Timetable.Periods.Count} 节）");

            case Cmds.SetSettings:
                if (request.Settings is null) return Fail("缺少设置数据");
                RunOnUi(() =>
                {
                    ApplyPatch(request.Settings);
                    SaveConfig();
                    ApplyHotkeyConfig();
                    _locks.UpdateConfig(_config);
                    RefreshLockText(DateTime.Now);
                });
                Log.Info("Engine", "已接收教师端下发的设置");
                return Ok("设置已更新");

            case Cmds.Reload:
                RunOnUi(ReloadConfig);
                return Ok("已重新读取配置文件");

            case Cmds.RestartApp:
                RunOnUi(() => Restart(restartGuard: true));
                return Ok("正在重启大屏端");

            case Cmds.Shutdown:
                RunOnUi(() => RequestShutdown("教师端远程停止保护"));
                return Ok("保护程序已停止");

            default:
                return Fail($"未知指令：{request.Cmd}");
        }
    }

    private void ApplyPatch(SettingsPatch p)
    {
        if (p.ScreenName is not null) _config.ScreenName = p.ScreenName;
        if (p.ControlToken is not null && p.ControlToken.Length > 0) _config.ControlToken = p.ControlToken;
        if (p.LockTitle is not null) _config.LockTitle = p.LockTitle;
        if (p.LockMessage is not null) _config.LockMessage = p.LockMessage;
        if (p.UnlockHint is not null) _config.UnlockHint = p.UnlockHint;
        if (p.FooterText is not null) _config.FooterText = p.FooterText;
        if (p.AutoLockOnClassEnd is not null) _config.AutoLockOnClassEnd = p.AutoLockOnClassEnd.Value;
        if (p.AutoUnlockOnClassStart is not null) _config.AutoUnlockOnClassStart = p.AutoUnlockOnClassStart.Value;
        if (p.LockOutsidePeriods is not null) _config.LockOutsidePeriods = p.LockOutsidePeriods.Value;
        if (p.BlockKeyboardShortcuts is not null) _config.BlockKeyboardShortcuts = p.BlockKeyboardShortcuts.Value;
        if (p.EnforceSystemPolicies is not null) _config.EnforceSystemPolicies = p.EnforceSystemPolicies.Value;
        if (p.LockOnStartup is not null) _config.LockOnStartup = p.LockOnStartup.Value;
        if (p.BackgroundColor is not null) _config.BackgroundColor = p.BackgroundColor;
        if (p.BackgroundColor2 is not null) _config.BackgroundColor2 = p.BackgroundColor2;
        if (p.AccentColor is not null) _config.AccentColor = p.AccentColor;

        if (p.EmergencyHotkey is not null) _config.EmergencyHotkey = p.EmergencyHotkey;
        if (p.EmergencyPassword is not null) _config.EmergencyPassword = p.EmergencyPassword;

        if (p.DailyPassword is not null) _config.DailyPassword = p.DailyPassword.Clone();
        if (p.UsbKey is not null) _config.UsbKey = p.UsbKey.Clone();
        if (p.ClassIslandLink is not null) _config.ClassIslandLink = p.ClassIslandLink.Clone();
        if (p.SecretUnlock is not null) _config.SecretUnlock = p.SecretUnlock.Clone();

        // 让新的热键、U 盘配置、ClassIsland 联动立刻生效
        ApplyHotkeyConfig();
        _usb.Update(_config.UsbKey);
        _classIsland.Update(_config.ClassIslandLink);
        SyncSecretSequence();

        if (IsLocked) _hook.Blocking = _config.BlockKeyboardShortcuts;
    }

    private GuardResponse Ok(string message) => new()
    {
        Ok = true,
        Message = message,
        Status = GetStatus(),
    };

    private static GuardResponse Fail(string error) => new() { Ok = false, Error = error };

    public GuardStatus GetStatus()
    {
        var now = DateTime.Now;
        return new GuardStatus
        {
            Name = _config.ScreenName,
            Locked = IsLocked,
            Reason = LastReason,
            Machine = Protocol.MachineName,
            Version = Protocol.ProductVersion,
            CurrentPeriod = ScheduleEngine.DescribeCurrentPeriod(_config, now),
            NextEvent = ScheduleEngine.DescribeNextEvent(_config, now),
            AutoLockOnClassEnd = _config.AutoLockOnClassEnd,
            TimetableEnabled = _config.Timetable.Enabled,
            ServerTime = now,
            ConfigPath = AppPaths.GuardConfigFile,
            DailyPasswordInfo = DailyPasswordDescription(),
            UsbKeyInfo = UsbKeyDescription(),
            ClassIslandInfo = _classIsland.Describe(),
            SecretUnlockInfo = SecretUnlockDescription(),
            EmergencyHotkey = _config.EmergencyHotkey,
            Settings = BuildSettingsSnapshot(),
        };
    }

    /// <summary>把当前生效的设置导出成快照。口令类字段刻意留空，绝不通过网络回传。</summary>
    private SettingsPatch BuildSettingsSnapshot() => new()
    {
        ScreenName = _config.ScreenName,
        ControlToken = null,
        EmergencyPassword = null,
        LockTitle = _config.LockTitle,
        LockMessage = _config.LockMessage,
        UnlockHint = _config.UnlockHint,
        FooterText = _config.FooterText,
        AutoLockOnClassEnd = _config.AutoLockOnClassEnd,
        AutoUnlockOnClassStart = _config.AutoUnlockOnClassStart,
        LockOutsidePeriods = _config.LockOutsidePeriods,
        BlockKeyboardShortcuts = _config.BlockKeyboardShortcuts,
        EnforceSystemPolicies = _config.EnforceSystemPolicies,
        LockOnStartup = _config.LockOnStartup,
        BackgroundColor = _config.BackgroundColor,
        BackgroundColor2 = _config.BackgroundColor2,
        AccentColor = _config.AccentColor,
        EmergencyHotkey = _config.EmergencyHotkey,
        DailyPassword = _config.DailyPassword.Clone(),
        UsbKey = _config.UsbKey.Clone(),
        ClassIslandLink = _config.ClassIslandLink.Clone(),
        SecretUnlock = _config.SecretUnlock.Clone(),
    };

    // ------------------------------------------------------------------
    // 配置
    // ------------------------------------------------------------------

    public void ReloadConfig()
    {
        try
        {
            var fresh = Json.LoadOrCreate(AppPaths.GuardConfigFile, GuardConfig.CreateDefault);
            if (string.IsNullOrWhiteSpace(fresh.ControlToken)) fresh.ControlToken = Token.NewSecret();
            _config = fresh;
            ApplyHotkeyConfig();
            _usb.Update(_config.UsbKey);
            _classIsland.Update(_config.ClassIslandLink);
            _locks.UpdateConfig(_config);
            Log.Info("Engine", "配置文件已重新加载");
        }
        catch (Exception ex)
        {
            Log.Error("Engine", "重新加载配置失败", ex);
        }
    }

    public void SaveConfig() => Json.TrySave(AppPaths.GuardConfigFile, _config);

    // ------------------------------------------------------------------
    // 紧急解锁 / 退出
    // ------------------------------------------------------------------

    private void OnEmergencyHotkey()
    {
        // 这里已经在 UI 线程上（由 PostToUi 异步投递），可以直接弹窗。
        // 绝不能在键盘钩子回调里同步弹窗 —— 那会把钩子阻塞掉，
        // 超过系统阈值后 Windows 会直接卸载钩子，锁定界面就废了。
        if (_promptOpen) return;

        _promptOpen = true;
        try
        {
            var prompt = new PasswordPrompt(
                $"请输入解锁口令（{_config.EmergencyHotkey}）",
                allowExit: true,
                hint: _config.DailyPassword.PromptHint,
                validator: ValidateLocalPassword)
            {
                Owner = _locks.Windows.FirstOrDefault(w => !w.IsDisposed),
            };

            if (prompt.ShowDialog() != DialogResult.OK) return;

            if (prompt.Result == PasswordPrompt.Choice.Unlock)
                Unlock("大屏本地口令解锁", "teacher");
            else if (prompt.Result == PasswordPrompt.Choice.Exit)
                RequestShutdown("教师在本机退出保护程序");
        }
        finally
        {
            _promptOpen = false;
        }
    }

    /// <summary>供托盘菜单使用：要求输入口令，通过后执行动作。</summary>
    public bool RequirePassword(string subtitle, bool allowExit, out bool exitChosen)
    {
        exitChosen = false;
        if (_promptOpen) return false;

        _promptOpen = true;
        try
        {
            var prompt = new PasswordPrompt(subtitle, allowExit, _config.DailyPassword.PromptHint, ValidateLocalPassword);
            if (prompt.ShowDialog() != DialogResult.OK) return false;
            if (prompt.Result == PasswordPrompt.Choice.Exit) exitChosen = true;
            return prompt.Result != PasswordPrompt.Choice.None;
        }
        finally
        {
            _promptOpen = false;
        }
    }

    // ------------------------------------------------------------------
    // 口令校验：每日口令 + 固定口令 + 试错限制
    // ------------------------------------------------------------------

    private DateTime _attemptDate = DateTime.Today;
    private int _failedAttempts;

    /// <summary>教师端远程控制口令：固定强口令；若配置允许，也接受今天的每日口令。</summary>
    private bool ValidateControlToken(string? token)
    {
        if (Token.Matches(_config.ControlToken, token)) return true;

        if (_config.DailyPassword.AcceptForRemoteControl &&
            DailyPasswordRules.IsValid(token, DateTime.Now, _config.DailyPassword, out _))
        {
            Log.Info("Control", "本次远程控制使用了每日口令");
            return true;
        }

        return false;
    }

    /// <summary>
    /// 本地验证框的口令校验（每日口令 或 固定应急口令），并限制每天试错次数。
    /// 返回 null = 通过；返回字符串 = 显示给用户的**通用**提示。
    /// 绝不泄漏「今天该含哪个数字」这类规则信息，详细原因只写日志。
    /// </summary>
    private string? ValidateLocalPassword(string input)
    {
        var today = DateTime.Today;
        if (_attemptDate != today) { _attemptDate = today; _failedAttempts = 0; }

        var limit = _config.DailyPassword.MaxAttemptsPerDay;
        if (limit > 0 && _failedAttempts >= limit)
        {
            Log.Warn("Unlock", $"今日试错次数已用完（{_failedAttempts} 次），拒绝继续尝试");
            return "今日尝试次数已用完，请改用其他方式解锁";
        }

        if (_config.CheckUnlockPassword(input, DateTime.Now, out var why))
        {
            _failedAttempts = 0;
            Log.Info("Unlock", $"本地解锁成功（方式：{why}）");
            return null;
        }

        _failedAttempts++;
        Log.Warn("Unlock", $"本地解锁口令错误：{why}（今日第 {_failedAttempts} 次）");

        if (limit > 0)
        {
            var left = Math.Max(0, limit - _failedAttempts);
            return left > 0 ? $"口令不正确（今日还可尝试 {left} 次）" : "口令不正确，今日尝试次数已用完";
        }

        return "口令不正确";
    }

    /// <summary>今日剩余可尝试次数（0 表示不限制）。</summary>
    public int RemainingAttempts
    {
        get
        {
            var limit = _config.DailyPassword.MaxAttemptsPerDay;
            if (limit <= 0) return int.MaxValue;
            if (_attemptDate != DateTime.Today) return limit;
            return Math.Max(0, limit - _failedAttempts);
        }
    }

    /// <summary>今天的每日口令规则说明，给老师看。</summary>
    public string DailyPasswordDescription() =>
        DailyPasswordRules.Describe(DateTime.Now, _config.DailyPassword);

    /// <summary>今天的一个合法示例口令，给老师看。</summary>
    public string DailyPasswordSample() =>
        _config.DailyPassword.Enabled ? DailyPasswordRules.SampleFor(DateTime.Now, _config.DailyPassword) : "";

    public string UsbKeyDescription()
    {
        var cfg = _config.UsbKey;
        if (!cfg.Enabled) return "U 盘密钥：未启用";

        var present = _usb.IsPresent ? $"已插入（{_usb.PresentDrive}）" : "未插入";
        var serials = cfg.VolumeSerials.Count > 0 ? string.Join("、", cfg.VolumeSerials) : "（未登记）";
        return $"U 盘密钥：已启用 / {present}\r\n" +
               $"已登记序列号：{serials}\r\n" +
               $"匹配方式：{cfg.Match}    插入解锁：{(cfg.UnlockOnInsert ? "是" : "否")}    拔出重锁：{(cfg.LockOnRemove ? "是" : "否")}";
    }

    public UsbKeyMonitor UsbMonitor => _usb;

    public ClassIslandLink ClassIsland => _classIsland;

    /// <summary>秘密解锁序列的状态说明，给托盘菜单和教师端看。</summary>
    public string SecretUnlockDescription()
    {
        var cfg = _config.SecretUnlock;
        if (!cfg.Enabled) return "秘密解锁序列：未启用";

        var pattern = cfg.ParsePattern();
        if (pattern.Length < 2) return "秘密解锁序列：已启用，但序列配置无法识别，实际不生效";

        var mods = new List<string>();
        if (cfg.RequireCtrl) mods.Add("Ctrl");
        if (cfg.RequireAlt) mods.Add("Alt");
        if (cfg.RequireShift) mods.Add("Shift");
        var prefix = mods.Count > 0 ? string.Join(" + ", mods) + " + " : "";

        var tail = cfg.RequirePassword ? "　→ 按完还要输口令" : "　→ 按完直接解锁";

        var warn = (!cfg.RequirePassword && mods.Count == 0)
            ? "\r\n⚠ 当前是「无修饰键 + 直接解锁」：知道这串按键的人都能解开。\r\n" +
              "   建议至少加上 Ctrl 或改成「按完还要输口令」。"
            : "";

        return $"秘密解锁序列：已启用 / {prefix}{cfg.Describe()}{tail}{warn}";
    }

    // ------------------------------------------------------------------
    // U 盘物理密钥
    // ------------------------------------------------------------------

    private void OnUsbKeyInserted(string drive)
    {
        if (!_config.UsbKey.UnlockOnInsert) return;
        Log.Info("UsbKey", $"密钥插入 → 自动解锁（{drive}）");
        Unlock($"U 盘密钥已插入（{drive}）", "usb");
    }

    private void OnUsbKeyRemoved(string drive)
    {
        if (!_config.UsbKey.LockOnRemove) return;
        Log.Warn("UsbKey", $"密钥拔出 → 自动重新锁定（{drive}）");
        Lock("U 盘密钥已拔出", "usb");
    }

    public void RequestShutdown(string reason)
    {
        Log.Warn("Engine", $"停止保护：{reason}");
        Stop(reason);
    }

    /// <summary>重启：先释放保护，再拉起新进程（看门狗会守着新进程）。</summary>
    public void Restart(bool restartGuard)
    {
        var exe = AppInfo.ExecutablePath;
        Stop("重启");
        try
        {
            Process.Start(new ProcessStartInfo(exe, Simulate ? "--simulate" : "")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
        }
        catch (Exception ex)
        {
            Log.Error("Engine", "重启失败", ex);
        }
    }

    private void Stop(string reason)
    {
        RunOnUi(() =>
        {
            _disposed = true;

            try { _scheduleTimer?.Stop(); _scheduleTimer?.Dispose(); } catch { }
            try { _guardTimer?.Stop(); _guardTimer?.Dispose(); } catch { }
            try { _classIsland.Stop(); } catch { }
            _scheduleTimer = null;
            _guardTimer = null;

            _hook.Blocking = false;
            _hook.Uninstall();
            _locks.Hide();
            _policies.Restore();

            try { _server?.Dispose(); } catch { }
            try { _discovery?.Dispose(); } catch { }
            _server = null;
            _discovery = null;

            try { _stopEvent?.Set(); } catch { }   // 让看门狗一起退出
            try { _watchdog?.Dispose(); } catch { }
            _watchdog = null;

            IsLocked = false;
            LastReason = "已停止保护：" + reason;
            StateChanged?.Invoke();
            ShutdownRequested?.Invoke();
        });
    }

    // ------------------------------------------------------------------

    private void RunOnUi(Action action)
    {
        try
        {
            if (_dispatcher.IsDisposed) { action(); return; }
            if (_dispatcher.InvokeRequired) _dispatcher.Invoke(action);
            else action();
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException)
        {
            // 消息循环已退出，直接执行
            try { action(); } catch { }
        }
    }

    /// <summary>
    /// 异步投递到 UI 线程，立即返回。
    /// 键盘钩子回调里必须用它 —— 同步 Invoke 会把钩子阻塞到超时被系统卸载。
    /// </summary>
    private void PostToUi(Action action)
    {
        try
        {
            if (_dispatcher.IsDisposed) return;
            _dispatcher.BeginInvoke(action);
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException)
        {
            // 句柄还没建好（极少见），退化成线程池执行
            try { ThreadPool.QueueUserWorkItem(_ => action()); } catch { }
        }
    }

    public void Dispose()
    {
        try { _hook.Dispose(); } catch { }
        try { _classIsland.Dispose(); } catch { }
        try { _usb.Dispose(); } catch { }
        try { _locks.Dispose(); } catch { }
        try { _server?.Dispose(); } catch { }
        try { _discovery?.Dispose(); } catch { }
        try { _dispatcher.Dispose(); } catch { }
        try { _stopEvent?.Dispose(); } catch { }
    }
}
