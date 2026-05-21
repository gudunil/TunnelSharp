using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography.X509Certificates;

namespace TunnelSharp.Server.Certificates;

/// <summary>
/// 证书信息，包含证书元数据
/// </summary>
public sealed class CertificateInfo
{
    /// <summary>
    /// 域名
    /// </summary>
    public required string Domain { get; init; }

    /// <summary>
    /// X.509 证书
    /// </summary>
    public required X509Certificate2 Certificate { get; init; }

    /// <summary>
    /// 证书颁发时间
    /// </summary>
    public DateTime IssuedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 证书过期时间
    /// </summary>
    public DateTime NotAfter { get; init; }

    /// <summary>
    /// 证书是否自动续期
    /// </summary>
    public bool AutoRenew { get; set; } = true;

    /// <summary>
    /// 证书来源
    /// </summary>
    public CertificateSource Source { get; init; } = CertificateSource.Manual;

    /// <summary>
    /// ACME 账户邮箱（如果证书通过 ACME 获取）
    /// </summary>
    public string? AcmeAccountEmail { get; init; }

    /// <summary>
    /// 附加元数据
    /// </summary>
    public Dictionary<string, string> Metadata { get; init; } = new();

    /// <summary>
    /// 检查证书是否即将过期（默认 30 天内）
    /// </summary>
    /// <param name="daysBeforeExpiry">过期前多少天视为即将过期</param>
    /// <returns>是否即将过期</returns>
    public bool IsExpiringSoon(int daysBeforeExpiry = 30)
    {
        return NotAfter <= DateTime.UtcNow.AddDays(daysBeforeExpiry);
    }

    /// <summary>
    /// 检查证书是否已过期
    /// </summary>
    /// <returns>是否已过期</returns>
    public bool IsExpired()
    {
        return NotAfter <= DateTime.UtcNow;
    }
}

/// <summary>
/// 证书来源
/// </summary>
public enum CertificateSource
{
    /// <summary>
    /// 手动导入
    /// </summary>
    Manual,

    /// <summary>
    /// ACME 自动申请（Let's Encrypt 等）
    /// </summary>
    Acme,

    /// <summary>
    /// 自签名证书
    /// </summary>
    SelfSigned
}

/// <summary>
/// ACME 挑战类型
/// </summary>
public enum AcmeChallengeType
{
    /// <summary>
    /// HTTP-01 验证（需要在 /.well-known/acme-challenge/ 路径下提供验证文件）
    /// </summary>
    Http01,

    /// <summary>
    /// DNS-01 验证（需要添加 DNS TXT 记录）
    /// </summary>
    Dns01
}

/// <summary>
/// ACME 账户信息
/// </summary>
public sealed class AcmeAccountInfo
{
    /// <summary>
    /// 账户邮箱
    /// </summary>
    public required string Email { get; init; }

    /// <summary>
    /// ACME 服务地址
    /// </summary>
    public required string DirectoryUrl { get; init; }

    /// <summary>
    /// 账户私钥（PEM 格式）
    /// </summary>
    public string? AccountKeyPem { get; init; }

    /// <summary>
    /// 账户 ID
    /// </summary>
    public string? AccountId { get; init; }

    /// <summary>
    /// 账户创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// 证书申请请求
/// </summary>
public sealed class CertificateRequest
{
    /// <summary>
    /// 域名列表（支持通配符，如 *.example.com）
    /// </summary>
    public required IReadOnlyList<string> Domains { get; init; }

    /// <summary>
    /// ACME 账户邮箱
    /// </summary>
    public required string Email { get; init; }

    /// <summary>
    /// 挑战类型
    /// </summary>
    public AcmeChallengeType ChallengeType { get; init; } = AcmeChallengeType.Http01;

    /// <summary>
    /// 是否自动续期
    /// </summary>
    public bool AutoRenew { get; init; } = true;

    /// <summary>
    /// ACME 服务地址（默认 Let's Encrypt 生产环境）
    /// </summary>
    public string DirectoryUrl { get; init; } = "https://acme-v02.api.letsencrypt.org/directory";

    /// <summary>
    /// DNS 提供商配置（用于 DNS-01 验证）
    /// </summary>
    public Dictionary<string, string>? DnsProviderConfig { get; init; }
}

/// <summary>
/// 证书申请结果
/// </summary>
public sealed class CertificateRequestResult
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Success { get; init; }

    /// <summary>
    /// 证书信息（成功时）
    /// </summary>
    public CertificateInfo? CertificateInfo { get; init; }

    /// <summary>
    /// 错误信息（失败时）
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 需要执行的验证操作（如 HTTP-01 需要提供的验证文件路径和内容）
    /// </summary>
    public IReadOnlyList<AcmeChallenge>? PendingChallenges { get; init; }
}

