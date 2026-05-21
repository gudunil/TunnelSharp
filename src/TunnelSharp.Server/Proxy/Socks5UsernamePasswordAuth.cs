using System.Buffers;
using System.Text;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// SOCKS5 用户名密码认证方法实现（方法代码 0x02）。
/// </summary>
/// <remarks>
/// 实现 RFC 1929 定义的用户名密码认证协议。
/// 认证请求格式：
/// <list type="bullet">
///   <item><description>1 字节：版本号（0x01）</description></item>
///   <item><description>1 字节：用户名长度</description></item>
///   <item><description>N 字节：用户名</description></item>
///   <item><description>1 字节：密码长度</description></item>
///   <item><description>N 字节：密码</description></item>
/// </list>
/// 认证响应格式：
/// <list type="bullet">
///   <item><description>1 字节：版本号（0x01）</description></item>
///   <item><description>1 字节：状态（0x00=成功，0x01=失败）</description></item>
/// </list>
/// </remarks>
public sealed class Socks5UsernamePasswordAuth : ISocks5Authentication
{
    private readonly Func<string, string, bool> _validateCredentials;

    /// <summary>
    /// 获取认证方法代码 0x02（用户名密码认证）。
    /// </summary>
    public byte MethodCode => 0x02;

    /// <summary>
    /// 获取认证方法名称 "Username/Password Authentication"。
    /// </summary>
    public string Name => "Username/Password Authentication";

    /// <summary>
    /// 初始化 <see cref="Socks5UsernamePasswordAuth"/> 的新实例。
    /// </summary>
    /// <param name="validateCredentials">
    /// 凭证验证委托。接收用户名和密码，返回验证结果。
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="validateCredentials"/> 为 null。</exception>
    public Socks5UsernamePasswordAuth(Func<string, string, bool> validateCredentials)
    {
        _validateCredentials = validateCredentials ?? throw new ArgumentNullException(nameof(validateCredentials));
    }

    /// <summary>
    /// 执行用户名密码认证。
    /// </summary>
    /// <param name="stream">与客户端的网络流。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>认证结果，包含是否成功、用户名和错误信息。</returns>
    /// <remarks>
    /// 从流中读取用户名密码请求，验证凭证，并发送响应。
    /// 使用 <see cref="ArrayPool{T}.Shared"/> 分配缓冲区以减少 GC 压力。
    /// </remarks>
    public async ValueTask<Socks5AuthResult> AuthenticateAsync(Stream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(513);
        try
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, 513), ct);
            if (bytesRead < 2)
            {
                return Socks5AuthResult.Failed("Invalid authentication request: too short");
            }

            var version = buffer[0];
            if (version != 0x01)
            {
                return Socks5AuthResult.Failed($"Unsupported authentication version: {version}");
            }

            var usernameLen = buffer[1];
            if (bytesRead < 2 + usernameLen + 1)
            {
                return Socks5AuthResult.Failed("Invalid authentication request: username length mismatch");
            }

            var username = Encoding.UTF8.GetString(buffer, 2, usernameLen);

            var passwordLen = buffer[2 + usernameLen];
            if (bytesRead < 2 + usernameLen + 1 + passwordLen)
            {
                return Socks5AuthResult.Failed("Invalid authentication request: password length mismatch");
            }

            var password = Encoding.UTF8.GetString(buffer, 2 + usernameLen + 1, passwordLen);

            var isValid = _validateCredentials(username, password);

            var response = new byte[] { 0x01, (byte)(isValid ? 0x00 : 0x01) };
            await stream.WriteAsync(response, ct);

            return isValid
                ? Socks5AuthResult.Successful(username)
                : Socks5AuthResult.Failed("Invalid credentials");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
