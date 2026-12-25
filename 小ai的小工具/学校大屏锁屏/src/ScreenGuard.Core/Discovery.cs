using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ScreenGuard.Core;

/// <summary>
/// 大屏端：监听 UDP 广播，回应教师端的自动发现请求。
/// 只暴露“名称/端口/是否已锁”这类非敏感信息，控制仍必须凭口令走 TCP。
/// </summary>
public sealed class DiscoveryServer : IDisposable
{
    private readonly int _port;
    private readonly Func<DiscoveryReply> _snapshot;
    private readonly CancellationTokenSource _cts = new();
    private UdpClient? _udp;
    private Task? _loop;

    public DiscoveryServer(int port, Func<DiscoveryReply> snapshot)
    {
        _port = port;
        _snapshot = snapshot;
    }

    public void Start()
    {
        _udp = new UdpClient(AddressFamily.InterNetwork);
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.ExclusiveAddressUse = false;
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, _port));
        _udp.EnableBroadcast = true;

        _loop = Task.Run(() => LoopAsync(_cts.Token));
        Log.Info("Discovery", $"自动发现服务已启动，UDP 端口 {_port}");
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var buffer = new byte[2048];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_udp is null) break;
                var result = await _udp.ReceiveAsync(ct).ConfigureAwait(false);
                var text = Encoding.UTF8.GetString(result.Buffer).Trim();
                if (text != Protocol.DiscoveryRequestMagic) continue;

                var reply = _snapshot();
                reply.Address = Protocol.LocalIPv4();
                var payload = Protocol.Utf8NoBom.GetBytes(Json.ToWire(reply));
                await _udp.SendAsync(payload, payload.Length, result.RemoteEndPoint).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                Log.Warn("Discovery", "UDP 接收异常: " + ex.Message);
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error("Discovery", "发现服务异常", ex);
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }
        _ = buffer;
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _udp?.Dispose(); } catch { }
        try { _cts.Dispose(); } catch { }
    }
}

/// <summary>教师端：广播扫描局域网内的大屏。</summary>
public static class DiscoveryClient
{
    public static async Task<List<DiscoveryReply>> ScanAsync(
        int discoveryPort = Protocol.DefaultDiscoveryPort,
        int timeoutMs = 900,
        CancellationToken ct = default)
    {
        var found = new Dictionary<string, DiscoveryReply>(StringComparer.OrdinalIgnoreCase);

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.EnableBroadcast = true;
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        var request = Protocol.Utf8NoBom.GetBytes(Protocol.DiscoveryRequestMagic);
        var targets = new List<IPEndPoint>
        {
            new(IPAddress.Broadcast, discoveryPort),
        };
        // 部分交换机/防火墙不放行 255.255.255.255，补发子网定向广播。
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var mask = ua.IPv4Mask;
                    if (mask is null) continue;
                    var ip = ua.Address.GetAddressBytes();
                    var mk = mask.GetAddressBytes();
                    var bc = new byte[4];
                    for (var i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | (mk[i] ^ 255));
                    var ep = new IPEndPoint(new IPAddress(bc), discoveryPort);
                    if (!targets.Any(t => t.Address.Equals(ep.Address))) targets.Add(ep);
                }
            }
        }
        catch { }

        foreach (var t in targets)
        {
            try { await udp.SendAsync(request, request.Length, t).ConfigureAwait(false); }
            catch { /* 某些网卡不允许广播，忽略 */ }
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(remaining);
                var result = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                var text = Encoding.UTF8.GetString(result.Buffer).Trim();
                if (!text.StartsWith('{')) continue;
                var reply = Json.FromWire<DiscoveryReply>(text);
                if (reply is null || reply.Magic != Protocol.DiscoveryReplyMagic) continue;
                reply.Address = result.RemoteEndPoint.Address.ToString();
                found[reply.Address + ":" + reply.Port] = reply;
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { break; }
            catch { /* 单包解析失败继续 */ }
        }

        return found.Values.OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList();
    }
}