/// <summary>
/// ACME 挑战信息
/// </summary>
public sealed class AcmeChallenge
{
    /// <summary>
    /// 域名
    /// </summary>
    public required string Domain { get; init; }

    /// <summary>
    /// 挑战类型
    /// </summary>
    public required AcmeChallengeType Type { get; init; }

    /// <summary>
    /// 挑战 Token
    /// </summary>
    public required string Token { get; init; }

    /// <summary>
    /// 验证内容（HTTP-01 为文件内容，DNS-01 为 TXT 记录值）
    /// </summary>
    public required string Content { get; init; }

    /// <summary>
    /// 验证路径（仅 HTTP-01）
    /// </summary>
    public string? HttpPath { get; init; }

    /// <summary>
    /// DNS 记录名称（仅 DNS-01）
    /// </summary>
    public string? DnsRecordName { get; init; }
}

/// <summary>
/// 证书管理器接口，负责证书的获取、存储、更新和续期
/// </summary>
public interface ICertificateManager
{
    /// <summary>
    /// 获取指定域名的证书
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>证书信息，不存在则返回 null</returns>
    ValueTask<CertificateInfo?> GetCertificateAsync(string domain, CancellationToken ct = default);

    /// <summary>
    /// 保存证书
    /// </summary>
    /// <param name="info">证书信息</param>
    /// <param name="ct">取消令牌</param>
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    ValueTask SaveCertificateAsync(CertificateInfo info, CancellationToken ct = default);

    /// <summary>
    /// 删除证书
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否删除成功</returns>
    ValueTask<bool> DeleteCertificateAsync(string domain, CancellationToken ct = default);

    /// <summary>
    /// 获取所有证书
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>证书列表</returns>
    ValueTask<IReadOnlyList<CertificateInfo>> GetAllCertificatesAsync(CancellationToken ct = default);

    /// <summary>
    /// 申请证书
    /// </summary>
    /// <param name="request">证书申请请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>申请结果</returns>
    ValueTask<CertificateRequestResult> RequestCertificateAsync(CertificateRequest request, CancellationToken ct = default);

    /// <summary>
    /// 续期证书
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>续期结果</returns>
    ValueTask<CertificateRequestResult> RenewCertificateAsync(string domain, CancellationToken ct = default);

    /// <summary>
    /// 检查证书是否需要续期
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否需要续期</returns>
    ValueTask<bool> NeedsRenewalAsync(string domain, CancellationToken ct = default);

    /// <summary>
    /// 导入证书
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="certificatePem">证书 PEM 格式</param>
    /// <param name="privateKeyPem">私钥 PEM 格式</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>导入的证书信息</returns>
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    ValueTask<CertificateInfo> ImportCertificateAsync(
        string domain,
        string certificatePem,
        string privateKeyPem,
        CancellationToken ct = default);

    /// <summary>
    /// 导出证书
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>证书和私钥的 PEM 格式</returns>
    ValueTask<(string CertificatePem, string PrivateKeyPem)?> ExportCertificateAsync(
        string domain,
        CancellationToken ct = default);

    /// <summary>
    /// 创建自签名证书（用于测试或开发环境）
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="validityDays">有效期（天）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>证书信息</returns>
    ValueTask<CertificateInfo> CreateSelfSignedCertificateAsync(
        string domain,
        int validityDays = 365,
        CancellationToken ct = default);

    /// <summary>
    /// 获取即将过期的证书列表
    /// </summary>
    /// <param name="daysBeforeExpiry">过期前多少天</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>证书列表</returns>
    ValueTask<IReadOnlyList<CertificateInfo>> GetExpiringCertificatesAsync(
        int daysBeforeExpiry = 30,
        CancellationToken ct = default);

    /// <summary>
    /// 完成 ACME 订单并获取证书
    /// </summary>
    /// <param name="domain">域名</param>
    /// <param name="challenges">已完成的验证挑战</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>申请结果</returns>
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    ValueTask<CertificateRequestResult> FinalizeOrderAsync(
        string domain,
        IReadOnlyList<AcmeChallenge> challenges,
        CancellationToken ct = default);

    /// <summary>
    /// 证书变更事件
    /// </summary>
    event Func<CertificateInfo, ValueTask>? OnCertificateAdded;

    /// <summary>
    /// 证书更新事件
    /// </summary>
    event Func<CertificateInfo, ValueTask>? OnCertificateUpdated;

    /// <summary>
    /// 证书删除事件
    /// </summary>
    event Func<string, ValueTask>? OnCertificateDeleted;
}
