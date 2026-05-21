namespace TunnelSharp.Server.Certificates;

/// <summary>
/// ACME 客户端接口，用于与 ACME 服务器（如 Let's Encrypt）交互
/// </summary>
public interface IAcmeClient
{
    /// <summary>
    /// 创建或获取 ACME 账户
    /// </summary>
    /// <param name="email">账户邮箱</param>
    /// <param name="directoryUrl">ACME 目录 URL</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>账户信息</returns>
    ValueTask<AcmeAccountInfo> CreateOrGetAccountAsync(
        string email,
        string directoryUrl,
        CancellationToken ct = default);

    /// <summary>
    /// 申请证书订单
    /// </summary>
    /// <param name="domains">域名列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>订单 ID 和需要完成的验证挑战</returns>
    ValueTask<(string OrderId, IReadOnlyList<AcmeChallenge> Challenges)> CreateOrderAsync(
        IReadOnlyList<string> domains,
        CancellationToken ct = default);

    /// <summary>
    /// 完成域名验证
    /// </summary>
    /// <param name="challenge">验证挑战</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>验证是否成功</returns>
    ValueTask<bool> CompleteChallengeAsync(
        AcmeChallenge challenge,
        CancellationToken ct = default);

    /// <summary>
    /// 检查验证状态
    /// </summary>
    /// <param name="orderId">订单 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>所有验证是否已完成</returns>
    ValueTask<bool> CheckValidationStatusAsync(
        string orderId,
        CancellationToken ct = default);

    /// <summary>
    /// 完成证书订单并获取证书
    /// </summary>
    /// <param name="orderId">订单 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>证书 PEM 和私钥 PEM</returns>
    ValueTask<(string CertificatePem, string PrivateKeyPem)?> FinalizeOrderAsync(
        string orderId,
        CancellationToken ct = default);

    /// <summary>
    /// 撤销证书
    /// </summary>
    /// <param name="certificatePem">证书 PEM</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否撤销成功</returns>
    ValueTask<bool> RevokeCertificateAsync(
        string certificatePem,
        CancellationToken ct = default);
}
