using System.Net;
using System.Net.Quic;
using FluentAssertions;
using TunnelSharp.Shared.Transport;
using Xunit;
using static Xunit.Skip;
using TransportType = TunnelSharp.Shared.Transport.TransportType;

namespace TunnelSharp.Shared.Tests.Transport;

public sealed class TransportSelectorTests
{
    [Fact]
    public void Constructor_WithDefaultParameters_SetsDefaults()
    {
        var selector = new TransportSelector();

        selector.IsQuicSupported.Should().Be(QuicConnection.IsSupported);
        selector.PreferredTransport.Should().Be(TransportType.Quic);
    }

    [Fact]
    public void Constructor_WithCustomPriority_SetsPreferredTransport()
    {
        var selector = new TransportSelector(priority: new[] { TransportType.Tcp, TransportType.Quic });

        selector.PreferredTransport.Should().Be(TransportType.Tcp);
    }

    [Fact]
    public void IsQuicSupported_ReturnsConsistentValue()
    {
        var selector = new TransportSelector();

        selector.IsQuicSupported.Should().Be(QuicConnection.IsSupported);
    }

    [Fact]
    public async Task ConnectAsync_WithTcpOnly_ReturnsTcpTransport()
    {
        await using var listener = new TcpTransportListener(new IPEndPoint(IPAddress.Loopback, 0));
        var acceptTask = listener.AcceptLoopAsync(CancellationToken.None);

        var selector = new TransportSelector(priority: new[] { TransportType.Tcp });

        var transport = await selector.ConnectAsync(
            listener.LocalEndPoint.Address.ToString(),
            listener.LocalEndPoint.Port,
            CancellationToken.None,
            preferQuic: false);

        transport.Should().BeOfType<TcpTransport>();
        transport.IsConnected.Should().BeTrue();

        await transport.DisposeAsync();
    }

    [SkippableFact]
    public async Task ConnectAsync_WithQuicPreferred_FallsBackToTcp()
    {
        Skip.If(QuicConnection.IsSupported, "This test is for platforms without QUIC support");

        await using var listener = new TcpTransportListener(new IPEndPoint(IPAddress.Loopback, 0));
        var acceptTask = listener.AcceptLoopAsync(CancellationToken.None);

        var selector = new TransportSelector();

        var transport = await selector.ConnectAsync(
            listener.LocalEndPoint.Address.ToString(),
            listener.LocalEndPoint.Port,
            CancellationToken.None,
            preferQuic: true);

        transport.Should().BeOfType<TcpTransport>();
        transport.IsConnected.Should().BeTrue();

        await transport.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_CalledMultipleTimes_DoesNotThrow()
    {
        var selector = new TransportSelector();

        await selector.DisposeAsync();
        var act = () => selector.DisposeAsync().AsTask();
        await act.Should().NotThrowAsync();
    }
}
