namespace TunnelSharp.Shared.Events;

/// <summary>
/// 服务端连接成功事件
/// </summary>
/// <param name="ServerName">服务端名称</param>
public sealed record ServerConnectedEvent(string ServerName) : IEvent;

/// <summary>
/// 服务端连接失败事件
/// </summary>
/// <param name="ServerName">服务端名称</param>
public sealed record ServerConnectionFailedEvent(string ServerName) : IEvent;

/// <summary>
/// 服务端断开连接事件
/// </summary>
/// <param name="ServerName">服务端名称</param>
public sealed record ServerDisconnectedEvent(string ServerName) : IEvent;

/// <summary>
/// 服务端故障转移事件
/// </summary>
/// <param name="FailedServer">故障的服务端名称</param>
/// <param name="NewServer">新的服务端名称</param>
public sealed record ServerFailoverEvent(string FailedServer, string NewServer) : IEvent;

/// <summary>
/// 服务端健康状态变更事件
/// </summary>
/// <param name="ServerName">服务端名称</param>
/// <param name="NewStatus">新的健康状态</param>
/// <param name="OldStatus">旧的健康状态</param>
public sealed record ServerHealthChangedEvent(string ServerName, HealthStatus NewStatus, HealthStatus OldStatus) : IEvent;
