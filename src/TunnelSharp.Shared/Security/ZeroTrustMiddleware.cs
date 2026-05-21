namespace TunnelSharp.Shared.Security;

/// <summary>
/// 零信任中间件，将 ACL 检查集成到代理数据流中
/// 每次代理请求都经过授权检查和审计日志记录
/// 实现"永不信任，始终验证"的零信任原则
/// </summary>
public sealed class ZeroTrustMiddleware
{
    private readonly AccessControlService _accessControl;
    private readonly SecurityAuditLogger _auditLogger;

    /// <summary>
    /// 创建零信任中间件
    /// </summary>
    /// <param name="accessControl">访问控制服务</param>
    /// <param name="auditLogger">安全审计日志记录器</param>
    public ZeroTrustMiddleware(AccessControlService accessControl, SecurityAuditLogger auditLogger)
    {
        _accessControl = accessControl;
        _auditLogger = auditLogger;
    }

    /// <summary>
    /// 授权访问检查，验证连接是否有权访问指定服务并记录审计日志
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <param name="serviceName">目标服务名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>授权结果</returns>
    public ValueTask<AuthorizationResult> AuthorizeAccessAsync(string connectionId, string serviceName, CancellationToken ct)
    {
        var result = _accessControl.CheckAccess(connectionId, serviceName);

        var acl = _accessControl.GetConnectionAcl(connectionId);
        string userId = acl?.UserId ?? "unknown";
        string clientIp = acl?.ClientIp ?? "unknown";

        bool granted = result == AuthorizationResult.Granted;
        _auditLogger.LogAccessAttempt(userId, serviceName, clientIp, granted);

        return new ValueTask<AuthorizationResult>(result);
    }
}
