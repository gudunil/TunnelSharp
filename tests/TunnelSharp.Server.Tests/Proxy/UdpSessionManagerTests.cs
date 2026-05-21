using FluentAssertions;
using System.Net;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Models;

namespace TunnelSharp.Server.Tests.Proxy;

public sealed class UdpSessionManagerTests
{
    [Fact]
    public async Task GetOrCreateSession_CreatesNewSession()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);

        var session = manager.GetOrCreateSession(clientEndpoint, localEndpoint);

        session.SessionId.Should().Be(1u);
        session.ClientEndpoint.Should().Be(clientEndpoint);
        session.LocalEndpoint.Should().Be(localEndpoint);
        manager.ActiveSessionCount.Should().Be(1);
    }

    [Fact]
    public async Task GetOrCreateSession_ReturnsExistingSession()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);

        var session1 = manager.GetOrCreateSession(clientEndpoint, localEndpoint);
        await Task.Delay(10);
        var session2 = manager.GetOrCreateSession(clientEndpoint, localEndpoint);

        session1.SessionId.Should().Be(session2.SessionId);
        session2.LastActiveTime.Should().BeAfter(session1.LastActiveTime);
        manager.ActiveSessionCount.Should().Be(1);
    }

    [Fact]
    public async Task GetOrCreateSession_IncrementsSessionId()
    {
        await using var manager = new UdpSessionManager();
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);

        var session1 = manager.GetOrCreateSession(new IPEndPoint(IPAddress.Parse("192.168.1.1"), 1111), localEndpoint);
        var session2 = manager.GetOrCreateSession(new IPEndPoint(IPAddress.Parse("192.168.1.2"), 2222), localEndpoint);
        var session3 = manager.GetOrCreateSession(new IPEndPoint(IPAddress.Parse("192.168.1.3"), 3333), localEndpoint);

        session1.SessionId.Should().Be(1u);
        session2.SessionId.Should().Be(2u);
        session3.SessionId.Should().Be(3u);
        manager.ActiveSessionCount.Should().Be(3);
    }

    [Fact]
    public async Task FindSession_ByEndpoint_ReturnsCorrectSession()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        manager.GetOrCreateSession(clientEndpoint, localEndpoint);

        var found = manager.FindSession(clientEndpoint);

        found.Should().NotBeNull();
        found!.Value.ClientEndpoint.Should().Be(clientEndpoint);
    }

    [Fact]
    public async Task FindSession_ByEndpoint_ReturnsNullForNonExistent()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);

        var found = manager.FindSession(clientEndpoint);

        found.Should().BeNull();
    }

    [Fact]
    public async Task FindSession_ById_ReturnsCorrectSession()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var session = manager.GetOrCreateSession(clientEndpoint, localEndpoint);

        var found = manager.FindSession(session.SessionId);

        found.Should().NotBeNull();
        found!.Value.SessionId.Should().Be(session.SessionId);
    }

    [Fact]
    public async Task FindSession_ById_ReturnsNullForNonExistent()
    {
        await using var manager = new UdpSessionManager();

        var found = manager.FindSession(999u);

        found.Should().BeNull();
    }

    [Fact]
    public async Task TouchSession_UpdatesLastActiveTime()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var session = manager.GetOrCreateSession(clientEndpoint, localEndpoint);
        await Task.Delay(10);

        var result = manager.TouchSession(session.SessionId);

        result.Should().BeTrue();
        var updated = manager.FindSession(session.SessionId);
        updated!.Value.LastActiveTime.Should().BeAfter(session.LastActiveTime);
    }

    [Fact]
    public async Task TouchSession_ReturnsFalseForNonExistent()
    {
        await using var manager = new UdpSessionManager();

        var result = manager.TouchSession(999u);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task RemoveSession_ById_RemovesSession()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var session = manager.GetOrCreateSession(clientEndpoint, localEndpoint);
        manager.ActiveSessionCount.Should().Be(1);

        var result = manager.RemoveSession(session.SessionId);

        result.Should().BeTrue();
        manager.ActiveSessionCount.Should().Be(0);
        manager.FindSession(session.SessionId).Should().BeNull();
    }

    [Fact]
    public async Task RemoveSession_ByEndpoint_RemovesSession()
    {
        await using var manager = new UdpSessionManager();
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        manager.GetOrCreateSession(clientEndpoint, localEndpoint);
        manager.ActiveSessionCount.Should().Be(1);

        var result = manager.RemoveSession(clientEndpoint);

        result.Should().BeTrue();
        manager.ActiveSessionCount.Should().Be(0);
    }

    [Fact]
    public async Task RemoveSession_ReturnsFalseForNonExistent()
    {
        await using var manager = new UdpSessionManager();

        var result = manager.RemoveSession(999u);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task GetAllSessions_ReturnsAllSessions()
    {
        await using var manager = new UdpSessionManager();
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        manager.GetOrCreateSession(new IPEndPoint(IPAddress.Parse("192.168.1.1"), 1111), localEndpoint);
        manager.GetOrCreateSession(new IPEndPoint(IPAddress.Parse("192.168.1.2"), 2222), localEndpoint);
        manager.GetOrCreateSession(new IPEndPoint(IPAddress.Parse("192.168.1.3"), 3333), localEndpoint);

        var all = manager.GetAllSessions();

        all.Should().HaveCount(3);
    }

    [Fact]
    public async Task CleanupExpiredSessions_RemovesExpiredSessions()
    {
        var shortTimeout = TimeSpan.FromMilliseconds(50);
        await using var manager = new UdpSessionManager(sessionTimeout: shortTimeout, cleanupInterval: TimeSpan.FromMilliseconds(10));
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        manager.GetOrCreateSession(clientEndpoint, localEndpoint);
        manager.ActiveSessionCount.Should().Be(1);

        await Task.Delay(100);

        var removed = manager.CleanupExpiredSessions();

        removed.Should().Be(1);
        manager.ActiveSessionCount.Should().Be(0);
    }

    [Fact]
    public async Task OnSessionCreated_EventFires()
    {
        await using var manager = new UdpSessionManager();
        UdpSession? createdSession = null;
        manager.OnSessionCreated += s => createdSession = s;

        var session = manager.GetOrCreateSession(
            new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345),
            new IPEndPoint(IPAddress.Any, 53));

        createdSession.Should().NotBeNull();
        createdSession!.Value.SessionId.Should().Be(session.SessionId);
    }

    [Fact]
    public async Task OnSessionRemoved_EventFires()
    {
        await using var manager = new UdpSessionManager();
        uint? removedSessionId = null;
        manager.OnSessionRemoved += id => removedSessionId = id;

        var session = manager.GetOrCreateSession(
            new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345),
            new IPEndPoint(IPAddress.Any, 53));
        manager.RemoveSession(session.SessionId);

        removedSessionId.Should().Be(session.SessionId);
    }

    [Fact]
    public async Task DisposeAsync_StopsCleanupTask()
    {
        var manager = new UdpSessionManager();
        manager.GetOrCreateSession(
            new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345),
            new IPEndPoint(IPAddress.Any, 53));

        await manager.DisposeAsync();

        manager.ActiveSessionCount.Should().Be(0);
    }
}
