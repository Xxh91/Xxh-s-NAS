using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ScreenGuard.Core;

/// <summary>大屏端 TCP 控制服务：一行一条 JSON。</summary>
public sealed class ControlServer : IDisposable
{
    private readonly int _port;
    private readonly Func<GuardRequest, GuardResponse> _handler;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;

    public ControlServer(int port, Func<GuardRequest, GuardResponse> handler)
    {
        _port = port;
        _handler = handler;
    }

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _listener.Start();
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        Log.Info("Control", $"控制服务已启动，TCP 端口 {_port}");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                if (_listener is null) break;
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                Log.Warn("Control", "接受连接失败: " + ex.Message);
                await Task.Delay(300, ct).ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        var remote = "?";
        try
        {
            remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
            client.NoDelay = true;
            using (client)
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Protocol.Utf8NoBom, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(stream, Protocol.Utf8NoBom, 4096, leaveOpen: true) { AutoFlush = true };

                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (!ct.IsCancellationRequested && DateTime.UtcNow < deadline)
                {
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null) break;
                    line = line.Trim();
                    if (line.Length == 0) continue;
                    if (line.Length > 256 * 1024) { await writer.WriteLineAsync("{\"ok\":false,\"error\":\"请求过大\"}").ConfigureAwait(false); break; }

                    GuardResponse response;
                    GuardRequest? request = null;
                    try
                    {
                        request = Json.FromWire<GuardRequest>(line);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Control", $"来自 {remote} 的报文无法解析: {ex.Message}");
                    }

                    if (request is null)
                    {
                        response = new GuardResponse { Ok = false, Error = "报文格式错误" };
                    }
                    else if (!Validate(request.Token))
                    {
                        response = new GuardResponse { Ok = false, Error = "口令错误" };
                        Log.Warn("Control", $"来自 {remote} 的 {request.Cmd} 被拒绝：口令错误");
                    }
                    else
                    {
                        try
                        {
                            response = _handler(request);
                            Log.Info("Control", $"来自 {remote} 执行 {request.Cmd} → {(response.Ok ? "成功" : response.Error)}");
                        }
                        catch (Exception ex)
                        {
                            response = new GuardResponse { Ok = false, Error = "执行失败: " + ex.Message };
                            Log.Error("Control", "处理指令异常", ex);
                        }
                    }

                    var json = Json.ToWire(response);
                    await writer.WriteLineAsync(json.AsMemory(), ct).ConfigureAwait(false);
                    if (request?.Cmd == Cmds.Shutdown) break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warn("Control", $"连接 {remote} 处理异常: {ex.Message}");
        }
    }

    /// <summary>当前有效口令，由大屏端动态提供（支持运行时改口令）。</summary>
    public Func<string> CurrentToken { get; set; } = () => "";

    /// <summary>
    /// 口令校验器。默认只比固定口令；
    /// 大屏端可以重写它，把「按星期变化的每日口令」也一并接受。
    /// </summary>
    public Func<string?, bool> Validate { get; set; } = token => Token.Matches("", token);

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _cts.Dispose(); } catch { }
    }
}

/// <summary>教师端：向大屏发送指令。</summary>
public static class ControlClient
{
    public static async Task<GuardResponse> SendAsync(
        string host,
        GuardRequest request,
        int port = Protocol.DefaultControlPort,
        int timeoutMs = 3000,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
        var token = timeoutCts.Token;

        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, token).ConfigureAwait(false);
            client.NoDelay = true;
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, Protocol.Utf8NoBom, 4096, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(stream, Protocol.Utf8NoBom, false, 4096, leaveOpen: true);

            await writer.WriteLineAsync(Json.ToWire(request).AsMemory(), token).ConfigureAwait(false);
            var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(line))
                return new GuardResponse { Ok = false, Error = "大屏端没有回应" };

            var response = Json.FromWire<GuardResponse>(line);
            return response ?? new GuardResponse { Ok = false, Error = "应答无法解析" };
        }
        catch (OperationCanceledException)
        {
            return new GuardResponse { Ok = false, Error = "连接超时" };
        }
        catch (SocketException ex)
        {
            return new GuardResponse { Ok = false, Error = "无法连接大屏: " + ex.Message };
        }
        catch (Exception ex)
        {
            return new GuardResponse { Ok = false, Error = ex.Message };
        }
    }
}
