namespace UsbBench;

/// <summary>一个评分维度：值落在各档位之间就取对应分数，满分 100。</summary>
public sealed class Dimension
{
    public string Key;
    public string Name;
    public string Detail;
    public double Weight;
    public double Score;
    public double Value;
    public string Unit;
    public double WarnBelow = -1;    // 低于此值给红色警示
    public bool Ascending = true;    // true: 越大越好

    public Dimension(string key, string name, double weight, string unit)
    {
        Key = key; Name = name; Weight = weight; Unit = unit;
    }

    /// <summary>按阶梯表打分。table 为 (阈值, 该阈值对应的分数)，阈值必须升序。</summary>
    public Dimension Table(double value, params (double at, double score)[] table)
    {
        Value = value;
        if (table.Length == 0) { Score = 0; return this; }
        if (value <= table[0].at) { Score = table[0].score; return this; }
        if (value >= table[^1].at) { Score = table[^1].score; return this; }
        for (int i = 1; i < table.Length; i++)
        {
            if (value <= table[i].at)
            {
                var (x0, y0) = table[i - 1];
                var (x1, y1) = table[i];
                double t = (value - x0) / Math.Max(x1 - x0, 1e-9);
                Score = y0 + t * (y1 - y0);
                return this;
            }
        }
        Score = table[^1].score;
        return this;
    }

    public Dimension Warn(double below) { WarnBelow = below; return this; }
    public string ValueText
    {
        get
        {
            if (Unit == "ms") return Value < 0.1 ? $"{Value:0.000} {Unit}" : $"{Value:0.00} {Unit}";
            if (Unit == "%") return $"{Value:0.0} {Unit}";
            return Value >= 100 ? $"{Value:0} {Unit}" : $"{Value:0.0} {Unit}";
        }
    }
}

public sealed class Grade
{
    public string Title;
    public string Emoji;
    public int Color;         // ARGB
    public string Comment;
}

public sealed class Verdict
{
    public double Total;
    public string Title;
    public string Emoji;
    public int Color;
    public string Comment;
    public List<string> Highlights = new();
    public List<string> Warnings = new();
    public List<Dimension> Dimensions = new();
}

public static class Rating
{
    public static readonly (double min, string title, string emoji, int color, string comment)[] Ladder =
    {
        (88, "夯",     "🔥", unchecked((int)0xFF10B981), "神级固态 U 盘，体验直逼内置 NVMe SSD。"),
        (75, "顶尖",   "⭐", unchecked((int)0xFF22C55E), "优秀的高速固态 U 盘，日常与大文件拷贝都很爽。"),
        (62, "扎实",   "👍", unchecked((int)0xFF84CC16), "主流固态 U 盘水准，能稳定胜任绝大部分任务。"),
        (50, "及格",   "🙂", unchecked((int)0xFFEAB308), "普通水平。小文件够用，拷贝大文件需要耐心。"),
        (38, "偏弱",   "😐", unchecked((int)0xFFF97316), "入门 U 盘水平，建议只用来存文档和照片。"),
        (25, "拖后腿", "😣", unchecked((int)0xFFF43F5E), "速度明显落后，稍大的文件就会让你久等。"),
        (0,  "拉",     "🗑", unchecked((int)0xFF991B1B), "典型劣质 / 扩容盘特征，大文件写入慢到不可用，慎存重要数据。"),
    };

    public static Grade GradeOf(double score)
    {
        foreach (var g in Ladder)
            if (score >= g.min)
                return new Grade { Title = g.title, Emoji = g.emoji, Color = g.color, Comment = g.comment };
        var last = Ladder[^1];
        return new Grade { Title = last.title, Emoji = last.emoji, Color = last.color, Comment = last.comment };
    }

