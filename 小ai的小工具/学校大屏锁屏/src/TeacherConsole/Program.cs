using ScreenGuard.Core;

namespace TeacherConsole;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        AppPaths.EnsureCreated();

        if (args.Any(a => a is "--help" or "-h" or "/?"))
        {
            MessageBox.Show(
                "【教师端】教室大屏控制台\r\n" +
                "本程序装在老师的电脑上（办公机 / 笔记本都行），它自己不会锁屏。\r\n" +
                "教室大屏那台电脑上装的是另一个文件：「学生端-教室大屏电脑.exe」。\r\n" +
                "─────────────────────────────────\r\n\r\n" +
                "怎么用：\r\n" +
                "1. 填写与大屏端一致的「控制口令」并保存；\r\n" +
                "   （大屏上托盘菜单 →「查看状态 / 控制口令」里能看到）\r\n" +
                "2. 点击「扫描大屏」自动发现本网段的教室大屏（也可手动输入 IP）；\r\n" +
                "3. 勾选目标大屏后点「锁定大屏」或「解除锁定」。\r\n" +
                "4. 「编辑课表与设置」排好作息后，点「下发课表 / 设置」推送到全校大屏。\r\n\r\n" +
                "学生端配置文件：" + AppPaths.GuardConfigFile + "\r\n" +
                "教师端配置文件：" + AppPaths.TeacherConfigFile,
                "教师端 · 使用说明", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var config = Json.LoadOrCreate(AppPaths.TeacherConfigFile, () => new TeacherConfig());

        // 单独打开「解锁方式设置」窗口（教师端右键快捷方式里可以配这个参数）
        if (args.Any(a => a is "--unlock-settings" or "--unlock"))
        {
            config.Settings.DailyPassword ??= new DailyPasswordRule();
            config.Settings.UsbKey ??= new UsbKeyConfig();

            using var dialog = new UnlockSettingsForm(
                config.Settings.DailyPassword,
                config.Settings.UsbKey,
                config.Settings.EmergencyHotkey,
                config.Settings.EmergencyPassword);

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                config.Settings.DailyPassword = dialog.DailyPassword;
                config.Settings.UsbKey = dialog.UsbKey;
                config.Settings.EmergencyHotkey = dialog.EmergencyHotkey;
                config.Settings.EmergencyPassword = dialog.EmergencyPassword;
                Json.TrySave(AppPaths.TeacherConfigFile, config);
                MessageBox.Show(
                    "解锁方式已保存到本机。\r\n\r\n" +
                    "要让它在大屏上生效，请打开教师端主界面，勾选目标大屏后点「下发课表 / 设置」。\r\n\r\n" +
                    "今天：" + DailyPasswordRules.Describe(DateTime.Now, dialog.DailyPassword),
                    "已保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        if (string.IsNullOrWhiteSpace(config.ControlToken))
        {
            // 同机安装（老师电脑同时也跑大屏端）时，自动读取大屏端的口令，省得手抄。
            try
            {
                if (File.Exists(AppPaths.GuardConfigFile))
                {
                    var guard = Json.LoadOrCreate(AppPaths.GuardConfigFile, GuardConfig.CreateDefault);
                    if (!string.IsNullOrWhiteSpace(guard.ControlToken))
                    {
                        config.ControlToken = guard.ControlToken;
                        Json.TrySave(AppPaths.TeacherConfigFile, config);
                    }
                }
                else
                {
                    config.ControlToken = Token.NewSecret();
                    Json.TrySave(AppPaths.TeacherConfigFile, config);
                }
            }
            catch { }
        }

        Application.Run(new MainForm(config));
    }
}
