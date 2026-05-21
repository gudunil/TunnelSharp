using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Server.Certificates;

/// <summary>
/// 证书自动续期后台服务
/// 定期检查证书过期时间，在证书即将过期时自动续期
/// </summary>
public sealed class CertificateRenewalService : BackgroundService
{
    private readonly ICertificateManager _certificateManager;
    private readonly ILogger<CertificateRenewalService> _logger;
    private readonly TimeSpan _checkInterval;
    private readonly int _renewalDaysBeforeExpiry;

    /// <summary>
    /// 证书续期事件
    /// </summary>
    public event Func<string, CertificateRequestResult, ValueTask>? OnCertificateRenewed;

    /// <summary>
    /// 创建证书续期服务
    /// </summary>
    /// <param name="certificateManager">证书管理器</param>
    /// <param name="logger">日志器</param>
    /// <param name="checkInterval">检查间隔，默认 24 小时</param>
    /// <param name="renewalDaysBeforeExpiry">过期前多少天续期，默认 30 天</param>
    public CertificateRenewalService(
        ICertificateManager certificateManager,
        ILogger<CertificateRenewalService> logger,
        TimeSpan? checkInterval = null,
        int renewalDaysBeforeExpiry = 30)
    {
        _certificateManager = certificateManager;
        _logger = logger;
        _checkInterval = checkInterval ?? TimeSpan.FromHours(24);
        _renewalDaysBeforeExpiry = renewalDaysBeforeExpiry;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Certificate renewal service started. Check interval: {CheckInterval}, Renewal days: {RenewalDays}",
            _checkInterval, _renewalDaysBeforeExpiry);

        using var timer = new PeriodicTimer(_checkInterval);

        try
        {
            await CheckAndRenewCertificatesAsync(stoppingToken);

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await CheckAndRenewCertificatesAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Certificate renewal service stopped");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Certificate renewal service encountered an error");
        }
    }

    private async Task CheckAndRenewCertificatesAsync(CancellationToken ct)
    {
        _logger.LogDebug("Checking certificates for renewal");

        try
        {
            var expiringCerts = await _certificateManager.GetExpiringCertificatesAsync(
                _renewalDaysBeforeExpiry, ct);

            if (expiringCerts.Count == 0)
            {
                _logger.LogDebug("No certificates need renewal");
                return;
            }

            _logger.LogInformation("Found {Count} certificates that need renewal", expiringCerts.Count);

            foreach (var cert in expiringCerts)
            {
                if (ct.IsCancellationRequested)
                    break;

                await RenewCertificateAsync(cert, ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking certificates for renewal");
        }
    }

    private async Task RenewCertificateAsync(CertificateInfo cert, CancellationToken ct)
    {
        _logger.LogInformation(
            "Attempting to renew certificate for domain: {Domain}, expires at: {ExpiryDate}",
            cert.Domain, cert.NotAfter);

        try
        {
            var result = await _certificateManager.RenewCertificateAsync(cert.Domain, ct);

            if (result.Success)
            {
                _logger.LogInformation("Certificate renewed successfully for domain: {Domain}", cert.Domain);

                if (OnCertificateRenewed != null)
                    await OnCertificateRenewed(cert.Domain, result);
            }
            else if (result.PendingChallenges != null && result.PendingChallenges.Count > 0)
            {
                _logger.LogWarning(
                    "Certificate renewal requires manual challenge completion for domain: {Domain}. " +
                    "Challenges: {ChallengeCount}",
                    cert.Domain, result.PendingChallenges.Count);

                foreach (var challenge in result.PendingChallenges)
                {
                    _logger.LogInformation(
                        "Challenge for {Domain}: Type={Type}, Token={Token}, Path={HttpPath}",
                        challenge.Domain, challenge.Type, challenge.Token, challenge.HttpPath);
                }
            }
            else
            {
                _logger.LogError(
                    "Failed to renew certificate for domain: {Domain}. Error: {Error}",
                    cert.Domain, result.ErrorMessage);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error renewing certificate for domain: {Domain}", cert.Domain);
        }
    }
}
