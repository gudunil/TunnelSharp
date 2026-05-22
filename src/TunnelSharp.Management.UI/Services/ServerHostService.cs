using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.UI.Services;

namespace TunnelSharp.Management.UI.Services;

/// <summary>
/// 服务端宿主服务，封装 TunnelServer 的生命周期管理
/// 作为 IHostedService 注入 ASP.NET Core 主机，与 Kestrel 共享生命周期
/// 桥接 TunnelServer 事件到 DI 容器中的其他服务
/// </summary>
public sealed class ServerHostService : IHostedService, IAsyncDisposable
{
    private readonly ServerSection _config;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ActivityLogService _activityLog;
    private TunnelServer? _server;
    private readonly TaskCompletionSource _started = new();

    public ServerHostService(ServerSection config, ILoggerFactory loggerFactory, ActivityLogService activityLog)
    {
        _config = config;
        _loggerFactory = loggerFactory;
        _activityLog = activityLog;
    }

    /// <summary>
    /// 获取 TunnelServer 实例，启动前访问将抛出异常
    /// </summary>
    public TunnelServer Server => _server
        ?? throw new InvalidOperationException("Server not started");

    /// <summary>
    /// 等待 TunnelServer 完成启动
    /// </summary>
    public Task ServerReady => _started.Task;

    /// <summary>
    /// 客户端认证成功事件
    /// </summary>
    public event Func<string, ValueTask>? ClientConnected;

    /// <summary>
    /// 客户端断开连接事件
    /// </summary>
    public event Func<string, ValueTask>? ClientDisconnected;

    /// <summary>
    /// 隧道打开事件
    /// </summary>
    public event Func<string, int, ValueTask>? TunnelOpened;

    /// <summary>
    /// 隧道关闭事件
    /// </summary>
    public event Func<string, ValueTask>? TunnelClosed;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken ct)
    {
        var logger = _loggerFactory.CreateLogger<TunnelServer>();
        _server = new TunnelServer(_config, null, logger);

        _server.OnControlConnectionEstablished += OnConnectionEstablished;
        _server.OnControlConnectionDisconnected += OnConnectionDisconnected;

        await _server.StartAsync(ct);
        _started.SetResult();

        _activityLog.Log($"Server started on {_config.BindAddr}:{_config.BindPort}");
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken ct)
    {
        if (_server != null)
        {
            _activityLog.Log("Server stopping...");
            await _server.DisposeAsync();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_server != null)
            await _server.DisposeAsync();
    }

    private async ValueTask OnConnectionEstablished(ServerControlConnection conn)
    {
        conn.OnAuthenticated += async clientId =>
        {
            _activityLog.Log($"Client authenticated: {clientId}");
            if (ClientConnected != null)
                await ClientConnected(clientId);
        };

        conn.OnTunnelOpened += async (serviceName, port) =>
        {
            _activityLog.Log($"Tunnel opened: {serviceName} on port {port}");
            if (TunnelOpened != null)
                await TunnelOpened(serviceName, port);
        };

        conn.OnTunnelClosed += async serviceName =>
        {
            _activityLog.Log($"Tunnel closed: {serviceName}");
            if (TunnelClosed != null)
                await TunnelClosed(serviceName);
        };

        await ValueTask.CompletedTask;
    }

    private async ValueTask OnConnectionDisconnected(string clientId)
    {
        _activityLog.Log($"Client disconnected: {clientId}");
        if (ClientDisconnected != null)
            await ClientDisconnected(clientId);
    }
}
