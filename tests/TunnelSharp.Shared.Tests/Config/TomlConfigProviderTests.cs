using FluentAssertions;
using TunnelSharp.Shared.Config;

namespace TunnelSharp.Shared.Tests.Config;

public sealed class TomlConfigProviderTests
{
    private readonly TomlConfigProvider _provider = new();

    [Fact]
    public void ParseServerConfig_WithValidToml_ReturnsConfig()
    {
        var toml = """
[server]
bind_addr = "0.0.0.0"
bind_port = 7000

[[server.services]]
name = "web"
bind_port = 8080
local_port = 3000
""";

        var config = _provider.ParseServerConfig(toml);

        config.Should().NotBeNull();
        config.Server.BindAddr.Should().Be("0.0.0.0");
        config.Server.BindPort.Should().Be(7000);
    }

    [Fact]
    public void ParseClientConfig_WithValidToml_ReturnsConfig()
    {
        var toml = """
[client]

[[client.servers]]
name = "primary"
addr = "1.2.3.4"
port = 7000

[[client.services]]
name = "web"
local_port = 3000
""";

        var config = _provider.ParseClientConfig(toml);

        config.Should().NotBeNull();
        config.Client.Should().NotBeNull();
    }

    [Fact]
    public void SerializeServerConfig_ReturnsTomlString()
    {
        var config = new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "0.0.0.0",
                BindPort = 7000,
            },
        };

        var toml = _provider.SerializeServerConfig(config);

        toml.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void SerializeClientConfig_ReturnsTomlString()
    {
        var config = new ClientConfig
        {
            Client = new ClientSection(),
        };

        var toml = _provider.SerializeClientConfig(config);

        toml.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void ParseServerConfig_WithEmptyString_ReturnsDefaultConfig()
    {
        var config = _provider.ParseServerConfig("");

        config.Should().NotBeNull();
    }

    [Fact]
    public void ParseClientConfig_WithEmptyString_ReturnsDefaultConfig()
    {
        var config = _provider.ParseClientConfig("");

        config.Should().NotBeNull();
    }
}
