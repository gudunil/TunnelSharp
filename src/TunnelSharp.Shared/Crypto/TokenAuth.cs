using System.Security.Cryptography;
using System.Text;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// Token 认证器，使用恒定时间比较防止时序攻击
/// </summary>
public sealed class TokenAuth
{
    private readonly byte[] _validTokenBytes;

    /// <summary>
    /// 创建 Token 认证器
    /// </summary>
    /// <param name="validToken">有效的 Token 值</param>
    public TokenAuth(string validToken)
    {
        _validTokenBytes = Encoding.UTF8.GetBytes(validToken ?? string.Empty);
    }

    /// <summary>
    /// 验证提供的 Token 是否匹配
    /// 使用 CryptographicOperations.FixedTimeEquals 防止时序攻击
    /// </summary>
    /// <param name="token">待验证的 Token</param>
    /// <returns>是否匹配</returns>
    public bool Validate(string token)
    {
        var tokenBytes = Encoding.UTF8.GetBytes(token ?? string.Empty);
        if (tokenBytes.Length != _validTokenBytes.Length)
            return false;
        return CryptographicOperations.FixedTimeEquals(tokenBytes, _validTokenBytes);
    }

    /// <summary>
    /// 验证提供的 Token 字节是否匹配
    /// </summary>
    /// <param name="tokenBytes">待验证的 Token 字节</param>
    /// <returns>是否匹配</returns>
    public bool Validate(ReadOnlySpan<byte> tokenBytes)
    {
        if (tokenBytes.Length != _validTokenBytes.Length)
            return false;
        return CryptographicOperations.FixedTimeEquals(tokenBytes, _validTokenBytes);
    }
}
