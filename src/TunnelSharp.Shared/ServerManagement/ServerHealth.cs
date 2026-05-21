using TunnelSharp.Shared.Events;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 服务端健康信息，包含延迟、丢包率、负载和健康状态
/// </summary>
public sealed record ServerHealth
{
    /// <summary>
    /// 平均延迟（毫秒），初始值为正无穷表示未知
    /// </summary>
    public double LatencyMs { get; set; } = double.PositiveInfinity;

    /// <summary>
    /// 丢包率，范围 0.0-1.0，初始值 1.0 表示全部丢失
    /// </summary>
    public double PacketLoss { get; set; } = 1.0;

    /// <summary>
    /// 服务端负载（0.0 ~ 1.0），表示服务端当前负载占比
    /// </summary>
    /// <remarks>
    /// 0.0 表示空闲，1.0 表示满载。
    /// 默认值为 0.0，表示尚未采集到负载数据。
    /// </remarks>
    public double Load { get; set; }

    /// <summary>
    /// 健康状态，初始值为 Unknown
    /// </summary>
    public HealthStatus Status { get; set; } = HealthStatus.Unknown;

    /// <summary>
    /// 最近一次健康检查时间
    /// </summary>
    public DateTime? LastCheckTime { get; set; }
}
