using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 告警服务，监听服务端事件总线并生成结构化告警记录
/// 支持订阅连接失败、故障转移、断线、健康降级等事件
/// 提供告警存储、查询和 IObservable 订阅功能
/// </summary>
/// <remarks>
/// 性能优化：
/// - 告警存储使用锁保护的 List，限制最大 1000 条，超出时删除最旧告警
/// - 使用 AlertObservable 实现 IObservable 模式，支持多订阅者并发通知
/// - 事件处理轻量级，仅创建 Alert record 并触发通知
/// </remarks>
public sealed class AlertService : IDisposable
{
    private const int MaxAlerts = 1000;

    private readonly object _lock = new();
    private readonly List<Alert> _alerts = new();
    private readonly AlertObservable _observable = new();
    private readonly EventBus _eventBus;
    private readonly ConnectionPolicy _policy;
    private readonly ILogger<AlertService> _logger;
    private readonly List<Action> _unsubscribers = new();
    private bool _disposed;

    /// <summary>
    /// 创建告警服务实例
    /// </summary>
    /// <param name="eventBus">事件总线，用于订阅服务端事件</param>
    /// <param name="policy">连接策略，控制是否订阅断线和健康降级告警</param>
    /// <param name="logger">日志记录器</param>
    public AlertService(
        EventBus eventBus,
        ConnectionPolicy policy,
        ILogger<AlertService> logger)
    {
        _eventBus = eventBus;
        _policy = policy;
        _logger = logger;

        _unsubscribers.Add(_eventBus.Subscribe<ServerConnectionFailedEvent>(OnConnectionFailed));
        _unsubscribers.Add(_eventBus.Subscribe<ServerFailoverEvent>(OnFailover));

        if (_policy.AlertOnDisconnect)
        {
            _unsubscribers.Add(_eventBus.Subscribe<ServerDisconnectedEvent>(OnDisconnected));
        }

        if (_policy.AlertOnHealthDegrade)
        {
            _unsubscribers.Add(_eventBus.Subscribe<ServerHealthChangedEvent>(OnHealthChanged));
        }
    }

    /// <summary>
    /// 获取告警可观察对象，支持订阅实时告警通知
    /// </summary>
    /// <returns>告警事件流的 IObservable 实例</returns>
    public IObservable<Alert> Alerts => _observable;

    /// <summary>
    /// 获取最近的告警记录，按时间倒序返回
    /// </summary>
    /// <param name="count">返回的最大告警数量，默认 100</param>
    /// <returns>最近的告警列表，数量不超过 count</returns>
    public IReadOnlyList<Alert> GetRecentAlerts(int count = 100)
    {
        lock (_lock)
        {
            var resultCount = Math.Min(count, _alerts.Count);
            var result = new List<Alert>(resultCount);
            var startIndex = _alerts.Count - resultCount;

            for (var i = _alerts.Count - 1; i >= startIndex; i--)
            {
                result.Add(_alerts[i]);
            }

            return result;
        }
    }

    private ValueTask OnConnectionFailed(ServerConnectionFailedEvent evt, CancellationToken ct)
    {
        var alert = new Alert(
            Timestamp: DateTimeOffset.UtcNow,
            Level: AlertLevel.Error,
            ServerName: evt.ServerName,
            Message: $"Server '{evt.ServerName}' connection failed",
            Category: AlertCategory.Connection
        );

        AddAlert(alert);
        return ValueTask.CompletedTask;
    }

    private ValueTask OnFailover(ServerFailoverEvent evt, CancellationToken ct)
    {
        var alert = new Alert(
            Timestamp: DateTimeOffset.UtcNow,
            Level: AlertLevel.Warning,
            ServerName: evt.FailedServer,
            Message: $"Server failover from '{evt.FailedServer}' to '{evt.NewServer}'",
            Category: AlertCategory.Failover
        );

        AddAlert(alert);
        return ValueTask.CompletedTask;
    }

    private ValueTask OnDisconnected(ServerDisconnectedEvent evt, CancellationToken ct)
    {
        var alert = new Alert(
            Timestamp: DateTimeOffset.UtcNow,
            Level: AlertLevel.Warning,
            ServerName: evt.ServerName,
            Message: $"Server '{evt.ServerName}' disconnected",
            Category: AlertCategory.Connection
        );

        AddAlert(alert);
        return ValueTask.CompletedTask;
    }

    private ValueTask OnHealthChanged(ServerHealthChangedEvent evt, CancellationToken ct)
    {
        if (evt.NewStatus == HealthStatus.Healthy || evt.NewStatus == HealthStatus.Unknown)
        {
            return ValueTask.CompletedTask;
        }

        var level = evt.NewStatus switch
        {
            HealthStatus.Warning => AlertLevel.Warning,
            HealthStatus.Degraded => AlertLevel.Warning,
            HealthStatus.Unhealthy => AlertLevel.Error,
            HealthStatus.Critical => AlertLevel.Critical,
            _ => AlertLevel.Info
        };

        var alert = new Alert(
            Timestamp: DateTimeOffset.UtcNow,
            Level: level,
            ServerName: evt.ServerName,
            Message: $"Server '{evt.ServerName}' health changed from {evt.OldStatus} to {evt.NewStatus}",
            Category: AlertCategory.Health
        );

        AddAlert(alert);
        return ValueTask.CompletedTask;
    }

    private void AddAlert(Alert alert)
    {
        lock (_lock)
        {
            _alerts.Add(alert);

            if (_alerts.Count > MaxAlerts)
            {
                _alerts.RemoveAt(0);
            }
        }

        _observable.OnNext(alert);
        _logger.LogDebug("Alert generated: {Level} - {Message}", alert.Level, alert.Message);
    }

    /// <summary>
    /// 释放资源，取消所有事件订阅
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var unsubscribe in _unsubscribers)
        {
            unsubscribe();
        }

        _unsubscribers.Clear();
        _observable.OnCompleted();
        _disposed = true;
    }
}
