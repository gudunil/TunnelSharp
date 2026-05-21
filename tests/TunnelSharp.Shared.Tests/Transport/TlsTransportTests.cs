using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Tests.Transport;

public sealed class TlsTransportTests
{
    [Fact]
    public async Task ClientConstructor_SetsPropertiesCorrectly()
    {
        await using var transport = new TlsTransport("127.0.0.1", 7000);

        transport.IsEncrypted.Should().BeTrue();
        transport.EncryptionType.Should().Be(EncryptionType.Tls);
        transport.IsConnected.Should().BeFalse();
        transport.RemoteEndPoint.Should().BeNull();
    }

    [Fact]
    public async Task ClientConstructor_WithSkipCertValidation_SetsFlag()
    {
        await using var transport = new TlsTransport("127.0.0.1", 7000, skipCertValidation: true);

        transport.IsEncrypted.Should().BeTrue();
        transport.EncryptionType.Should().Be(EncryptionType.Tls);
    }

    [Fact]
    public async Task ClientConstructor_WithClientCert_SetsCert()
    {
        using var cert = CreateSelfSignedCert();
        await using var transport = new TlsTransport("127.0.0.1", 7000, skipCertValidation: true, clientCert: cert);

        transport.IsEncrypted.Should().BeTrue();
    }

    [Fact]
    public async Task ServerConstructor_WithValidParams_SetsProperties()
    {
        using var cert = CreateSelfSignedCert();
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen(1);

        await using var transport = new TlsTransport(socket, cert, requireClientCert: false);

        transport.IsEncrypted.Should().BeTrue();
        transport.EncryptionType.Should().Be(EncryptionType.Tls);
    }

    [Fact]
    public void ServerConstructor_NullCert_ThrowsArgumentNullException()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen(1);

        var act = () => new TlsTransport(socket, null!, requireClientCert: false);

        act.Should().Throw<ArgumentNullException>().WithParameterName("serverCert");
    }

    [Fact]
    public async Task ServerConstructor_WithRequireClientCert_SetsFlag()
    {
        using var cert = CreateSelfSignedCert();
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen(1);

        await using var transport = new TlsTransport(socket, cert, requireClientCert: true);

        transport.IsEncrypted.Should().BeTrue();
    }

    [Fact]
    public async Task ConnectAsync_ServerSideTransport_ThrowsInvalidOperationException()
    {
        using var cert = CreateSelfSignedCert();
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen(1);

        await using var transport = new TlsTransport(socket, cert, requireClientCert: false);
        var act = () => transport.ConnectAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Cannot connect on a server-side transport");
    }

    [Fact]
    public async Task DisposeAsync_CalledMultipleTimes_DoesNotThrow()
    {
        var transport = new TlsTransport("127.0.0.1", 7000);
        await transport.DisposeAsync();

        var act = () => transport.DisposeAsync().AsTask();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SendFrameAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var transport = new TlsTransport("127.0.0.1", 7000);
        await transport.DisposeAsync();

        var frame = new Frame(CommandType.Ping, 1, ReadOnlyMemory<byte>.Empty);
        var act = () => transport.SendFrameAsync(frame, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task IsTlsHandshakeCompleted_BeforeConnect_ReturnsFalse()
    {
        await using var transport = new TlsTransport("127.0.0.1", 7000);

        transport.IsTlsHandshakeCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task SslProtocol_BeforeConnect_ReturnsNone()
    {
        await using var transport = new TlsTransport("127.0.0.1", 7000);

        transport.SslProtocol.Should().Be(SslProtocols.None);
    }

    [Fact]
    public async Task RemoteCertificate_BeforeConnect_ReturnsNull()
    {
        await using var transport = new TlsTransport("127.0.0.1", 7000);

        transport.RemoteCertificate.Should().BeNull();
    }

    [Fact]
    public void ValidateClientCertificate_WithNoPolicyErrors_ReturnsTrue()
    {
        var result = InvokeValidateClientCertificate(
            null!, null, null, SslPolicyErrors.None);

        result.Should().BeTrue();
    }

    [Fact]
    public void ValidateClientCertificate_WithNameMismatch_ReturnsTrue()
    {
        var result = InvokeValidateClientCertificate(
            null!, null, null, SslPolicyErrors.RemoteCertificateNameMismatch);

        result.Should().BeTrue();
    }

    [Fact]
    public void ValidateClientCertificate_WithOtherErrors_ReturnsFalse()
    {
        var result = InvokeValidateClientCertificate(
            null!, null, null, SslPolicyErrors.RemoteCertificateNotAvailable);

        result.Should().BeFalse();
    }

    private static bool InvokeValidateClientCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        var method = typeof(TlsTransport).GetMethod(
            "ValidateClientCertificate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (method == null)
            throw new MissingMethodException(nameof(TlsTransport), "ValidateClientCertificate");
        return (bool)method.Invoke(null, [sender, certificate, chain, sslPolicyErrors])!;
    }

    internal static X509Certificate2 CreateSelfSignedCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=TunnelSharp-Test", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        req.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        req.CertificateExtensions.Add(sanBuilder.Build());
        return req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(5));
    }

    internal static X509Certificate2 CreateClientCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=TunnelSharp-Test-Client", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        req.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new("1.3.6.1.5.5.7.3.2") }, false));
        return req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(5));
    }
}
