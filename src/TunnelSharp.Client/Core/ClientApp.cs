using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.P2P;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Client.Core;

/// <summary>
/// 客户端应用，管理客户端生命周期和核心组件
/// 协调控制连接、P2P 管理器、多服务端管理和本地转发器的启动与停止
/// </summary>
public sealed class ClientApp : IAsyncDisposable
{
    private readonly ClientConfig _config;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly EventBus _eventBus;

    private ServerConnectionManager? _serverManager;
    private readonly Dictionary<string, ServerHealthMonitor> _healthMonitors = new();
    private readonly Dictionary<string, ReconnectWorker> _reconnectWorkers = new();
    private AlertService? _alertService;
    private CancellationTokenSource? _appCts;

    private P2pManager? _p2pManager;
    private StunClient? _stunClient;
    private Task? _eventProcessTask;
    private int _disposed;
    private int _started;

    /// <summary>
    /// 服务端连接管理器实例，启动后可用
    /// </summary>
    public ServerConnectionManager? ServerManager => _serverManager;

    /// <summary>
    /// 告警服务实例，启动后可用
    /// </summary>
    public AlertService? AlertService => _alertService;

    /// <summary>
    /// 事件总线实例，启动后可用
    /// </summary>
    public EventBus EventBus => _eventBus;

    /// <summary>
    /// P2P 连接管理器实例，启动后可用
    /// </summary>
    public P2pManager? P2pManager => _p2pManager;

    /// <summary>
    /// 创建客户端应用
    /// </summary>
    /// <param name="config">客户端配置</param>
    /// <param name="loggerFactory">日志工厂</param>
    /// <exception cref="ArgumentNullException">必填参数为 null 时抛出</exception>
    public ClientApp(ClientConfig config, ILoggerFactory loggerFactory)
        : this(config, loggerFactory, new EventBus())
    {
    }

