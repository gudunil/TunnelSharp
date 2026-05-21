using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// TLS 辅助工具，提供 SslStream 配置和证书验证
/// </summary>
public sealed class TlsHelper
{
    /// <summary>
    /// 默认 TLS 协议版本（TLS 1.2 + TLS 1.3）
    /// </summary>
    public static SslProtocols DefaultProtocols => SslProtocols.Tls13 | SslProtocols.Tls12;

    /// <summary>
    /// 创建服务端 SSL 认证选项
    /// </summary>
    /// <param name="certificate">服务端证书</param>
    /// <param name="clientCertificateRequired">是否要求客户端证书</param>
    /// <returns>SSL 服务端认证选项</returns>
    public static SslServerAuthenticationOptions CreateServerOptions(
        X509Certificate2 certificate,
        bool clientCertificateRequired = false)
    {
        return new SslServerAuthenticationOptions
        {
            ServerCertificate = certificate,
            ClientCertificateRequired = clientCertificateRequired,
            EnabledSslProtocols = DefaultProtocols,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        };
    }

    /// <summary>
    /// 创建客户端 SSL 认证选项
    /// </summary>
    /// <param name="targetHost">目标主机名</param>
    /// <param name="insecure">是否跳过证书验证（仅用于测试）</param>
    /// <param name="clientCertificate">客户端证书（可选）</param>
    /// <returns>SSL 客户端认证选项</returns>
    public static SslClientAuthenticationOptions CreateClientOptions(
        string targetHost,
        bool insecure = false,
        X509Certificate2? clientCertificate = null)
    {
        return new SslClientAuthenticationOptions
        {
            TargetHost = targetHost,
            EnabledSslProtocols = DefaultProtocols,
            ClientCertificates = clientCertificate != null
                ? new X509Certificate2Collection(clientCertificate)
                : null,
            RemoteCertificateValidationCallback = insecure
                ? DangerousValidateServerCertificate
                : ValidateServerCertificate
        };
    }

    /// <summary>
    /// 安全的服务端证书验证回调
    /// 仅当无任何策略错误时通过验证
    /// </summary>
    /// <param name="sender">发送方</param>
    /// <param name="certificate">证书</param>
    /// <param name="chain">证书链</param>
    /// <param name="sslPolicyErrors">SSL 策略错误</param>
    /// <returns>是否验证通过</returns>
    public static bool ValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        return sslPolicyErrors == SslPolicyErrors.None;
    }

    /// <summary>
    /// 危险的证书验证回调（跳过所有验证，仅用于测试）
    /// </summary>
    /// <param name="sender">发送方</param>
    /// <param name="certificate">证书</param>
    /// <param name="chain">证书链</param>
    /// <param name="sslPolicyErrors">SSL 策略错误</param>
    /// <returns>始终返回 true</returns>
    public static bool DangerousValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        return true;
    }
}
