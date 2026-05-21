using FluentAssertions;
using TunnelSharp.Server.Proxy;

namespace TunnelSharp.Server.Tests.Proxy;

public sealed class WebSocketRouteMatcherTests
{
    [Fact]
    public void AddRoute_ExactPath_MatchesCorrectly()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");

        var result = matcher.Match("/ws/client1");

        result.Should().NotBeNull();
        result!.Value.ClientId.Should().Be("client-001");
        result.Value.MatchedPattern.Should().Be("/ws/client1");
        result.Value.CapturedSegments.Should().BeEmpty();
    }

    [Fact]
    public void Match_NonExistentPath_ReturnsNull()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");

        var result = matcher.Match("/ws/client2");

        result.Should().BeNull();
    }

    [Fact]
    public void AddRoute_WildcardAtEnd_MatchesAnySuffix()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/*", "client-001");

        var result1 = matcher.Match("/ws/abc");
        var result2 = matcher.Match("/ws/xyz");
        var result3 = matcher.Match("/ws/123");

        result1.Should().NotBeNull();
        result1!.Value.ClientId.Should().Be("client-001");
        result1.Value.CapturedSegments.Should().ContainSingle().Which.Should().Be("abc");

        result2.Should().NotBeNull();
        result2!.Value.CapturedSegments.Should().ContainSingle().Which.Should().Be("xyz");

        result3.Should().NotBeNull();
        result3!.Value.CapturedSegments.Should().ContainSingle().Which.Should().Be("123");
    }

    [Fact]
    public void AddRoute_WildcardInMiddle_MatchesCorrectly()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/*/data", "client-001");

        var result1 = matcher.Match("/ws/abc/data");
        var result2 = matcher.Match("/ws/xyz/data");

        result1.Should().NotBeNull();
        result1!.Value.ClientId.Should().Be("client-001");
        result1.Value.CapturedSegments.Should().ContainSingle().Which.Should().Be("abc");

        result2.Should().NotBeNull();
        result2!.Value.CapturedSegments.Should().ContainSingle().Which.Should().Be("xyz");
    }

    [Fact]
    public void AddRoute_MultipleWildcards_CapturesAll()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/*/*/data", "client-001");

        var result = matcher.Match("/ws/abc/xyz/data");

        result.Should().NotBeNull();
        result!.Value.CapturedSegments.Should().HaveCount(2);
        result.Value.CapturedSegments[0].Should().Be("abc");
        result.Value.CapturedSegments[1].Should().Be("xyz");
    }

    [Fact]
    public void AddRoute_MultipleRoutes_MatchesCorrectOne()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");
        matcher.AddRoute("/ws/client2", "client-002");
        matcher.AddRoute("/ws/*", "client-wildcard");

        var result1 = matcher.Match("/ws/client1");
        var result2 = matcher.Match("/ws/client2");
        var result3 = matcher.Match("/ws/unknown");

        result1!.Value.ClientId.Should().Be("client-001");
        result2!.Value.ClientId.Should().Be("client-002");
        result3!.Value.ClientId.Should().Be("client-wildcard");
    }

    [Fact]
    public void RemoveRoute_RemovesExactPath()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");
        matcher.RemoveRoute("/ws/client1");

        var result = matcher.Match("/ws/client1");

        result.Should().BeNull();
    }

    [Fact]
    public void RemoveRoute_RemovesWildcardRoute()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/*", "client-001");
        matcher.RemoveRoute("/ws/*");

        var result = matcher.Match("/ws/abc");

        result.Should().BeNull();
    }

    [Fact]
    public void GetAllRoutes_ReturnsAllRegisteredRoutes()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");
        matcher.AddRoute("/ws/*", "client-wildcard");

        var routes = matcher.GetAllRoutes();

        routes.Should().HaveCount(2);
        routes.Should().Contain(r => r.Pattern == "/ws/client1" && r.ClientId == "client-001" && !r.IsWildcard);
        routes.Should().Contain(r => r.Pattern == "/ws/*" && r.ClientId == "client-wildcard" && r.IsWildcard);
    }

    [Fact]
    public void Clear_RemovesAllRoutes()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");
        matcher.AddRoute("/ws/*", "client-wildcard");

        matcher.Clear();

        matcher.GetAllRoutes().Should().BeEmpty();
        matcher.Match("/ws/client1").Should().BeNull();
        matcher.Match("/ws/abc").Should().BeNull();
    }

    [Fact]
    public void Match_CaseInsensitive_MatchesCorrectly()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/Client1", "client-001");

        var result = matcher.Match("/ws/client1");

        result.Should().NotBeNull();
        result!.Value.ClientId.Should().Be("client-001");
    }

    [Fact]
    public void AddRoute_OverwritesExistingRoute()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1", "client-001");
        matcher.AddRoute("/ws/client1", "client-002");

        var result = matcher.Match("/ws/client1");

        result!.Value.ClientId.Should().Be("client-002");
    }

    [Fact]
    public void Match_EmptyPath_MatchesRootRoute()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/", "root-client");

        var result = matcher.Match("/");

        result.Should().NotBeNull();
        result!.Value.ClientId.Should().Be("root-client");
    }

    [Fact]
    public void Match_TrailingSlash_HandlesCorrectly()
    {
        var matcher = new WebSocketRouteMatcher();
        matcher.AddRoute("/ws/client1/", "client-001");

        var result = matcher.Match("/ws/client1/");

        result.Should().NotBeNull();
        result!.Value.ClientId.Should().Be("client-001");
    }
}
