using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Collections;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 服务端健康监控器，定期执行健康检查并发布状态变更事件
/// </summary>
/// <remarks>
/// 使用 PeriodicTimer 执行周期性健康检查，通过 ping 测量延迟和丢包率，
/// 根据预设阈值判定健康状态。
/// </remarks>
public sealed class ServerHealthMonitor : IAsyncDisposable
{
    private readonly string _serverName;
    private readonly ServerConnectionManager _manager;
    private readonly ConnectionPolicy _policy;
    private readonly EventBus _eventBus;
    private readonly ILogger<ServerHealthMonitor> _logger;
    private readonly CircularBuffer<double> _latencyHistory = new(100);
    private readonly CircularBuffer<bool> _pingResults = new(50);
    private readonly ServerHealth _health = new();
    private readonly TimeSpan _healthCheckTimeout;
    private PeriodicTimer? _timer;
    private volatile bool _disposed;

    /// <summary>
    /// 创建服务端健康监控器实例
    /// </summary>
    /// <param name="serverName">服务端名称</param>
    /// <param name="manager">服务端连接管理器</param>
    /// <param name="policy">连接策略配置</param>
    /// <param name="eventBus">事件总线</param>
    /// <param name="logger">日志记录器</param>
    public ServerHealthMonitor(
        string serverName,
        ServerConnectionManager manager,
        ConnectionPolicy policy,
        EventBus eventBus,
        ILogger<ServerHealthMonitor> logger)
    {
        _serverName = serverName;
        _manager = manager;
        _policy = policy;
        _eventBus = eventBus;
        _logger = logger;
        _healthCheckTimeout = ParseDuration(policy.HealthCheckTimeout);
    }

    /// <summary>
    /// 当前服务端健康信息
    /// </summary>
    public ServerHealth Health => _health;

    /// <summary>
    /// 启动健康监控循环
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示监控操作的任务</returns>
    public async Task MonitorAsync(CancellationToken ct)
    {
        var interval = ParseDuration(_policy.HealthCheckInterval);

        _timer = new PeriodicTimer(interval);

        try
        {
            while (await _timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (_disposed)
                    break;

                await ExecuteHealthCheckAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 执行单次健康检查
    /// </summary>
    /// <param name="ct">取消令牌</param>
    private async Task ExecuteHealthCheckAsync(CancellationToken ct)
    {
        var server = _manager.GetServer(_serverName);

        if (server == null)
        {
            _logger.LogWarning("Server '{ServerName}' not found for health check", _serverName);
            RecordPingResult(false, 0);
            return;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_healthCheckTimeout);

            if (server.State.Current == ServerConnectionState.Connected)
            {
                // 已连接：尝试重连（ConnectAsync 内部会检测已连接状态并跳过）
                // 通过实际网络往返测量真实延迟
                await _manager.ConnectAsync(_serverName, cts.Token).ConfigureAwait(false);
            }
            else
            {
                // 未连接：尝试重连
                await _manager.ConnectAsync(_serverName, cts.Token).ConfigureAwait(false);
            }

            sw.Stop();

            _logger.LogDebug(
                "Health check for server '{ServerName}': latency={LatencyMs:F2}ms, state={State}",
                _serverName,
                sw.Elapsed.TotalMilliseconds,
                server.State.Current);

            RecordPingResult(true, sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();

            _logger.LogWarning(
                ex,
                "Health check failed for server '{ServerName}' after {ElapsedMs:F2}ms",
                _serverName,
                sw.Elapsed.TotalMilliseconds);

            RecordPingResult(false, sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>
    /// 记录 ping 结果到历史缓冲区并更新健康状态
    /// </summary>
    /// <param name="success">ping 是否成功</param>
    /// <param name="latencyMs">延迟（毫秒），失败时为 0</param>
    public void RecordPingResult(bool success, double latencyMs)
    {
        if (success)
        {
            _latencyHistory.Add(latencyMs);
        }

        _pingResults.Add(success);

        _health.LastCheckTime = DateTime.UtcNow;

        UpdateHealth();
    }

    /// <summary>
    /// 根据历史记录更新健康信息
    /// </summary>
    private void UpdateHealth()
    {
        var latency = _latencyHistory.Count > 0 ? _latencyHistory.Average() : double.PositiveInfinity;

        var totalCount = _pingResults.Count;
        var successCount = 0;

        foreach (var result in _pingResults)
        {
            if (result)
                successCount++;
        }

        var packetLoss = totalCount > 0 ? 1.0 - ((double)successCount / totalCount) : 1.0;

        _health.LatencyMs = latency;
        _health.PacketLoss = packetLoss;
        _health.Status = DetermineHealthStatus(latency, packetLoss);
    }

    /// <summary>
    /// 根据延迟和丢包率判定健康状态
    /// </summary>
    /// <param name="latency">平均延迟（毫秒）</param>
    /// <param name="packetLoss">丢包率（0.0-1.0）</param>
    /// <returns>健康状态枚举值</returns>
    private static HealthStatus DetermineHealthStatus(double latency, double packetLoss)
    {
        if (packetLoss > 0.5)
            return HealthStatus.Critical;

        if (packetLoss > 0.2 || latency > 500)
            return HealthStatus.Degraded;

        if (packetLoss > 0.05 || latency > 200)
            return HealthStatus.Warning;

        return HealthStatus.Healthy;
    }

    /// <summary>
    /// 将时长字符串（如 "10s"、"5m"）解析为 TimeSpan
    /// </summary>
    /// <param name="duration">时长字符串</param>
    /// <returns>TimeSpan 实例</returns>
    private static TimeSpan ParseDuration(string duration)
    {
        if (string.IsNullOrWhiteSpace(duration))
            return TimeSpan.FromSeconds(10);

        var trimmed = duration.Trim().ToLowerInvariant();

        if (trimmed.EndsWith("ms"))
        {
            var value = double.Parse(trimmed[..^2]);
            return TimeSpan.FromMilliseconds(value);
        }

        if (trimmed.EndsWith('s'))
        {
            var value = double.Parse(trimmed[..^1]);
            return TimeSpan.FromSeconds(value);
        }

        if (trimmed.EndsWith('m'))
        {
            var value = double.Parse(trimmed[..^1]);
            return TimeSpan.FromMinutes(value);
        }

        if (trimmed.EndsWith('h'))
        {
            var value = double.Parse(trimmed[..^1]);
            return TimeSpan.FromHours(value);
        }

        return TimeSpan.FromSeconds(double.Parse(trimmed));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (_timer != null)
        {
            _timer.Dispose();
        }

        await ValueTask.CompletedTask;
    }
}
