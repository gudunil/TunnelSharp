using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Client;

/// <summary>
/// 客户端控制连接，管理认证、心跳、隧道开关和代理流
/// 通过 TCP 传输与 Multiplexer 实现多路复用的控制平面
/// </summary>
public sealed class ClientControlConnection : IAsyncDisposable
{
    private readonly TcpTransport _transport;
    private readonly Multiplexer _multiplexer;
    private readonly BufferPool _bufferPool;
    private readonly string _clientName;
    private readonly string _token;
    private readonly ILogger _logger;
    private bool _authenticated;
    private bool _disposed;
    private readonly ConcurrentDictionary<uint, ProxyStream> _proxyStreams = new();
    private readonly ConcurrentDictionary<CommandType, TaskCompletionSource<OpenTunnelResponse>> _pendingRequests = new();
    private readonly ConcurrentDictionary<string, ServiceTarget> _serviceTargets = new();

    /// <summary>
    /// 是否已通过认证
    /// </summary>
    public bool IsAuthenticated => _authenticated;

    /// <summary>
    /// 多路复用器实例，用于管理虚拟流
    /// </summary>
    public Multiplexer Multiplexer => _multiplexer;

    /// <summary>
    /// 当前活跃代理流数量
    /// </summary>
    public int ActiveProxyStreamCount => _proxyStreams.Count;

    /// <summary>
    /// 认证成功事件
    /// </summary>
    public event Func<ValueTask>? OnAuthenticated;

    /// <summary>
    /// 连接断开事件
    /// </summary>
    public event Func<ValueTask>? OnDisconnected;

    /// <summary>
    /// 创建客户端控制连接
    /// </summary>
    /// <param name="transport">TCP 传输实例</param>
    /// <param name="clientName">客户端名称，用于认证</param>
    /// <param name="token">认证令牌</param>
    /// <param name="bufferPool">缓冲区池</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public ClientControlConnection(TcpTransport transport, string clientName, string token, BufferPool bufferPool, ILogger<ClientControlConnection>? logger = null)
    {
        _transport = transport;
        _clientName = clientName;
        _token = token;
        _bufferPool = bufferPool;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ClientControlConnection>.Instance;
        _multiplexer = new Multiplexer(transport);
        _multiplexer.OnStreamCreated += OnRemoteStreamCreated;
        _transport.OnFrameReceived += OnControlFrameReceived;
        _transport.OnClosed += OnTransportClosed;
    }

    /// <summary>
    /// 注册本地服务目标，当远端创建流时自动转发到指定地址
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <param name="localAddr">本地地址</param>
    /// <param name="localPort">本地端口</param>
    public void RegisterServiceTarget(string serviceName, string localAddr, int localPort)
    {
        _serviceTargets[serviceName] = new ServiceTarget(localAddr, localPort);
    }

    /// <summary>
    /// 移除已注册的本地服务目标
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    public void RemoveServiceTarget(string serviceName)
    {
        _serviceTargets.TryRemove(serviceName, out _);
    }

    private async ValueTask OnRemoteStreamCreated(MultiplexedStream stream)
    {
        if (_serviceTargets.IsEmpty)
        {
            await stream.DisposeAsync();
            return;
        }

        var target = _serviceTargets.Values.First();
        _ = RelayToServiceAsync(stream, target.Addr, target.Port);
    }

    private async Task RelayToServiceAsync(MultiplexedStream stream, string localAddr, int localPort)
    {
        try
        {
            using var socket = new System.Net.Sockets.Socket(
                System.Net.Sockets.AddressFamily.InterNetwork,
                System.Net.Sockets.SocketType.Stream,
                System.Net.Sockets.ProtocolType.Tcp);
            await socket.ConnectAsync(localAddr, localPort);

            var proxyStream = new ProxyStream(stream);
            var connection = new LocalProxyConnection(socket, proxyStream, _bufferPool);
            _proxyStreams[stream.StreamId] = proxyStream;

            await connection.RunAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            await stream.DisposeAsync();
        }
        finally
        {
            _proxyStreams.TryRemove(stream.StreamId, out _);
        }
    }

