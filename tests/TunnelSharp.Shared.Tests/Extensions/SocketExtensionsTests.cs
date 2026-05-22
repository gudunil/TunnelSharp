using System.Net.Sockets;
using FluentAssertions;
using TunnelSharp.Shared.Extensions;

#pragma warning disable CS0618 // Obsolete methods tested intentionally

namespace TunnelSharp.Shared.Tests.Extensions;

public sealed class SocketExtensionsTests
{
    [Fact]
    public void ConfigureAsServer_SetsNoDelay()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.ConfigureAsServer();

        socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay)
            .Should().NotBeNull();
    }

    [Fact]
    public void ConfigureAsServer_SetsReuseAddress()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.ConfigureAsServer();

        var reuseAddress = (int?)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress);
        reuseAddress.Should().NotBe(0);
    }

    [Fact]
    public void ConfigureAsServer_SetsBufferSizes()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.ConfigureAsServer(receiveBufferSize: 32768, sendBufferSize: 16384);

        socket.ReceiveBufferSize.Should().Be(32768);
        socket.SendBufferSize.Should().Be(16384);
    }

    [Fact]
    public void ConfigureAsClient_SetsNoDelay()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.ConfigureAsClient();

        socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay)
            .Should().NotBeNull();
    }

    [Fact]
    public void ConfigureAsClient_SetsKeepAlive()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.ConfigureAsClient();

        var keepAlive = (int?)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive);
        keepAlive.Should().NotBe(0);
    }

    [Fact]
    public void ConfigureAsClient_SetsBufferSizes()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.ConfigureAsClient(receiveBufferSize: 32768, sendBufferSize: 16384);

        socket.ReceiveBufferSize.Should().Be(32768);
        socket.SendBufferSize.Should().Be(16384);
    }

    [Fact]
    public void ConfigureForGame_SetsNoDelay()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        socket.ConfigureForGame();

        socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay)
            .Should().NotBeNull();
    }

    [Fact]
    public void ConfigureForGame_SetsDontFragment()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        socket.ConfigureForGame();

        var dontFragment = (int?)socket.GetSocketOption(SocketOptionLevel.IP, SocketOptionName.DontFragment);
        dontFragment.Should().NotBe(0);
    }

    [Fact]
    public void ConfigureForGame_SetsBufferSizes()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        socket.ConfigureForGame();

        socket.ReceiveBufferSize.Should().Be(64 * 1024);
        socket.SendBufferSize.Should().Be(64 * 1024);
    }

    [Fact]
    public void ConfigureForIoT_SetsBufferSizes()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        socket.ConfigureForIoT();

        socket.ReceiveBufferSize.Should().Be(4 * 1024);
        socket.SendBufferSize.Should().Be(4 * 1024);
    }

    [Fact]
    public void ConfigureForIoT_SetsReuseAddress()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        socket.ConfigureForIoT();

        var reuseAddress = (int?)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress);
        reuseAddress.Should().NotBe(0);
    }
}
