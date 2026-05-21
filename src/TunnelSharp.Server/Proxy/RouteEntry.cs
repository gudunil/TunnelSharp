namespace TunnelSharp.Server.Proxy;

/// <summary>
/// 路由条目，定义 Host 到客户端的映射关系
/// </summary>
public sealed class RouteEntry
{
    /// <summary>
    /// 路由 ID，唯一标识
    /// </summary>
    public required string RouteId { get; init; }

    /// <summary>
    /// 匹配的 Host 名称，支持通配符 (*.example.com)
    /// </summary>
    public required string Host { get; init; }

    /// <summary>
    /// 目标客户端 ID
    /// </summary>
    public required string ClientId { get; init; }

    /// <summary>
    /// 客户端本地服务地址
    /// </summary>
    public string LocalAddr { get; init; } = "127.0.0.1";

    /// <summary>
    /// 客户端本地服务端口
    /// </summary>
    public int LocalPort { get; init; }

    /// <summary>
    /// 路由创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 路由是否启用
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// 附加元数据
    /// </summary>
    public Dictionary<string, string> Metadata { get; init; } = new();
}
