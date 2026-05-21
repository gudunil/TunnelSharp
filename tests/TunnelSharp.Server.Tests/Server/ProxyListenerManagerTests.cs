using System.Net;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using Xunit;

namespace TunnelSharp.Server.Tests.Server;

public sealed class ProxyListenerManagerTests
{
    [Fact]
    public async Task CreateListenerAsync_ValidPort_Succeeds()
    {
        await using var manager = new ProxyListenerManager();
        var port = GetAvailablePort();

        var result = await manager.CreateListenerAsync(port, "127.0.0.1", "test-service", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Port.Should().Be(port);
        manager.IsPortInUse(port).Should().BeTrue();
        manager.ListenerCount.Should().Be(1);
    }

    [Fact]
    public async Task CreateListenerAsync_PortZero_AssignsDynamicPort()
    {
        await using var manager = new ProxyListenerManager();

        var result = await manager.CreateListenerAsync(0, "127.0.0.1", "dynamic-service", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Port.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task CreateListenerAsync_PortConflict_ReturnsError()
    {
        await using var manager = new ProxyListenerManager();
        var port = GetAvailablePort();

        await manager.CreateListenerAsync(port, "127.0.0.1", "service1", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        var result = await manager.CreateListenerAsync(port, "127.0.0.1", "service2", "client2",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCode.PortConflict);
    }

    [Fact]
    public async Task RemoveListenerAsync_ExistingPort_Succeeds()
    {
        await using var manager = new ProxyListenerManager();
        var port = GetAvailablePort();

        await manager.CreateListenerAsync(port, "127.0.0.1", "test-service", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        await manager.RemoveListenerAsync(port, CancellationToken.None);

        manager.IsPortInUse(port).Should().BeFalse();
        manager.ListenerCount.Should().Be(0);
    }

    [Fact]
    public async Task RemoveAllListenersForClientAsync_RemovesOnlyClientListeners()
    {
        await using var manager = new ProxyListenerManager();
        var port1 = GetAvailablePort();
        var port2 = GetAvailablePort();

        await manager.CreateListenerAsync(port1, "127.0.0.1", "service1", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);
        await manager.CreateListenerAsync(port2, "127.0.0.1", "service2", "client2",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        await manager.RemoveAllListenersForClientAsync("client1", CancellationToken.None);

        manager.IsPortInUse(port1).Should().BeFalse();
        manager.IsPortInUse(port2).Should().BeTrue();
    }

    [Fact]
    public async Task GetListener_ReturnsCorrectEntry()
    {
        await using var manager = new ProxyListenerManager();
        var port = GetAvailablePort();

        await manager.CreateListenerAsync(port, "127.0.0.1", "test-service", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        var entry = manager.GetListener(port);
        entry.Should().NotBeNull();
        entry!.Port.Should().Be(port);
        entry.ServiceName.Should().Be("test-service");
        entry.ClientId.Should().Be("client1");
    }

    [Fact]
    public async Task GetAllListeners_ReturnsAllEntries()
    {
        await using var manager = new ProxyListenerManager();
        var port1 = GetAvailablePort();
        var port2 = GetAvailablePort();

        await manager.CreateListenerAsync(port1, "127.0.0.1", "service1", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);
        await manager.CreateListenerAsync(port2, "127.0.0.1", "service2", "client2",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        var listeners = manager.GetAllListeners();
        listeners.Should().HaveCount(2);
    }

    [Fact]
    public async Task DisposeAsync_ReleasesAllListeners()
    {
        var manager = new ProxyListenerManager();
        var port1 = GetAvailablePort();
        var port2 = GetAvailablePort();

        await manager.CreateListenerAsync(port1, "127.0.0.1", "service1", "client1",
            _ => ValueTask.CompletedTask, CancellationToken.None);
        await manager.CreateListenerAsync(port2, "127.0.0.1", "service2", "client2",
            _ => ValueTask.CompletedTask, CancellationToken.None);

        await manager.DisposeAsync();

        manager.ListenerCount.Should().Be(0);
    }

    private static int GetAvailablePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
