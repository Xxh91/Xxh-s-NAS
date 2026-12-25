using System.Text.Json.Serialization;

namespace ScreenGuard.Core;

/// <summary>一节课。</summary>
public sealed class Period
{
    /// <summary>节次名称，如“第 1 节”“上午大课间”。</summary>
    public string Name { get; set; } = "";

    /// <summary>开始时间 HH:mm。留空表示只关心结束时间。</summary>
    public string Start { get; set; } = "";

    /// <summary>结束（下课）时间 HH:mm。到点自动锁屏。</summary>
    public string End { get; set; } = "";

    /// <summary>该节课生效的星期（1=周一 … 7=周日）。null / 空 = 使用课表全局的星期设置。</summary>
    public List<int>? Days { get; set; }

    [JsonIgnore]
    public TimeOnly? StartTime => Timetable.Parse(Start);

    [JsonIgnore]
    public TimeOnly? EndTime => Timetable.Parse(End);

    public Period Clone() => new()
    {
        Name = Name,
        Start = Start,
        End = End,
        Days = Days is null ? null : new List<int>(Days),
    };
}

/// <summary>作息时间表。</summary>
public sealed class Timetable
{
    /// <summary>全校上课日（1=周一 … 7=周日）。默认周一至周五。</summary>
    public List<int> Weekdays { get; set; } = new() { 1, 2, 3, 4, 5 };

    /// <summary>作息节次，按时间顺序排列。</summary>
    public List<Period> Periods { get; set; } = new();

    [JsonIgnore]
    public bool Enabled => Periods.Count > 0 && Weekdays.Count > 0;

    public Timetable Clone() => new()
    {
        Weekdays = new List<int>(Weekdays),
        Periods = Periods.Select(p => p.Clone()).ToList(),
    };

    public static TimeOnly? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (TimeOnly.TryParse(text, out var t)) return t;
        // 兼容 8:5 / 8：05 之类的写法
        var parts = text.Replace('：', ':').Split(':');
        if (parts.Length is 2 or 3
            && int.TryParse(parts[0], out var h)
            && int.TryParse(parts[1], out var m)
            && h is >= 0 and <= 23 && m is >= 0 and <= 59)
        {
            var s = parts.Length == 3 && int.TryParse(parts[2], out var ss) ? ss : 0;
            return new TimeOnly(h, m, Math.Clamp(s, 0, 59));
        }
        return null;
    }

    /// <summary>ISO 星期：周一=1 … 周日=7。</summary>
    public static int IsoWeekday(DateTime t) =>
        t.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)t.DayOfWeek;

    public bool IsSchoolDay(DateTime t) => Weekdays.Contains(IsoWeekday(t));

    public bool IsPeriodActiveOn(Period p, DateTime day) =>
        p.Days is { Count: > 0 } ? p.Days.Contains(IsoWeekday(day)) : IsSchoolDay(day);

    /// <summary>返回当前时刻所处的“上课中”时间段；不在任何一节内则返回 null。</summary>
    public Period? PeriodAt(DateTime now)
    {
        if (!Enabled || !IsSchoolDay(now)) return null;
        var tod = TimeOnly.FromDateTime(now);
        foreach (var p in Periods)
        {
            if (!IsPeriodActiveOn(p, now)) continue;
            var s = p.StartTime;
            var e = p.EndTime;
            if (s is null || e is null) continue;
            if (tod >= s && tod < e) return p;
        }
        return null;
    }

    /// <summary>按“开始时间”排序后返回副本，保证扫描顺序稳定。</summary>
    public IEnumerable<Period> Ordered() =>
        Periods.Where(p => p.StartTime is not null || p.EndTime is not null)
               .OrderBy(p => p.StartTime ?? p.EndTime ?? TimeOnly.MinValue);
}
