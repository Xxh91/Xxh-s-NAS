using System.Diagnostics;
using ClassIsland.Shared.IPC;
using ScreenGuard.Core;

namespace BigScreenGuard;

/// <summary>
/// 与 ClassIsland 的联动。
///
/// ClassIsland（https://github.com/ClassIsland/ClassIsland）是教室大屏上常用的开源课表工具，
/// 它官方提供 IPC 跨进程接口（命名管道 <c>ClassIsland.IPC.v2.Server</c>），内置这些事件：
///
///     classisland.lessonsService.onClass                  上课
///     classisland.lessonsService.onBreakingTime           课间休息
///     classisland.lessonsService.onAfterSchool            放学
///     classisland.lessonsService.currentTimeStateChanged  时间点状态变化
///
/// 于是「上课自动解锁、下课自动锁屏」可以直接跟着 ClassIsland 的课表走 ——
/// 老师临时调课、换课，锁定行为会一起变，比我们本地的作息表准。
///
/// 实现要点：
///   · 事件处理器必须在 Connect() 之前注册（官方文档明确要求）；
///   · IPC 回调在后台线程触发，这里只做计数和转发，真正的锁屏/解锁由 GuardEngine 回到 UI 线程做；
///   · ClassIsland 不在运行 / 没装 / 版本不匹配时，全部当「未连接」处理，绝不抛异常影响锁屏主流程。
/// </summary>
public sealed class ClassIslandLink : IDisposable
{
    private ClassIslandLinkConfig _config = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private IpcClient? _client;

    private volatile bool _connected;
    private volatile bool _running;
    private volatile string _lastError = "";
    private DateTime _connectedAt = DateTime.MinValue;
    private DateTime _lastEventAt = DateTime.MinValue;
    private string _lastEventName = "";
    private long _eventCount;
    private bool _disposed;

    /// <summary>收到「上课」事件。参数是给日志看的中文说明。</summary>
    public event Action<string>? ClassStarted;

    /// <summary>收到「课间休息」事件。</summary>
    public event Action<string>? BreakingTimeStarted;

    /// <summary>收到「放学」事件。</summary>
    public event Action<string>? AfterSchool;

    public bool IsConnected => _connected;

    /// <summary>ClassIsland 进程当前是否在运行。</summary>
    public bool IsRunning => _running;

    public string LastError => _lastError;

    public DateTime LastEventAt => _lastEventAt;

    public string LastEventName => _lastEventName;

    public long EventCount => Interlocked.Read(ref _eventCount);

    public ClassIslandLinkConfig Config => _config;

    // ------------------------------------------------------------------

    public void Start(ClassIslandLinkConfig config)
    {
        _config = config?.Clone() ?? new ClassIslandLinkConfig();
        if (!_config.Enabled)
        {
            Log.Info("ClassIsland", "联动未启用");
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        Log.Info("ClassIsland", $"联动已启动，目标进程：{_config.ProcessName}.exe");
    }

    /// <summary>配置热更新：直接换掉，连接循环下一轮会用新配置。</summary>
    public void Update(ClassIslandLinkConfig config)
    {
        var wasEnabled = _config.Enabled;
        _config = config?.Clone() ?? new ClassIslandLinkConfig();

        if (_config.Enabled && (!wasEnabled || _loop is null || _loop.IsCompleted))
        {
            Start(_config);
        }
        else if (!_config.Enabled)
        {
            Stop(logIt: false);
        }
    }

    public void Stop(bool logIt = true)
    {
        try { _cts?.Cancel(); } catch { }

        try { (_client?.Provider as IDisposable)?.Dispose(); } catch { }
        _client = null;
        _connected = false;

        if (logIt && _config.Enabled) Log.Info("ClassIsland", "联动已停止");
    }

    // ------------------------------------------------------------------

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_config.Enabled)
                {
                    _connected = false;
                    await Task.Delay(2000, ct).ConfigureAwait(false);
                    continue;
                }

                _running = IsProcessRunning(_config.ProcessName);

                if (!_running)
                {
                    _connected = false;
                    // ClassIsland 没在跑，等一会再试
                    await Task.Delay(Clamp(_config.ReconnectIntervalMs), ct).ConfigureAwait(false);
                    continue;
                }

