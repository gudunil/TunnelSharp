using System.Security.Cryptography;
using System.Text;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 安全日志辅助类，确保日志中不包含敏感数据（Token、密码、密钥）
/// 客户端标识在日志中使用 SHA256 哈希后的前 8 位十六进制表示
/// </summary>
public static class SecurityLogHelper
{
    private static readonly int HashPrefixLength = 8;

    /// <summary>
    /// 格式化认证失败日志，不包含任何敏感凭据
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="failureType">失败类型（如 token_invalid、password_invalid、dual_failed）</param>
    /// <returns>脱敏后的日志字符串</returns>
    public static string FormatAuthFailure(string clientId, string failureType)
    {
        string hashedId = HashClientId(clientId);
        return $"AuthFailure: client={hashedId}, type={failureType}, time={DateTimeOffset.UtcNow:O}";
    }

    /// <summary>
    /// 格式化认证成功日志，不包含任何敏感凭据
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="methods">已验证的方法列表</param>
    /// <returns>脱敏后的日志字符串</returns>
    public static string FormatAuthSuccess(string clientId, string[] methods)
    {
        string hashedId = HashClientId(clientId);
        string methodList = string.Join(",", methods);
        return $"AuthSuccess: client={hashedId}, methods={methodList}, time={DateTimeOffset.UtcNow:O}";
    }

    /// <summary>
    /// 格式化账户锁定日志
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="failureCount">连续失败次数</param>
    /// <returns>脱敏后的日志字符串</returns>
    public static string FormatAccountLocked(string clientId, int failureCount)
    {
        string hashedId = HashClientId(clientId);
        return $"AccountLocked: client={hashedId}, failures={failureCount}, time={DateTimeOffset.UtcNow:O}";
    }

    /// <summary>
    /// 对客户端标识进行单向哈希，用于日志脱敏
    /// 返回 SHA256 哈希的前 8 位十六进制字符
    /// </summary>
    /// <param name="clientId">原始客户端标识</param>
    /// <returns>哈希后的客户端标识前缀</returns>
    public static string HashClientId(string clientId)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(clientId);
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).AsSpan(0, HashPrefixLength).ToString().ToLowerInvariant();
    }
}
