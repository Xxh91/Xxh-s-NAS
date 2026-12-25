using System.Text;

namespace ScreenGuard.Core;

/// <summary>极简滚动日志。大屏端长期运行，必须自己控制体积。</summary>
public static class Log
{
    private static readonly object Gate = new();
    private const long MaxBytes = 512 * 1024;

    public static string CurrentFile =>
        Path.Combine(AppPaths.LogDir, $"screenguard-{DateTime.Now:yyyyMMdd}.log");

    public static void Info(string tag, string message) => Write("INFO ", tag, message);
    public static void Warn(string tag, string message) => Write("WARN ", tag, message);

    public static void Error(string tag, string message, Exception? ex = null) =>
        Write("ERROR", tag, ex is null ? message : $"{message} :: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string tag, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{tag}] {message}";
        try { Console.WriteLine(line); } catch { /* WinExe 无控制台 */ }

        try
        {
            lock (Gate)
            {
                AppPaths.EnsureCreated();
                var file = CurrentFile;
                var fi = new FileInfo(file);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    var old = Path.Combine(AppPaths.LogDir, $"screenguard-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                    try { File.Move(file, old, overwrite: true); } catch { }
                }
                File.AppendAllText(file, line + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch
        {
            // 日志失败绝不能影响锁屏主流程。
        }
    }

    public static string ReadTail(int maxLines = 400)
    {
        try
        {
            var file = CurrentFile;
            if (!File.Exists(file)) return "（暂无日志）";
            var lines = File.ReadAllLines(file, Encoding.UTF8);
            if (lines.Length <= maxLines) return string.Join(Environment.NewLine, lines);
            return string.Join(Environment.NewLine, lines[^maxLines..]);
        }
        catch (Exception ex)
        {
            return "读取日志失败: " + ex.Message;
        }
    }
}