    /// <summary>
    /// 创建客户端应用，使用外部提供的事件总线
    /// </summary>
    /// <param name="config">客户端配置</param>
    /// <param name="loggerFactory">日志工厂</param>
    /// <param name="eventBus">事件总线实例</param>
    /// <exception cref="ArgumentNullException">必填参数为 null 时抛出</exception>
    public ClientApp(ClientConfig config, ILoggerFactory loggerFactory, EventBus eventBus)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _logger = loggerFactory.CreateLogger<ClientApp>();
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
    }

    /// <summary>
    /// 启动客户端应用，初始化多服务端管理、P2P 管理器等核心组件
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">应用已释放时抛出</exception>
    /// <exception cref="InvalidOperationException">应用已启动时抛出</exception>
    public Task StartAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ClientApp));

        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("ClientApp already started");

        _appCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var connectionPolicy = _config.Client.ConnectionPolicy;

        _serverManager = new TunnelServerConnectionManager(
            _eventBus,
            connectionPolicy,
            _config.Client.Services,
            _loggerFactory);

        _alertService = new AlertService(
            _eventBus,
            connectionPolicy,
            _loggerFactory.CreateLogger<AlertService>());

        _eventProcessTask = Task.Run(() => _eventBus.ProcessAsync(_appCts.Token), _appCts.Token);

        foreach (var serverConfig in _config.Client.Servers)
        {
            var endpoint = new ServerEndpoint
            {
                Name = serverConfig.Name,
                Addr = serverConfig.Addr,
                Port = serverConfig.Port,
                Priority = serverConfig.Priority,
                AutoConnect = serverConfig.AutoConnect,
                TransportType = serverConfig.TransportType,
                TlsInsecure = serverConfig.TlsInsecure,
                NoisePattern = serverConfig.NoisePattern,
                NoiseRemotePublicKey = serverConfig.NoiseRemotePublicKey,
                Token = serverConfig.Token,
                Password = serverConfig.Password
            };

            _serverManager.AddServerAsync(endpoint, _appCts.Token).GetAwaiter().GetResult();

            var healthMonitor = new ServerHealthMonitor(
                endpoint.Name,
                _serverManager,
                connectionPolicy,
                _eventBus,
                _loggerFactory.CreateLogger<ServerHealthMonitor>());

            _healthMonitors[endpoint.Name] = healthMonitor;

            var monitorTask = Task.Run(() => healthMonitor.MonitorAsync(_appCts.Token), _appCts.Token);

            if (endpoint.AutoConnect && connectionPolicy.ReconnectEnabled)
            {
                var reconnectPolicy = new ReconnectPolicy(
                    connectionPolicy,
                    _loggerFactory.CreateLogger<ReconnectPolicy>());

                var reconnectWorker = new ReconnectWorker(
                    _serverManager,
                    reconnectPolicy,
                    endpoint.Name,
                    _loggerFactory.CreateLogger<ReconnectWorker>());

                _reconnectWorkers[endpoint.Name] = reconnectWorker;

                var reconnectTask = Task.Run(() => reconnectWorker.RunAsync(_appCts.Token), _appCts.Token);
            }
        }

        foreach (var serverConfig in _config.Client.Servers.Where(s => s.AutoConnect))
        {
            try
            {
                _serverManager.ConnectAsync(serverConfig.Name, _appCts.Token).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to auto-connect to server '{ServerName}'", serverConfig.Name);
            }
        }

        var p2pConfig = _config.Client.P2p;
        if (p2pConfig.Enabled)
        {
            InitializeP2pManager(p2pConfig);
        }
        else
        {
            _logger.LogInformation("P2P is disabled in configuration");
        }

        _logger.LogInformation(
            "ClientApp started (servers={ServerCount}, P2P={P2pEnabled})",
            _config.Client.Servers.Count,
            p2pConfig.Enabled);

        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止客户端应用，释放所有核心组件
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">应用已释放时抛出</exception>
    public async Task StopAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ClientApp));

        _logger.LogInformation("ClientApp stopping");

        _appCts?.Cancel();

        foreach (var monitor in _healthMonitors.Values)
        {
            await monitor.DisposeAsync();
        }
        _healthMonitors.Clear();

        _reconnectWorkers.Clear();

        if (_serverManager is not null)
        {
            var statuses = _serverManager.GetAllStatuses();
            foreach (var status in statuses)
            {
                try
                {
                    await _serverManager.DisconnectAsync(status.Name, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to disconnect from server '{ServerName}'", status.Name);
                }
            }

            if (_serverManager is IAsyncDisposable disposableManager)
            {
                await disposableManager.DisposeAsync();
            }
        }

        _alertService?.Dispose();
        _alertService = null;

        if (_p2pManager is not null)
        {
            await _p2pManager.DisposeAsync();
            _p2pManager = null;
        }

        _stunClient?.Dispose();
        _stunClient = null;

        if (_eventProcessTask is not null && !_eventProcessTask.IsCompleted)
        {
            try
            {
                await _eventProcessTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
        }

        _logger.LogInformation("ClientApp stopped");
    }

    private void InitializeP2pManager(P2pConfig p2pConfig)
    {
        var stunEndpoints = StunClient.ParseStunServers(p2pConfig.StunServers);
        _stunClient = new StunClient(stunEndpoints, _loggerFactory.CreateLogger<StunClient>());

        TurnClient? turnClient = null;
        if (p2pConfig.TurnServers.Count > 0)
        {
            var turnServer = p2pConfig.TurnServers[0];
            if (!string.IsNullOrEmpty(turnServer.Url))
            {
                var turnUri = new Uri(turnServer.Url);
                var turnHost = turnUri.Host;
                var turnPort = turnUri.Port > 0 ? turnUri.Port : 3478;
                turnClient = new TurnClient(
                    turnHost,
                    turnPort,
                    turnServer.Username,
                    turnServer.Credential,
                    _loggerFactory.CreateLogger<TurnClient>());
            }
        }

        var holePuncher = new HolePuncher(_loggerFactory.CreateLogger<HolePuncher>());
        var cgnatDetector = new CgnatDetector(_stunClient, _loggerFactory.CreateLogger<CgnatDetector>());

        _p2pManager = new P2pManager(
            _stunClient,
            turnClient,
            holePuncher,
            cgnatDetector,
            _loggerFactory,
            _loggerFactory.CreateLogger<P2pManager>());

        _logger.LogInformation("P2P manager initialized with {StunServerCount} STUN servers", stunEndpoints.Length);
    }

    /// <summary>
    /// 异步释放客户端应用资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await StopAsync(CancellationToken.None);

        await _eventBus.DisposeAsync();

        _appCts?.Dispose();
        _appCts = null;
    }
}
