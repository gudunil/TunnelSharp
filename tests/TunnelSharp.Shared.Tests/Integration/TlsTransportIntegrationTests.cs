using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class TlsTransportIntegrationTests : IAsyncLifetime
{
    private TlsTransportListener? _listener;
    private X509Certificate2? _serverCert;

    public async Task InitializeAsync()
    {
        _serverCert = CreateServerCert();
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        _listener = new TlsTransportListener(ep, _serverCert);
    }

    public async Task DisposeAsync()
    {
        if (_listener != null)
            await _listener.DisposeAsync();
        _serverCert?.Dispose();
    }

    private IPEndPoint GetListenerEndPoint() => _listener!.LocalEndPoint;

    [Fact]
    public async Task TlsClient_ConnectsToServer_WithSelfSignedCert()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);
        await client.ConnectAsync(CancellationToken.None);

        client.IsConnected.Should().BeTrue();
        client.IsTlsHandshakeCompleted.Should().BeTrue();
        client.IsEncrypted.Should().BeTrue();
        client.EncryptionType.Should().Be(EncryptionType.Tls);

        var server = await tcs.Task;
        server.IsConnected.Should().BeTrue();

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task TlsClient_ServerPerformsTlsHandshake()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverRunTask = server.RunAsync(serverCts.Token);

        await Task.Delay(200);

        server.IsTlsHandshakeCompleted.Should().BeTrue();

        serverCts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task TlsTransport_CanExchangeFrames()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        var receivedFrames = new List<Frame>();
        server.OnFrameReceived += frame =>
        {
            lock (receivedFrames)
            {
                receivedFrames.Add(frame);
            }
            return ValueTask.CompletedTask;
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clientRunTask = client.RunAsync(cts.Token);
        var serverRunTask = server.RunAsync(cts.Token);

        await Task.Delay(200);

        var payload = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        var frame = new Frame(CommandType.Data, 42, payload, FrameFlags.Syn);
        await client.SendFrameAsync(frame, CancellationToken.None);

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(Task.Run(async () =>
        {
            while (true)
            {
                lock (receivedFrames)
                {
                    if (receivedFrames.Count > 0)
                        break;
                }
                await Task.Delay(10);
            }
        }), timeout);

        completed.Should().NotBe(timeout, "frame should be received within timeout");

        lock (receivedFrames)
        {
            receivedFrames.Should().HaveCount(1);
            receivedFrames[0].Header.Command.Should().Be(CommandType.Data);
            receivedFrames[0].Header.StreamId.Should().Be(42u);
            receivedFrames[0].Header.Flags.Should().Be(FrameFlags.Syn);
            receivedFrames[0].Payload.ToArray().Should().BeEquivalentTo(payload);
        }

        cts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task TlsTransport_MultipleFrames_CanBeSentAndReceived()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        var receivedFrames = new List<Frame>();
        server.OnFrameReceived += frame =>
        {
            lock (receivedFrames)
            {
                receivedFrames.Add(frame);
            }
            return ValueTask.CompletedTask;
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clientRunTask = client.RunAsync(cts.Token);
        var serverRunTask = server.RunAsync(cts.Token);

        await Task.Delay(200);

        var framesToSend = new List<Frame>
        {
            new(CommandType.Auth, 1, new byte[] { 0x01 }, FrameFlags.Syn),
            new(CommandType.Data, 2, new byte[] { 0x02, 0x03 }, FrameFlags.Ack),
            new(CommandType.Ping, 3, ReadOnlyMemory<byte>.Empty),
            new(CommandType.Window, 4, new byte[] { 0x04, 0x05, 0x06 }),
        };

        foreach (var f in framesToSend)
        {
            await client.SendFrameAsync(f, CancellationToken.None);
        }

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(Task.Run(async () =>
        {
            while (true)
            {
                lock (receivedFrames)
                {
                    if (receivedFrames.Count >= framesToSend.Count)
                        break;
                }
                await Task.Delay(10);
            }
        }), timeout);

        completed.Should().NotBe(timeout, "all frames should be received within timeout");

        lock (receivedFrames)
        {
            receivedFrames.Should().HaveCount(framesToSend.Count);
            for (var i = 0; i < framesToSend.Count; i++)
            {
                receivedFrames[i].Header.Command.Should().Be(framesToSend[i].Header.Command);
                receivedFrames[i].Header.StreamId.Should().Be(framesToSend[i].Header.StreamId);
                receivedFrames[i].Header.Flags.Should().Be(framesToSend[i].Header.Flags);
                receivedFrames[i].Payload.ToArray().Should().BeEquivalentTo(framesToSend[i].Payload.ToArray());
            }
        }

        cts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task TlsTransport_BidirectionalFrameExchange()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        var clientReceivedFrames = new List<Frame>();
        var serverReceivedFrames = new List<Frame>();

        client.OnFrameReceived += frame =>
        {
            lock (clientReceivedFrames)
            {
                clientReceivedFrames.Add(frame);
            }
            return ValueTask.CompletedTask;
        };

        server.OnFrameReceived += frame =>
        {
            lock (serverReceivedFrames)
            {
                serverReceivedFrames.Add(frame);
            }
            return ValueTask.CompletedTask;
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clientRunTask = client.RunAsync(cts.Token);
        var serverRunTask = server.RunAsync(cts.Token);

        await Task.Delay(200);

        var clientFrame = new Frame(CommandType.Data, 1, new byte[] { 0x01 }, FrameFlags.Syn);
        var serverFrame = new Frame(CommandType.Data, 2, new byte[] { 0x02 }, FrameFlags.Ack);

        await client.SendFrameAsync(clientFrame, CancellationToken.None);
        await server.SendFrameAsync(serverFrame, CancellationToken.None);

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(Task.Run(async () =>
        {
            while (true)
            {
                lock (clientReceivedFrames)
                lock (serverReceivedFrames)
                {
                    if (clientReceivedFrames.Count > 0 && serverReceivedFrames.Count > 0)
                        break;
                }
                await Task.Delay(10);
            }
        }), timeout);

        completed.Should().NotBe(timeout, "bidirectional frames should be received within timeout");

        cts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task TlsTransport_DetectsDisconnection()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;
        server.OnClosed += () =>
        {
            closedTcs.SetResult();
            return ValueTask.CompletedTask;
        };

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverRunTask = server.RunAsync(serverCts.Token);

        await client.DisposeAsync();

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(closedTcs.Task, timeout);
        completed.Should().NotBe(timeout, "OnClosed should fire within timeout");

        await server.DisposeAsync();
    }

    [Fact]
    public async Task TlsClient_WithoutSkipCertValidation_RejectsSelfSignedCert()
    {
        var ep = GetListenerEndPoint();

        _listener!.OnConnectionAccepted += _ => ValueTask.CompletedTask;
        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: false);

        var act = async () => await client.ConnectAsync(CancellationToken.None);
        await act.Should().ThrowAsync<AuthenticationException>();

        await client.DisposeAsync();
    }

    [Fact]
    public async Task Mtls_ClientWithoutCert_FailsToConnect()
    {
        var serverCert = CreateServerCert();
        await using var listener = new TlsTransportListener(
            new IPEndPoint(IPAddress.Loopback, 0), serverCert, requireClientCert: true);

        var ep = listener.LocalEndPoint;
        listener.OnConnectionAccepted += _ => ValueTask.CompletedTask;
        var acceptTask = listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(ep.Address.ToString(), ep.Port, skipCertValidation: true);

        var act = async () => await client.ConnectAsync(CancellationToken.None);
        await act.Should().ThrowAsync<AuthenticationException>();

        await client.DisposeAsync();
        serverCert.Dispose();
    }

    private static X509Certificate2 CreateServerCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=TunnelSharp-Test-Server", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        req.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddIpAddress(IPAddress.IPv6Loopback);
        req.CertificateExtensions.Add(sanBuilder.Build());
        return req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(5));
    }
}

