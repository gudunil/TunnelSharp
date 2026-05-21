using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Server.Tests.Server;

public sealed class DataRelayerTests
{
    [Fact]
    public async Task DisposeAsync_CleansUpResources()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var acceptTask = listener.AcceptSocketAsync();
        using var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await clientSocket.ConnectAsync(IPAddress.Loopback, port);
        using var serverSocket = await acceptTask;

        await using var relayer = new DataRelayer(serverSocket, CreateMockStream());
        await relayer.DisposeAsync();

        listener.Stop();
    }

    [Fact]
    public void BytesSent_InitialValue_IsZero()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var relayer = new DataRelayer(socket, CreateMockStream());
        relayer.BytesSent.Should().Be(0);
    }

    [Fact]
    public void BytesReceived_InitialValue_IsZero()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var relayer = new DataRelayer(socket, CreateMockStream());
        relayer.BytesReceived.Should().Be(0);
    }

    private static MultiplexedStream CreateMockStream()
    {
        var mockTransport = new TestMockTransport();
        var multiplexer = new Multiplexer(mockTransport);
        return multiplexer.OpenStreamAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    private sealed class TestMockTransport : ITransport
    {
        public Task ConnectAsync(CancellationToken ct) => Task.CompletedTask;
        public Task RunAsync(CancellationToken ct) => Task.CompletedTask;
        public ValueTask SendFrameAsync(Frame frame, CancellationToken ct) => ValueTask.CompletedTask;
        public event Func<Frame, ValueTask>? OnFrameReceived { add { } remove { } }
        public event Func<ValueTask>? OnClosed { add { } remove { } }
        public bool IsConnected => true;
        public string? RemoteEndPoint => "127.0.0.1:0";
        public bool IsEncrypted => false;
        public EncryptionType EncryptionType => EncryptionType.None;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
