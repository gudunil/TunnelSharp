using System.Net.Security;
using System.Security.Authentication;
using FluentAssertions;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class TlsHelperTests
{
    [Fact]
    public void DefaultProtocols_ContainsTls12AndTls13()
    {
        var protocols = TlsHelper.DefaultProtocols;
        protocols.Should().HaveFlag(SslProtocols.Tls12);
        protocols.Should().HaveFlag(SslProtocols.Tls13);
    }

    [Fact]
    public void CreateServerOptions_ReturnsOptionsWithCorrectProtocols()
    {
        using var cert = CreateSelfSignedCert();
        var options = TlsHelper.CreateServerOptions(cert);

        options.ServerCertificate.Should().Be(cert);
        options.EnabledSslProtocols.Should().Be(TlsHelper.DefaultProtocols);
        options.ClientCertificateRequired.Should().BeFalse();
    }

    [Fact]
    public void CreateServerOptions_WithClientCertificateRequired_SetsFlag()
    {
        using var cert = CreateSelfSignedCert();
        var options = TlsHelper.CreateServerOptions(cert, clientCertificateRequired: true);

        options.ClientCertificateRequired.Should().BeTrue();
    }

    [Fact]
    public void CreateClientOptions_ReturnsOptionsWithCorrectTargetHost()
    {
        var options = TlsHelper.CreateClientOptions("example.com");

        options.TargetHost.Should().Be("example.com");
        options.EnabledSslProtocols.Should().Be(TlsHelper.DefaultProtocols);
        options.ClientCertificates.Should().BeNull();
    }

    [Fact]
    public void CreateClientOptions_SecureMode_UsesSafeValidation()
    {
        var options = TlsHelper.CreateClientOptions("example.com", insecure: false);

        options.RemoteCertificateValidationCallback.Should().Be((RemoteCertificateValidationCallback)TlsHelper.ValidateServerCertificate);
    }

    [Fact]
    public void CreateClientOptions_InsecureMode_UsesDangerousValidation()
    {
        var options = TlsHelper.CreateClientOptions("example.com", insecure: true);

        options.RemoteCertificateValidationCallback.Should().Be((RemoteCertificateValidationCallback)TlsHelper.DangerousValidateServerCertificate);
    }

    [Fact]
    public void CreateClientOptions_WithClientCertificate_SetsCertificates()
    {
        using var cert = CreateSelfSignedCert();
        var options = TlsHelper.CreateClientOptions("example.com", clientCertificate: cert);

        options.ClientCertificates.Should().NotBeNull();
        options.ClientCertificates!.Count.Should().Be(1);
    }

    [Fact]
    public void ValidateServerCertificate_WithNoPolicyErrors_ReturnsTrue()
    {
        var result = TlsHelper.ValidateServerCertificate(
            null!, null, null, SslPolicyErrors.None);

        result.Should().BeTrue();
    }

    [Fact]
    public void ValidateServerCertificate_WithPolicyErrors_ReturnsFalse()
    {
        var result = TlsHelper.ValidateServerCertificate(
            null!, null, null, SslPolicyErrors.RemoteCertificateNotAvailable);

        result.Should().BeFalse();
    }

    [Fact]
    public void DangerousValidateServerCertificate_AlwaysReturnsTrue()
    {
        var result = TlsHelper.DangerousValidateServerCertificate(
            null!, null, null, SslPolicyErrors.RemoteCertificateNotAvailable);

        result.Should().BeTrue();
    }

    [Fact]
    public void DangerousValidateServerCertificate_WithNoErrors_ReturnsTrue()
    {
        var result = TlsHelper.DangerousValidateServerCertificate(
            null!, null, null, SslPolicyErrors.None);

        result.Should().BeTrue();
    }

    private static System.Security.Cryptography.X509Certificates.X509Certificate2 CreateSelfSignedCert()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=Test", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(5));
    }
}
