namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 会话令牌验证结果，包含有效性、客户端标识和过期时间
/// </summary>
public sealed class SessionTokenResult
{
    /// <summary>令牌是否有效</summary>
    public bool IsValid { get; init; }

    /// <summary>令牌对应的客户端标识</summary>
    public string? ClientId { get; init; }

    /// <summary>令牌过期时间（UTC）</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>创建有效的验证结果</summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="expiresAt">过期时间</param>
    /// <returns>有效的 SessionTokenResult</returns>
    public static SessionTokenResult Valid(string clientId, DateTimeOffset expiresAt) => new()
    {
        IsValid = true,
        ClientId = clientId,
        ExpiresAt = expiresAt
    };

    /// <summary>创建无效的验证结果</summary>
    /// <returns>无效的 SessionTokenResult</returns>
    public static SessionTokenResult Invalid() => new()
    {
        IsValid = false
    };
}
