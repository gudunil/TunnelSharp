namespace TunnelSharp.Shared.Security;

/// <summary>
/// 零信任授权检查结果
/// </summary>
public enum AuthorizationResult
{
    /// <summary>访问已授权</summary>
    Granted,

    /// <summary>访问被拒绝</summary>
    Denied,

    /// <summary>请求的服务不存在</summary>
    ServiceNotFound
}
