using System.Collections.Concurrent;

namespace TunnelSharp.Shared.Security;

/// <summary>
/// 集中式访问控制服务，管理服务上下文和连接级 ACL
/// 线程安全，使用 ConcurrentDictionary 管理并发访问
/// 实现零信任架构的核心：每个连接必须显式授权才能访问服务
/// </summary>
public sealed class AccessControlService
{
    private readonly ConcurrentDictionary<string, ServiceContext> _services = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConnectionAcl> _connections = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 注册新的代理服务，创建其隔离上下文
    /// </summary>
    /// <param name="serviceName">服务名称，全局唯一</param>
    /// <param name="ownerId">服务所有者客户端标识</param>
    /// <param name="allowedUsers">允许访问的用户列表，null 或包含 "*" 表示允许所有用户</param>
    /// <param name="allowedIps">允许访问的 IP 白名单，null 或空集合表示允许所有 IP</param>
    /// <returns>创建的服务上下文；如果服务名已存在则返回 null</returns>
    public ServiceContext? RegisterService(
        string serviceName,
        string ownerId,
        HashSet<string>? allowedUsers = null,
        HashSet<string>? allowedIps = null)
    {
        var context = new ServiceContext(serviceName, ownerId, allowedUsers, allowedIps);

        if (!_services.TryAdd(serviceName, context))
            return null;

        return context;
    }

    /// <summary>
    /// 注销代理服务，移除其隔离上下文
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <returns>是否成功移除</returns>
    public bool UnregisterService(string serviceName)
    {
        return _services.TryRemove(serviceName, out _);
    }

    /// <summary>
    /// 获取指定服务的隔离上下文
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <returns>服务上下文；不存在时返回 null</returns>
    public ServiceContext? GetService(string serviceName)
    {
        return _services.TryGetValue(serviceName, out var context) ? context : null;
    }

    /// <summary>
    /// 为新连接创建访问控制列表
    /// 根据连接的用户标识和 IP 地址，自动授予可访问的服务权限
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <param name="clientId">客户端标识</param>
    /// <param name="userId">用户标识</param>
    /// <param name="clientIp">客户端 IP 地址</param>
    /// <returns>创建的连接 ACL；如果连接 ID 已存在则返回 null</returns>
    public ConnectionAcl? CreateConnectionAcl(string connectionId, string clientId, string userId, string clientIp)
    {
        var acl = new ConnectionAcl(connectionId, clientId, userId, clientIp);

        foreach (var kvp in _services)
        {
            if (kvp.Value.IsAccessAllowed(userId, clientIp))
                acl.GrantAccess(kvp.Key);
        }

        acl.Seal();

        if (!_connections.TryAdd(connectionId, acl))
            return null;

        return acl;
    }

    /// <summary>
    /// 检查指定连接是否被授权访问指定服务
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <param name="serviceName">服务名称</param>
    /// <returns>授权结果</returns>
    public AuthorizationResult CheckAccess(string connectionId, string serviceName)
    {
        if (!_services.TryGetValue(serviceName, out _))
            return AuthorizationResult.ServiceNotFound;

        if (!_connections.TryGetValue(connectionId, out var acl))
            return AuthorizationResult.Denied;

        return acl.HasAccess(serviceName) ? AuthorizationResult.Granted : AuthorizationResult.Denied;
    }

    /// <summary>
    /// 移除连接的访问控制列表，用于连接断开时清理
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <returns>是否成功移除</returns>
    public bool RemoveConnection(string connectionId)
    {
        return _connections.TryRemove(connectionId, out _);
    }

    /// <summary>
    /// 获取指定连接的 ACL
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <returns>连接 ACL；不存在时返回 null</returns>
    public ConnectionAcl? GetConnectionAcl(string connectionId)
    {
        return _connections.TryGetValue(connectionId, out var acl) ? acl : null;
    }

    /// <summary>
    /// 获取当前已注册的服务数量
    /// </summary>
    public int ServiceCount => _services.Count;

    /// <summary>
    /// 获取当前活跃连接数量
    /// </summary>
    public int ConnectionCount => _connections.Count;
}