    /// <summary>
    /// 打开新的代理流，通过多路复用器创建虚拟流
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>新创建的代理流</returns>
    /// <exception cref="ObjectDisposedException">控制连接已释放</exception>
    public async ValueTask<ProxyStream> OpenProxyStreamAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        var stream = await _multiplexer.OpenStreamAsync(ct);
        var proxyStream = new ProxyStream(stream);
        _proxyStreams[stream.StreamId] = proxyStream;
        return proxyStream;
    }

    /// <summary>
    /// 注册外部创建的代理流
    /// </summary>
    /// <param name="stream">代理流实例</param>
    public void RegisterProxyStream(ProxyStream stream)
    {
        _proxyStreams[stream.StreamId] = stream;
    }

    /// <summary>
    /// 移除指定流 ID 的代理流
    /// </summary>
    /// <param name="streamId">流 ID</param>
    public void RemoveProxyStream(uint streamId)
    {
        _proxyStreams.TryRemove(streamId, out _);
    }

    /// <summary>
    /// 发送打开隧道请求，等待服务端响应（超时 10 秒）
    /// </summary>
    /// <param name="request">打开隧道请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>服务端响应</returns>
    /// <exception cref="ObjectDisposedException">控制连接已释放</exception>
    public async ValueTask<OpenTunnelResponse> SendOpenTunnelAsync(OpenTunnelRequest request, CancellationToken ct)
    {
        ThrowIfDisposed();

        var tcs = new TaskCompletionSource<OpenTunnelResponse>();
        _pendingRequests[CommandType.OpenTunnel] = tcs;

        try
        {
            var payload = request.Serialize();
            var frame = new Frame(CommandType.OpenTunnel, 0, payload, FrameFlags.Syn | FrameFlags.Fin);
            await _transport.SendFrameAsync(frame, ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            try
            {
                return await tcs.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                return OpenTunnelResponse.Fail(ErrorCode.InternalError, "OpenTunnel request timed out");
            }
        }
        finally
        {
            _pendingRequests.TryRemove(CommandType.OpenTunnel, out _);
        }
    }

    /// <summary>
    /// 发送关闭隧道请求，等待服务端响应（超时 10 秒）
    /// </summary>
    /// <param name="serviceName">要关闭的服务名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>服务端响应</returns>
    /// <exception cref="ObjectDisposedException">控制连接已释放</exception>
    public async ValueTask<OpenTunnelResponse> SendCloseTunnelAsync(string serviceName, CancellationToken ct)
    {
        ThrowIfDisposed();

        var tcs = new TaskCompletionSource<OpenTunnelResponse>();
        _pendingRequests[CommandType.CloseTunnel] = tcs;

        try
        {
            var payload = Encoding.UTF8.GetBytes(serviceName);
            var frame = new Frame(CommandType.CloseTunnel, 0, payload, FrameFlags.Syn | FrameFlags.Fin);
            await _transport.SendFrameAsync(frame, ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            try
            {
                return await tcs.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                return OpenTunnelResponse.Fail(ErrorCode.InternalError, "CloseTunnel request timed out");
            }
        }
        finally
        {
            _pendingRequests.TryRemove(CommandType.CloseTunnel, out _);
        }
    }

    private async ValueTask OnControlFrameReceived(Frame frame)
    {
        if (frame.Header.StreamId != 0)
            return;

        switch (frame.Header.Command)
        {
            case CommandType.Auth:
            case CommandType.AuthAck:
                await HandleAuthResponseAsync(frame);
                break;
            case CommandType.Ping:
                await HandlePingAsync(frame);
                break;
            case CommandType.OpenTunnel:
                await HandleOpenTunnelResponseAsync(frame);
                break;
            case CommandType.CloseTunnel:
                await HandleCloseTunnelResponseAsync(frame);
                break;
        }
    }

    private async ValueTask HandleAuthResponseAsync(Frame frame)
    {
        var response = Encoding.UTF8.GetString(frame.Payload.Span);
        if (response == "OK")
        {
            _authenticated = true;
            _logger.LogInformation("Client {ClientName} authenticated successfully", _clientName);
            if (OnAuthenticated != null)
                await OnAuthenticated();
        }
        else
        {
            _logger.LogWarning("Authentication failed for client {ClientName}", _clientName);
        }
    }

    private ValueTask HandleOpenTunnelResponseAsync(Frame frame)
    {
        if (_pendingRequests.TryRemove(CommandType.OpenTunnel, out var tcs))
        {
            try
            {
                var response = OpenTunnelResponse.Parse(frame.Payload.Span);
                tcs.TrySetResult(response);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }
        return ValueTask.CompletedTask;
    }

    private ValueTask HandleCloseTunnelResponseAsync(Frame frame)
    {
        if (_pendingRequests.TryRemove(CommandType.CloseTunnel, out var tcs))
        {
            try
            {
                var response = OpenTunnelResponse.Parse(frame.Payload.Span);
                tcs.TrySetResult(response);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 处理收到的 Ping 帧，回复 Pong 帧
    /// 符合 TECHNICAL_SPEC.md 中 PING/PONG 心跳协议规范
    /// </summary>
    private async ValueTask HandlePingAsync(Frame frame)
    {
        var response = new Frame(CommandType.Pong, 0, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn | FrameFlags.Fin);
        await _transport.SendFrameAsync(response, CancellationToken.None);
    }

    private async ValueTask OnTransportClosed()
    {
        foreach (var tcs in _pendingRequests.Values)
        {
            tcs.TrySetException(new InvalidOperationException("Transport closed"));
        }
        _pendingRequests.Clear();

        if (OnDisconnected != null)
            await OnDisconnected();
    }

    /// <summary>
    /// 运行控制连接，发送认证帧后进入读写循环
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">控制连接已释放</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        var authPayload = Encoding.UTF8.GetBytes($"{_clientName}\n{_token}");
        var authFrame = new Frame(CommandType.Auth, 0, authPayload, FrameFlags.Syn | FrameFlags.Fin);
        await _transport.SendFrameAsync(authFrame, ct);

        await _transport.RunAsync(ct);
    }

    /// <summary>
    /// 发送心跳（Ping 帧）
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">控制连接已释放</exception>
    public async ValueTask SendHeartbeatAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        var ping = new Frame(CommandType.Ping, 0, ReadOnlyMemory<byte>.Empty);
        await _transport.SendFrameAsync(ping, ct);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源，关闭所有代理流、多路复用器和传输
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var tcs in _pendingRequests.Values)
        {
            tcs.TrySetException(new ObjectDisposedException(nameof(ClientControlConnection)));
        }
        _pendingRequests.Clear();

        foreach (var stream in _proxyStreams.Values)
        {
            await stream.DisposeAsync();
        }
        _proxyStreams.Clear();

        await _multiplexer.DisposeAsync();
        await _transport.DisposeAsync();
    }
}

internal readonly struct ServiceTarget
{
    public string Addr { get; }
    public int Port { get; }

    public ServiceTarget(string addr, int port)
    {
        Addr = addr;
        Port = port;
    }
}
