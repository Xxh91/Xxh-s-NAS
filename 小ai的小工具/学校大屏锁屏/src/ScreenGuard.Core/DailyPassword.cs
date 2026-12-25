using System.Text.Json.Serialization;

namespace ScreenGuard.Core;

/// <summary>
/// 「按星期变化的每日口令」规则。
///
/// 老师只需要记住一条规则 + 自己的固定部分，口令每天都不一样，
/// 学生偷看到的昨天口令今天就用不了了。
///
/// 默认规则（ExactlyWeekdayContained）：
///     口令是 6 位纯数字，只要里面**包含**今天的星期数字就算通过。
///     周一含 1、周二含 2 …… 周日含 7；
///     出现在哪一位、出现几次都随意。
///     例：周一，输入 123456 / 004100 / 998871 都行（都含 1）。
///
/// ⚠ 安全提醒：这个规则的强度就是「6 位里至少有 1 位猜中」，
///   随机乱按一次约有一半概率通过。它是给老师用的**便捷回退**，
///   真正的安全边界是「U 盘物理密钥」和「教师端固定口令」。
///   想加强：把 MinOccurrences 调到 3~4，或填 RequiredPositions。
/// </summary>
public sealed class DailyPasswordRule
{
    /// <summary>是否启用每日口令。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>口令位数。默认 6 位。</summary>
    public int Length { get; set; } = 6;

    /// <summary>周一…周日各对应哪个数字，必须正好 7 个字符。</summary>
    public string WeekdayDigits { get; set; } = "1234567";

    /// <summary>今天的星期数字至少要出现几次。默认 1 次。</summary>
    public int MinOccurrences { get; set; } = 1;

    /// <summary>
    /// 必须出现的位置（从 1 开始数）。留空 = 任意位置都可以。
    /// 例：填 [1] 表示第 1 位必须是今天的星期数字；填 [2,4] 表示第 2、4 位都必须是。
    /// </summary>
    public List<int> RequiredPositions { get; set; } = new();

    /// <summary>每天最多允许试错几次，超过就锁定输入框一段时间。0 = 不限制。</summary>
    public int MaxAttemptsPerDay { get; set; } = 10;

    /// <summary>每日口令是否也能用来远程控制（教师端）。默认否，远程控制仍用固定的强口令。</summary>
    public bool AcceptForRemoteControl { get; set; } = false;

    /// <summary>锁屏界面验证框里的提示语。留空 = 不额外提示（推荐，别让学生看出规则）。</summary>
    public string PromptHint { get; set; } = "";

    [JsonIgnore]
    public bool IsSane =>
        Length is >= 1 and <= 32 &&
        !string.IsNullOrEmpty(WeekdayDigits) &&
        WeekdayDigits.Length >= 7;

    public DailyPasswordRule Clone() => new()
    {
        Enabled = Enabled,
        Length = Length,
        WeekdayDigits = WeekdayDigits,
        MinOccurrences = MinOccurrences,
        RequiredPositions = new List<int>(RequiredPositions),
        MaxAttemptsPerDay = MaxAttemptsPerDay,
        AcceptForRemoteControl = AcceptForRemoteControl,
        PromptHint = PromptHint,
    };

    /// <summary>返回今天应该包含的数字字符。</summary>
    public char DigitForDay(DateTime day)
    {
        var index = Timetable.IsoWeekday(day) - 1; // 周日=7 → 索引 6
        var map = string.IsNullOrEmpty(WeekdayDigits) ? "1234567" : WeekdayDigits;
        if (index < 0) index = 0;
        if (index >= map.Length) index = map.Length - 1;
        return map[index];
    }
}

/// <summary>每日口令的校验与说明。</summary>
public static class DailyPasswordRules
{
    /// <summary>校验输入是否符合今天的规则。<paramref name="reason"/> 只给老师看，不要显示在锁屏界面上。</summary>
    public static bool IsValid(string? input, DateTime now, DailyPasswordRule rule, out string reason)
    {
        reason = "";
        if (rule is null || !rule.Enabled)
        {
            reason = "未启用每日口令";
            return false;
        }

        var text = (input ?? "").Trim();
        if (text.Length == 0)
        {
            reason = "口令为空";
            return false;
        }

        var length = Math.Clamp(rule.Length, 1, 32);
        if (text.Length != length)
        {
            reason = $"需要 {length} 位数字";
            return false;
        }

        foreach (var c in text)
        {
            if (c is < '0' or > '9')
            {
                reason = "只能输入数字";
                return false;
            }
        }

        var digit = rule.DigitForDay(now);

        var need = Math.Max(1, rule.MinOccurrences);
        var count = 0;
        foreach (var c in text)
            if (c == digit) count++;

        if (count < need)
        {
            reason = $"至少要有 {need} 位是 {digit}";
            return false;
        }

        foreach (var pos in rule.RequiredPositions)
        {
            if (pos < 1 || pos > length) continue;
            if (text[pos - 1] != digit)
            {
                reason = $"第 {pos} 位必须是 {digit}";
                return false;
            }
        }

        return true;
    }

    /// <summary>给老师看的一句话说明，例如「今天周五 → 6 位数字，至少含 1 个 5」。</summary>
    public static string Describe(DateTime day, DailyPasswordRule rule)
    {
        if (rule is null || !rule.Enabled) return "每日口令：未启用";

        var digit = rule.DigitForDay(day);
        var length = Math.Clamp(rule.Length, 1, 32);
        var need = Math.Max(1, rule.MinOccurrences);

        var sb = new System.Text.StringBuilder();
        sb.Append($"{WeekdayName(day)} → {length} 位纯数字，至少含 {need} 个「{digit}」");

        if (rule.RequiredPositions is { Count: > 0 })
        {
            var positions = rule.RequiredPositions.Where(p => p >= 1 && p <= length).OrderBy(p => p);
            var list = string.Join("、", positions.Select(p => "第 " + p + " 位"));
            if (list.Length > 0) sb.Append($"，且 {list} 必须是「{digit}」");
        }

        return sb.ToString();
    }

    /// <summary>给老师看的示例口令（随机生成一个合法的）。</summary>
    public static string SampleFor(DateTime day, DailyPasswordRule rule)
    {
        var length = Math.Clamp(rule?.Length ?? 6, 1, 32);
        var digit = rule?.DigitForDay(day) ?? '1';
        var need = Math.Max(1, rule?.MinOccurrences ?? 1);

        var chars = new char[length];
        for (var i = 0; i < length; i++) chars[i] = (char)('0' + Random.Shared.Next(0, 10));

        // 先把必须的位置填上
        var placed = 0;
        if (rule?.RequiredPositions is { Count: > 0 })
        {
            foreach (var pos in rule.RequiredPositions.Where(p => p >= 1 && p <= length))
            {
                if (chars[pos - 1] != digit) { chars[pos - 1] = digit; placed++; }
            }
        }

        // 再保证出现次数够
        for (var i = 0; i < length && placed < need; i++)
        {
            if (chars[i] != digit) { chars[i] = digit; placed++; }
        }

        return new string(chars);
    }

    /// <summary>今天的星期数字，做成粗校验用的正则说明（教师端展示用）。</summary>
    public static string WeekdayName(DateTime day) => ScheduleEngine.WeekdayName(Timetable.IsoWeekday(day));
}
