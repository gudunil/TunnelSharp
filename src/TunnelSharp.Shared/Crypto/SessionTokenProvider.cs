using System.Security.Cryptography;
using System.Text;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 会话令牌提供者，使用 HMAC-SHA256 签名
/// 令牌格式: {clientId}:{expiryEpoch}:{signature}
/// 签名密钥通过 HKDF 从服务端认证 Token 派生
/// </summary>
public sealed class SessionTokenProvider
{
    private readonly byte[] _hmacKey;
    private readonly TimeSpan _ttl;

    /// <summary>
    /// 创建会话令牌提供者
    /// </summary>
    /// <param name="serverToken">服务端认证 Token，用于通过 HKDF 派生 HMAC 密钥</param>
    /// <param name="ttl">会话令牌有效期。默认 24 小时</param>
    public SessionTokenProvider(string serverToken, TimeSpan? ttl = null)
    {
        _ttl = ttl ?? TimeSpan.FromHours(24);
        _hmacKey = DeriveKey(serverToken);
    }

    /// <summary>
    /// 为指定客户端生成签名会话令牌
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <returns>签名的会话令牌字符串</returns>
    public string GenerateToken(string clientId)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(_ttl);
        long expiryEpoch = expiresAt.ToUnixTimeSeconds();
        string payload = $"{clientId}:{expiryEpoch}";
        string signature = ComputeSignature(payload);
        return $"{payload}:{signature}";
    }

    /// <summary>
    /// 验证会话令牌的有效性，检查签名和过期时间
    /// </summary>
    /// <param name="token">待验证的会话令牌</param>
    /// <returns>验证结果</returns>
    public SessionTokenResult ValidateSessionToken(string token)
    {
        if (string.IsNullOrEmpty(token))
            return SessionTokenResult.Invalid();

        var parts = token.Split(':');
        if (parts.Length != 3)
            return SessionTokenResult.Invalid();

        string clientId = parts[0];
        if (!long.TryParse(parts[1], out long expiryEpoch))
            return SessionTokenResult.Invalid();

        string providedSignature = parts[2];
        string payload = $"{clientId}:{parts[1]}";
        string expectedSignature = ComputeSignature(payload);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(providedSignature),
                Encoding.UTF8.GetBytes(expectedSignature)))
            return SessionTokenResult.Invalid();

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiryEpoch);
        if (DateTimeOffset.UtcNow >= expiresAt)
            return SessionTokenResult.Invalid();

        return SessionTokenResult.Valid(clientId, expiresAt);
    }

    private string ComputeSignature(string payload)
    {
        byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);
        byte[] hash = HMACSHA256.HashData(_hmacKey, payloadBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static byte[] DeriveKey(string serverToken)
    {
        byte[] inputKeyMaterial = Encoding.UTF8.GetBytes(serverToken);
        byte[] salt = Encoding.UTF8.GetBytes("TunnelSharp-SessionToken-HKDF-Salt-v1");
        byte[] info = Encoding.UTF8.GetBytes("HMAC-SHA256-SessionSigning");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, inputKeyMaterial, 32, salt, info);
    }
}
