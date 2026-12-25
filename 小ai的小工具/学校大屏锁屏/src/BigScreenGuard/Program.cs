using ScreenGuard.Core;

namespace BigScreenGuard;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        AppPaths.EnsureCreated();

        // ---- 看门狗模式（无界面） ----
        if (TryGetValue(args, "--watchdog", out var pidText) && int.TryParse(pidText, out var parentPid))
            return Watchdog.Run(parentPid);

        // ---- 锁屏画面预览（不装钩子、不写策略，若干秒后自动退出） ----
        if (HasFlag(args, "--preview"))
        {
            ApplicationConfiguration.Initialize();
            var previewConfig = Json.LoadOrCreate(AppPaths.GuardConfigFile, GuardConfig.CreateDefault);
            var seconds = TryGetValue(args, "--preview", out var secText) && int.TryParse(secText, out var sec) ? sec : 8;
            Application.Run(new PreviewContext(previewConfig, seconds));
            return 0;
        }

        // ---- 维护命令 ----
        if (HasFlag(args, "--reset-policy"))
        {
            PolicyEnforcer.RecoverFromCrash();
            Info("已清理本程序写入的系统策略（任务管理器 / 桌面右键等已恢复）。");
            return 0;
        }

        if (HasFlag(args, "--install-autostart"))
        {
            Info(AutoStart.Enable() ? "已设置开机自动运行。" : "设置开机自启失败，请查看日志。");
            return 0;
        }

        if (HasFlag(args, "--add-firewall-rule"))
        {
            var fwConfig = Json.LoadOrCreate(AppPaths.GuardConfigFile, GuardConfig.CreateDefault);
            var ok = FirewallHelper.AddRules(fwConfig.ControlPort, fwConfig.DiscoveryPort);
            Info(ok
                ? $"已放行防火墙端口：TCP {fwConfig.ControlPort} / UDP {fwConfig.DiscoveryPort}。"
                : "添加防火墙规则失败（可能取消了 UAC 提权）。");
            return 0;
        }

        if (HasFlag(args, "--uninstall-autostart"))
        {
            Info(AutoStart.Disable() ? "已取消开机自动运行。" : "取消开机自启失败，请查看日志。");
            return 0;
        }

        if (HasFlag(args, "--help") || HasFlag(args, "-h") || HasFlag(args, "/?"))
        {
            Info(
                "【学生端】教室大屏防误用保护\r\n" +
                $"本程序 = {AppInfo.ExecutableName}\r\n" +
                AppInfo.RoleWhere + "\r\n" +
                $"老师电脑上装的是另一个文件：{AppInfo.TeacherEndName}\r\n" +
                "─────────────────────────────────\r\n\r\n" +
                "直接双击运行即可。常用参数：\r\n" +
                "  --preview [秒数]      预览锁屏画面（默认 8 秒后自动退出，不会锁死）\r\n" +
                "  --simulate            模拟模式：只开网络与调度，不真的锁屏（调试用）\r\n" +
                "  --install-autostart   设置开机自动运行\r\n" +
                "  --uninstall-autostart 取消开机自动运行\r\n" +
                "  --add-firewall-rule   放行防火墙端口（需管理员，会弹 UAC）\r\n" +
                "  --reset-policy        清理本程序写入的系统策略（误锁时的急救命令）\r\n" +
                "  --watchdog <pid>      内部使用：看门狗模式\r\n\r\n" +
                "配置文件：" + AppPaths.GuardConfigFile + "\r\n" +
                "运行日志：" + AppPaths.LogDir);
            return 0;
        }

        var simulate = HasFlag(args, "--simulate") || HasFlag(args, "--no-lock");

        ApplicationConfiguration.Initialize();

        // 上一次异常退出可能留下了策略，先恢复现场
        PolicyEnforcer.RecoverFromCrash();

        var configFileExisted = File.Exists(AppPaths.GuardConfigFile);
        var config = Json.LoadOrCreate(AppPaths.GuardConfigFile, GuardConfig.CreateDefault);
        if (string.IsNullOrWhiteSpace(config.ControlToken))
        {
            config.ControlToken = Token.NewSecret();
            Json.TrySave(AppPaths.GuardConfigFile, config);
        }

        // 首次运行绝不自锁：此时老师还没看过配置、也不知道口令，
        // 直接锁上会让人以为电脑坏了。等配置好再开 lockOnStartup。
        var firstRun = !configFileExisted;
        if (firstRun)
        {
            config.LockOnStartup = false;
            Json.TrySave(AppPaths.GuardConfigFile, config);
            Log.Warn("Program", "首次运行：已关闭开机自锁，等待管理员完成配置");
        }

        if (simulate)
        {
            config.LockOnStartup = false;
            config.BlockKeyboardShortcuts = false;
            config.EnforceSystemPolicies = false;
            config.EnableWatchdog = false;
            Log.Warn("Program", "已进入模拟模式：不会锁屏、不写策略、不启动看门狗");
        }

        if (firstRun && !simulate)
        {
            MessageBox.Show(
                "你正在运行的是【学生端】\r\n" +
                "它只能装在教室大屏电脑上（学生面前那台）。\r\n" +
                $"老师电脑上要装的是另一个文件：{AppInfo.TeacherEndName}\r\n" +
                "─────────────────────────────────\r\n" +
                "首次运行 —— 还差 3 步配置\r\n\r\n" +
                "1) 先记下本次自动生成的控制口令（教师端要用它来远程控制这台大屏）：\r\n\r\n" +
                "        " + config.ControlToken + "\r\n\r\n" +
                "2) 用记事本打开配置文件，修改教室名和作息表：\r\n" +
                "        " + AppPaths.GuardConfigFile + "\r\n" +
                "    · screenName —— 改成教室名，例如“高三(1)班大屏”\r\n" +
                "    · timetable  —— 改成学校实际的下课时间\r\n\r\n" +
                "3) 把口令填进老师电脑上的【教师端】，点“扫描大屏”确认能发现这台大屏。\r\n" +
                "    确认无误后，把配置里的 lockOnStartup 改成 true\r\n" +
                "    （或在教师端勾选“开机启动即锁定”后下发），\r\n" +
                "    再回到托盘菜单勾选“开机自动运行”。\r\n\r\n" +
                "★ 为避免误锁，本次启动不会自动锁屏，也不会写入系统策略。\r\n" +
                "★ 任何时候都可以在大屏上按 Ctrl+Alt+Shift+U 输入口令解锁。",
                "学生端（教室大屏）· 首次运行", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---- 单实例 ----
        using var mutex = new Mutex(true, @"Local\ClassScreenGuard_BigScreen", out var isNew);
        if (!isNew)
        {
            Log.Info("Program", "已有实例在运行，通知它立即锁定后退出");
            try
            {
                ControlClient.SendAsync("127.0.0.1",
                        new GuardRequest { Token = config.ControlToken, Cmd = Cmds.Lock },
                        config.ControlPort, timeoutMs: 1500)
                    .GetAwaiter().GetResult();
            }
            catch { }
            return 0;
        }

        try
        {
            Application.Run(new TrayContext(config, simulate));
        }
        catch (Exception ex)
        {
            Log.Error("Program", "主循环异常退出", ex);
            PolicyEnforcer.RecoverFromCrash();
            MessageBox.Show("程序异常退出：\r\n" + ex.Message + "\r\n\r\n已自动恢复系统策略。", "错误",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
        }

        return 0;
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetValue(string[] args, string flag, out string value)
    {
        value = "";
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                value = args[i + 1];
                return true;
            }
        }
        return false;
    }

    private static void Info(string message) =>
        MessageBox.Show(message, "教室大屏防误用保护", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
