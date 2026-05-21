namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 服务端状态 DTO，用于 API 响应和数据传输
/// </summary>
/// <remarks>
/// 轻量级只读数据传输对象，用于向 UI 层或外部 API 暴露服务端状态信息，
/// 不包含敏感信息（如 Token、Password）。
/// </remarks>
public sealed record ServerStatus
{
    /// <summary>
    /// 服务端名称
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 服务端地址（IP 或域名）
    /// </summary>
    public string Address { get; init; } = string.Empty;

    /// <summary>
    /// 服务端端口号
    /// </summary>
    public int Port { get; init; }

    /// <summary>
    /// 当前连接状态
    /// </summary>
    public ServerConnectionState State { get; init; }

    /// <summary>
    /// 服务端优先级，数值越小优先级越高
    /// </summary>
    public int Priority { get; init; }

    /// <summary>
    /// 延迟（毫秒），最近一次健康检查的 RTT
    /// </summary>
    public double LatencyMs { get; init; }

    /// <summary>
    /// 丢包率（0.0 ~ 1.0），最近 N 次健康检查的丢包率
    /// </summary>
    public double PacketLoss { get; init; }

    /// <summary>
    /// 当前活跃连接数（多路复用流数量）
    /// </summary>
    public int ActiveConnections { get; init; }

    /// <summary>
    /// 持续运行时间（从首次连接成功到当前时间）
    /// </summary>
    /// <remarks>
    /// null 表示服务端尚未连接成功。
    /// </remarks>
    public TimeSpan? Uptime { get; init; }

    /// <summary>
    /// 从 ManagedServer 实例创建 ServerStatus DTO
    /// </summary>
    /// <param name="server">受管服务端实例</param>
    /// <returns>服务端状态 DTO</returns>
    /// <exception cref="ArgumentNullException">server 为 null 时抛出</exception>
    public static ServerStatus FromManagedServer(ManagedServer server)
    {
        ArgumentNullException.ThrowIfNull(server);

        return new ServerStatus
        {
            Name = server.Endpoint.Name,
            Address = server.Endpoint.Addr,
            Port = server.Endpoint.Port,
            State = server.State.Current,
            Priority = server.Endpoint.Priority,
            LatencyMs = server.Health.LatencyMs,
            PacketLoss = server.Health.PacketLoss,
            ActiveConnections = server.ActiveStreamCount,
            Uptime = server.ConnectedSince.HasValue
                ? DateTimeOffset.UtcNow - server.ConnectedSince.Value
                : null
        };
    }
}
