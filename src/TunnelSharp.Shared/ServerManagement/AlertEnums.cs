namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 告警级别枚举
/// </summary>
public enum AlertLevel
{
    /// <summary>信息级别，用于记录正常事件</summary>
    Info,

    /// <summary>警告级别，表示需要注意的异常情况</summary>
    Warning,

    /// <summary>错误级别，表示发生了需要立即处理的错误</summary>
    Error,

    /// <summary>严重级别，表示系统出现严重故障</summary>
    Critical
}

/// <summary>
/// 告警分类枚举
/// </summary>
public enum AlertCategory
{
    /// <summary>连接相关告警</summary>
    Connection,

    /// <summary>健康状态相关告警</summary>
    Health,

    /// <summary>故障转移相关告警</summary>
    Failover,

    /// <summary>P2P 连接相关告警</summary>
    P2P
}
