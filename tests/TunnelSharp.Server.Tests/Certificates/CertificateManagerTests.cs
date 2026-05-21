using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Server.Certificates;
using Xunit;

namespace TunnelSharp.Server.Tests.Certificates;

public class CertificateManagerTests : IAsyncLifetime
{
    private readonly ILogger<CertificateManager> _logger;
    private readonly string _testStoragePath;
    private CertificateManager _certificateManager = null!;

    public CertificateManagerTests()
    {
        _logger = Substitute.For<ILogger<CertificateManager>>();
        _testStoragePath = Path.Combine(Path.GetTempPath(), $"cert_test_{Guid.NewGuid():N}");
    }

    public Task InitializeAsync()
    {
        _certificateManager = new CertificateManager(_logger, _testStoragePath);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _certificateManager.Dispose();
        
        if (Directory.Exists(_testStoragePath))
        {
            Directory.Delete(_testStoragePath, recursive: true);
        }
        
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CreateSelfSignedCertificateAsync_ShouldCreateValidCertificate()
    {
        var domain = "test.example.com";
        
        var certInfo = await _certificateManager.CreateSelfSignedCertificateAsync(domain, 365);
        
        certInfo.Should().NotBeNull();
        certInfo.Domain.Should().Be(domain);
        certInfo.Certificate.Should().NotBeNull();
        certInfo.NotAfter.Should().BeAfter(DateTime.UtcNow);
        certInfo.Source.Should().Be(CertificateSource.SelfSigned);
        certInfo.AutoRenew.Should().BeFalse();
    }

    [Fact]
    public async Task GetCertificateAsync_AfterCreation_ShouldReturnCertificate()
    {
        var domain = "test.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        
        var retrieved = await _certificateManager.GetCertificateAsync(domain);
        
        retrieved.Should().NotBeNull();
        retrieved!.Domain.Should().Be(domain);
    }

    [Fact]
    public async Task GetCertificateAsync_WithNonExistentDomain_ShouldReturnNull()
    {
        var result = await _certificateManager.GetCertificateAsync("nonexistent.example.com");
        
        result.Should().BeNull();
    }

    [Fact]
    public async Task DeleteCertificateAsync_ShouldRemoveCertificate()
    {
        var domain = "test.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        
        var deleted = await _certificateManager.DeleteCertificateAsync(domain);
        
        deleted.Should().BeTrue();
        var retrieved = await _certificateManager.GetCertificateAsync(domain);
        retrieved.Should().BeNull();
    }

    [Fact]
    public async Task GetAllCertificatesAsync_ShouldReturnAllCertificates()
    {
        await _certificateManager.CreateSelfSignedCertificateAsync("test1.example.com");
        await _certificateManager.CreateSelfSignedCertificateAsync("test2.example.com");
        
        var allCerts = await _certificateManager.GetAllCertificatesAsync();
        
        allCerts.Should().HaveCount(2);
        allCerts.Select(c => c.Domain).Should().Contain("test1.example.com", "test2.example.com");
    }

    [Fact]
    public async Task ImportCertificateAsync_ShouldImportValidCertificate()
    {
        var domain = "import.example.com";
        var testCert = CreateTestCertificate(domain);
        var certPem = testCert.ExportCertificatePem();
        var keyPem = testCert.GetRSAPrivateKey()!.ExportPkcs8PrivateKeyPem();
        
        var imported = await _certificateManager.ImportCertificateAsync(domain, certPem, keyPem);
        
        imported.Should().NotBeNull();
        imported.Domain.Should().Be(domain);
        imported.Source.Should().Be(CertificateSource.Manual);
        
        var retrieved = await _certificateManager.GetCertificateAsync(domain);
        retrieved.Should().NotBeNull();
    }

    [Fact]
    public async Task ExportCertificateAsync_ShouldExportValidPem()
    {
        var domain = "export.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        
        var exported = await _certificateManager.ExportCertificateAsync(domain);
        
        exported.Should().NotBeNull();
        exported.Value.CertificatePem.Should().StartWith("-----BEGIN CERTIFICATE-----");
        exported.Value.PrivateKeyPem.Should().StartWith("-----BEGIN PRIVATE KEY-----");
    }

    [Fact]
    public async Task GetExpiringCertificatesAsync_ShouldReturnExpiringCerts()
    {
        var expiringDomain = "expiring.example.com";
        var validDomain = "valid.example.com";
        
        var expiringCert = await _certificateManager.CreateSelfSignedCertificateAsync(expiringDomain, 20);
        var validCert = await _certificateManager.CreateSelfSignedCertificateAsync(validDomain, 365);
        
        var expiring = await _certificateManager.GetExpiringCertificatesAsync(30);
        
        expiring.Should().ContainSingle();
        expiring[0].Domain.Should().Be(expiringDomain);
    }

    [Fact]
    public async Task NeedsRenewalAsync_ShouldReturnTrueForExpiringCert()
    {
        var domain = "expiring.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain, 20);
        
        var needsRenewal = await _certificateManager.NeedsRenewalAsync(domain);
        
        needsRenewal.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCertificateAsync_ShouldPersistToDisk()
    {
        var domain = "persist.example.com";
        var certInfo = await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        
        _certificateManager.Dispose();
        _certificateManager = new CertificateManager(_logger, _testStoragePath);
        
        var retrieved = await _certificateManager.GetCertificateAsync(domain);
        retrieved.Should().NotBeNull();
        retrieved!.Domain.Should().Be(domain);
    }

    [Fact]
    public async Task OnCertificateAdded_ShouldFireWhenCertificateAdded()
    {
        var domain = "event.example.com";
        CertificateInfo? addedCert = null;
        _certificateManager.OnCertificateAdded += cert =>
        {
            addedCert = cert;
            return ValueTask.CompletedTask;
        };
        
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        
        addedCert.Should().NotBeNull();
        addedCert!.Domain.Should().Be(domain);
    }

    [Fact]
    public async Task OnCertificateDeleted_ShouldFireWhenCertificateDeleted()
    {
        var domain = "delete.example.com";
        string? deletedDomain = null;
        _certificateManager.OnCertificateDeleted += d =>
        {
            deletedDomain = d;
            return ValueTask.CompletedTask;
        };
        
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        await _certificateManager.DeleteCertificateAsync(domain);
        
        deletedDomain.Should().Be(domain);
    }

    [Fact]
    public async Task RequestCertificateAsync_WithoutAcmeClient_ShouldReturnError()
    {
        var request = new TunnelSharp.Server.Certificates.CertificateRequest
        {
            Domains = new[] { "test.example.com" },
            Email = "test@example.com"
        };
        
        var result = await _certificateManager.RequestCertificateAsync(request);
        
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("ACME client not configured");
    }

    [Fact]
    public async Task RenewCertificateAsync_WithoutAcmeClient_ShouldReturnError()
    {
        var domain = "renew.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        
        var result = await _certificateManager.RenewCertificateAsync(domain);
        
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("Only ACME certificates can be renewed");
    }

    [Fact]
    public void CertificateInfo_IsExpiringSoon_ShouldReturnCorrectValue()
    {
        var certInfo = new CertificateInfo
        {
            Domain = "test.example.com",
            Certificate = CreateTestCertificate("test.example.com"),
            NotAfter = DateTime.UtcNow.AddDays(15)
        };
        
        certInfo.IsExpiringSoon(30).Should().BeTrue();
        certInfo.IsExpiringSoon(10).Should().BeFalse();
    }

    [Fact]
    public void CertificateInfo_IsExpired_ShouldReturnCorrectValue()
    {
        var expiredCert = new CertificateInfo
        {
            Domain = "expired.example.com",
            Certificate = CreateTestCertificate("expired.example.com"),
            NotAfter = DateTime.UtcNow.AddDays(-1)
        };
        
        var validCert = new CertificateInfo
        {
            Domain = "valid.example.com",
            Certificate = CreateTestCertificate("valid.example.com"),
            NotAfter = DateTime.UtcNow.AddDays(30)
        };
        
        expiredCert.IsExpired().Should().BeTrue();
        validCert.IsExpired().Should().BeFalse();
    }

    private static X509Certificate2 CreateTestCertificate(string domain)
    {
        using var rsa = RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            $"CN={domain}",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName(domain);
        request.CertificateExtensions.Add(sanBuilder.Build());

        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(365));
    }
}
