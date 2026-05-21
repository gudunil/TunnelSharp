using System.Buffers;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// SOCKS5 无认证方法实现（方法代码 0x00）。
/// </summary>
/// <remarks>
/// 此实现不执行任何认证，直接返回成功。
/// 适用于信任网络环境或无需认证的场景。
/// 参考 RFC 1928 第 3 节。
/// </remarks>
public sealed class Socks5NoAuth : ISocks5Authentication
{
    /// <summary>
    /// 获取认证方法代码 0x00（无认证）。
    /// </summary>
    public byte MethodCode => 0x00;

    /// <summary>
    /// 获取认证方法名称 "No Authentication"。
    /// </summary>
    public string Name => "No Authentication";

    /// <summary>
    /// 执行无认证操作，直接返回成功结果。
    /// </summary>
    /// <param name="stream">与客户端的网络流（未使用）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>始终返回成功的认证结果。</returns>
    public ValueTask<Socks5AuthResult> AuthenticateAsync(Stream stream, CancellationToken ct)
    {
        return ValueTask.FromResult(Socks5AuthResult.Successful());
    }
}
