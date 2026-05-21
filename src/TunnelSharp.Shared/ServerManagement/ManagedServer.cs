namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 受管服务端实例，聚合端点配置、连接状态、健康监控信息
/// </summary>
/// <remarks>
/// 封装单个服务端实例的完整生命周期管理，包括连接状态、健康数据、
/// 失败计数、活跃连接数等运行时信息。
/// </remarks>
public sealed class ManagedServer
{
    private int _failureCount;

    /// <summary>
    /// 服务端端点配置（只读）
    /// </summary>
    public ServerEndpoint Endpoint { get; }

    /// <summary>
    /// 连接状态管理器
    /// </summary>
    public ServerConnectionStateManager State { get; } = new();

    /// <summary>
    /// 服务端健康数据
    /// </summary>
    public ServerHealth Health { get; set; } = new();

    /// <summary>
    /// 连续失败次数，使用 Interlocked 保证线程安全
    /// </summary>
    /// <remarks>
    /// 连接成功时重置为 0，每次连接失败时递增。
    /// 用于触发故障转移判断。
    /// </remarks>
    public int FailureCount => Volatile.Read(ref _failureCount);

    /// <summary>
    /// 首次连接成功时间，null 表示从未连接成功过
    /// </summary>
    public DateTimeOffset? ConnectedSince { get; set; }

    /// <summary>
    /// 当前活跃流（Stream）数量
    /// </summary>
    public int ActiveStreamCount { get; set; }

    /// <summary>
    /// 创建受管服务端实例
    /// </summary>
    /// <param name="endpoint">服务端端点配置</param>
    /// <exception cref="ArgumentNullException">endpoint 为 null 时抛出</exception>
    public ManagedServer(ServerEndpoint endpoint)
    {
        Endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
    }

    /// <summary>
    /// 递增失败计数（线程安全）
    /// </summary>
    /// <returns>递增后的失败次数</returns>
    public int IncrementFailureCount() => Interlocked.Increment(ref _failureCount);

    /// <summary>
    /// 重置失败计数为 0（线程安全），通常在连接成功时调用
    /// </summary>
    public void ResetFailureCount() => Interlocked.Exchange(ref _failureCount, 0);

    /// <summary>
    /// 记录连接成功时间
    /// </summary>
    public void MarkConnected()
    {
        ConnectedSince = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// 清除连接成功时间
    /// </summary>
    public void MarkDisconnected()
    {
        ConnectedSince = null;
    }

    /// <summary>
    /// 返回受管服务端的字符串表示
    /// </summary>
    /// <returns>格式化的服务端信息字符串</returns>
    public override string ToString() =>
        $"ManagedServer(Name={Endpoint.Name}, State={State.Current}, Failures={FailureCount})";
}
