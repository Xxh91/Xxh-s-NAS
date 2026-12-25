using System.Runtime.InteropServices;

namespace UsbBench;

internal static class Program
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int pid);

    [STAThread]
    private static void Main(string[] args)
    {
        bool console = args.Contains("--console");
        if (console) AttachConsole(-1);

        if (console)
        {
            var rest = args.Where(a => a != "--console").ToArray();
            Environment.ExitCode = ConsoleMode.Run(rest);
            return;
        }

        ApplicationConfiguration.Initialize();
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            MessageBox.Show("发生未处理的错误:\n" + e.ExceptionObject, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        try { Application.Run(new MainForm()); }
        catch (Exception ex) { MessageBox.Show(ex.ToString(), "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
