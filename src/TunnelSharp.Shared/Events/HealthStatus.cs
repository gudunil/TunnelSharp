namespace TunnelSharp.Shared.Events;

/// <summary>
/// 服务器健康状态枚举
/// </summary>
public enum HealthStatus
{
    /// <summary>健康状态未知</summary>
    Unknown,

    /// <summary>服务器健康，正常响应</summary>
    Healthy,

    /// <summary>服务器状态警告，延迟或丢包率轻微偏高，但仍可用</summary>
    Warning,

    /// <summary>服务器已降级，部分功能受限</summary>
    Degraded,

    /// <summary>服务器不健康，出现异常</summary>
    Unhealthy,

    /// <summary>服务器状态危急，延迟或丢包率严重偏高</summary>
    Critical
}
