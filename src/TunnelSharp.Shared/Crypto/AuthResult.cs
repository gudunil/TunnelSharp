namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 认证结果，包含授权状态、已验证的方法列表和可选的会话令牌
/// </summary>
public sealed class AuthResult
{
    /// <summary>是否授权通过</summary>
    public bool IsGranted { get; init; }

    /// <summary>已验证通过的认证方法列表</summary>
    public string[] Methods { get; init; } = [];

    /// <summary>认证成功后颁发的会话令牌</summary>
    public string? SessionToken { get; init; }

    /// <summary>认证失败时的错误信息</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>创建成功的认证结果</summary>
    /// <param name="methods">已验证的方法</param>
    /// <param name="sessionToken">会话令牌</param>
    /// <returns>成功的 AuthResult</returns>
    public static AuthResult Success(string[] methods, string? sessionToken = null) => new()
    {
        IsGranted = true,
        Methods = methods,
        SessionToken = sessionToken
    };

    /// <summary>创建失败的认证结果</summary>
    /// <param name="errorMessage">错误信息</param>
    /// <returns>失败的 AuthResult</returns>
    public static AuthResult Failure(string errorMessage) => new()
    {
        IsGranted = false,
        ErrorMessage = errorMessage
    };
}
