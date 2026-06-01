using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TunnelSharp.Client.Core;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.UI.Services;

namespace TunnelSharp.Client.UI.Services;

/// <summary>
/// 客户端宿主服务，封装 ClientApp 的生命周期管理
/// 作为 IHostedService 注入 ASP.NET Core 主机，与 Kestrel 共享生命周期
/// 桥接 ClientApp 事件到 DI 容器中的其他服务
/// </summary>
public sealed class ClientHostService : IHostedService, IAsyncDisposable
{
    private readonly ClientConfig _config;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ActivityLogService _activityLog;
    private ClientApp? _app;
    private readonly TaskCompletionSource _started = new();
    private readonly List<Action> _unsubscribeActions = [];

    public ClientHostService(ClientConfig config, ILoggerFactory loggerFactory, ActivityLogService activityLog)
    {
        _config = config;
        _loggerFactory = loggerFactory;
        _activityLog = activityLog;
    }

    /// <summary>
    /// 获取 ClientApp 实例，启动前访问将抛出异常
    /// </summary>
    public ClientApp App => _app
        ?? throw new InvalidOperationException("ClientApp not started");

    /// <summary>
    /// 等待 ClientApp 完成启动
    /// </summary>
    public Task AppReady => _started.Task;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken ct)
    {
        _app = new ClientApp(_config, _loggerFactory);

        SubscribeToEvents();

        await _app.StartAsync(ct);
        _started.SetResult();

        _activityLog.Log($"Client started with {_config.Client.Servers.Count} server(s)");
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken ct)
    {
        _activityLog.Log("Client stopping...");
        await CleanupAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CleanupAsync();
    }

    private async ValueTask CleanupAsync()
    {
        foreach (var unsub in _unsubscribeActions)
            unsub();
        _unsubscribeActions.Clear();

        if (_app != null)
            await _app.DisposeAsync();
    }

    private void SubscribeToEvents()
    {
        if (_app?.EventBus is null) return;

        _unsubscribeActions.Add(_app.EventBus.Subscribe<ServerConnectedEvent>((evt, _) =>
        {
            _activityLog.Log($"Connected to server: {evt.ServerName}");
            return ValueTask.CompletedTask;
        }));

        _unsubscribeActions.Add(_app.EventBus.Subscribe<ServerDisconnectedEvent>((evt, _) =>
        {
            _activityLog.Log($"Disconnected from server: {evt.ServerName}");
            return ValueTask.CompletedTask;
        }));

        _unsubscribeActions.Add(_app.EventBus.Subscribe<ServerConnectionFailedEvent>((evt, _) =>
        {
            _activityLog.Log($"Connection failed: {evt.ServerName}");
            return ValueTask.CompletedTask;
        }));

        _unsubscribeActions.Add(_app.EventBus.Subscribe<ServerFailoverEvent>((evt, _) =>
        {
            _activityLog.Log($"Failover: {evt.FailedServer} -> {evt.NewServer}");
            return ValueTask.CompletedTask;
        }));

        _unsubscribeActions.Add(_app.EventBus.Subscribe<ServerHealthChangedEvent>((evt, _) =>
        {
            _activityLog.Log($"Health changed: {evt.ServerName} -> {evt.NewStatus}");
            return ValueTask.CompletedTask;
        }));
    }
}
