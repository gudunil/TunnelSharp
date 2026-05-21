namespace TunnelSharp.Server.Proxy;

/// <summary>
/// 路由注册表接口，管理 Host 到客户端的路由映射
/// </summary>
public interface IRouteRegistry
{
    /// <summary>
    /// 添加路由
    /// </summary>
    /// <param name="entry">路由条目</param>
    /// <returns>是否添加成功</returns>
    bool AddRoute(RouteEntry entry);

    /// <summary>
    /// 移除路由
    /// </summary>
    /// <param name="routeId">路由 ID</param>
    /// <returns>是否移除成功</returns>
    bool RemoveRoute(string routeId);

    /// <summary>
    /// 获取指定路由
    /// </summary>
    /// <param name="routeId">路由 ID</param>
    /// <returns>路由条目，不存在则返回 null</returns>
    RouteEntry? GetRoute(string routeId);

    /// <summary>
    /// 根据 Host 查找路由
    /// </summary>
    /// <param name="host">Host 名称</param>
    /// <returns>匹配的路由条目，无匹配则返回 null</returns>
    RouteEntry? FindRouteByHost(string host);

    /// <summary>
    /// 获取指定客户端的所有路由
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    /// <returns>路由条目列表</returns>
    IReadOnlyList<RouteEntry> GetRoutesByClient(string clientId);

    /// <summary>
    /// 获取所有路由
    /// </summary>
    /// <returns>所有路由条目</returns>
    IReadOnlyList<RouteEntry> GetAllRoutes();

    /// <summary>
    /// 清除所有路由
    /// </summary>
    void Clear();

    /// <summary>
    /// 获取路由数量
    /// </summary>
    int RouteCount { get; }

    /// <summary>
    /// 路由变更事件
    /// </summary>
    event Action<RouteEntry>? OnRouteAdded;

    /// <summary>
    /// 路由移除事件
    /// </summary>
    event Action<string>? OnRouteRemoved;
}