[Trait("Category", "Integration")]
public sealed class MtlsTransportIntegrationTests : IAsyncLifetime
{
    private TlsTransportListener? _listener;
    private X509Certificate2? _serverCert;
    private X509Certificate2? _clientCert;

    public async Task InitializeAsync()
    {
        _serverCert = CreateServerCert();
        _clientCert = CreateClientCert();
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        _listener = new TlsTransportListener(ep, _serverCert, requireClientCert: true);
    }

    public async Task DisposeAsync()
    {
        if (_listener != null)
            await _listener.DisposeAsync();
        _serverCert?.Dispose();
        _clientCert?.Dispose();
    }

    private IPEndPoint GetListenerEndPoint() => _listener!.LocalEndPoint;

    [Fact]
    public async Task Mtls_ClientWithCert_ConnectsSuccessfully()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(
            ep.Address.ToString(), ep.Port,
            skipCertValidation: true,
            clientCert: _clientCert);
        await client.ConnectAsync(CancellationToken.None);

        client.IsConnected.Should().BeTrue();
        client.IsTlsHandshakeCompleted.Should().BeTrue();

        var server = await tcs.Task;

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverRunTask = server.RunAsync(serverCts.Token);

        await Task.Delay(200);

        server.IsTlsHandshakeCompleted.Should().BeTrue();

        serverCts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Mtls_CanExchangeFrames()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TlsTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TlsTransport(
            ep.Address.ToString(), ep.Port,
            skipCertValidation: true,
            clientCert: _clientCert);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        var receivedFrames = new List<Frame>();
        server.OnFrameReceived += frame =>
        {
            lock (receivedFrames)
            {
                receivedFrames.Add(frame);
            }
            return ValueTask.CompletedTask;
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clientRunTask = client.RunAsync(cts.Token);
        var serverRunTask = server.RunAsync(cts.Token);

        await Task.Delay(200);

        var payload = new byte[] { 0xCA, 0xFE, 0xBA, 0xBE };
        var frame = new Frame(CommandType.Data, 99, payload, FrameFlags.Syn);
        await client.SendFrameAsync(frame, CancellationToken.None);

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(Task.Run(async () =>
        {
            while (true)
            {
                lock (receivedFrames)
                {
                    if (receivedFrames.Count > 0)
                        break;
                }
                await Task.Delay(10);
            }
        }), timeout);

        completed.Should().NotBe(timeout, "frame should be received within timeout");

        lock (receivedFrames)
        {
            receivedFrames.Should().HaveCount(1);
            receivedFrames[0].Header.Command.Should().Be(CommandType.Data);
            receivedFrames[0].Header.StreamId.Should().Be(99u);
            receivedFrames[0].Payload.ToArray().Should().BeEquivalentTo(payload);
        }

        cts.Cancel();
        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    private static X509Certificate2 CreateServerCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=TunnelSharp-MTLS-Test-Server", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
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

    private static X509Certificate2 CreateClientCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=TunnelSharp-MTLS-Test-Client", rsa, HashAlgorithmName.SHA256,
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
