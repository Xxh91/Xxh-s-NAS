using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace UsbBench;

/// <summary>无缓冲文件 I/O。绕过 Windows 缓存，才能测到介质真实的读写速度。</summary>
internal static class Native
{
    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 1;
    public const uint FILE_SHARE_WRITE = 2;
    public const uint CREATE_ALWAYS = 2;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_NO_BUFFERING = 0x20000000;
    public const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;
    public const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    public const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
    public const uint StorageDeviceProperty = 0;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ReadFile(SafeFileHandle hFile, IntPtr lpBuffer, uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteFile(SafeFileHandle hFile, IntPtr lpBuffer, uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool FlushFileBuffers(SafeFileHandle hFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetFilePointerEx(SafeFileHandle hFile, long liDistanceToMove,
        out long lpNewFilePointer, uint dwMoveMethod);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetFilePointerEx(SafeFileHandle hFile, long liDistanceToMove,
        IntPtr lpNewFilePointer, uint dwMoveMethod);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode,
        IntPtr lpInBuffer, uint nInBufferSize, IntPtr lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetFileSizeEx(SafeFileHandle hFile, out long lpFileSize);

    public static SafeFileHandle OpenWrite(string path)
        => CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, CREATE_ALWAYS, FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH | FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);

    public static SafeFileHandle OpenRead(string path)
        => CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING | FILE_FLAG_SEQUENTIAL_SCAN | FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);

    public static SafeFileHandle OpenVolume(string volume) // e.g. @"\\.\E:"
        => CreateFileW(volume, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
}

/// <summary>把物理扇区大小问出来，否则无缓冲 I/O 一定失败(ERROR_INVALID_PARAMETER)。</summary>
internal static class VolumeInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY { public uint PropertyId; public uint QueryType; public byte AdditionalParameters; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_DESCRIPTOR_HEADER { public uint Version; public uint Size; }

    private static int? _sector;

    public static int SectorSize(char driveLetter)
    {
        if (_sector.HasValue) return _sector.Value;
        _sector = Query(driveLetter) ?? 512;
        return _sector.Value;
    }

    private static int? Query(char driveLetter)
    {
        string vol = @"\\.\" + char.ToUpperInvariant(driveLetter) + ":";
        using var h = Native.OpenVolume(vol);
        if (h.IsInvalid) return null;

        var q = new STORAGE_PROPERTY_QUERY { PropertyId = Native.StorageDeviceProperty, QueryType = 0 };
        int qSize = Marshal.SizeOf<STORAGE_PROPERTY_QUERY>();
        IntPtr pq = Marshal.AllocHGlobal(qSize);
        IntPtr ph = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.StructureToPtr(q, pq, false);
            if (!Native.DeviceIoControl(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, pq, (uint)qSize, ph, 8, out _, IntPtr.Zero))
                return null;
            var hdr = Marshal.PtrToStructure<DEVICE_DESCRIPTOR_HEADER>(ph);
            if (hdr.Size <= 8 || hdr.Size > 65536) return null;

            IntPtr pd = Marshal.AllocHGlobal((int)hdr.Size);
            try
            {
                if (!Native.DeviceIoControl(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, pq, (uint)qSize, pd, hdr.Size, out _, IntPtr.Zero))
                    return null;
                // DEVICE_DESCRIPTOR: Version(4) Size(4) DeviceType(1) DeviceTypeModifier(1) RemovableMedia(1) CommandQueueing(1) VendorIdOffset(4) ...
                int bytesPerSectorOffset = 4 + 4 + 1 + 1 + 1 + 1 + 4 + 4 + 4 + 4 + 4 + 4 + 4 + 4;
                int bps = Marshal.ReadInt32(pd, bytesPerSectorOffset);
                if (bps >= 512 && bps <= 65536 && (bps & (bps - 1)) == 0) return bps;
                return null;
            }
            finally { Marshal.FreeHGlobal(pd); }
        }
        catch { return null; }
        finally
        {
            Marshal.FreeHGlobal(pq);
            Marshal.FreeHGlobal(ph);
        }
    }
}

public sealed class QuickResult
{
    public double SeqReadMBps;
    public double SeqWriteMBps;
    public double Rand4kReadMBps;
    public double Rand4kWriteMBps;
    public double Rand4kReadIops;
    public double Rand4kWriteIops;
    public double Latency4kReadMs;
    public double Latency4kWriteMs;
    public double WriteDropPct;   // 降速百分比
    public bool DropMeasured;
    public double TotalSeconds;
}

public sealed class PhaseResult
{
    public double MBps;
    public double Iops;
    public double LatencyMs;
}

/// <summary>测试引擎。所有测量都在无缓存、写直达的条件下进行。</summary>
public sealed class BenchEngine
{
    private const int SeqBlock = 1 << 20;   // 顺序 1MB 块
    private const int RandBlock = 1 << 12;  // 随机 4KB 块
    private const int BigFileBlocks = 8;    // 降速测试每次 8MB 突发

