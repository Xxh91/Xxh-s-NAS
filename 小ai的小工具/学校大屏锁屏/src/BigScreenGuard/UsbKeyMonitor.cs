using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// U 盘物理密钥监控：轮询可移动磁盘，插上匹配的密钥盘就解锁，拔掉就重新锁定。
///
/// 用轮询而不是 WMI 事件，是因为 WMI 在部分精简版 Windows / 组策略受限的机器上
/// 会被禁用，而轮询只要 1.5 秒一次，开销可以忽略，且不会漏掉插拔。
/// </summary>
public sealed class UsbKeyMonitor : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new();
    private UsbKeyConfig _config = new();
    private bool _disposed;

    /// <summary>当前插着的密钥盘根目录（例如 E:\），没有则为 null。</summary>
    private string? _presentDrive;

    public UsbKeyMonitor()
    {
        _timer.Tick += (_, _) => Poll();
    }

    /// <summary>密钥盘插入（参数是盘符，例如 E:\）。在 UI 线程触发。</summary>
    public event Action<string>? KeyInserted;

    /// <summary>密钥盘拔出（参数是原盘符）。在 UI 线程触发。</summary>
    public event Action<string>? KeyRemoved;

    public bool IsPresent => _presentDrive is not null;

    public string? PresentDrive => _presentDrive;

    public IReadOnlyList<UsbKeyScanner.DriveInfoItem> LastScan { get; private set; } = Array.Empty<UsbKeyScanner.DriveInfoItem>();

    public void Update(UsbKeyConfig config)
    {
        _config = config ?? new UsbKeyConfig();
        var interval = Math.Clamp(_config.PollIntervalMs, 300, 30000);
        _timer.Interval = interval;

        if (_config.Enabled) _timer.Start();
        else _timer.Stop();

        if (!_config.Enabled && _presentDrive is not null)
        {
            _presentDrive = null; // 配置被关掉了，不再认为密钥在插着
        }
    }

    public void Start() => Update(_config);

    public void Stop() => _timer.Stop();

    /// <summary>立刻扫描一次（托盘菜单点了之后马上刷新）。</summary>
    public IReadOnlyList<UsbKeyScanner.DriveInfoItem> ScanNow()
    {
        LastScan = UsbKeyScanner.Enumerate(_config.IncludeFixedDrives, _config.KeyFileName);
        return LastScan;
    }

    private void Poll()
    {
        if (_disposed) return;

        try
        {
            if (!_config.Enabled)
            {
                if (_presentDrive is not null) _presentDrive = null;
                return;
            }

            var drives = ScanNow();

            string? matched = null;
            foreach (var d in drives)
            {
                if (UsbKeyScanner.Matches(d, _config, out _))
                {
                    matched = d.Root;
                    break;
                }
            }

            if (matched is not null && _presentDrive is null)
            {
                _presentDrive = matched;
                Log.Info("UsbKey", $"密钥 U 盘已插入：{matched}");
                try { KeyInserted?.Invoke(matched); } catch (Exception ex) { Log.Error("UsbKey", "插入处理异常", ex); }
            }
            else if (matched is null && _presentDrive is not null)
            {
                var old = _presentDrive;
                _presentDrive = null;
                Log.Warn("UsbKey", $"密钥 U 盘已拔出：{old}");
                try { KeyRemoved?.Invoke(old); } catch (Exception ex) { Log.Error("UsbKey", "拔出处理异常", ex); }
            }
            else if (matched is not null && _presentDrive is not null && !string.Equals(matched, _presentDrive, StringComparison.OrdinalIgnoreCase))
            {
                _presentDrive = matched; // 换了个盘符（同时插了两个），保持“在位”状态不抖动
            }
        }
        catch (Exception ex)
        {
            Log.Error("UsbKey", "U 盘监控异常", ex);
        }
    }

    /// <summary>把当前插着的某个盘登记为密钥盘（托盘菜单用）。</summary>
    public bool TryCapture(string root, out string message)
    {
        var drives = ScanNow();
        var drive = drives.FirstOrDefault(d => string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase));
        if (drive is null)
        {
            message = "没有找到这个磁盘（可能已经拔掉了）";
            return false;
        }

        _config.Enabled = true;
        _config.Match = UsbKeyMatch.SerialOnly;
        if (!_config.VolumeSerials.Any(s => string.Equals(UsbKeyScanner.FormatSerial(UsbKeyScanner.ReadSerial(drive.Root)), s.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            _config.VolumeSerials.Add(drive.Serial);
        }

        message = $"已登记密钥盘 {drive.Root}（序列号 {drive.Serial}）";
        return true;
    }

    /// <summary>登记后立刻按新配置重新判定一次在位状态，避免要等一个轮询周期。</summary>
    public void RefreshPresence()
    {
        _presentDrive = null;
        Poll();
    }

    public UsbKeyConfig Config => _config;

    public void Dispose()
    {
        _disposed = true;
        try { _timer.Stop(); _timer.Dispose(); } catch { }
    }
}
