using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Server;

/// <summary>
/// 服务端控制连接，管理客户端认证、心跳、隧道开关和代理连接
/// 通过 TCP 传输与 Demultiplexer 实现多路复用的控制平面
/// </summary>
public sealed class ServerControlConnection : IAsyncDisposable
{
    private readonly TcpTransport _transport;
    private readonly Demultiplexer _demultiplexer;
    private readonly BufferPool _bufferPool;
    private readonly AuthConfig? _authConfig;
    private readonly ProxyListenerManager? _proxyListenerManager;
    private readonly ServiceMappingTable? _serviceMappingTable;
    private readonly ProxyMonitor? _proxyMonitor;
    private readonly ILogger _logger;
    private string? _clientId;
    private bool _authenticated;
    private bool _disposed;
    private readonly ConcurrentDictionary<uint, ProxyConnection> _proxyConnections = new();

    /// <summary>
    /// 客户端标识，认证成功后设置
    /// </summary>
    public string? ClientId => _clientId;

    /// <summary>
    /// 是否已通过认证
    /// </summary>
    public bool IsAuthenticated => _authenticated;

    /// <summary>
    /// 帧解复用器实例，用于管理服务端侧虚拟流
    /// </summary>
    public Demultiplexer Demultiplexer => _demultiplexer;

    /// <summary>
    /// 当前活跃代理连接数量
    /// </summary>
    public int ActiveProxyConnectionCount => _proxyConnections.Count;

    /// <summary>
    /// 客户端认证成功事件，参数为客户端 ID
    /// </summary>
    public event Func<string, ValueTask>? OnAuthenticated;

    /// <summary>
    /// 连接断开事件
    /// </summary>
    public event Func<ValueTask>? OnDisconnected;

    /// <summary>
    /// 隧道打开事件，参数为服务名称和端口
    /// </summary>
    public event Func<string, int, ValueTask>? OnTunnelOpened;

    /// <summary>
    /// 隧道关闭事件，参数为服务名称
    /// </summary>
    public event Func<string, ValueTask>? OnTunnelClosed;