    private readonly string _dir;
    private readonly char _drive;
    private readonly int _sector;
    private readonly Action<int, string> _progress;
    private readonly List<string> _temp = new();

    public BenchEngine(string dir, char drive, Action<int, string> progress)
    {
        _dir = dir;
        _drive = drive;
        _sector = VolumeInfo.SectorSize(drive);
        _progress = progress;
    }

    /// <summary>
    /// 选一个真的能写的目录。很多 U 盘 / 分区根目录对普通用户是只读的
    /// (例如裸盘 ACL 只给 Users RX)，写根目录会直接 ERROR_ACCESS_DENIED。
    /// 依次尝试：根目录 → 自建子目录 → 根目录下任一可写的已存在子目录。
    /// </summary>
    public static string ResolveWritableDir(string root, out string note)
    {
        note = null;
        if (CanWrite(root)) return root;

        string sub = Path.Combine(root, "U盘评测缓存");
        try
        {
            Directory.CreateDirectory(sub);
            if (CanWrite(sub)) { note = $"根目录不可写，已改用子目录: {sub}"; return sub; }
        }
        catch { }

        // 根目录本身不允许建目录时，退而求其次：找一个已存在且可写的子目录
        try
        {
            foreach (var d in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(d);
                if (name.StartsWith("$") || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (CanWrite(d))
                {
                    note = $"根目录不可写，已改用子目录: {d}";
                    return d;
                }
            }
        }
        catch { }

        throw new IOException(
            $"该磁盘的根目录不可写，且没有找到可写的子目录。\n" +
            $"常见原因：U 盘写保护开关已打开、磁盘被设为只读，或该分区权限受限。\n" +
            $"请检查写保护开关，或换一个可写的目录后再试。");
    }

    /// <summary>用一个带唯一名字的探针文件确认目录真的可写。</summary>
    private static bool CanWrite(string dir)
    {
        string probe = Path.Combine(dir, "ubw_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
        try
        {
            using (var fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.WriteByte(0);
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>把块大小对齐到扇区边界，否则无缓冲 I/O 会报 ERROR_INVALID_PARAMETER。</summary>
    private int Align(int n) => (_sector <= 4096) ? ((n + _sector - 1) / _sector) * _sector : ((n + 4096 - 1) / 4096) * 4096;

    public void Cleanup()
    {
        _temp.Clear();
    }

    // ---------- 顺序读写 ----------

    public PhaseResult SequentialWrite(int mb, int pct)
    {
        string path = Path.Combine(_dir, "ub_seq_w.tmp");
        _temp.Add(path);
        int block = Align(SeqBlock);
        IntPtr buf = Marshal.AllocHGlobal(block);
        try
        {
            for (int i = 0; i < block; i += 4096) Marshal.WriteInt32(buf, i, i);
            using var h = Native.OpenWrite(path);
            if (h.IsInvalid) throw new IOException("无法创建测试文件: " + Marshal.GetLastWin32Error());

            var sw = Stopwatch.StartNew();
            int done = 0;
            for (int m = 0; m < mb; m++)
            {
                if (!Native.WriteFile(h, buf, (uint)block, out uint wrote, IntPtr.Zero) || wrote != block)
                    throw new IOException("写入失败: " + Marshal.GetLastWin32Error());
                done++;
                _progress(pct + (12 * done / Math.Max(1, mb)), $"顺序写入 {done}/{mb} MB");
            }
            Native.FlushFileBuffers(h);
            sw.Stop();
            using var f = File.Create(path + ".keep");
            return new PhaseResult { MBps = done / sw.Elapsed.TotalSeconds };
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public PhaseResult SequentialRead(int mb, int pct)
    {
        string path = Path.Combine(_dir, "ub_seq_w.tmp");
        int block = Align(SeqBlock);
        IntPtr buf = Marshal.AllocHGlobal(block);
        try
        {
            using var h = Native.OpenRead(path);
            if (h.IsInvalid) throw new IOException("无法打开测试文件: " + Marshal.GetLastWin32Error());
            ValidateSize(h, mb);

            var sw = Stopwatch.StartNew();
            int done = 0;
            while (done < mb)
            {
                if (!Native.ReadFile(h, buf, (uint)block, out uint got, IntPtr.Zero)) break;
                if (got == 0) break;
                done++;
                _progress(pct + (12 * done / Math.Max(1, mb)), $"顺序读取 {done}/{mb} MB");
            }
            sw.Stop();
            return new PhaseResult { MBps = done / sw.Elapsed.TotalSeconds };
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static void ValidateSize(SafeFileHandle h, int expectMB)
    {
        if (!Native.GetFileSizeEx(h, out long size) || size < (long)expectMB * 1024 * 1024)
            throw new IOException("测试文件不完整");
    }

    // ---------- 4K 随机 ----------

    /// <summary>
    /// read=true 时做 4K 随机读，否则做 4K 随机写(在固定窗口内覆盖)。
    /// 采用「突发 + 批次计时」：一批 BURST 次 IO 一起计时取均值，
    /// 这样单次计时开销被摊薄，测出来的是真实的排队深度 1 延迟，而不是 API 调用开销。
    /// </summary>
    public PhaseResult Random4K(bool read, int seconds, int fileMB, int pct)
    {
        const int BURST = 64;
        string name = read ? "ub_r4k.tmp" : "ub_w4k.tmp";
        string path = Path.Combine(_dir, name);
        int block = Align(RandBlock);
        int totalBlocks = (fileMB * 1024 * 1024) / block;
        if (totalBlocks < 16) totalBlocks = 16;

        IntPtr buf = Marshal.AllocHGlobal(block);
        SafeFileHandle h = null;
        try
        {
            for (int i = 0; i < block; i += 4) Marshal.WriteInt32(buf, i, i * 2654435761u.GetHashCode());
            if (read)
            {
                if (!File.Exists(path))
                {
                    // 随机读需要先铺满数据；不存在就自己造一个
                    using var w = Native.OpenWrite(path);
                    if (w.IsInvalid) throw new IOException($"无法创建 {Path.GetFileName(path)} (错误 {Marshal.GetLastWin32Error()})");
                    _temp.Add(path);
                    for (int i = 0; i < totalBlocks; i++)
                    {
                        if (!Native.WriteFile(w, buf, (uint)block, out _, IntPtr.Zero))
                            throw new IOException("预分配失败: " + Marshal.GetLastWin32Error());
                        if ((i & 0xFF) == 0) _progress(pct, $"准备随机读数据 {i * block / 1048576}/{fileMB} MB");
                    }
                    Native.FlushFileBuffers(w);
                }
                h = Native.OpenRead(path);
                if (h.IsInvalid) throw new IOException($"无法打开 {Path.GetFileName(path)} (错误 {Marshal.GetLastWin32Error()})");
            }
            else
            {
                h = Native.OpenWrite(path);
                if (h.IsInvalid) throw new IOException($"无法创建 {Path.GetFileName(path)} (错误 {Marshal.GetLastWin32Error()})");
                _temp.Add(path);
                for (int i = 0; i < totalBlocks; i++)
                    if (!Native.WriteFile(h, buf, (uint)block, out _, IntPtr.Zero))
                        throw new IOException("预分配失败: " + Marshal.GetLastWin32Error());
                // 立刻回卷文件指针，后续随机写从文件头部开始
                Native.SetFilePointerEx(h, 0, IntPtr.Zero, 0);
            }

            var rnd = new Random(20240613);
            var lat = new List<double>(1 << 14);
            var swAll = Stopwatch.StartNew();
            long ops = 0;
            while (swAll.Elapsed.TotalSeconds < seconds)
            {
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < BURST; i++)
                {
                    long off = (long)rnd.Next(totalBlocks) * block;
                    if (!Native.SetFilePointerEx(h, off, IntPtr.Zero, 0)) break;
                    bool ok = read
                        ? Native.ReadFile(h, buf, (uint)block, out uint got, IntPtr.Zero) && got == block
                        : Native.WriteFile(h, buf, (uint)block, out got, IntPtr.Zero) && got == block;
                    if (!ok) break;
                    ops++;
                }
                long t1 = Stopwatch.GetTimestamp();
                lat.Add((t1 - t0) * 1000.0 / Stopwatch.Frequency / BURST);
                if (lat.Count > 50000) lat.RemoveRange(0, 25000);
                if ((lat.Count & 0xF) == 0)
                    _progress(pct + (int)(4 * swAll.Elapsed.TotalSeconds / seconds), $"4K 随机{(read ? "读" : "写")} {ops} 次");
            }
            swAll.Stop();
            double mb = ops * (RandBlock / 1048576.0);
            double sec = swAll.Elapsed.TotalSeconds;
            lat.Sort();
            double p50 = lat.Count > 0 ? lat[lat.Count / 2] : 0;
            return new PhaseResult
            {
                MBps = mb / Math.Max(sec, 0.0001),
                Iops = ops / Math.Max(sec, 0.0001),
                LatencyMs = p50
            };
        }
        finally
        {
            h?.Dispose();
            Marshal.FreeHGlobal(buf);
        }
    }

    // ---------- 顺序大文件(为降速测试准备数据源) ----------

    public PhaseResult RawFastWrite(int mb, int pct)
    {
        string path = Path.Combine(_dir, "ub_raw.tmp");
        _temp.Add(path);
        int block = Align(SeqBlock);
        IntPtr buf = Marshal.AllocHGlobal(block);
        try
        {
            for (int i = 0; i < block; i += 4096) Marshal.WriteInt32(buf, i, i);
            using var h = Native.OpenWrite(path);
            var sw = Stopwatch.StartNew();
            for (int m = 0; m < mb; m++)
            {
                if (!Native.WriteFile(h, buf, (uint)block, out uint wrote, IntPtr.Zero) || wrote != block)
                    throw new IOException("写入失败");
                _progress(pct + (10 * (m + 1) / Math.Max(1, mb)), $"准备测试数据 {m + 1}/{mb} MB");
            }
            Native.FlushFileBuffers(h);
            sw.Stop();
            return new PhaseResult { MBps = mb / sw.Elapsed.TotalSeconds };
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // ---------- 降速(掉速)测试 ----------

    /// <summary>持续写入固定 LBA 范围并以 8MB 为单位统计瞬时速度，考察 SLC 缓存耗尽后的真实写入水平。</summary>
    public List<double> WriteDropSamples(long regionMB, long totalMB, int pct)
    {
        string path = Path.Combine(_dir, "ub_drop.tmp");
        _temp.Add(path);
        int block = Align(SeqBlock);
        int burst = BigFileBlocks;
        IntPtr buf = Marshal.AllocHGlobal(block);
        var samples = new List<double>();
        try
        {
            for (int i = 0; i < block; i += 4096) Marshal.WriteInt32(buf, i, i);
            using var h = Native.OpenWrite(path);
            if (h.IsInvalid) throw new IOException("无法创建测试文件");

            long burstsPerRound = Math.Max(1, regionMB / burst);
            long rounds = Math.Max(1, totalMB / regionMB);
            long totalBursts = burstsPerRound * rounds;
            long done = 0;
            for (long r = 0; r < rounds; r++)
            {
                Native.SetFilePointerEx(h, 0, IntPtr.Zero, 0);
                for (long b = 0; b < burstsPerRound; b++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int k = 0; k < burst; k++)
                        if (!Native.WriteFile(h, buf, (uint)block, out _, IntPtr.Zero))
                            throw new IOException("写入失败");
                    sw.Stop();
                    samples.Add(burst / Math.Max(sw.Elapsed.TotalSeconds, 0.0001));
                    done++;
                    _progress(pct + (int)(10.0 * done / totalBursts), $"持续写入 {done * burst}/{totalBursts * burst} MB");
                }
            }
            Native.FlushFileBuffers(h);
            return samples;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>本工具可能创建的所有文件名。清理时按名字兜底，避免中断后残留垃圾。</summary>
    private static readonly string[] OwnedFiles =
    {
        "ub_seq_w.tmp", "ub_seq_w.tmp.keep", "ub_r4k.tmp", "ub_w4k.tmp", "ub_raw.tmp", "ub_drop.tmp"
    };

    public void DeleteTemp()
    {
        foreach (var f in _temp) { try { File.Delete(f); } catch { } }
        _temp.Clear();
        // 兜底：把本工具命名过的文件全部删掉，防止异常退出留下垃圾
        foreach (var name in OwnedFiles)
        {
            try { File.Delete(Path.Combine(_dir, name)); } catch { }
        }
    }

    public string RawPath => Path.Combine(_dir, "ub_raw.tmp");
    public string SeqPath => Path.Combine(_dir, "ub_seq_w.tmp");
    public string RandReadPath => Path.Combine(_dir, "ub_r4k.tmp");
}
