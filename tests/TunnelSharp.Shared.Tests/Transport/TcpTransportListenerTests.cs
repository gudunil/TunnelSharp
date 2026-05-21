using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Tests.Transport;

public sealed class TcpTransportListenerTests
{
    [Fact]
    public async Task AcceptLoopAsync_AcceptsConnections()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        await using var listener = new TcpTransportListener(ep);

        var acceptedTcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.OnConnectionAccepted += transport =>
        {
            acceptedTcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var acceptTask = listener.AcceptLoopAsync(CancellationToken.None);

        var clientEp = listener.LocalEndPoint;
        var client = new TcpTransport(clientEp.Address.ToString(), clientEp.Port);
        await client.ConnectAsync(CancellationToken.None);

        var server = await acceptedTcs.Task;
        server.IsConnected.Should().BeTrue();

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task OnConnectionAccepted_FiresOnNewConnection()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        await using var listener = new TcpTransportListener(ep);

        var eventFired = false;
        TcpTransport? acceptedTransport = null;
        listener.OnConnectionAccepted += transport =>
        {
            eventFired = true;
            acceptedTransport = transport;
            return ValueTask.CompletedTask;
        };

        var acceptTask = listener.AcceptLoopAsync(CancellationToken.None);

        var clientEp = listener.LocalEndPoint;
        var client = new TcpTransport(clientEp.Address.ToString(), clientEp.Port);
        await client.ConnectAsync(CancellationToken.None);

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(Task.Run(async () =>
        {
            while (!eventFired)
                await Task.Delay(10);
        }), timeout);

        completed.Should().NotBe(timeout, "OnConnectionAccepted should fire within timeout");
        eventFired.Should().BeTrue();
        acceptedTransport.Should().NotBeNull();

        await client.DisposeAsync();
        await acceptedTransport!.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_StopsAccepting()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        var listener = new TcpTransportListener(ep);

        var savedEp = listener.LocalEndPoint;

        using var cts = new CancellationTokenSource();
        var acceptTask = listener.AcceptLoopAsync(cts.Token);

        cts.Cancel();

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(acceptTask, timeout);
        completed.Should().NotBe(timeout, "AcceptLoopAsync should complete after cancellation");

        await listener.DisposeAsync();

        var act = () => new TcpTransport(savedEp.Address.ToString(), savedEp.Port).ConnectAsync(CancellationToken.None);

        await act.Should().ThrowAsync<SocketException>();
    }

    [Fact]
    public async Task LocalEndPoint_ReturnsActualBoundEndPoint()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        await using var listener = new TcpTransportListener(ep);

        listener.LocalEndPoint.Should().NotBeNull();
        listener.LocalEndPoint.Address.Should().Be(IPAddress.Loopback);
        listener.LocalEndPoint.Port.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task DisposeAsync_CalledMultipleTimes_DoesNotThrow()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        var listener = new TcpTransportListener(ep);

        await listener.DisposeAsync();
        var act = () => listener.DisposeAsync().AsTask();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task AcceptLoopAsync_MultipleConnections_AllAccepted()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 0);
        await using var listener = new TcpTransportListener(ep);

        var acceptedTransports = new List<TcpTransport>();
        var acceptCount = 3;
        var allAcceptedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        listener.OnConnectionAccepted += transport =>
        {
            lock (acceptedTransports)
            {
                acceptedTransports.Add(transport);
                if (acceptedTransports.Count >= acceptCount)
                    allAcceptedTcs.SetResult();
            }
            return ValueTask.CompletedTask;
        };

        var acceptTask = listener.AcceptLoopAsync(CancellationToken.None);

        var clientEp = listener.LocalEndPoint;
        var clients = new List<TcpTransport>();
        for (var i = 0; i < acceptCount; i++)
        {
            var client = new TcpTransport(clientEp.Address.ToString(), clientEp.Port);
            await client.ConnectAsync(CancellationToken.None);
            clients.Add(client);
        }

        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(allAcceptedTcs.Task, timeout);
        completed.Should().NotBe(timeout, "all connections should be accepted within timeout");

        lock (acceptedTransports)
        {
            acceptedTransports.Should().HaveCount(acceptCount);
        }

        foreach (var client in clients)
        {
            await client.DisposeAsync();
        }
        foreach (var server in acceptedTransports)
        {
            await server.DisposeAsync();
        }
    }
}
