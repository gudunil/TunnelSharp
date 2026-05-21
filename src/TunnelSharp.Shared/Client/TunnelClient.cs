using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Client;

public sealed class TunnelClient : IAsyncDisposable
{
    private readonly ServerEndpointConfig _serverConfig;
    private readonly BufferPool _bufferPool;
    private readonly ILogger<TunnelClient> _logger;
    private TcpTransport? _controlTransport;
    private ClientControlConnection? _controlConnection;
    private bool _disposed;
    private CancellationTokenSource? _cts;

    public bool IsConnected => _controlConnection?.IsAuthenticated ?? false;
    public string? ClientName => _serverConfig.Name;
    public ClientControlConnection? ControlConnection => _controlConnection;

    public event Func<ValueTask>? OnConnected;
    public event Func<ValueTask>? OnDisconnected;
    public event Func<ValueTask>? OnAuthenticated;

    public TunnelClient(ServerEndpointConfig serverConfig, BufferPool? bufferPool = null, ILogger<TunnelClient>? logger = null)
    {
        _serverConfig = serverConfig;
        _bufferPool = bufferPool ?? new BufferPool();
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<TunnelClient>.Instance;
    }

    public async Task ConnectAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        _logger.LogInformation("Connecting to server {ServerAddr}:{ServerPort}", _serverConfig.Addr, _serverConfig.Port);

        _controlTransport = new TcpTransport(_serverConfig.Addr, _serverConfig.Port, new ConnectionObjectPool(_bufferPool));
        await _controlTransport.ConnectAsync(ct);

        _logger.LogInformation("TCP connection established");

        _controlConnection = new ClientControlConnection(_controlTransport, _serverConfig.Name, _serverConfig.Token, _bufferPool);
        _controlConnection.OnAuthenticated += () =>
        {
            _logger.LogInformation("Client authenticated successfully");
            if (OnAuthenticated != null)
                return OnAuthenticated();
            return ValueTask.CompletedTask;
        };
        _controlConnection.OnDisconnected += () =>
        {
            _logger.LogInformation("Client disconnected from server");
            if (OnDisconnected != null)
                return OnDisconnected();
            return ValueTask.CompletedTask;
        };

        if (OnConnected != null)
            await OnConnected();

        _ = _controlConnection.RunAsync(_cts.Token);
    }

    public async ValueTask OpenTunnelAsync(string serviceName, int localPort, int remotePort, string localAddr = "127.0.0.1", string bindAddr = "0.0.0.0", string serviceType = "tcp", CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_controlConnection == null || !_controlConnection.IsAuthenticated)
            throw new InvalidOperationException("Not connected to server");

        _logger.LogInformation("Opening tunnel: service={ServiceName}, localPort={LocalPort}, remotePort={RemotePort}", serviceName, localPort, remotePort);

        var request = new OpenTunnelRequest
        {
            ServiceName = serviceName,
            BindPort = remotePort,
            BindAddr = bindAddr,
            ServiceType = serviceType
        };

        var response = await _controlConnection.SendOpenTunnelAsync(request, ct);

        if (!response.Success)
        {
            _logger.LogError("Failed to open tunnel: {ErrorCode} - {ErrorMessage}", response.ErrorCode, response.ErrorMessage);
            throw new TunnelException(response.ErrorCode, response.ErrorMessage ?? "Unknown error");
        }

        var actualPort = response.ActualPort;
        _logger.LogInformation("Tunnel opened on server port {ActualPort}, registering local service target {LocalAddr}:{LocalPort}", actualPort, localAddr, localPort);

        _controlConnection.RegisterServiceTarget(serviceName, localAddr, localPort);

        _logger.LogInformation("Tunnel fully established: service={ServiceName}, localPort={LocalPort}, remotePort={ActualPort}", serviceName, localPort, actualPort);
    }

    public async ValueTask CloseTunnelAsync(string serviceName, CancellationToken ct)
    {
        ThrowIfDisposed();

        _logger.LogInformation("Closing tunnel for service {ServiceName}", serviceName);

        if (_controlConnection != null)
        {
            _controlConnection.RemoveServiceTarget(serviceName);

            var response = await _controlConnection.SendCloseTunnelAsync(serviceName, ct);
            if (!response.Success)
            {
                _logger.LogWarning("CloseTunnel response: {ErrorCode} - {ErrorMessage}", response.ErrorCode, response.ErrorMessage);
            }
        }

        _logger.LogInformation("Tunnel closed for {ServiceName}", serviceName);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _cts?.Cancel();
        _cts?.Dispose();

        if (_controlConnection != null)
            await _controlConnection.DisposeAsync();

        if (_controlTransport != null)
            await _controlTransport.DisposeAsync();
    }
}

public sealed class TunnelException : Exception
{
    public ErrorCode ErrorCode { get; }

    public TunnelException(ErrorCode errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }
}
