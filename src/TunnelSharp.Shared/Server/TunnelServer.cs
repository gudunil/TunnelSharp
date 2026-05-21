using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Server;

public sealed class TunnelServer : IAsyncDisposable
{
    private readonly ServerSection _config;
    private readonly BufferPool _bufferPool;
    private readonly ILogger<TunnelServer> _logger;
    private TcpTransportListener? _controlListener;
    private readonly ConcurrentDictionary<string, ServerControlConnection> _controlConnections = new();
    private readonly ConcurrentDictionary<string, ServiceConfig> _serviceConfigs = new();
    private bool _disposed;
    private CancellationTokenSource? _cts;

    public ProxyListenerManager ProxyListenerManager { get; }
    public ServiceMappingTable ServiceMappingTable { get; }
    public ProxyMonitor ProxyMonitor { get; }

    public event Func<ServerControlConnection, ValueTask>? OnControlConnectionEstablished;
    public event Func<string, ValueTask>? OnControlConnectionDisconnected;

    public TunnelServer(ServerSection config, BufferPool? bufferPool = null, ILogger<TunnelServer>? logger = null)
    {
        _config = config;
        _bufferPool = bufferPool ?? new BufferPool();
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<TunnelServer>.Instance;
        ProxyListenerManager = new ProxyListenerManager(_logger as ILogger<ProxyListenerManager>);
        ServiceMappingTable = new ServiceMappingTable();
        ProxyMonitor = new ProxyMonitor();
    }

    public async Task StartAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var endPoint = new IPEndPoint(IPAddress.Parse(_config.BindAddr), _config.BindPort);
        _controlListener = new TcpTransportListener(endPoint, new ConnectionObjectPool(_bufferPool));
        _controlListener.OnConnectionAccepted += OnControlConnectionAccepted;

        _logger.LogInformation("Server listener created on {BindAddr}:{BindPort}", _config.BindAddr, _config.BindPort);

        _ = _controlListener.AcceptLoopAsync(_cts.Token);

        await Task.CompletedTask;
    }

    public int ActiveControlConnectionCount => _controlConnections.Count;
    public int ActiveProxyListenerCount => ProxyListenerManager.ListenerCount;

    public IReadOnlyList<ServerControlConnection> GetAllControlConnections() => _controlConnections.Values.ToList();

    public ServerControlConnection? GetControlConnection(string clientId) =>
        _controlConnections.TryGetValue(clientId, out var conn) ? conn : null;

    private async ValueTask OnControlConnectionAccepted(TcpTransport transport)
    {
        var controlConn = new ServerControlConnection(
            transport,
            _bufferPool,
            _config.Auth,
            ProxyListenerManager,
            ServiceMappingTable,
            ProxyMonitor,
            _logger as ILogger<ServerControlConnection>);

        controlConn.OnAuthenticated += (clientId) =>
        {
            _controlConnections[clientId] = controlConn;
            _logger.LogInformation("Control connection authenticated: {ClientId}", clientId);
            return ValueTask.CompletedTask;
        };

        controlConn.OnDisconnected += async () =>
        {
            if (controlConn.ClientId != null)
            {
                _controlConnections.TryRemove(controlConn.ClientId, out _);

                await ProxyListenerManager.RemoveAllListenersForClientAsync(controlConn.ClientId, CancellationToken.None);
                ServiceMappingTable.RemoveAllForClient(controlConn.ClientId);

                _logger.LogInformation("Control connection disconnected: {ClientId}, cleaned up proxy listeners and service mappings", controlConn.ClientId);
                if (OnControlConnectionDisconnected != null)
                    await OnControlConnectionDisconnected(controlConn.ClientId);
            }
        };

        if (OnControlConnectionEstablished != null)
            await OnControlConnectionEstablished(controlConn);

        _ = controlConn.RunAsync(_cts?.Token ?? CancellationToken.None);
    }

    public void RegisterService(ServiceConfig service)
    {
        _serviceConfigs[service.Name] = service;
    }

    public ServiceConfig? GetServiceConfig(string name) =>
        _serviceConfigs.TryGetValue(name, out var config) ? config : null;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _cts?.Cancel();
        _cts?.Dispose();

        foreach (var conn in _controlConnections.Values)
        {
            await conn.DisposeAsync();
        }
        _controlConnections.Clear();

        await ProxyListenerManager.DisposeAsync();

        if (_controlListener != null)
            await _controlListener.DisposeAsync();
    }
}
