using FluentAssertions;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Server;

namespace TunnelSharp.Server.Tests;

public sealed class TunnelServerTests
{
    private readonly BufferPool _bufferPool = new();

    [Fact]
    public void Constructor_WithValidConfig_CreatesInstance()
    {
        var config = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = 7000,
            Auth = new AuthConfig { Token = "test-token" }
        };

        var server = new TunnelServer(config, _bufferPool);

        server.Should().NotBeNull();
        server.ActiveControlConnectionCount.Should().Be(0);
    }

    [Fact]
    public void Constructor_WithNullBufferPool_CreatesDefaultBufferPool()
    {
        var config = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = 7000
        };

        var server = new TunnelServer(config);

        server.Should().NotBeNull();
    }

    [Fact]
    public void RegisterService_AddsServiceConfig()
    {
        var config = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = 7000
        };
        var server = new TunnelServer(config, _bufferPool);

        var serviceConfig = new ServiceConfig
        {
            Name = "test-service",
            LocalAddr = "127.0.0.1",
            LocalPort = 8080
        };

        server.RegisterService(serviceConfig);

        var retrieved = server.GetServiceConfig("test-service");
        retrieved.Should().NotBeNull();
        retrieved!.Name.Should().Be("test-service");
        retrieved.LocalPort.Should().Be(8080);
    }

    [Fact]
    public void GetServiceConfig_WithNonExistentName_ReturnsNull()
    {
        var config = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = 7000
        };
        var server = new TunnelServer(config, _bufferPool);

        var result = server.GetServiceConfig("non-existent");

        result.Should().BeNull();
    }

    [Fact]
    public void GetAllControlConnections_WhenNoConnections_ReturnsEmptyList()
    {
        var config = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = 7000
        };
        var server = new TunnelServer(config, _bufferPool);

        var connections = server.GetAllControlConnections();

        connections.Should().BeEmpty();
    }

    [Fact]
    public void GetControlConnection_WithNonExistentId_ReturnsNull()
    {
        var config = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = 7000
        };
        var server = new TunnelServer(config, _bufferPool);

        var result = server.GetControlConnection("non-existent");

        result.Should().BeNull();
    }
}
