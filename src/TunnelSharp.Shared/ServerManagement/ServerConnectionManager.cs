using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 多服务端连接管理器，负责添加、删除、连接、断开服务端，并支持故障转移
/// </summary>
public abstract class ServerConnectionManager
{
    private readonly ConcurrentDictionary<string, ManagedServer> _servers = new();
    private readonly ConnectionPolicy _policy;
    private readonly EventBus _eventBus;
    private readonly ILogger<ServerConnectionManager> _logger;

    /// <summary>
    /// 创建多服务端连接管理器实例
    /// </summary>
    /// <param name="eventBus">事件总线，用于发布连接状态变更事件</param>
    /// <param name="policy">连接策略，控制故障转移等行为</param>
    /// <param name="logger">日志记录器</param>
    public ServerConnectionManager(
        EventBus eventBus,
        ConnectionPolicy policy,
        ILogger<ServerConnectionManager> logger)
    {
        _eventBus = eventBus;
        _policy = policy;
        _logger = logger;
    }

    /// <summary>
    /// 添加服务端到管理器，如果 AutoConnect 为 true 则自动连接
    /// </summary>
    /// <param name="endpoint">服务端端点配置</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ArgumentException">服务端名称已存在</exception>
    public async Task AddServerAsync(ServerEndpoint endpoint, CancellationToken ct)
    {
        var managed = new ManagedServer(endpoint);
        if (!_servers.TryAdd(endpoint.Name, managed))
        {
            throw new ArgumentException($"Server '{endpoint.Name}' already exists");
        }

        _logger.LogInformation("Server '{ServerName}' added", endpoint.Name);

        if (endpoint.AutoConnect)
        {
            await ConnectAsync(endpoint.Name, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 从管理器移除服务端并断开连接
    /// </summary>
    /// <param name="name">服务端名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>如果服务端存在并成功移除返回 true，否则返回 false</returns>
    public async Task<bool> RemoveServerAsync(string name, CancellationToken ct)
    {
        if (!_servers.TryGetValue(name, out var managed))
        {
            _logger.LogWarning("Server '{ServerName}' not found for removal", name);
            return false;
        }

        await DisconnectInternalAsync(managed, name, ct).ConfigureAwait(false);
        _servers.TryRemove(name, out _);
        _logger.LogInformation("Server '{ServerName}' removed", name);
        return true;
    }

    /// <summary>
    /// 连接到指定服务端，执行状态转换并发布事件
    /// </summary>
    /// <param name="name">服务端名称</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ArgumentException">服务端不存在</exception>
    /// <exception cref="InvalidOperationException">状态转换无效</exception>
    public async Task ConnectAsync(string name, CancellationToken ct)
    {
        if (!_servers.TryGetValue(name, out var managed))
        {
            throw new ArgumentException($"Server '{name}' not found");
        }

        // 已连接的服务端无需重连
        if (managed.State.Current == ServerConnectionState.Connected)
        {
            return;
        }

        managed.State.TransitionTo(ServerConnectionState.Connecting);

        try
        {
            await ConnectToServerAsync(name, managed.Endpoint, ct).ConfigureAwait(false);

            managed.State.TransitionTo(ServerConnectionState.Connected);
            managed.ResetFailureCount();
            managed.MarkConnected();

            _logger.LogInformation("Server '{ServerName}' connected", name);
            await _eventBus.PublishAsync(new ServerConnectedEvent(name), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            managed.IncrementFailureCount();
            _logger.LogError(ex, "Server '{ServerName}' connection failed (failure count: {FailureCount})", name, managed.FailureCount);

            try
            {
                managed.State.TransitionTo(ServerConnectionState.Failed);
            }
            catch (InvalidOperationException)
            {
                managed.State.TransitionTo(ServerConnectionState.Disconnected);
            }

            managed.MarkDisconnected();
            await _eventBus.PublishAsync(new ServerConnectionFailedEvent(name), ct).ConfigureAwait(false);

            if (_policy.FailoverEnabled && managed.FailureCount >= _policy.FailoverThreshold)
            {
                _logger.LogWarning("Server '{ServerName}' reached failover threshold, attempting failover", name);
                await TryFailoverAsync(name, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 断开与指定服务端的连接
    /// </summary>
    /// <param name="name">服务端名称</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ArgumentException">服务端不存在</exception>
    public async Task DisconnectAsync(string name, CancellationToken ct)
    {
        if (!_servers.TryGetValue(name, out var managed))
        {
            throw new ArgumentException($"Server '{name}' not found");
        }

        await DisconnectInternalAsync(managed, name, ct).ConfigureAwait(false);
    }

    private async Task DisconnectInternalAsync(ManagedServer managed, string name, CancellationToken ct)
    {
        var current = managed.State.Current;
        if (current == ServerConnectionState.Disconnected)
        {
            managed.MarkDisconnected();
            await _eventBus.PublishAsync(new ServerDisconnectedEvent(name), ct).ConfigureAwait(false);
            return;
        }

        try
        {
            managed.State.TransitionTo(ServerConnectionState.Disconnected);
        }
        catch (InvalidOperationException)
        {
            if (current == ServerConnectionState.Connecting)
            {
                managed.State.TransitionTo(ServerConnectionState.Failed);
            }
            managed.State.TransitionTo(ServerConnectionState.Disconnected);
        }

        managed.MarkDisconnected();
        _logger.LogInformation("Server '{ServerName}' disconnected", name);
        await _eventBus.PublishAsync(new ServerDisconnectedEvent(name), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取指定名称的服务端（任意状态）
    /// </summary>
    /// <param name="name">服务端名称</param>
    /// <returns>ManagedServer 实例，不存在则返回 null</returns>
    public ManagedServer? GetServer(string name)
    {
        return _servers.TryGetValue(name, out var managed) ? managed : null;
    }

    /// <summary>
    /// 获取当前活跃的服务端，支持按名称优先选择
    /// </summary>
    /// <param name="preferredName">优先选择的服务端名称，为 null 时按优先级和延迟选择</param>
    /// <returns>活跃的 ManagedServer 实例，如果没有活跃服务端则返回 null</returns>
    public ManagedServer? GetActiveServer(string? preferredName = null)
    {
        if (preferredName != null && _servers.TryGetValue(preferredName, out var preferred)
            && preferred.State.Current == ServerConnectionState.Connected)
        {
            return preferred;
        }

        return _servers.Values
            .Where(s => s.State.Current == ServerConnectionState.Connected)
            .OrderBy(s => s.Endpoint.Priority)
            .ThenBy(s => s.Health.LatencyMs)
            .FirstOrDefault();
    }

    /// <summary>
    /// 获取所有服务端的状态快照
    /// </summary>
    /// <returns>只读的服务端状态列表</returns>
    public IReadOnlyList<ServerStatus> GetAllStatuses()
    {
        return _servers.Values.Select(s => new ServerStatus
        {
            Name = s.Endpoint.Name,
            Address = s.Endpoint.Addr,
            Port = s.Endpoint.Port,
            State = s.State.Current,
            Priority = s.Endpoint.Priority,
            LatencyMs = s.Health.LatencyMs,
            PacketLoss = s.Health.PacketLoss,
            ActiveConnections = s.ActiveStreamCount,
            Uptime = s.ConnectedSince != null ? DateTimeOffset.UtcNow - s.ConnectedSince.Value : null
        }).ToList().AsReadOnly();
    }

    /// <summary>
    /// 尝试故障转移到其他服务端
    /// </summary>
    /// <param name="failedServer">故障的服务端名称</param>
    /// <param name="ct">取消令牌</param>
    public async Task TryFailoverAsync(string failedServer, CancellationToken ct)
    {
        var candidates = _servers.Values
            .Where(s => s.Endpoint.Name != failedServer)
            .Where(s => s.State.Current == ServerConnectionState.Disconnected
                || s.State.Current == ServerConnectionState.Failed)
            .OrderBy(s => s.Endpoint.Priority)
            .ToList();

        foreach (var candidate in candidates)
        {
            try
            {
                _logger.LogInformation("Attempting failover to server '{ServerName}'", candidate.Endpoint.Name);
                await ConnectAsync(candidate.Endpoint.Name, ct).ConfigureAwait(false);

                if (candidate.State.Current == ServerConnectionState.Connected)
                {
                    _logger.LogInformation("Failover to server '{ServerName}' successful", candidate.Endpoint.Name);
                    await _eventBus.PublishAsync(
                        new ServerFailoverEvent(failedServer, candidate.Endpoint.Name), ct).ConfigureAwait(false);
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failover to server '{ServerName}' failed", candidate.Endpoint.Name);
            }
        }

        _logger.LogError("No suitable failover candidate found for server '{ServerName}'", failedServer);
    }

    /// <summary>
    /// 获取指定服务端的健康信息
    /// </summary>
    /// <param name="name">服务端名称</param>
    /// <returns>服务端健康信息，如果服务端不存在则返回 null</returns>
    public ServerHealth? GetServerHealth(string name)
    {
        return _servers.TryGetValue(name, out var managed) ? managed.Health : null;
    }

    /// <summary>
    /// 实际连接到服务端的逻辑，子类可重写以提供自定义实现
    /// </summary>
    /// <param name="name">服务端名称</param>
    /// <param name="endpoint">服务端端点配置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步连接操作的 ValueTask</returns>
    protected virtual ValueTask ConnectToServerAsync(string name, ServerEndpoint endpoint, CancellationToken ct)
    {
        // 默认实现：模拟连接成功（用于测试和子类扩展）
        // 实际实现应在此处执行真实的网络连接逻辑
        _logger.LogDebug("Connecting to server '{ServerName}' at {Addr}:{Port}", name, endpoint.Addr, endpoint.Port);
        return ValueTask.CompletedTask;
    }
}
