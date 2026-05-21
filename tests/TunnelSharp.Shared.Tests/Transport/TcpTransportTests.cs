using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Tests.Transport;

public sealed class TcpTransportTests : IAsyncLifetime
{
    private TcpTransportListener? _listener;

    public async Task InitializeAsync()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        _listener = new TcpTransportListener(ep);
    }

    public async Task DisposeAsync()
    {
        if (_listener != null)
        {
            await _listener.DisposeAsync();
        }
    }

    private IPEndPoint GetListenerEndPoint() => _listener!.LocalEndPoint;

    [Fact]
    public async Task ConnectAsync_ClientConnectsToServer_Succeeds()
    {
        var ep = GetListenerEndPoint();
        var client = new TcpTransport(ep.Address.ToString(), ep.Port);

        await client.ConnectAsync(CancellationToken.None);

        client.IsConnected.Should().BeTrue();
        client.RemoteEndPoint.Should().NotBeNull();

        await client.DisposeAsync();
    }

    [Fact]
    public async Task ConnectAsync_ServerSideTransport_ThrowsInvalidOperationException()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen(1);

        var serverTransport = new TcpTransport(socket);

        var act = () => serverTransport.ConnectAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Cannot connect on a server-side transport");

        await serverTransport.DisposeAsync();
    }

    [Fact]
    public async Task ClientAndServer_CanExchangeFrames()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        var receivedFrames = new List<Frame>();
        server.OnFrameReceived += frame =>
        {
            receivedFrames.Add(frame);
            return ValueTask.CompletedTask;
        };

        var clientRunTask = client.RunAsync(CancellationToken.None);
        var serverRunTask = server.RunAsync(CancellationToken.None);

        var payload = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        var frame = new Frame(CommandType.Data, 42, payload, FrameFlags.Syn);
        await client.SendFrameAsync(frame, CancellationToken.None);

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(Task.Run(async () =>
        {
            while (receivedFrames.Count == 0)
                await Task.Delay(10);
        }), timeout);

        completed.Should().NotBe(timeout, "frame should be received within timeout");

        receivedFrames.Should().HaveCount(1);
        receivedFrames[0].Header.Command.Should().Be(CommandType.Data);
        receivedFrames[0].Header.StreamId.Should().Be(42u);
        receivedFrames[0].Header.Flags.Should().Be(FrameFlags.Syn);
        receivedFrames[0].Payload.ToArray().Should().BeEquivalentTo(payload);

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task ServerAcceptsConnection_ClientConnectsSuccessfully()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        server.IsConnected.Should().BeTrue();
        server.RemoteEndPoint.Should().NotBeNull();

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Transport_DetectsDisconnection()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;
        server.OnClosed += () =>
        {
            closedTcs.SetResult();
            return ValueTask.CompletedTask;
        };

        var serverRunTask = server.RunAsync(CancellationToken.None);

        await client.DisposeAsync();

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(closedTcs.Task, timeout);
        completed.Should().NotBe(timeout, "OnClosed should fire within timeout");

        await server.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_CalledMultipleTimes_DoesNotThrow()
    {
        var ep = GetListenerEndPoint();
        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
        await client.ConnectAsync(CancellationToken.None);

        await client.DisposeAsync();
        var act = () => client.DisposeAsync().AsTask();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SendFrameAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var ep = GetListenerEndPoint();
        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
        await client.ConnectAsync(CancellationToken.None);
        await client.DisposeAsync();

        var frame = new Frame(CommandType.Ping, 1, ReadOnlyMemory<byte>.Empty);
        var act = () => client.SendFrameAsync(frame, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task MultipleFrames_CanBeSentAndReceived()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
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

        var clientRunTask = client.RunAsync(CancellationToken.None);
        var serverRunTask = server.RunAsync(CancellationToken.None);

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

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task RunAsync_CalledTwice_ThrowsInvalidOperationException()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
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

    [Fact]
    public async Task RemoteEndPoint_ReturnsCorrectValue()
    {
        var ep = GetListenerEndPoint();
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);

        _listener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = _listener.AcceptLoopAsync(CancellationToken.None);

        var client = new TcpTransport(ep.Address.ToString(), ep.Port);
        await client.ConnectAsync(CancellationToken.None);

        var server = await tcs.Task;

        client.RemoteEndPoint.Should().Contain("127.0.0.1");
        server.RemoteEndPoint.Should().Contain("127.0.0.1");

        await client.DisposeAsync();
        await server.DisposeAsync();
    }
}
