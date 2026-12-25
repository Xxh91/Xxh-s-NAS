namespace ScreenGuard.Core;

/// <summary>程序使用的固定路径。默认 %ProgramData%\ClassScreenGuard，可用环境变量 CSG_DATA_DIR 覆盖。</summary>
public static class AppPaths
{
    public const string AppFolderName = "ClassScreenGuard";

    public static string DataDir { get; } = ResolveDataDir();

    public static string GuardConfigFile => Path.Combine(DataDir, "guardscreen.json");
    public static string TeacherConfigFile => Path.Combine(DataDir, "teacher.json");
    public static string PolicyBackupFile => Path.Combine(DataDir, "policy-backup.json");
    public static string LogDir => Path.Combine(DataDir, "logs");

    private static string ResolveDataDir()
    {
        var custom = Environment.GetEnvironmentVariable("CSG_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom)) return Path.GetFullPath(custom);

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
            return Path.Combine(programData, AppFolderName);

        return Path.Combine(AppContext.BaseDirectory, "data");
    }

    public static void EnsureCreated()
    {
        try { Directory.CreateDirectory(DataDir); } catch { /* ignore */ }
        try { Directory.CreateDirectory(LogDir); } catch { /* ignore */ }
    }
}
