namespace TunnelSharp.Server.Proxy;

/// <summary>
/// 定义 SOCKS5 认证方法的接口。
/// </summary>
/// <remarks>
/// 实现此接口以支持自定义认证方法。SOCKS5 协议支持多种认证方法，
/// 包括无认证（0x00）、GSSAPI（0x01）、用户名密码（0x02）等。
/// 参考 RFC 1928 第 3 节。
/// </remarks>
public interface ISocks5Authentication
{
    /// <summary>
    /// 获取认证方法代码。
    /// </summary>
    /// <value>
    /// SOCKS5 认证方法代码。常见值：
    /// <list type="bullet">
    ///   <item><description>0x00 - 无认证</description></item>
    ///   <item><description>0x02 - 用户名密码认证（RFC 1929）</description></item>
    /// </list>
    /// </value>
    byte MethodCode { get; }

    /// <summary>
    /// 获取认证方法的名称。
    /// </summary>
    /// <value>认证方法的人类可读名称。</value>
    string Name { get; }

    /// <summary>
    /// 对客户端进行认证。
    /// </summary>
    /// <param name="stream">与客户端的网络流。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>认证结果，包含是否成功、用户名和错误信息。</returns>
    ValueTask<Socks5AuthResult> AuthenticateAsync(Stream stream, CancellationToken ct);
}

/// <summary>
/// 表示 SOCKS5 认证结果。
/// </summary>
public readonly struct Socks5AuthResult
{
    /// <summary>
    /// 获取认证是否成功。
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// 获取已认证的用户名（如果适用）。
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// 获取错误信息（如果认证失败）。
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 创建成功的认证结果。
    /// </summary>
    /// <param name="username">已认证的用户名（可选）。</param>
    /// <returns>成功的认证结果。</returns>
    public static Socks5AuthResult Successful(string? username = null) => new()
    {
        IsSuccess = true,
        Username = username
    };

    /// <summary>
    /// 创建失败的认证结果。
    /// </summary>
    /// <param name="errorMessage">错误信息。</param>
    /// <returns>失败的认证结果。</returns>
    public static Socks5AuthResult Fail(string errorMessage) => new()
    {
        IsSuccess = false,
        ErrorMessage = errorMessage
    };

    /// <summary>
    /// 创建失败的认证结果（<see cref="Fail"/> 的别名）。
    /// </summary>
    /// <param name="errorMessage">错误信息。</param>
    /// <returns>失败的认证结果。</returns>
    public static Socks5AuthResult Failed(string errorMessage) => Fail(errorMessage);
}
