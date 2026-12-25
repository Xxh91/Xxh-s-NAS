using System.Diagnostics;
using System.Management;
using System.Text;

namespace UsbBench;

public sealed class DriveTarget
{
    public char Letter;
    public string Root;
    public string Label = "";
    public string FileSystem = "";
    public long TotalBytes;
    public long FreeBytes;
    public bool Removable;
    public string DriveTypeText = "";
    public string BusTypeText = "";
    public string Model = "";
    public string Serial = "";
    public override string ToString() => $"{(string.IsNullOrEmpty(Label) ? "可移动磁盘" : Label)} ({Letter}:)";
}

public static class DriveScanner
{
    public static List<DriveTarget> Scan()
    {
        var list = new List<DriveTarget>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Removable && d.DriveType != DriveType.Fixed) continue;
            if (!d.IsReady) continue;
            DriveTarget t;
            try
            {
                t = new DriveTarget
                {
                    Letter = d.Name[0],
                    Root = d.RootDirectory.FullName,
                    Label = d.VolumeLabel,
                    FileSystem = d.DriveFormat,
                    TotalBytes = d.TotalSize,
                    FreeBytes = d.TotalFreeSpace,
                    Removable = d.DriveType == DriveType.Removable,
                    DriveTypeText = d.DriveType == DriveType.Removable ? "可移动磁盘" : "本地磁盘",
                };
            }
            catch { continue; }
            try { FillWmi(t); } catch { }
            list.Add(t);
        }
        return list;
    }

    private static void FillWmi(DriveTarget t)
    {
        string q = $"SELECT * FROM Win32_LogicalDisk WHERE DeviceID='{t.Letter}:'";
        using var s = new ManagementObjectSearcher(q);
        foreach (ManagementObject o in s.Get())
        {
            var dt = o["DriveType"];
            if (dt != null) t.DriveTypeText = ((int)dt) switch
            {
                2 => "可移动磁盘", 3 => "本地磁盘", 4 => "网络驱动器", 5 => "光驱", 6 => "RAM 盘", _ => "未知"
            };
        }
    }

    /// <summary>通过分区 -> 物理磁盘 -> USB 控制器 的链路，判断总线类型与是否真的外接。</summary>
    public static void ResolveBus(DriveTarget t, out string bus, out string model, out string serial)
    {
        bus = "未知"; model = ""; serial = "";
        try
        {
            string partQuery = $"ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID='{t.Letter}:'}} WHERE AssocClass=Win32_LogicalDiskToPartition";
            string diskId = null;
            using (var s = new ManagementObjectSearcher(partQuery))
                foreach (ManagementObject p in s.Get())
                {
                    using var s2 = new ManagementObjectSearcher(
                        $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{p["DeviceID"]}'}} WHERE AssocClass=Win32_DiskDriveToDiskPartition");
                    foreach (ManagementObject dd in s2.Get()) { diskId = dd["DeviceID"]?.ToString(); break; }
                    if (diskId != null) break;
                }
            if (diskId == null) return;

            using var sd = new ManagementObjectSearcher($"SELECT * FROM Win32_DiskDrive WHERE DeviceID='{Esc(diskId)}'");
            foreach (ManagementObject dd in sd.Get())
            {
                bus = dd["InterfaceType"]?.ToString() ?? "未知";
                model = (dd["Model"]?.ToString() ?? "").Trim();
                serial = (dd["SerialNumber"]?.ToString() ?? "").Trim();
                t.BusTypeText = bus;
                t.Model = model;
                t.Serial = serial;
            }
        }
        catch { }
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");
}

public sealed class TestPlan
{
    public int SeqSizeMB;
    public int RandFileMB;
    public int RandSeconds;
    public int DropRegionMB;
    public int DropTotalMB;
    public bool SkipDrop;
}

public sealed class BenchReport
{
    public DriveTarget Target;
    public QuickResult Result;
    public Verdict Verdict;
    public TestPlan Plan;
    public DateTime StartedAt;
    public string LogText = "";
}

public sealed class Runner
{
    private readonly Action<int, string> _progress;
    private readonly Action<string> _log;
    public volatile bool Cancelled;

    public Runner(Action<int, string> progress, Action<string> log)
    {
        _progress = progress; _log = log;
    }

    public static TestPlan MakePlan(long freeBytes, bool quick)
    {
        long freeMB = freeBytes / (1024 * 1024);
        var p = new TestPlan();
        long want = quick ? 320 : 640;
        long cap = Math.Max(64, freeMB - 64);
        p.SeqSizeMB = (int)Math.Min(want, cap);
        p.SeqSizeMB = (int)(p.SeqSizeMB / 64 * 64);
        if (p.SeqSizeMB < 64) p.SeqSizeMB = 64;

        // 4K 随机窗口要够大，否则数据全落在主控缓存里，测出来的速度虚高
        p.RandFileMB = (int)Math.Clamp(quick ? 1024 : 4096, 128, Math.Max(128, freeMB / 3));
        p.RandSeconds = quick ? 5 : 10;
        p.DropRegionMB = (int)Math.Clamp(p.SeqSizeMB / 20, 2, 8);
        long dropWant = quick ? 1024 : 2048;
        p.DropTotalMB = (int)Math.Min(dropWant, Math.Max(64, freeMB - p.SeqSizeMB - 64));
        p.SkipDrop = p.DropTotalMB < 128;
        return p;
    }

    public BenchReport Run(DriveTarget t, TestPlan plan, bool quick)
    {
        var report = new BenchReport { Target = t, Plan = plan, StartedAt = DateTime.Now };
        var sb = new StringBuilder();
        string dirNote;
        string workDir;
        try { workDir = BenchEngine.ResolveWritableDir(t.Root, out dirNote); }
        catch (Exception ex)
        {
            Log(sb, "无法在该磁盘上写入测试文件: " + ex.Message);
            report.LogText = sb.ToString();
            return report;
        }
        var engine = new BenchEngine(workDir, t.Letter, (p, msg) => { _progress(p, msg); });
        var r = new QuickResult();
        var total = Stopwatch.StartNew();
        int sector = VolumeInfo.SectorSize(t.Letter);
        Log(sb, $"测试目标 : {t.Letter}:  [{t.DriveTypeText}] {t.Label}");
        Log(sb, $"容量     : {t.TotalBytes / 1073741824.0:0.0} GB，可用 {t.FreeBytes / 1073741824.0:0.0} GB");
        Log(sb, $"文件系统 : {t.FileSystem}");
        if (!string.IsNullOrEmpty(t.Model)) Log(sb, $"设备型号 : {t.Model}");
        if (!string.IsNullOrEmpty(t.BusTypeText)) Log(sb, $"总线类型 : {t.BusTypeText}");
        Log(sb, $"扇区大小 : {sector} 字节 (无缓冲 I/O 对齐)");
        if (!string.IsNullOrEmpty(dirNote)) Log(sb, $"写入目录 : {dirNote}");
        Log(sb, $"测试规模 : 顺序 {plan.SeqSizeMB} MB / 随机 {plan.RandSeconds}s / 持续写入 {plan.DropTotalMB} MB");
        Log(sb, "");

        try
        {
            _progress(1, "准备中…");

            // 1) 顺序写
            var sw = engine.SequentialWrite(plan.SeqSizeMB, 3);
            r.SeqWriteMBps = sw.MBps;
            Log(sb, $"[顺序写入] {sw.MBps,8:0.0} MB/s");

            // 2) 顺序读
            var sr = engine.SequentialRead(plan.SeqSizeMB, 18);
            r.SeqReadMBps = sr.MBps;
            Log(sb, $"[顺序读取] {sr.MBps,8:0.0} MB/s");

            if (Cancelled) throw new OperationCanceledException();

            // 3) 4K 随机读
            var rr = engine.Random4K(true, plan.RandSeconds, plan.RandFileMB, 46);
            r.Rand4kReadMBps = rr.MBps; r.Rand4kReadIops = rr.Iops; r.Latency4kReadMs = rr.LatencyMs;
            Log(sb, $"[4K 随机读] {rr.Iops,8:0} IOPS   {rr.MBps:0.00} MB/s   延迟 {rr.LatencyMs:0.00} ms");

            if (Cancelled) throw new OperationCanceledException();

            // 4) 4K 随机写
            var rw = engine.Random4K(false, plan.RandSeconds, Math.Max(128, plan.RandFileMB / 8), 62);
            r.Rand4kWriteMBps = rw.MBps; r.Rand4kWriteIops = rw.Iops; r.Latency4kWriteMs = rw.LatencyMs;
            Log(sb, $"[4K 随机写] {rw.Iops,8:0} IOPS   {rw.MBps:0.00} MB/s   延迟 {rw.LatencyMs:0.00} ms");

            engine.DeleteTemp();
            if (Cancelled) throw new OperationCanceledException();

            // 5) 降速测试
            long freeNow = 0;
            try { freeNow = new DriveInfo(t.Root).AvailableFreeSpace; } catch { freeNow = long.MaxValue; }
            int dropTotal = (int)Math.Min(plan.DropTotalMB, Math.Max(0, freeNow / (1024 * 1024) - 32));
            if (!plan.SkipDrop && dropTotal >= 128)
            {
                var samples = engine.WriteDropSamples(plan.DropRegionMB, dropTotal, 76);
                if (samples.Count >= 8)
                {
                    var head = Median(samples.Take(Math.Max(2, samples.Count / 5)).ToList());
                    var tail = Median(samples.Skip(Math.Max(0, samples.Count * 4 / 5)).ToList());
                    r.DropMeasured = true;
                    r.WriteDropPct = head > 0.1 ? Math.Clamp((head - tail) / head * 100.0, 0, 100) : 0;
                    Log(sb, "");
                    Log(sb, $"[持续写入] 起始 {head:0.0} MB/s → 末尾 {tail:0.0} MB/s，掉速 {r.WriteDropPct:0.0}%");
                    Log(sb, "  速度曲线: " + Sparkline(samples));
                }
            }
            else
            {
                Log(sb, "");
                Log(sb, "[持续写入] 可用空间不足，已跳过降速测试。");
            }

            r.TotalSeconds = total.Elapsed.TotalSeconds;
            report.Result = r;
            report.Verdict = Rating.Evaluate(r, t.Removable, t.FileSystem);
            _progress(100, "完成");
            Log(sb, "");
            Log(sb, $"总耗时   : {r.TotalSeconds:0.0} 秒");
        }
        catch (OperationCanceledException)
        {
            Log(sb, "");
            Log(sb, "已被用户中止。");
            report.Result = r;
            report.Verdict = null;
        }
        catch (Exception ex)
        {
            Log(sb, "");
            Log(sb, "测试失败: " + ex.Message);
            report.Result = r;
            report.Verdict = null;
        }
        finally
        {
            try { engine.DeleteTemp(); } catch { }
            try
            {
                if (workDir != t.Root && Directory.Exists(workDir) &&
                    Directory.GetFiles(workDir).Length == 0 && Directory.GetDirectories(workDir).Length == 0)
                    Directory.Delete(workDir);
            }
            catch { }
        }

        report.LogText = sb.ToString();
        return report;
    }

    private void Log(StringBuilder sb, string line)
    {
        sb.AppendLine(line);
        _log?.Invoke(line);
    }

    private static double Median(List<double> xs)
    {
        if (xs.Count == 0) return 0;
        var s = new List<double>(xs); s.Sort();
        return s[s.Count / 2];
    }

    /// <summary>把速度序列画成 Unicode 迷你折线图，一眼看出什么时候掉速。</summary>
    public static string Sparkline(List<double> xs)
    {
        if (xs.Count == 0) return "";
        const string blocks = "▁▂▃▄▅▆▇█";
        double max = xs.Max(), min = xs.Min();
        var sb = new StringBuilder();
        int step = Math.Max(1, xs.Count / 60);
        for (int i = 0; i < xs.Count; i += step)
        {
            double v = xs[i];
            int idx = max - min < 0.001 ? 4 : (int)Math.Round((v - min) / (max - min) * 7);
            sb.Append(blocks[Math.Clamp(idx, 0, 7)]);
        }
        return sb.ToString();
    }
}
