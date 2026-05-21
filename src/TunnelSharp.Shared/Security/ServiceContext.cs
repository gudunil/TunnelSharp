namespace TunnelSharp.Shared.Security;

/// <summary>
/// 服务隔离上下文，表示一个代理服务的独立认证和授权边界
/// 每个服务拥有自己的访问控制策略：允许的用户列表和 IP 白名单
/// </summary>
public sealed class ServiceContext
{
    private readonly HashSet<string> _allowedUsers;
    private readonly HashSet<string> _allowedIps;

    /// <summary>
    /// 服务名称，全局唯一标识
    /// </summary>
    public string ServiceName { get; }

    /// <summary>
    /// 服务所有者的客户端标识
    /// </summary>
    public string OwnerClientId { get; }

    /// <summary>
    /// 允许访问的用户列表（只读视图）
    /// </summary>
    public IReadOnlySet<string> AllowedUsers => _allowedUsers;

    /// <summary>
    /// 允许访问的 IP 白名单（只读视图）
    /// </summary>
    public IReadOnlySet<string> AllowedIps => _allowedIps;

    /// <summary>
    /// 创建服务隔离上下文
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <param name="ownerClientId">服务所有者客户端标识</param>
    /// <param name="allowedUsers">允许访问的用户列表，空集合或包含 "*" 表示允许所有用户</param>
    /// <param name="allowedIps">允许访问的 IP 白名单，空集合表示允许所有 IP</param>
    public ServiceContext(
        string serviceName,
        string ownerClientId,
        HashSet<string>? allowedUsers = null,
        HashSet<string>? allowedIps = null)
    {
        ServiceName = serviceName;
        OwnerClientId = ownerClientId;
        _allowedUsers = allowedUsers ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" };
        _allowedIps = allowedIps ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 检查指定用户和 IP 是否被允许访问此服务
    /// </summary>
    /// <param name="userId">用户标识</param>
    /// <param name="clientIp">客户端 IP 地址</param>
    /// <returns>是否允许访问</returns>
    public bool IsAccessAllowed(string userId, string clientIp)
    {
        bool userAllowed = _allowedUsers.Contains("*") || _allowedUsers.Contains(userId);
        if (!userAllowed)
            return false;

        if (_allowedIps.Count == 0)
            return true;

        return _allowedIps.Contains(clientIp);
    }
}
