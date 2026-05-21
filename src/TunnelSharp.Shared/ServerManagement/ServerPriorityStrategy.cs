using TunnelSharp.Shared.Events;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 服务端优先级选择策略基类，定义如何从多个已连接的服务端中选择最佳目标。
/// </summary>
/// <remarks>
/// 提供统一的 <see cref="SelectBest"/> 抽象方法，由派生类实现具体的选择逻辑。
/// 所有策略实现必须处理空列表和全不健康服务器等边界情况。
/// </remarks>
public abstract class ServerPriorityStrategy
{
    /// <summary>
    /// 从已连接的服务端列表中选择最佳服务端。
    /// </summary>
    /// <param name="connected">已连接的服务端列表，包含健康状态信息</param>
    /// <returns>选中的最佳服务端，若无可用服务端则返回 null</returns>
    public abstract ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected);
}

/// <summary>
/// 手动优先级策略，根据服务端配置的 <see cref="ServerEndpoint.Priority"/> 值选择最低优先级的服务端。
/// </summary>
/// <remarks>
/// 数值越小表示优先级越高（Priority 值最低者优先选中）。
/// 适用于用户希望显式控制服务端选择顺序的场景。
/// 当多个服务端优先级相同时，选择列表中第一个出现的。
/// </remarks>
public sealed class ManualStrategy : ServerPriorityStrategy
{
    /// <inheritdoc/>
    /// <remarks>
    /// 选择逻辑：遍历所有已连接服务端，找出 Endpoint.Priority 值最小的一个。
    /// 边界处理：空列表返回 null。
    /// </remarks>
    public override ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected)
    {
        if (connected.Count == 0)
        {
            return null;
        }

        ManagedServer? best = null;
        var lowestPriority = int.MaxValue;

        for (var i = 0; i < connected.Count; i++)
        {
            var server = connected[i];
            if (server.Endpoint.Priority < lowestPriority)
            {
                lowestPriority = server.Endpoint.Priority;
                best = server;
            }
        }

        return best;
    }
}

/// <summary>
/// 延迟优先策略，根据服务端健康延迟值 <see cref="ServerHealth.LatencyMs"/> 选择最低延迟的服务端。
/// </summary>
/// <remarks>
/// 首先过滤掉健康状态大于 <see cref="HealthStatus.Warning"/> 的不健康服务端，
/// 然后在剩余服务端中选择 LatencyMs 最小的一个。
/// 当所有服务端都不健康时返回 null。
/// 延迟值相同时，选择列表中第一个出现的。
/// </remarks>
public sealed class LatencyStrategy : ServerPriorityStrategy
{
    /// <inheritdoc/>
    /// <remarks>
    /// 选择逻辑：
    /// 1. 过滤：排除 Health.Status > HealthStatus.Warning 的服务端
    /// 2. 排序：在健康的服务端中找出 LatencyMs 最小的
    /// 边界处理：空列表或全不健康时返回 null。
    /// </remarks>
    public override ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected)
    {
        if (connected.Count == 0)
        {
            return null;
        }

        ManagedServer? best = null;
        var lowestLatency = double.MaxValue;

        for (var i = 0; i < connected.Count; i++)
        {
            var server = connected[i];
            
            if (server.Health.Status > HealthStatus.Warning)
            {
                continue;
            }

            if (server.Health.LatencyMs < lowestLatency)
            {
                lowestLatency = server.Health.LatencyMs;
                best = server;
            }
        }

        return best;
    }
}

/// <summary>
/// 负载均衡策略，在健康的服务端之间进行轮询选择，实现请求均匀分布。
/// </summary>
/// <remarks>
/// 首先过滤掉健康状态大于 <see cref="HealthStatus.Warning"/> 的不健康服务端，
/// 然后使用 <see cref="Interlocked.Increment"/> 实现线程安全的轮询索引。
/// 适用于需要均匀分配流量到多个服务端的场景。
/// 当所有服务端都不健康时返回 null。
/// </remarks>
public sealed class LoadBalancedStrategy : ServerPriorityStrategy
{
    private int _currentIndex;

    /// <inheritdoc/>
    /// <remarks>
    /// 选择逻辑：
    /// 1. 过滤：排除 Health.Status > HealthStatus.Warning 的服务端
    /// 2. 轮询：使用 Interlocked.Increment 获取下一个索引，对健康服务端数量取模
    /// 边界处理：空列表或全不健康时返回 null。
    /// 线程安全：_currentIndex 使用原子操作保证并发安全。
    /// </remarks>
    public override ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected)
    {
        if (connected.Count == 0)
        {
            return null;
        }

        var healthyServers = new List<ManagedServer>(connected.Count);

        for (var i = 0; i < connected.Count; i++)
        {
            var server = connected[i];
            if (server.Health.Status <= HealthStatus.Warning)
            {
                healthyServers.Add(server);
            }
        }

        if (healthyServers.Count == 0)
        {
            return null;
        }

        var index = Interlocked.Increment(ref _currentIndex);
        return healthyServers[(int)((uint)index % (uint)healthyServers.Count)];
    }
}
