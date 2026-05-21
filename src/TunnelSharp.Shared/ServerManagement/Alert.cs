namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 告警记录，包含告警级别、服务端名称、消息和分类
/// </summary>
/// <param name="Timestamp">告警产生时间戳</param>
/// <param name="Level">告警级别</param>
/// <param name="ServerName">受影响的服务端名称</param>
/// <param name="Message">告警消息</param>
/// <param name="Category">告警分类</param>
public sealed record Alert(
    DateTimeOffset Timestamp,
    AlertLevel Level,
    string ServerName,
    string Message,
    AlertCategory Category
);