                await ConnectOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                Log.Error("ClassIsland", "联动循环异常", ex);
            }

            try { await Task.Delay(Clamp(_config.ReconnectIntervalMs), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }

        _connected = false;
        _running = false;
    }

    private async Task ConnectOnceAsync(CancellationToken ct)
    {
        IpcClient? client = null;
        try
        {
            client = new IpcClient();

            // ⚠ 官方文档明确要求：必须在使用 Connect() 连接之前注册事件处理器
            client.JsonIpcProvider.AddNotifyHandler(
                IpcRoutedNotifyIds.OnClassNotifyId,
                () => Raise("上课", ClassStarted));

            client.JsonIpcProvider.AddNotifyHandler(
                IpcRoutedNotifyIds.OnBreakingTimeNotifyId,
                () => Raise("课间休息", BreakingTimeStarted));

            client.JsonIpcProvider.AddNotifyHandler(
                IpcRoutedNotifyIds.OnAfterSchoolNotifyId,
                () => Raise("放学", AfterSchool));

            await client.Connect().WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);

            _client = client;
            _connected = true;
            _connectedAt = DateTime.Now;
            _lastError = "";
            client = null; // 交给字段持有，别在 finally 里被 Dispose
            Log.Info("ClassIsland", "已连接到 ClassIsland IPC");

            // 连接期间保持循环，直到被取消或 ClassIsland 退出
            while (!ct.IsCancellationRequested && _config.Enabled && IsProcessRunning(_config.ProcessName))
            {
                await Task.Delay(2000, ct).ConfigureAwait(false);
            }

            if (_config.Enabled) Log.Warn("ClassIsland", "ClassIsland 已退出，联动断开");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            Log.Warn("ClassIsland", $"连接失败（{ex.GetType().Name}）：{ex.Message}");
        }
        finally
        {
            _connected = false;
            try { if (client is not null) (client.Provider as IDisposable)?.Dispose(); } catch { }
            try { (_client?.Provider as IDisposable)?.Dispose(); } catch { }
            _client = null;
        }
    }

    /// <summary>
    /// IPC 回调里执行。这里只做计数和转发 ——
    /// 真正的锁屏/解锁由 GuardEngine 用 BeginInvoke 回到 UI 线程做，
    /// 避免在 IPC 回调线程里碰窗口。
    /// </summary>
    private void Raise(string name, Action<string>? handler)
    {
        try
        {
            Interlocked.Increment(ref _eventCount);
            _lastEventAt = DateTime.Now;
            _lastEventName = name;
            Log.Info("ClassIsland", $"收到事件：{name}");

            var text = $"ClassIsland：{name}";
            handler?.Invoke(text);
        }
        catch (Exception ex)
        {
            Log.Error("ClassIsland", $"处理 {name} 事件异常", ex);
        }
    }

    private static bool IsProcessRunning(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        var found = false;
        try
        {
            // 注意：必须用「前缀匹配」而不是全等。
            // ClassIsland 的启动器叫 ClassIsland.exe（启动完就退出），
            // 真正常驻的是 ClassIsland.Desktop.exe。
            // 全等匹配会永远认为它没在运行，联动也就永远不会去连接。
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!found && ProcessMatch.NameMatches(p.ProcessName, processName)) found = true;
                }
                catch
                {
                    // 个别系统进程读不到名字，跳过
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }
        catch
        {
            return false;
        }

        return found;
    }

    private static int Clamp(int ms) => Math.Clamp(ms, 1000, 60000);

    // ------------------------------------------------------------------

    /// <summary>给托盘菜单和教师端看的状态说明。</summary>
    public string Describe()
    {
        var cfg = _config;
        if (!cfg.Enabled) return "ClassIsland 联动：未启用";

        var where = !_running
            ? $"未检测到 {cfg.ProcessName}.exe 在运行"
            : _connected
                ? $"已连接（已连接 {Format(DateTime.Now - _connectedAt)}）"
                : $"检测到 {cfg.ProcessName}.exe，但未连接上" + (string.IsNullOrEmpty(_lastError) ? "" : $"（{_lastError}）");

        var lastEvent = _lastEventAt == DateTime.MinValue
            ? "还没有收到过事件"
            : $"最近事件：{_lastEventName}（{_lastEventAt:HH:mm:ss}），累计 {EventCount} 次";

        return $"ClassIsland 联动：已启用 / {where}\r\n" +
               $"{lastEvent}\r\n" +
               $"上课→解锁：{(cfg.UnlockOnClass ? "是" : "否")}    " +
               $"课间→锁定：{(cfg.LockOnBreakingTime ? "是" : "否")}    " +
               $"放学→锁定：{(cfg.LockOnAfterSchool ? "是" : "否")}\r\n" +
               $"联动连接时停用本机作息表：{(cfg.SuspendOwnTimetable ? "是" : "否")}    " +
               $"连不上时回退本机作息表：{(cfg.FallbackToOwnTimetable ? "是" : "否")}";
    }

    private static string Format(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{(int)span.TotalHours} 小时 {span.Minutes} 分" : $"{span.Minutes} 分 {span.Seconds} 秒";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop(logIt: false);
        try { _cts?.Dispose(); } catch { }
    }
}
