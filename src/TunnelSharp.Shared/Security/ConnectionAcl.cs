namespace TunnelSharp.Shared.Security;

/// <summary>
/// 连接级访问控制列表，跟踪单个连接被允许访问的服务集合
/// 创建后不可变：服务只能在连接建立时添加，运行时不可修改
/// 实现最小权限原则：连接仅拥有显式授权的服务访问权限
/// </summary>
public sealed class ConnectionAcl
{
    private readonly HashSet<string> _accessibleServices;
    private readonly string _connectionId;
    private readonly string _clientId;
    private readonly string _userId;
    private readonly string _clientIp;
    private volatile bool _sealed;

    /// <summary>
    /// 连接标识
    /// </summary>
    public string ConnectionId => _connectionId;

    /// <summary>
    /// 客户端标识
    /// </summary>
    public string ClientId => _clientId;

    /// <summary>
    /// 用户标识
    /// </summary>
    public string UserId => _userId;

    /// <summary>
    /// 客户端 IP 地址
    /// </summary>
    public string ClientIp => _clientIp;

    /// <summary>
    /// 是否已封印（封印后不可再添加服务）
    /// </summary>
    public bool IsSealed => _sealed;

    /// <summary>
    /// 创建连接级访问控制列表
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <param name="clientId">客户端标识</param>
    /// <param name="userId">用户标识</param>
    /// <param name="clientIp">客户端 IP 地址</param>
    public ConnectionAcl(string connectionId, string clientId, string userId, string clientIp)
    {
        _connectionId = connectionId;
        _clientId = clientId;
        _userId = userId;
        _clientIp = clientIp;
        _accessibleServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _sealed = false;
    }

    /// <summary>
    /// 授予对指定服务的访问权限
    /// 仅在 ACL 未封印时允许操作
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <returns>是否成功授予（已封印或已存在时返回 false）</returns>
    public bool GrantAccess(string serviceName)
    {
        if (_sealed)
            return false;

        lock (_accessibleServices)
        {
            if (_sealed)
                return false;
            return _accessibleServices.Add(serviceName);
        }
    }

    /// <summary>
    /// 撤销对指定服务的访问权限
    /// 仅在 ACL 未封印时允许操作
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <returns>是否成功撤销（已封印或不存时返回 false）</returns>
    public bool RevokeAccess(string serviceName)
    {
        if (_sealed)
            return false;

        lock (_accessibleServices)
        {
            if (_sealed)
                return false;
            return _accessibleServices.Remove(serviceName);
        }
    }

    /// <summary>
    /// 检查是否拥有对指定服务的访问权限
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <returns>是否拥有访问权限</returns>
    public bool HasAccess(string serviceName)
    {
        lock (_accessibleServices)
        {
            return _accessibleServices.Contains(serviceName);
        }
    }

    /// <summary>
    /// 封印 ACL，封印后不可再添加或撤销服务访问权限
    /// </summary>
    public void Seal()
    {
        _sealed = true;
    }

    /// <summary>
    /// 获取当前可访问的服务列表快照
    /// </summary>
    /// <returns>服务名称列表</returns>
    public IReadOnlyList<string> GetAccessibleServices()
    {
        lock (_accessibleServices)
        {
            return _accessibleServices.ToList();
        }
    }
}