    /// <summary>依据实测结果计算总分与评价。</summary>
    public static Verdict Evaluate(QuickResult r, bool isRemovable, string fsName)
    {
        var v = new Verdict();

        // 标尺锚点(实测量级):
        //   USB2.0 普通盘  读 25-35 写 8-12  4K读 400-700  4K写 20-80
        //   USB3.0 普通盘  读 90-130 写 25-45 4K读 800-1600 4K写 100-400
        //   USB3.0 高速盘  读 150-300 写 60-130 4K读 2000-4000 4K写 500-1500
        //   USB3.2 固态U盘 读 400-1000 写 300-900 4K读 5000-12000 4K写 4000-15000
        //   内置 NVMe SSD  读 2000+   写 1500+  4K读 30000+   4K写 40000+

        // ---- 顺序读取：大文件读取的上限 ----
        v.Dimensions.Add(new Dimension("sr", "顺序读取", 0.18, "MB/s")
            .Table(r.SeqReadMBps,
                (8, 0), (25, 18), (50, 32), (90, 46), (150, 60), (250, 72), (400, 84), (600, 92), (900, 100))
            .Warn(28));
        v.Dimensions[^1].Detail = "读取大文件(视频/镜像)的速度上限";

        // ---- 顺序写入：最能暴露「拉」的一项 ----
        v.Dimensions.Add(new Dimension("sw", "顺序写入", 0.24, "MB/s")
            .Table(r.SeqWriteMBps,
                (2, 0), (8, 14), (15, 28), (25, 40), (45, 52), (80, 64), (150, 76), (300, 88), (500, 96), (800, 100))
            .Warn(10));
        v.Dimensions[^1].Detail = "拷贝大文件到 U 盘的速度上限";

        // ---- 随机读取 4K IOPS：小文件、程序启动的关键 ----
        v.Dimensions.Add(new Dimension("rr", "4K 随机读", 0.22, "IOPS")
            .Table(r.Rand4kReadIops,
                (150, 0), (400, 14), (800, 28), (1500, 42), (2500, 55), (4500, 68), (8000, 80), (15000, 90), (30000, 100))
            .Warn(300));
        v.Dimensions[^1].Detail = "小文件读取、程序启动、系统响应";

        // ---- 随机写入 4K IOPS：廉价盘的重灾区 ----
        v.Dimensions.Add(new Dimension("rw", "4K 随机写", 0.14, "IOPS")
            .Table(r.Rand4kWriteIops,
                (5, 0), (20, 10), (50, 20), (120, 30), (300, 42), (700, 54), (1500, 64), (3500, 76), (8000, 88), (20000, 100))
            .Warn(20));
        v.Dimensions[^1].Detail = "大量小文件写入 U 盘(截图、源码、照片)";

        // ---- 延迟：以 4K 写延迟为主。4K 读延迟基本与「4K 随机读」同源，
        //      若以读为主会与随机读项重复计分，把廉价盘的短板掩盖掉。 ----
        double lat = r.Latency4kWriteMs > 0 ? r.Latency4kWriteMs * 0.7 + r.Latency4kReadMs * 0.3 : r.Latency4kReadMs;
        var latDim = new Dimension("lat", "响应延迟", 0.12, "ms");
        latDim.Table(lat, (0.01, 100), (0.05, 96), (0.15, 84), (0.35, 70), (0.7, 55), (1.2, 40), (2.0, 26), (4.0, 10), (8.0, 0));
        latDim.Ascending = false;
        latDim.Detail = "操作响应快慢(越低越好)";
        latDim.WarnBelow = -1;
        v.Dimensions.Add(latDim);

        // ---- 抗掉速：持续写入会不会崩 ----
        var dropDim = new Dimension("drop", "写入稳定性", 0.10, "%");
        if (r.DropMeasured)
        {
            // 降速比例越大越差
            dropDim.Ascending = false;
            dropDim.Table(r.WriteDropPct, (5, 100), (20, 88), (40, 72), (55, 58), (70, 42), (82, 24), (92, 8), (100, 0));
            dropDim.Detail = "长时间连续写入的速度衰减幅度";
        }
        else
        {
            dropDim.Value = 0;
            dropDim.Score = 60;              // 数据不足时给中性分，不奖励也不惩罚
            dropDim.Detail = "本次未能测得降速曲线";
        }
        v.Dimensions.Add(dropDim);

        // ---- 加权总分 ----
        double wsum = 0, total = 0;
        foreach (var d in v.Dimensions) { wsum += d.Weight; total += d.Weight * d.Score; }
        total = total / Math.Max(wsum, 1e-9);

        // ---- 修正项：识别「假高速」与「扩容/劣质盘」 ----
        if (r.DropMeasured && r.SeqWriteMBps > 60 && r.WriteDropPct > 75)
        {
            total -= 8;
            v.Warnings.Add($"前段 {r.SeqWriteMBps:0} MB/s 看着很快，但持续写入后掉速高达 {r.WriteDropPct:0}%，实际写入体验接近廉价盘。");
        }
        if (r.SeqWriteMBps < 5 && r.SeqReadMBps > 15)
        {
            total -= 6;
            v.Warnings.Add("写入速度极低而读取正常，是扩容盘 / 劣质闪存的典型特征，不建议存放重要数据。");
        }
        if (r.Rand4kWriteIops < 6 && r.Rand4kReadIops > 400)
        {
            total -= 4;
            v.Warnings.Add("4K 随机写低到异常，写入小文件时会出现明显卡顿。");
        }
        if (isRemovable == false)
            v.Warnings.Add("所选目标不是可移动磁盘，评分针对的是该分区的卷，而非 U 盘本身。");
        if (fsName != null && fsName.StartsWith("FAT", StringComparison.OrdinalIgnoreCase))
            v.Warnings.Add("文件系统为 FAT/FAT32，单文件不能超过 4GB，且速度通常低于 exFAT/NTFS。");

        total = Math.Clamp(total, 0, 100);
        var g = GradeOf(total);
        v.Total = total;
        v.Title = g.Title;
        v.Emoji = g.Emoji;
        v.Color = g.Color;
        v.Comment = g.Comment;

        // ---- 亮点 ----
        if (r.SeqReadMBps >= 300) v.Highlights.Add($"顺序读取 {r.SeqReadMBps:0} MB/s，已达到固态盘水准。");
        if (r.SeqWriteMBps >= 120) v.Highlights.Add($"顺序写入 {r.SeqWriteMBps:0} MB/s，拷贝大文件非常快。");
        if (r.Rand4kReadIops >= 5000) v.Highlights.Add($"4K 随机读 {r.Rand4kReadIops:0} IOPS，小文件响应干脆。");
        if (r.DropMeasured && r.WriteDropPct <= 12) v.Highlights.Add("长时间持续写入几乎不降速，稳定性出色。");
        if (lat < 0.3) v.Highlights.Add($"平均响应延迟仅 {lat:0.00} ms，操作跟手。");
        if (r.Rand4kWriteIops < 20) v.Warnings.Add($"4K 随机写仅 {r.Rand4kWriteIops:0} IOPS，写入大量小文件会非常慢。");
        if (r.SeqWriteMBps < 10) v.Warnings.Add($"顺序写入仅 {r.SeqWriteMBps:0.0} MB/s，拷贝一部电影要等很久。");
        if (r.SeqReadMBps < 30) v.Warnings.Add($"顺序读取仅 {r.SeqReadMBps:0} MB/s，属于较老的 USB 2.0 级别。");

        return v;
    }

    public static string OverallLine(Verdict v) =>
        $"综合评分 {v.Total:0.0} / 100　→　{v.Emoji} {v.Title}";
}