    /// <summary>
    /// 创建服务端控制连接
    /// </summary>
    /// <param name="transport">TCP 传输实例</param>
    /// <param name="bufferPool">缓冲区池</param>
    /// <param name="authConfig">认证配置，为 null 时不验证</param>
    /// <param name="proxyListenerManager">代理监听管理器，为 null 时无法创建隧道</param>
    /// <param name="serviceMappingTable">服务映射表，为 null 时无法创建隧道</param>
    /// <param name="proxyMonitor">代理监控器，为 null 时不收集指标</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public ServerControlConnection(
        TcpTransport transport,
        BufferPool bufferPool,
        AuthConfig? authConfig = null,
        ProxyListenerManager? proxyListenerManager = null,
        ServiceMappingTable? serviceMappingTable = null,
        ProxyMonitor? proxyMonitor = null,
        ILogger<ServerControlConnection>? logger = null)
    {
        _transport = transport;
        _bufferPool = bufferPool;
        _authConfig = authConfig;
        _proxyListenerManager = proxyListenerManager;
        _serviceMappingTable = serviceMappingTable;
        _proxyMonitor = proxyMonitor;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerControlConnection>.Instance;
        _demultiplexer = new Demultiplexer(transport);
        _transport.OnFrameReceived += OnControlFrameReceived;
        _transport.OnClosed += OnTransportClosed;
    }

    private async ValueTask OnControlFrameReceived(Frame frame)
    {
        if (frame.Header.StreamId != 0)
            return;

        switch (frame.Header.Command)
        {
            case CommandType.Auth:
                await HandleAuthAsync(frame);
                break;
            case CommandType.Ping:
                await HandlePingAsync(frame);
                break;
            case CommandType.OpenTunnel:
                await HandleOpenTunnelAsync(frame);
                break;
            case CommandType.CloseTunnel:
                await HandleCloseTunnelAsync(frame);
                break;
        }
    }

    private async ValueTask HandleAuthAsync(Frame frame)
    {
        var payload = Encoding.UTF8.GetString(frame.Payload.Span);
        var parts = payload.Split('\n');

        if (parts.Length < 2)
        {
            _logger.LogWarning("Auth frame has invalid format from {RemoteEndPoint}", _transport.RemoteEndPoint);
            var errResponse = new Frame(CommandType.AuthAck, 0,
                OpenTunnelResponse.Fail(ErrorCode.AuthFailed, "Invalid auth format").Serialize(),
                FrameFlags.Syn | FrameFlags.Fin);
            await _transport.SendFrameAsync(errResponse, CancellationToken.None);
            return;
        }

        _clientId = parts[0];
        var token = parts[1];

        if (_authConfig != null && !string.IsNullOrEmpty(_authConfig.Token))
        {
            var tokenAuth = new TokenAuth(_authConfig.Token);
            if (!tokenAuth.Validate(token))
            {
                _logger.LogWarning("Auth failed for client {ClientId} from {RemoteEndPoint}", _clientId, _transport.RemoteEndPoint);
                _authenticated = false;
                var failResponse = new Frame(CommandType.AuthAck, 0,
                    OpenTunnelResponse.Fail(ErrorCode.AuthFailed, "Authentication failed").Serialize(),
                    FrameFlags.Syn | FrameFlags.Fin);
                await _transport.SendFrameAsync(failResponse, CancellationToken.None);
                return;
            }
        }

        _authenticated = true;
        _logger.LogInformation("Client {ClientId} authenticated from {RemoteEndPoint}", _clientId, _transport.RemoteEndPoint);

        if (OnAuthenticated != null)
            await OnAuthenticated(_clientId);

        var response = new Frame(CommandType.AuthAck, 0, Encoding.UTF8.GetBytes("OK"), FrameFlags.Syn | FrameFlags.Fin);
        await _transport.SendFrameAsync(response, CancellationToken.None);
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

    private async ValueTask HandleOpenTunnelAsync(Frame frame)
    {
        OpenTunnelRequest request;
        try
        {
            request = OpenTunnelRequest.Parse(frame.Payload.Span);
        }
        catch (FormatException ex)
        {
            _logger.LogWarning("Invalid OpenTunnel request: {Error}", ex.Message);
            await SendOpenTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.FrameFormatError, ex.Message));
            return;
        }

        if (!_authenticated)
        {
            _logger.LogWarning("Unauthenticated OpenTunnel request from {RemoteEndPoint}", _transport.RemoteEndPoint);
            await SendOpenTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.NotAuthenticated, "Not authenticated"));
            return;
        }

        if (_proxyListenerManager == null || _serviceMappingTable == null)
        {
            _logger.LogError("ProxyListenerManager or ServiceMappingTable not configured");
            await SendOpenTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.InternalError, "Server not configured for proxy"));
            return;
        }

        if (_serviceMappingTable.GetByServiceName(request.ServiceName) != null)
        {
            _logger.LogWarning("Service name conflict: {ServiceName} already exists", request.ServiceName);
            await SendOpenTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.ServiceNameConflict, $"Service '{request.ServiceName}' already exists"));
            return;
        }

        _logger.LogInformation("Opening tunnel: service={ServiceName}, port={Port}, addr={BindAddr}, type={ServiceType}, client={ClientId}",
            request.ServiceName, request.BindPort, request.BindAddr, request.ServiceType, _clientId);

        var result = await _proxyListenerManager.CreateListenerAsync(
            request.BindPort,
            request.BindAddr,
            request.ServiceName,
            _clientId!,
            OnProxyConnection,
            CancellationToken.None);

        if (!result.Success)
        {
            _logger.LogWarning("Failed to create listener for service {ServiceName}: {Error}", request.ServiceName, result.ErrorMessage);
            await SendOpenTunnelResponseAsync(OpenTunnelResponse.Fail(result.ErrorCode, result.ErrorMessage ?? "Failed to create listener"));
            return;
        }

        var mapping = new ServiceMapping(
            request.ServiceName,
            _clientId!,
            result.Port,
            request.BindAddr,
            request.ServiceType,
            this);

        if (!_serviceMappingTable.TryAdd(mapping))
        {
            await _proxyListenerManager.RemoveListenerAsync(result.Port, CancellationToken.None);
            await SendOpenTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.ServiceNameConflict, "Failed to register service mapping"));
            return;
        }

        _logger.LogInformation("Tunnel opened: service={ServiceName}, actualPort={Port}, client={ClientId}",
            request.ServiceName, result.Port, _clientId);

        if (OnTunnelOpened != null)
            await OnTunnelOpened(request.ServiceName, result.Port);

        await SendOpenTunnelResponseAsync(OpenTunnelResponse.Ok(result.Port));
    }

    private async ValueTask HandleCloseTunnelAsync(Frame frame)
    {
        var serviceName = Encoding.UTF8.GetString(frame.Payload.Span).Trim();

        if (string.IsNullOrWhiteSpace(serviceName))
        {
            await SendCloseTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.InvalidServiceName, "Service name is empty"));
            return;
        }

        if (_serviceMappingTable == null || _proxyListenerManager == null)
        {
            await SendCloseTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.InternalError, "Server not configured"));
            return;
        }

        var mapping = _serviceMappingTable.GetByServiceName(serviceName);
        if (mapping == null)
        {
            await SendCloseTunnelResponseAsync(OpenTunnelResponse.Fail(ErrorCode.ServiceNotFound, $"Service '{serviceName}' not found"));
            return;
        }

        await _proxyListenerManager.RemoveListenerAsync(mapping.BindPort, CancellationToken.None);
        _serviceMappingTable.TryRemoveByServiceName(serviceName, out _);

        _logger.LogInformation("Tunnel closed: service={ServiceName}, client={ClientId}", serviceName, _clientId);

        if (OnTunnelClosed != null)
            await OnTunnelClosed(serviceName);

        await SendCloseTunnelResponseAsync(OpenTunnelResponse.Ok(mapping.BindPort));
    }

    private async ValueTask OnProxyConnection(System.Net.Sockets.Socket socket)
    {
        if (_disposed || !_authenticated) return;

        MultiplexedStream? stream = null;
        try
        {
            stream = await _demultiplexer.OpenStreamAsync(CancellationToken.None);
            var proxyConn = new ProxyConnection(stream, _proxyMonitor, _logger);
            _proxyConnections[stream.StreamId] = proxyConn;

            _proxyMonitor?.OnConnectionEstablished();

            await using var relayer = new DataRelayer(socket, stream, _proxyMonitor, _logger as ILogger<DataRelayer>);
            await relayer.RunAsync(CancellationToken.None);
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to handle proxy connection");
            _proxyMonitor?.OnConnectionFailed();
        }
        finally
        {
            if (stream != null)
                _proxyConnections.TryRemove(stream.StreamId, out _);
        }
    }

    private async ValueTask SendOpenTunnelResponseAsync(OpenTunnelResponse response)
    {
        var frame = new Frame(CommandType.OpenTunnel, 0, response.Serialize(), FrameFlags.Syn | FrameFlags.Fin);
        await _transport.SendFrameAsync(frame, CancellationToken.None);
    }

    private async ValueTask SendCloseTunnelResponseAsync(OpenTunnelResponse response)
    {
        var frame = new Frame(CommandType.CloseTunnel, 0, response.Serialize(), FrameFlags.Syn | FrameFlags.Fin);
        await _transport.SendFrameAsync(frame, CancellationToken.None);
    }

    private async ValueTask OnTransportClosed()
    {
        _logger.LogInformation("Control connection closed for client {ClientId}", _clientId);
        if (OnDisconnected != null)
            await OnDisconnected();
    }

    /// <summary>
    /// 运行控制连接，进入读写循环
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">控制连接已释放</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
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

    /// <summary>
    /// 获取指定流 ID 的代理连接
    /// </summary>
    /// <param name="streamId">流 ID</param>
    /// <returns>代理连接实例，不存在则返回 null</returns>
    public ProxyConnection? GetProxyConnection(uint streamId) =>
        _proxyConnections.TryGetValue(streamId, out var conn) ? conn : null;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源，关闭所有代理连接、解复用器和传输
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var proxy in _proxyConnections.Values)
        {
            await proxy.DisposeAsync();
        }
        _proxyConnections.Clear();

        await _demultiplexer.DisposeAsync();
        await _transport.DisposeAsync();
    }
}
