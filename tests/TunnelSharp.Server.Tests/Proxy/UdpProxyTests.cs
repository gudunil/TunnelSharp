using FluentAssertions;
using System.Net;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Models;

namespace TunnelSharp.Server.Tests.Proxy;

public sealed class UdpProxyTests
{
    [Fact]
    public void UdpSession_Create_SetsPropertiesCorrectly()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var createdTime = DateTime.UtcNow;

        var session = new UdpSession(1, clientEndpoint, localEndpoint, createdTime, createdTime);

        session.SessionId.Should().Be(1u);
        session.ClientEndpoint.Should().Be(clientEndpoint);
        session.LocalEndpoint.Should().Be(localEndpoint);
        session.CreatedTime.Should().Be(createdTime);
        session.LastActiveTime.Should().Be(createdTime);
    }

    [Fact]
    public void UdpSession_WithLastActiveTime_ReturnsNewInstance()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var createdTime = DateTime.UtcNow;
        var session = new UdpSession(1, clientEndpoint, localEndpoint, createdTime, createdTime);

        var newTime = createdTime.AddMinutes(1);
        var updated = session.WithLastActiveTime(newTime);

        updated.SessionId.Should().Be(session.SessionId);
        updated.ClientEndpoint.Should().Be(session.ClientEndpoint);
        updated.LastActiveTime.Should().Be(newTime);
        session.LastActiveTime.Should().Be(createdTime);
    }

    [Fact]
    public void UdpSession_Touch_UpdatesLastActiveTime()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var oldTime = DateTime.UtcNow.AddMinutes(-1);
        var session = new UdpSession(1, clientEndpoint, localEndpoint, oldTime, oldTime);

        var updated = session.Touch();

        updated.LastActiveTime.Should().BeAfter(oldTime);
    }

    [Fact]
    public void UdpSession_IsExpired_ReturnsCorrectValue()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var oldTime = DateTime.UtcNow.AddMinutes(-5);
        var session = new UdpSession(1, clientEndpoint, localEndpoint, oldTime, oldTime);

        session.IsExpired(TimeSpan.FromMinutes(1)).Should().BeTrue();
        session.IsExpired(TimeSpan.FromMinutes(10)).Should().BeFalse();
    }

    [Fact]
    public void UdpSession_GetKey_ReturnsCorrectFormat()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var session = new UdpSession(1, clientEndpoint, localEndpoint);

        var key = session.GetKey();

        key.Should().Be("192.168.1.100:12345");
    }

    [Fact]
    public void UdpSession_Equality_WorksCorrectly()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var session1 = new UdpSession(1, clientEndpoint, localEndpoint);
        var session2 = new UdpSession(1, clientEndpoint, localEndpoint);
        var session3 = new UdpSession(2, clientEndpoint, localEndpoint);

        session1.Should().Be(session2);
        session1.Should().NotBe(session3);
        (session1 == session2).Should().BeTrue();
        (session1 != session3).Should().BeTrue();
    }

    [Fact]
    public void UdpSession_GetHashCode_ReturnsConsistentValue()
    {
        var clientEndpoint = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 12345);
        var localEndpoint = new IPEndPoint(IPAddress.Any, 53);
        var session1 = new UdpSession(1, clientEndpoint, localEndpoint);
        var session2 = new UdpSession(1, clientEndpoint, localEndpoint);

        session1.GetHashCode().Should().Be(session2.GetHashCode());
    }
}
