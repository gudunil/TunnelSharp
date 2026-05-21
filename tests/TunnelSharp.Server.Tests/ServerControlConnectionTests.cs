using FluentAssertions;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Server.Tests;

public sealed class ServerControlConnectionTests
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
        var controlConn = new ServerControlConnection(transport, _bufferPool);

        controlConn.IsAuthenticated.Should().BeFalse();
        controlConn.ClientId.Should().BeNull();
        controlConn.ActiveProxyConnectionCount.Should().Be(0);
    }

    [Fact]
    public void Demultiplexer_IsInitialized()
    {
        using var socket = new System.Net.Sockets.Socket(
            System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        var transport = new TcpTransport(socket, new ConnectionObjectPool(_bufferPool));
        var controlConn = new ServerControlConnection(transport, _bufferPool);

        controlConn.Demultiplexer.Should().NotBeNull();
    }

    [Fact]
    public void GetProxyConnection_WithNonExistentId_ReturnsNull()
    {
        using var socket = new System.Net.Sockets.Socket(
            System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        var transport = new TcpTransport(socket, new ConnectionObjectPool(_bufferPool));
        var controlConn = new ServerControlConnection(transport, _bufferPool);

        var result = controlConn.GetProxyConnection(12345);

        result.Should().BeNull();
    }
}
