namespace ScreenGuard.Core;

public enum AutoAction
{
    None,
    Lock,
    Unlock,
}

public sealed record AutoEvent(DateTime Time, AutoAction Action, string PeriodName, string Reason);

/// <summary>
/// 作息驱动的自动锁屏/解锁。采用“时间区间扫描”而不是“整点比对”，
/// 这样电脑休眠、断电重启、系统时间被改之后依然能正确补算事件。
/// </summary>
public static class ScheduleEngine
{
    /// <summary>返回 (fromExclusive, toInclusive] 区间内应当触发的所有自动事件。</summary>
    public static List<AutoEvent> EventsBetween(GuardConfig cfg, DateTime fromExclusive, DateTime toInclusive)
    {
        var result = new List<AutoEvent>();
        if (!cfg.AutoLockOnClassEnd && !cfg.AutoUnlockOnClassStart) return result;
        if (!cfg.Timetable.Enabled) return result;
        if (toInclusive <= fromExclusive) return result;

        // 上限保护：时钟被大幅回拨时不至于扫描海量日期。
        var startDay = fromExclusive.Date;
        var dayCount = (toInclusive.Date - startDay).Days;
        if (dayCount > 60) startDay = toInclusive.Date.AddDays(-60);

        for (var day = startDay; day <= toInclusive.Date; day = day.AddDays(1))
        {
            foreach (var p in cfg.Timetable.Ordered())
            {
                if (!cfg.Timetable.IsPeriodActiveOn(p, day)) continue;

                if (cfg.AutoUnlockOnClassStart && p.StartTime is { } st)
                {
                    var t = day + st.ToTimeSpan();
                    if (t > fromExclusive && t <= toInclusive)
                        result.Add(new AutoEvent(t, AutoAction.Unlock, p.Name, $"{p.Name} 上课，自动解锁"));
                }

                if (cfg.AutoLockOnClassEnd && p.EndTime is { } et)
                {
                    var t = day + et.ToTimeSpan();
                    if (t > fromExclusive && t <= toInclusive)
                        result.Add(new AutoEvent(t, AutoAction.Lock, p.Name, $"{p.Name} 下课，自动锁定"));
                }
            }
        }

        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    /// <summary>严格模式：当前不在任何一节课内就应当保持锁定。</summary>
    public static bool StrictShouldLock(GuardConfig cfg, DateTime now)
    {
        if (!cfg.LockOutsidePeriods) return false;
        if (!cfg.Timetable.Enabled) return false;
        if (!cfg.Timetable.IsSchoolDay(now)) return false;

        var ordered = cfg.Timetable.Ordered().ToList();
        var firstStart = ordered.Select(p => p.StartTime).FirstOrDefault(t => t is not null);
        if (firstStart is { } fs && TimeOnly.FromDateTime(now) < fs) return false; // 早上第一节课之前不锁，方便老师提前准备

        return cfg.Timetable.PeriodAt(now) is null;
    }

    /// <summary>人类可读的“下一步动作”，显示在锁屏界面和教师端状态里。</summary>
    public static string DescribeNextEvent(GuardConfig cfg, DateTime now)
    {
        if (!cfg.Timetable.Enabled) return "未设置作息表（仅手动控制）";

        var found = FindNextEvent(cfg, now);
        if (found is null) return "近期无自动事件";

        var ev = found;
        var prefix = ev.Time.Date == now.Date
            ? ev.Time.ToString("HH:mm")
            : ev.Time.ToString("MM-dd HH:mm");

        var action = ev.Action == AutoAction.Lock ? "自动锁定" : "自动解锁";
        return $"{prefix} {action}（{ev.PeriodName}）";
    }

    public static AutoEvent? FindNextEvent(GuardConfig cfg, DateTime now)
    {
        if (!cfg.Timetable.Enabled) return null;
        var cursor = now;
        for (var i = 0; i < 30; i++)
        {
            var events = EventsBetween(cfg, cursor, cursor.AddDays(1));
            if (events.Count > 0) return events[0];
            cursor = cursor.AddDays(1).Date;
        }
        return null;
    }

    /// <summary>当前所处的节次名称。</summary>
    public static string DescribeCurrentPeriod(GuardConfig cfg, DateTime now) =>
        cfg.Timetable.PeriodAt(now)?.Name ?? "课间 / 非上课时间";

    /// <summary>把课表整理成便于教师端网格显示的文本行。</summary>
    public static string Summarize(Timetable t)
    {
        if (!t.Enabled) return "（空课表）";
        var days = string.Join("、", t.Weekdays.OrderBy(d => d).Select(WeekdayName));
        var lines = t.Ordered().Select(p => $"{(string.IsNullOrWhiteSpace(p.Start) ? "--:--" : p.Start)}-{(string.IsNullOrWhiteSpace(p.End) ? "--:--" : p.End)}  {p.Name}");
        return $"上课日：{days}\r\n" + string.Join("\r\n", lines);
    }

    public static string WeekdayName(int iso) => iso switch
    {
        1 => "周一",
        2 => "周二",
        3 => "周三",
        4 => "周四",
        5 => "周五",
        6 => "周六",
        7 => "周日",
        _ => "?",
    };
}
