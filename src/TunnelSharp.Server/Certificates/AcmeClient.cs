using Microsoft.Extensions.Logging;

namespace TunnelSharp.Server.Certificates;

/// <summary>
/// ACME 客户端实现占位符
/// 实际实现需要根据具体的 ACME 库来完成
/// </summary>
public sealed class AcmeClient : IAcmeClient, IDisposable
{
    private readonly ILogger<AcmeClient> _logger;
    private bool _disposed;

    /// <summary>
    /// Let's Encrypt 生产环境 ACME 目录 URL
    /// </summary>
    public const string LetsEncryptProductionUrl = "https://acme-v02.api.letsencrypt.org/directory";

    /// <summary>
    /// Let's Encrypt 测试环境 ACME 目录 URL
    /// </summary>
    public const string LetsEncryptStagingUrl = "https://acme-staging-v02.api.letsencrypt.org/directory";

    /// <summary>
    /// 创建 ACME 客户端
    /// </summary>
    /// <param name="logger">日志器</param>
    public AcmeClient(ILogger<AcmeClient> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public ValueTask<AcmeAccountInfo> CreateOrGetAccountAsync(
        string email,
        string directoryUrl,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException("ACME client implementation required. Please implement using Certes or another ACME library.");
    }

    /// <inheritdoc />
    public ValueTask<(string OrderId, IReadOnlyList<AcmeChallenge> Challenges)> CreateOrderAsync(
        IReadOnlyList<string> domains,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException("ACME client implementation required.");
    }

    /// <inheritdoc />
    public ValueTask<bool> CompleteChallengeAsync(
        AcmeChallenge challenge,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException("ACME client implementation required.");
    }

    /// <inheritdoc />
    public ValueTask<bool> CheckValidationStatusAsync(
        string orderId,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException("ACME client implementation required.");
    }

    /// <inheritdoc />
    public ValueTask<(string CertificatePem, string PrivateKeyPem)?> FinalizeOrderAsync(
        string orderId,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException("ACME client implementation required.");
    }

    /// <inheritdoc />
    public ValueTask<bool> RevokeCertificateAsync(
        string certificatePem,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        throw new NotImplementedException("ACME client implementation required.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
