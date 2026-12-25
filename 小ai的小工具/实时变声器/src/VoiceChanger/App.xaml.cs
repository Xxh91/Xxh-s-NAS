using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace VoiceChanger
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                try
                {
                    MessageBox.Show("发生未处理的错误：\n\n" + args.ExceptionObject,
                        "实时变声器", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch { }
            };

            if (e.Args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
            {
                RunSelfTest();
                return;
            }

            // WinExe 没有控制台，启动阶段的异常否则会完全静默（连窗口都不出现）。
            try
            {
                var win = new MainWindow();
                MainWindow = win;
                win.Show();
            }
            catch (Exception ex)
            {
                Log("创建主窗口失败:\r\n" + ex);
                MessageBox.Show("程序启动失败：\n\n" + ex.Message + "\n\n详情已写入 voicechanger-startup.log",
                    "实时变声器", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(3);
            }
        }

        internal static void Log(string text)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text + "\r\n";
            foreach (string dir in new[] { AppContext.BaseDirectory, Path.GetTempPath() })
            {
                try
                {
                    File.AppendAllText(Path.Combine(dir, "voicechanger-startup.log"), line, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        private void RunSelfTest()
        {
            string logPath = Path.Combine(AppContext.BaseDirectory, "selftest.log");

            // 建一个真实的主窗口用于离屏渲染验证（不显示）
            Window probe = null;
            try
            {
                probe = new MainWindow();
                probe.WindowStartupLocation = WindowStartupLocation.Manual;
                probe.Left = -4000;
                probe.Top = -4000;
                probe.ShowInTaskbar = false;
                probe.Show();
                probe.UpdateLayout();
                probe.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            }
            catch (Exception ex)
            {
                File.WriteAllText(logPath, "创建主窗口失败：" + ex, new UTF8Encoding(false));
                Shutdown(2);
                return;
            }

            int code = 1;
            try
            {
                code = SelfTest.Run(logPath, probe);
            }
            catch (Exception ex)
            {
                File.AppendAllText(logPath, "\n\n自检过程异常：\n" + ex, new UTF8Encoding(false));
            }
            finally
            {
                try { probe.Close(); } catch { }
            }

            Shutdown(code);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("操作失败：");
            sb.AppendLine();
            sb.AppendLine(e.Exception?.Message);
            MessageBox.Show(sb.ToString(), "实时变声器", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
    }
}
