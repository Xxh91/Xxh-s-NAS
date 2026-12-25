namespace BigScreenGuard;

/// <summary>
/// 本程序的身份信息。
/// 程序的可执行文件名是「学生端-教室大屏电脑.exe」——
/// 它就是装在教室大屏电脑（学生面前那台）上的那一端，
/// 请不要把它复制到老师的电脑上；老师电脑上装的是「教师端-老师电脑.exe」。
/// </summary>
public static class AppInfo
{
    public const string RoleName = "学生端";

    public const string RoleWhere = "装在【教室大屏电脑】上（学生面前那台）";

    public const string TeacherEndName = "教师端-老师电脑.exe";

    /// <summary>当前 exe 的完整路径（看门狗、重启都要用它）。</summary>
    public static string ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;

            try
            {
                var main = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(main) && File.Exists(main)) return main;
            }
            catch { }

            return Path.Combine(AppContext.BaseDirectory, "学生端-教室大屏电脑.exe");
        }
    }

    public static string ExecutableName
    {
        get
        {
            try { return Path.GetFileName(ExecutablePath); }
            catch { return "学生端-教室大屏电脑.exe"; }
        }
    }
}
