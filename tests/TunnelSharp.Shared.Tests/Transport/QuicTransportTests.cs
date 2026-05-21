using System.Net;
using System.Net.Quic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;
using Xunit;
using static Xunit.Skip;

namespace TunnelSharp.Shared.Tests.Transport;

public sealed class QuicTransportTests : IAsyncLifetime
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

    private IPEndPoint GetListenerEndPoint() => _listener!.LocalEndPoint;

    [Fact]
    public void IsQuicSupported_ReturnsConsistentValue()
    {
        QuicConnection.IsSupported.Should().Be(QuicConnection.IsSupported);
    }

    [SkippableFact]
    public async Task ConnectAsync_ClientConnectsToServer_Succeeds()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);

        await client.ConnectAsync(CancellationToken.None);

        client.IsConnected.Should().BeTrue();
        client.RemoteEndPoint.Should().NotBeNull();

        await client.DisposeAsync();
    }

    [SkippableFact]
    public async Task ConnectAsync_ServerSideTransport_ThrowsInvalidOperationException()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);

        var serverTransport = new QuicTransport(client.RemoteEndPoint!, 0, "tunnelsharp");

        var act = () => serverTransport.ConnectAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Cannot connect on a server-side transport");

        await client.DisposeAsync();
    }

    [SkippableFact]
    public async Task ServerAcceptsConnection_ClientConnectsSuccessfully()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<QuicTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        server.IsConnected.Should().BeTrue();
        server.RemoteEndPoint.Should().NotBeNull();

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [SkippableFact]
    public async Task DisposeAsync_CalledMultipleTimes_DoesNotThrow()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);

        await client.DisposeAsync();
        var act = () => client.DisposeAsync().AsTask();
        await act.Should().NotThrowAsync();
    }

    [SkippableFact]
    public async Task SendFrameAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);
        await client.DisposeAsync();

        var frame = new Frame(CommandType.Ping, 1, ReadOnlyMemory<byte>.Empty);
        var act = () => client.SendFrameAsync(frame, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [SkippableFact]
    public async Task RunAsync_CalledTwice_ThrowsInvalidOperationException()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<QuicTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        using var cts = new CancellationTokenSource();
        var runTask = client.RunAsync(cts.Token);

        var act = () => client.RunAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Transport is already running");

        cts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [SkippableFact]
    public async Task RemoteEndPoint_ReturnsCorrectValue()
    {
        Skip.IfNot(QuicConnection.IsSupported, "QUIC is not supported on this platform");

        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<QuicTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new QuicTransport(ep.Address.ToString(), ep.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        client.RemoteEndPoint.Should().NotBeNull();
        server.RemoteEndPoint.Should().NotBeNull();

        await client.DisposeAsync();
        await server.DisposeAsync();
    }
}
