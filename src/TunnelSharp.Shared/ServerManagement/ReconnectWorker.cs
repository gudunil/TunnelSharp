using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 重连工作器，根据重连策略自动尝试重连服务端
/// </summary>
public sealed class ReconnectWorker
{
    private readonly ServerConnectionManager _manager;
    private readonly ReconnectPolicy _policy;
    private readonly string _serverName;
    private readonly ILogger<ReconnectWorker> _logger;

    /// <summary>
    /// 创建重连工作器实例
    /// </summary>
    /// <param name="manager">服务端连接管理器</param>
    /// <param name="policy">重连策略</param>
    /// <param name="serverName">服务端名称</param>
    /// <param name="logger">日志记录器</param>
    public ReconnectWorker(
        ServerConnectionManager manager,
        ReconnectPolicy policy,
        string serverName,
        ILogger<ReconnectWorker> logger)
    {
        _manager = manager;
        _policy = policy;
        _serverName = serverName;
        _logger = logger;
    }

    /// <summary>
    /// 运行重连循环，直到连接成功或策略返回无限延迟
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            var delay = _policy.GetDelay(++attempt);

            if (delay == Timeout.InfiniteTimeSpan)
            {
                _logger.LogInformation(
                    "Stopping reconnect for server '{ServerName}' after {Attempt} attempts",
                    _serverName, attempt);
                return;
            }

            _logger.LogInformation(
                "Waiting {Delay} before reconnect attempt {Attempt} for server '{ServerName}'",
                delay, attempt, _serverName);

            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Reconnect cancelled for server '{ServerName}'", _serverName);
                return;
            }

            // 已连接的服务端无需重连
            var server = _manager.GetServer(_serverName);
            if (server?.State.Current == ServerConnectionState.Connected)
            {
                _logger.LogInformation("Server '{ServerName}' is already connected, stopping reconnect", _serverName);
                return;
            }

            try
            {
                _logger.LogInformation("Attempting reconnect {Attempt} for server '{ServerName}'", attempt, _serverName);
                await _manager.ConnectAsync(_serverName, ct).ConfigureAwait(false);

                _logger.LogInformation(
                    "Successfully reconnected to server '{ServerName}' after {Attempt} attempts",
                    _serverName, attempt);
                return;
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Reconnect cancelled during connection attempt for server '{ServerName}'", _serverName);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Reconnect attempt {Attempt} failed for server '{ServerName}'", attempt, _serverName);
            }
        }
    }
}
