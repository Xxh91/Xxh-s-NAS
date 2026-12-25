using System.Text;

namespace UsbBench;

public static class Report
{
    public static string ToText(BenchReport rep)
    {
        var sb = new StringBuilder();
        var v = rep.Verdict;
        var r = rep.Result;
        var t = rep.Target;

        sb.AppendLine("==================================================");
        sb.AppendLine("            U 盘性能评测报告");
        sb.AppendLine("==================================================");
        sb.AppendLine($"测试时间 : {rep.StartedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"设备     : {t.Letter}:  {(string.IsNullOrEmpty(t.Label) ? "(无卷标)" : t.Label)}");
        sb.AppendLine($"类型     : {t.DriveTypeText}" + (string.IsNullOrEmpty(t.BusTypeText) ? "" : $"  /  总线 {t.BusTypeText}"));
        if (!string.IsNullOrEmpty(t.Model)) sb.AppendLine($"型号     : {t.Model}");
        sb.AppendLine($"容量     : {t.TotalBytes / 1073741824.0:0.0} GB  (可用 {t.FreeBytes / 1073741824.0:0.0} GB)");
        sb.AppendLine($"文件系统 : {t.FileSystem}");
        sb.AppendLine();

        if (v != null)
        {
            sb.AppendLine("---------------- 综合评级 ----------------");
            sb.AppendLine($"  {v.Emoji}  {v.Title}      综合评分 {v.Total:0.0} / 100");
            sb.AppendLine($"  {v.Comment}");
            sb.AppendLine();

            sb.AppendLine("---------------- 各项评分 ----------------");
            foreach (var d in v.Dimensions)
                sb.AppendLine($"  {d.Name,-12} {d.ValueText,12}   得分 {d.Score,5:0.0}   (权重 {d.Weight * 100:0}%)");
            sb.AppendLine();

            sb.AppendLine("---------------- 实测数据 ----------------");
            sb.AppendLine($"  顺序写入      : {r.SeqWriteMBps,8:0.0} MB/s");
            sb.AppendLine($"  顺序读取      : {r.SeqReadMBps,8:0.0} MB/s");
            sb.AppendLine($"  4K 随机读     : {r.Rand4kReadIops,8:0} IOPS   ({r.Rand4kReadMBps:0.00} MB/s, 延迟 {r.Latency4kReadMs:0.00} ms)");
            sb.AppendLine($"  4K 随机写     : {r.Rand4kWriteIops,8:0} IOPS   ({r.Rand4kWriteMBps:0.00} MB/s, 延迟 {r.Latency4kWriteMs:0.00} ms)");
            sb.AppendLine(r.DropMeasured
                ? $"  持续写入掉速  : {r.WriteDropPct,8:0.0} %"
                : "  持续写入掉速  :     未测得");
            sb.AppendLine();

            if (v.Highlights.Count > 0)
            {
                sb.AppendLine("---------------- 优点 ----------------");
                foreach (var h in v.Highlights) sb.AppendLine("  + " + h);
                sb.AppendLine();
            }
            if (v.Warnings.Count > 0)
            {
                sb.AppendLine("---------------- 注意 ----------------");
                foreach (var w in v.Warnings) sb.AppendLine("  ! " + w);
                sb.AppendLine();
            }
        }

        sb.AppendLine("---------------- 测试日志 ----------------");
        sb.Append(rep.LogText);
        sb.AppendLine();
        sb.AppendLine("评分说明: 满分 100，按顺序读写 / 4K 随机 / 响应延迟 / 持续写入稳定性加权得出。");
        sb.AppendLine("          90+ 夯 | 75+ 顶尖 | 62+ 扎实 | 50+ 及格 | 38+ 偏弱 | 25+ 拖后腿 | 其余 拉");
        return sb.ToString();
    }
}
