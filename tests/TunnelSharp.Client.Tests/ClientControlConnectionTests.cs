using FluentAssertions;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Client;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Client.Tests;

public sealed class ClientControlConnectionTests
{
    private readonly BufferPool _bufferPool = new();

    [Fact]
    public void Constructor_InitializesWithCorrectDefaults()
    {
        using var socket = new System.Net.Sockets.Socket(
            System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        var transport = new TcpTransport(socket, new ConnectionObjectPool(_bufferPool));
        var controlConn = new ClientControlConnection(transport, "test-client", "test-token", _bufferPool);

        controlConn.IsAuthenticated.Should().BeFalse();
        controlConn.ActiveProxyStreamCount.Should().Be(0);
    }

    [Fact]
    public void Multiplexer_IsInitialized()
    {
        using var socket = new System.Net.Sockets.Socket(
            System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        var transport = new TcpTransport(socket, new ConnectionObjectPool(_bufferPool));
        var controlConn = new ClientControlConnection(transport, "test-client", "test-token", _bufferPool);

        controlConn.Multiplexer.Should().NotBeNull();
    }
}
