using System.Net;
using System.Net.Quic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using TunnelSharp.Shared.Transport;
using Xunit;
using static Xunit.Skip;

namespace TunnelSharp.Shared.Tests.Transport;

public sealed class QuicTransportListenerTests : IAsyncLifetime
{
    private QuicTransportListener? _listener;
    private X509Certificate2? _certificate;

    public async Task InitializeAsync()
    {
        if (!QuicConnection.IsSupported)
        {
            return;
        }

        _certificate = CreateSelfSignedCertificate();
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        _listener = new QuicTransportListener(ep, _certificate, "tunnelsharp");
        await _listener.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_listener != null)
        {
            await _listener.DisposeAsync();
        }
        _certificate?.Dispose();
    }

    private static X509Certificate2 CreateSelfSignedCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(sanBuilder.Build());

        var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.MachineKeySet);
    }

    [SkippableFact]
    public async Task StartAsync_StartsListener()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        _listener.Should().NotBeNull();
        _listener!.LocalEndPoint.Should().NotBeNull();
    }

    [SkippableFact]
    public async Task AcceptLoopAsync_AcceptsConnections()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var acceptedTcs = new TaskCompletionSource<QuicTransport>(TaskCreationOptions.RunContinuationsAsynchronously);
        _listener!.OnConnectionAccepted += transport =>
        {
            acceptedTcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var clientEp = _listener.LocalEndPoint;
        var client = new QuicTransport(clientEp.Address.ToString(), clientEp.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await acceptedTcs.Task;
        server.IsConnected.Should().BeTrue();

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [SkippableFact]
    public async Task DisposeAsync_StopsListener()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = _listener!.LocalEndPoint;

        await _listener.DisposeAsync();

        var act = () => _listener.AcceptLoopAsync(CancellationToken.None);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [SkippableFact]
    public async Task LocalEndPoint_ReturnsCorrectValue()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        _listener!.LocalEndPoint.Should().NotBeNull();
        _listener.LocalEndPoint.Address.Should().Be(IPAddress.Loopback);
    }
}
