using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Server.Certificates;

/// <summary>
/// 证书管理器实现，提供证书的获取、存储、更新和续期功能
/// 使用内存缓存提高性能，文件持久化确保证书不丢失
/// </summary>
public sealed class CertificateManager : ICertificateManager
{
    private readonly ConcurrentDictionary<string, CertificateInfo> _cache = new();
    private readonly ILogger<CertificateManager> _logger;
    private readonly string _storagePath;
    private readonly object _fileLock = new();
    private readonly IAcmeClient? _acmeClient;
    private readonly ConcurrentDictionary<string, string> _pendingOrders = new();
    private bool _disposed;

    /// <summary>
    /// 证书变更事件
    /// </summary>
    public event Func<CertificateInfo, ValueTask>? OnCertificateAdded;

    /// <summary>
    /// 证书更新事件
    /// </summary>
    public event Func<CertificateInfo, ValueTask>? OnCertificateUpdated;

    /// <summary>
    /// 证书删除事件
    /// </summary>
    public event Func<string, ValueTask>? OnCertificateDeleted;

    /// <summary>
    /// 创建证书管理器
    /// </summary>
    /// <param name="logger">日志器</param>
    /// <param name="storagePath">证书存储路径，默认为当前目录下的 certificates 文件夹</param>
    /// <param name="acmeClient">ACME 客户端（可选）</param>
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    public CertificateManager(
        ILogger<CertificateManager> logger,
        string? storagePath = null,
        IAcmeClient? acmeClient = null)
    {
        _logger = logger;
        _storagePath = storagePath ?? Path.Combine(Directory.GetCurrentDirectory(), "certificates");
        _acmeClient = acmeClient;
        
        Directory.CreateDirectory(_storagePath);
        LoadCertificatesFromDisk();
    }

    /// <inheritdoc />
    public ValueTask<CertificateInfo?> GetCertificateAsync(string domain, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(domain);
        
        if (_cache.TryGetValue(normalizedDomain, out var info))
        {
            _logger.LogDebug("Certificate found in cache for domain: {Domain}", normalizedDomain);
            return new ValueTask<CertificateInfo?>(info);
        }

        _logger.LogDebug("Certificate not found for domain: {Domain}", normalizedDomain);
        return new ValueTask<CertificateInfo?>((CertificateInfo?)null);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    public async ValueTask SaveCertificateAsync(CertificateInfo info, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(info.Domain);
        var isNew = !_cache.ContainsKey(normalizedDomain);

        _cache[normalizedDomain] = info;
        await PersistCertificateAsync(normalizedDomain, info, ct);

        if (isNew)
        {
            _logger.LogInformation("Certificate saved for domain: {Domain}", normalizedDomain);
            if (OnCertificateAdded != null)
                await OnCertificateAdded(info);
        }
        else
        {
            _logger.LogInformation("Certificate updated for domain: {Domain}", normalizedDomain);
            if (OnCertificateUpdated != null)
                await OnCertificateUpdated(info);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteCertificateAsync(string domain, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(domain);

        if (!_cache.TryRemove(normalizedDomain, out _))
        {
            _logger.LogWarning("Certificate not found for deletion: {Domain}", normalizedDomain);
            return false;
        }

        DeleteCertificateFiles(normalizedDomain);
        _logger.LogInformation("Certificate deleted for domain: {Domain}", normalizedDomain);

        if (OnCertificateDeleted != null)
            await OnCertificateDeleted(normalizedDomain);

        return true;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<CertificateInfo>> GetAllCertificatesAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return new ValueTask<IReadOnlyList<CertificateInfo>>(_cache.Values.ToList());
    }

    /// <inheritdoc />
    public async ValueTask<CertificateRequestResult> RequestCertificateAsync(
        CertificateRequest request,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        _logger.LogInformation("Certificate request received for domains: {Domains}",
            string.Join(", ", request.Domains));

        if (_acmeClient == null)
        {
            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "ACME client not configured. Use ImportCertificateAsync for manual certificate import."
            };
        }

        try
        {
            await _acmeClient.CreateOrGetAccountAsync(request.Email, request.DirectoryUrl, ct);

            var (orderId, challenges) = await _acmeClient.CreateOrderAsync(request.Domains, ct);

            foreach (var domain in request.Domains)
            {
                _pendingOrders[NormalizeDomain(domain)] = orderId;
            }

            _logger.LogInformation("ACME order created: {OrderId}, pending challenges: {Count}", 
                orderId, challenges.Count);

            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "Please complete the ACME challenges before finalizing the order",
                PendingChallenges = challenges
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to request certificate for domains: {Domains}",
                string.Join(", ", request.Domains));

            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = $"Failed to request certificate: {ex.Message}"
            };
        }
    }

    /// <inheritdoc />
    public async ValueTask<CertificateRequestResult> RenewCertificateAsync(
        string domain,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(domain);
        var certInfo = await GetCertificateAsync(normalizedDomain, ct);

        if (certInfo == null)
        {
            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = $"Certificate not found for domain: {normalizedDomain}"
            };
        }

