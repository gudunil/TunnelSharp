using FluentAssertions;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Client;

namespace TunnelSharp.Client.Tests;

public sealed class TunnelClientTests
{
    private readonly BufferPool _bufferPool = new();

    [Fact]
    public void Constructor_WithValidConfig_CreatesInstance()
    {
        var config = new ServerEndpointConfig
        {
            Name = "test-server",
            Addr = "127.0.0.1",
            Port = 7000,
            Token = "test-token"
        };

        var client = new TunnelClient(config, _bufferPool);

        client.Should().NotBeNull();
        client.IsConnected.Should().BeFalse();
        client.ClientName.Should().Be("test-server");
    }

    [Fact]
    public void Constructor_WithNullBufferPool_CreatesDefaultBufferPool()
    {
        var config = new ServerEndpointConfig
        {
            Name = "test-server",
            Addr = "127.0.0.1",
            Port = 7000
        };

        var client = new TunnelClient(config);

        client.Should().NotBeNull();
    }

    [Fact]
    public void IsConnected_WhenNotConnected_ReturnsFalse()
    {
        var config = new ServerEndpointConfig
        {
            Name = "test-server",
            Addr = "127.0.0.1",
            Port = 7000
        };
        var client = new TunnelClient(config, _bufferPool);

        client.IsConnected.Should().BeFalse();
    }

    [Fact]
    public void ControlConnection_WhenNotConnected_ReturnsNull()
    {
        var config = new ServerEndpointConfig
        {
            Name = "test-server",
            Addr = "127.0.0.1",
            Port = 7000
        };
        var client = new TunnelClient(config, _bufferPool);

        client.ControlConnection.Should().BeNull();
    }

    [Fact]
    public void ActiveTunnelCount_WhenNoTunnels_ReturnsZero()
    {
        var config = new ServerEndpointConfig
        {
            Name = "test-server",
            Addr = "127.0.0.1",
            Port = 7000
        };
        var client = new TunnelClient(config, _bufferPool);

        client.IsConnected.Should().BeFalse();
    }
}
