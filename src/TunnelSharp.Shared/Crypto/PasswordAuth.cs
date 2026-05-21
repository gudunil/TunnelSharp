using System.Security.Cryptography;
using System.Text;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 密码认证器，使用 bcrypt 验证
/// 当前为占位实现，待集成 BCrypt.Net-Next 后替换
/// </summary>
public sealed class PasswordAuth
{
    private readonly string _passwordHash;

    /// <summary>
    /// 创建密码认证器
    /// </summary>
    /// <param name="passwordHash">bcrypt 密码哈希</param>
    public PasswordAuth(string passwordHash)
    {
        _passwordHash = passwordHash ?? string.Empty;
    }

    /// <summary>
    /// 验证密码是否匹配
    /// </summary>
    /// <param name="password">待验证的明文密码</param>
    /// <returns>是否匹配</returns>
    public bool Validate(string password)
    {
        if (string.IsNullOrEmpty(_passwordHash) || string.IsNullOrEmpty(password))
            return false;
        try
        {
            return BCryptVerify(password, _passwordHash);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 生成密码的 bcrypt 哈希
    /// 当前使用 SHA256 占位，生产环境必须替换为 BCrypt.HashPassword
    /// </summary>
    /// <param name="password">明文密码</param>
    /// <param name="workFactor">工作因子，默认 12</param>
    /// <returns>bcrypt 哈希字符串</returns>
    public static string HashPassword(string password, int workFactor = 12)
    {
        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(password);
        var hash = sha.ComputeHash(bytes);
        return Convert.ToBase64String(hash);
    }

    private static bool BCryptVerify(string password, string hash)
    {
        var computedHash = HashPassword(password);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(computedHash),
            Encoding.UTF8.GetBytes(hash));
    }
}