        if (certInfo.Source != CertificateSource.Acme)
        {
            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "Only ACME certificates can be renewed automatically"
            };
        }

        if (_acmeClient == null)
        {
            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "ACME client not configured"
            };
        }

        _logger.LogInformation("Certificate renewal requested for domain: {Domain}", normalizedDomain);

        try
        {
            var email = certInfo.AcmeAccountEmail ?? throw new InvalidOperationException("ACME account email not found");
            
            await _acmeClient.CreateOrGetAccountAsync(email, AcmeClient.LetsEncryptProductionUrl, ct);

            var (orderId, challenges) = await _acmeClient.CreateOrderAsync(new[] { normalizedDomain }, ct);

            _pendingOrders[normalizedDomain] = orderId;

            _logger.LogInformation("Renewal order created: {OrderId}, pending challenges: {Count}", 
                orderId, challenges.Count);

            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "Please complete the ACME challenges before finalizing the renewal",
                PendingChallenges = challenges
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to renew certificate for domain: {Domain}", normalizedDomain);

            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = $"Failed to renew certificate: {ex.Message}"
            };
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> NeedsRenewalAsync(string domain, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var certInfo = await GetCertificateAsync(domain, ct);
        if (certInfo == null)
            return false;

        return certInfo.IsExpiringSoon(30) && certInfo.AutoRenew;
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    public async ValueTask<CertificateInfo> ImportCertificateAsync(
        string domain,
        string certificatePem,
        string privateKeyPem,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(domain);

        var certificate = X509Certificate2.CreateFromPem(certificatePem, privateKeyPem);

        var info = new CertificateInfo
        {
            Domain = normalizedDomain,
            Certificate = certificate,
            NotAfter = certificate.NotAfter,
            IssuedAt = certificate.NotBefore,
            Source = CertificateSource.Manual,
            AutoRenew = false
        };

        await SaveCertificateAsync(info, ct);

        _logger.LogInformation("Certificate imported for domain: {Domain}", normalizedDomain);
        return info;
    }

    /// <inheritdoc />
    public async ValueTask<(string CertificatePem, string PrivateKeyPem)?> ExportCertificateAsync(
        string domain,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(domain);
        var certInfo = await GetCertificateAsync(normalizedDomain, ct);

        if (certInfo == null)
            return null;

        var certPem = certInfo.Certificate.ExportCertificatePem();
        
        var privateKey = certInfo.Certificate.GetECDsaPrivateKey() ?? 
                         certInfo.Certificate.GetRSAPrivateKey() as AsymmetricAlgorithm;
        
        if (privateKey == null)
        {
            _logger.LogWarning("No private key found for certificate: {Domain}", normalizedDomain);
            return null;
        }

        var keyPem = privateKey.ExportPkcs8PrivateKeyPem();

        return (certPem, keyPem);
    }

    /// <inheritdoc />
    public ValueTask<CertificateInfo> CreateSelfSignedCertificateAsync(
        string domain,
        int validityDays = 365,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException(
            "Self-signed certificate creation is not available in .NET 10 preview. " +
            "Please use ImportCertificateAsync to import an existing certificate, " +
            "or implement certificate creation using a third-party library like BouncyCastle.");
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CertificateInfo>> GetExpiringCertificatesAsync(
        int daysBeforeExpiry = 30,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var allCerts = await GetAllCertificatesAsync(ct);
        return allCerts
            .Where(c => c.IsExpiringSoon(daysBeforeExpiry) && c.AutoRenew)
            .ToList();
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    public async ValueTask<CertificateRequestResult> FinalizeOrderAsync(
        string domain,
        IReadOnlyList<AcmeChallenge> challenges,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var normalizedDomain = NormalizeDomain(domain);

        if (_acmeClient == null)
        {
            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "ACME client not configured"
            };
        }

        if (!_pendingOrders.TryGetValue(normalizedDomain, out var orderId))
        {
            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = "No pending order found for domain"
            };
        }

        _logger.LogInformation("Finalizing order for domain: {Domain}", normalizedDomain);

        try
        {
            foreach (var challenge in challenges)
            {
                var completed = await _acmeClient.CompleteChallengeAsync(challenge, ct);
                if (!completed)
                {
                    return new CertificateRequestResult
                    {
                        Success = false,
                        ErrorMessage = $"Failed to complete challenge for domain: {challenge.Domain}"
                    };
                }
            }

            var validationCompleted = await _acmeClient.CheckValidationStatusAsync(orderId, ct);
            if (!validationCompleted)
            {
                return new CertificateRequestResult
                {
                    Success = false,
                    ErrorMessage = "Order validation not completed"
                };
            }

            var certData = await _acmeClient.FinalizeOrderAsync(orderId, ct);
            if (certData == null)
            {
                return new CertificateRequestResult
                {
                    Success = false,
                    ErrorMessage = "Failed to obtain certificate from ACME server"
                };
            }

            var (certPem, keyPem) = certData.Value;
            var certInfo = await ImportCertificateAsync(normalizedDomain, certPem, keyPem, ct);

            var updatedInfo = new CertificateInfo
            {
                Domain = certInfo.Domain,
                Certificate = certInfo.Certificate,
                NotAfter = certInfo.NotAfter,
                IssuedAt = certInfo.IssuedAt,
                Source = CertificateSource.Acme,
                AutoRenew = true,
                AcmeAccountEmail = challenges.FirstOrDefault()?.Domain
            };

            await SaveCertificateAsync(updatedInfo, ct);
            _pendingOrders.TryRemove(normalizedDomain, out _);

            _logger.LogInformation("Certificate obtained successfully for domain: {Domain}", normalizedDomain);

            return new CertificateRequestResult
            {
                Success = true,
                CertificateInfo = updatedInfo
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to finalize order for domain: {Domain}", normalizedDomain);

            return new CertificateRequestResult
            {
                Success = false,
                ErrorMessage = $"Failed to finalize order: {ex.Message}"
            };
        }
    }

    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    private void LoadCertificatesFromDisk()
    {
        _logger.LogInformation("Loading certificates from disk: {Path}", _storagePath);

        if (!Directory.Exists(_storagePath))
            return;

        foreach (var certDir in Directory.GetDirectories(_storagePath))
        {
            try
            {
                var domain = Path.GetFileName(certDir);
                var certFile = Path.Combine(certDir, "cert.pem");
                var keyFile = Path.Combine(certDir, "key.pem");
                var metaFile = Path.Combine(certDir, "meta.json");

                if (!File.Exists(certFile) || !File.Exists(keyFile))
                    continue;

                var certPem = File.ReadAllText(certFile);
                var keyPem = File.ReadAllText(keyFile);
                var certificate = X509Certificate2.CreateFromPem(certPem, keyPem);

                CertificateInfo info;
                if (File.Exists(metaFile))
                {
                    var metaJson = File.ReadAllText(metaFile);
                    var meta = JsonSerializer.Deserialize<CertificateMetadata>(metaJson);
                    if (meta != null)
                    {
                        info = new CertificateInfo
                        {
                            Domain = domain,
                            Certificate = certificate,
                            NotAfter = certificate.NotAfter,
                            IssuedAt = certificate.NotBefore,
                            Source = meta.Source,
                            AutoRenew = meta.AutoRenew,
                            AcmeAccountEmail = meta.AcmeAccountEmail,
                            Metadata = meta.Metadata ?? new Dictionary<string, string>()
                        };
                    }
                    else
                    {
                        info = new CertificateInfo
                        {
                            Domain = domain,
                            Certificate = certificate,
                            NotAfter = certificate.NotAfter,
                            IssuedAt = certificate.NotBefore
                        };
                    }
                }
                else
                {
                    info = new CertificateInfo
                    {
                        Domain = domain,
                        Certificate = certificate,
                        NotAfter = certificate.NotAfter,
                        IssuedAt = certificate.NotBefore
                    };
                }

                _cache[domain] = info;
                _logger.LogDebug("Certificate loaded for domain: {Domain}", domain);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load certificate from: {Path}", certDir);
            }
        }

        _logger.LogInformation("Loaded {Count} certificates from disk", _cache.Count);
    }

    [RequiresUnreferencedCode("Uses JSON serialization which is not trim-compatible.")]
    private async Task PersistCertificateAsync(string domain, CertificateInfo info, CancellationToken ct)
    {
        var certDir = Path.Combine(_storagePath, domain);
        Directory.CreateDirectory(certDir);

        var certFile = Path.Combine(certDir, "cert.pem");
        var keyFile = Path.Combine(certDir, "key.pem");
        var metaFile = Path.Combine(certDir, "meta.json");

        lock (_fileLock)
        {
            var certPem = info.Certificate.ExportCertificatePem();
            File.WriteAllText(certFile, certPem);

            var privateKey = info.Certificate.GetECDsaPrivateKey() ??
                             info.Certificate.GetRSAPrivateKey() as AsymmetricAlgorithm;

            if (privateKey != null)
            {
                var keyPem = privateKey.ExportPkcs8PrivateKeyPem();
                File.WriteAllText(keyFile, keyPem);
            }

            var meta = new CertificateMetadata
            {
                Source = info.Source,
                AutoRenew = info.AutoRenew,
                AcmeAccountEmail = info.AcmeAccountEmail,
                Metadata = info.Metadata
            };

            var metaJson = JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(metaFile, metaJson);
        }

        await Task.CompletedTask;
    }

    private void DeleteCertificateFiles(string domain)
    {
        var certDir = Path.Combine(_storagePath, domain);

        lock (_fileLock)
        {
            if (Directory.Exists(certDir))
            {
                Directory.Delete(certDir, recursive: true);
            }
        }
    }

    private static string NormalizeDomain(string domain)
    {
        return domain.ToLowerInvariant().Trim();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var cert in _cache.Values)
        {
            cert.Certificate.Dispose();
        }
        _cache.Clear();
    }

    private sealed class CertificateMetadata
    {
        public CertificateSource Source { get; set; }
        public bool AutoRenew { get; set; }
        public string? AcmeAccountEmail { get; set; }
        public Dictionary<string, string>? Metadata { get; set; }
    }
}
