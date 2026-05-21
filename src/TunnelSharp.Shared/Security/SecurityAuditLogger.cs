using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Security;

/// <summary>
/// 安全审计日志记录器，记录零信任架构下的访问审计事件
/// 使用结构化日志确保可查询性，日志中绝不包含敏感数据（Token、密码、密钥）
/// 客户端标识使用 SHA256 哈希脱敏
/// </summary>
public sealed class SecurityAuditLogger
{
    private readonly ILogger _logger;

    /// <summary>
    /// 创建安全审计日志记录器
    /// </summary>
    /// <param name="logger">Microsoft.Extensions.Logging 日志记录器</param>
    public SecurityAuditLogger(ILogger<SecurityAuditLogger> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 记录访问尝试事件
    /// </summary>
    /// <param name="userId">用户标识（脱敏后记录）</param>
    /// <param name="serviceName">目标服务名称</param>
    /// <param name="clientIp">客户端 IP 地址</param>
    /// <param name="granted">是否授权通过</param>
    public void LogAccessAttempt(string userId, string serviceName, string clientIp, bool granted)
    {
        string hashedUser = SecurityLogHelper.HashClientId(userId);

        if (granted)
        {
            _logger.LogInformation(
                "AccessGranted: User={HashedUser}, Service={ServiceName}, ClientIp={ClientIp}",
                hashedUser, serviceName, clientIp);
        }
        else
        {
            _logger.LogWarning(
                "AccessDenied: User={HashedUser}, Service={ServiceName}, ClientIp={ClientIp}",
                hashedUser, serviceName, clientIp);
        }
    }

    /// <summary>
    /// 记录服务注册事件
    /// </summary>
    /// <param name="clientId">注册服务的客户端标识（脱敏后记录）</param>
    /// <param name="serviceName">注册的服务名称</param>
    public void LogServiceRegistration(string clientId, string serviceName)
    {
        string hashedClient = SecurityLogHelper.HashClientId(clientId);
        _logger.LogInformation(
            "ServiceRegistered: Client={HashedClient}, Service={ServiceName}",
            hashedClient, serviceName);
    }

    /// <summary>
    /// 记录服务注销事件
    /// </summary>
    /// <param name="clientId">注销服务的客户端标识（脱敏后记录）</param>
    /// <param name="serviceName">注销的服务名称</param>
    public void LogServiceUnregistration(string clientId, string serviceName)
    {
        string hashedClient = SecurityLogHelper.HashClientId(clientId);
        _logger.LogInformation(
            "ServiceUnregistered: Client={HashedClient}, Service={ServiceName}",
            hashedClient, serviceName);
    }
}
