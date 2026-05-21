namespace TunnelSharp.Shared.Configuration;

/// <summary>
/// 证书配置模型
/// </summary>
/// <remarks>
/// 配置 HTTPS 代理的证书管理选项，包括证书路径、ACME 自动申请等。
/// </remarks>
public sealed class CertificateConfig
{
    /// <summary>
    /// 证书存储目录路径
    /// </summary>
    /// <remarks>
    /// 默认值：<c>./certs</c><br/>
    /// 用于存储证书文件和私钥文件的目录路径。
    /// </remarks>
    public string StoragePath { get; set; } = "./certs";

    /// <summary>
    /// 是否启用 ACME 自动证书申请
    /// </summary>
    /// <remarks>
    /// 默认值：<c>true</c><br/>
    /// 启用后将自动向 Let's Encrypt 申请证书。
    /// </remarks>
    public bool EnableAcme { get; set; } = true;

    /// <summary>
    /// ACME 服务器地址
    /// </summary>
    /// <remarks>
    /// 默认值：Let's Encrypt 生产环境<br/>
    /// 测试时可使用：<c>https://acme-staging-v02.api.letsencrypt.org/directory</c>
    /// </remarks>
    public string AcmeServerUrl { get; set; } = "https://acme-v02.api.letsencrypt.org/directory";

    /// <summary>
    /// ACME 账户邮箱地址
    /// </summary>
    /// <remarks>
    /// 用于 Let's Encrypt 账户注册和证书到期提醒。
    /// </remarks>
    public string AcmeEmail { get; set; } = string.Empty;

    /// <summary>
    /// ACME 域名验证方式
    /// </summary>
    /// <remarks>
    /// 默认值：<c>Http01</c><br/>
    /// 可选值：<c>Http01</c>（HTTP 验证）、<c>Dns01</c>（DNS 验证）
    /// </remarks>
    public AcmeChallengeType AcmeChallengeType { get; set; } = AcmeChallengeType.Http01;

    /// <summary>
    /// 证书自动续期提前天数
    /// </summary>
    /// <remarks>
    /// 默认值：<c>30</c> 天<br/>
    /// 当证书剩余有效期少于此天数时，自动触发续期。
    /// </remarks>
    public int RenewalDaysBeforeExpiry { get; set; } = 30;

    /// <summary>
    /// 证书续期检查间隔（小时）
    /// </summary>
    /// <remarks>
    /// 默认值：<c>24</c> 小时<br/>
    /// 后台服务定期检查证书过期时间的间隔。
    /// </remarks>
    public int RenewalCheckIntervalHours { get; set; } = 24;

    /// <summary>
    /// 默认证书路径（用于未配置 SNI 的请求）
    /// </summary>
    /// <remarks>
    /// PEM 格式证书文件路径。
    /// </remarks>
    public string? DefaultCertificatePath { get; set; }

    /// <summary>
    /// 默认私钥路径（用于未配置 SNI 的请求）
    /// </summary>
    /// <remarks>
    /// PEM 格式私钥文件路径。
    /// </remarks>
    public string? DefaultKeyPath { get; set; }

    /// <summary>
    /// 是否启用证书缓存
    /// </summary>
    /// <remarks>
    /// 默认值：<c>true</c><br/>
    /// 启用后将在内存中缓存证书，提高性能。
    /// </remarks>
    public bool EnableCache { get; set; } = true;

    /// <summary>
    /// 证书缓存过期时间（分钟）
    /// </summary>
    /// <remarks>
    /// 默认值：<c>60</c> 分钟<br/>
    /// 内存中证书缓存的有效时间。
    /// </remarks>
    public int CacheExpirationMinutes { get; set; } = 60;
}

/// <summary>
/// ACME 域名验证方式
/// </summary>
public enum AcmeChallengeType
{
    /// <summary>
    /// HTTP-01 验证
    /// </summary>
    /// <remarks>
    /// 通过 HTTP 请求验证域名所有权，需要在 <c>/.well-known/acme-challenge/</c> 路径下放置验证文件。
    /// 适用于大多数场景，但需要服务器可从公网访问。
    /// </remarks>
    Http01,

    /// <summary>
    /// DNS-01 验证
    /// </summary>
    /// <remarks>
    /// 通过 DNS TXT 记录验证域名所有权，适用于内网服务器或无法从公网访问的场景。
    /// 需要配置 DNS 服务商 API 凭证。
    /// </remarks>
    Dns01
}
