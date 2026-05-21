using FluentAssertions;
using TunnelSharp.Shared.Config;

namespace TunnelSharp.Shared.Tests.Config;

public sealed class ConfigValidatorTests
{
    private readonly ConfigValidator _validator = new();

    private static ServerConfig CreateValidServerConfig() => new()
    {
        Server = new ServerSection
        {
            BindAddr = "0.0.0.0",
            BindPort = 7000,
            DashboardAddr = "0.0.0.0",
            DashboardPort = 7500,
            Auth = new AuthConfig
            {
                Method = "dual",
                Token = "valid-token",
                PasswordHash = "valid-hash",
            },
            Metrics = new MetricsConfig
            {
                BindPort = 9090,
            },
            Services =
            [
                new ServiceConfig
                {
                    Name = "web",
                    BindPort = 8080,
                    LocalPort = 3000,
                },
            ],
        },
    };

    private static ClientConfig CreateValidClientConfig() => new()
    {
        Client = new ClientSection
        {
            Servers =
            [
                new ServerEndpointConfig
                {
                    Name = "primary",
                    Addr = "1.2.3.4",
                    Port = 7000,
                },
            ],
            Services =
            [
                new ServiceConfig
                {
                    Name = "web",
                    BindPort = 8080,
                    LocalPort = 3000,
                },
            ],
        },
    };

    [Fact]
    public void ValidateServerConfig_WithValidConfig_ShouldReturnNoErrors()
    {
        var config = CreateValidServerConfig();

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ValidateClientConfig_WithValidConfig_ShouldReturnNoErrors()
    {
        var config = CreateValidClientConfig();

        var result = _validator.ValidateClientConfig(config);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ValidateServerConfig_WithInvalidBindPort_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.BindPort = -1;

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server.bind_port" &&
            e.Message.Contains("65535"));
    }

    [Fact]
    public void ValidateServerConfig_WithPortAbove65535_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.BindPort = 70000;

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "server.bind_port");
    }

    [Fact]
    public void ValidateServerConfig_WithInvalidDashboardPort_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.DashboardPort = -100;

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "server.dashboard_port");
    }

    [Fact]
    public void ValidateServerConfig_WithInvalidMetricsPort_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Metrics.BindPort = 99999;

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "server.metrics.bind_port");
    }

    [Fact]
    public void ValidateServerConfig_WithEmptyBindAddr_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.BindAddr = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "server.bind_addr");
    }

    [Fact]
    public void ValidateServerConfig_WithInvalidAuthMethod_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "invalid";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server.auth.method" &&
            e.Message.Contains("Invalid auth method"));
    }

    [Fact]
    public void ValidateServerConfig_WithTokenAuthButNoToken_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "token";
        config.Server.Auth.Token = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server.auth.token" &&
            e.Message.Contains("Token is required"));
    }

    [Fact]
    public void ValidateServerConfig_WithPasswordAuthButNoHash_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "password";
        config.Server.Auth.PasswordHash = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server.auth.password_hash" &&
            e.Message.Contains("Password hash is required"));
    }

    [Fact]
    public void ValidateServerConfig_WithDualAuthButMissingToken_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "dual";
        config.Server.Auth.Token = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "server.auth.token");
    }

    [Fact]
    public void ValidateServerConfig_WithDualAuthButMissingPasswordHash_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "dual";
        config.Server.Auth.PasswordHash = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "server.auth.password_hash");
    }

    [Fact]
    public void ValidateServerConfig_WithServiceMissingName_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Services[0].Name = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "service.name" &&
            e.Message.Contains("Service name is required"));
    }

    [Fact]
    public void ValidateServerConfig_WithServiceInvalidPort_ShouldReturnError()
    {
        var config = CreateValidServerConfig();
        config.Server.Services[0].BindPort = -1;

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "service[web].bind_port" &&
            e.Message.Contains("65535"));
    }

    [Fact]
    public void ValidateClientConfig_WithNoServers_ShouldReturnError()
    {
        var config = CreateValidClientConfig();
        config.Client.Servers.Clear();

        var result = _validator.ValidateClientConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "client.servers" &&
            e.Message.Contains("At least one server"));
    }

    [Fact]
    public void ValidateClientConfig_WithServerMissingName_ShouldReturnError()
    {
        var config = CreateValidClientConfig();
        config.Client.Servers[0].Name = "";

        var result = _validator.ValidateClientConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server.name" &&
            e.Message.Contains("Server name is required"));
    }

    [Fact]
    public void ValidateClientConfig_WithServerMissingAddr_ShouldReturnError()
    {
        var config = CreateValidClientConfig();
        config.Client.Servers[0].Addr = "";

        var result = _validator.ValidateClientConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server[primary].addr" &&
            e.Message.Contains("Server address is required"));
    }

    [Fact]
    public void ValidateClientConfig_WithServerInvalidPort_ShouldReturnError()
    {
        var config = CreateValidClientConfig();
        config.Client.Servers[0].Port = 99999;

        var result = _validator.ValidateClientConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "server[primary].port" &&
            e.Message.Contains("65535"));
    }

    [Fact]
    public void ValidateClientConfig_WithServiceMissingName_ShouldReturnError()
    {
        var config = CreateValidClientConfig();
        config.Client.Services[0].Name = "";

        var result = _validator.ValidateClientConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Field == "service.name" &&
            e.Message.Contains("Service name is required"));
    }

    [Fact]
    public void ValidateServerConfig_WithValidTokenAuth_ShouldPass()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "token";
        config.Server.Auth.Token = "my-token";
        config.Server.Auth.PasswordHash = "";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ValidateServerConfig_WithValidPasswordAuth_ShouldPass()
    {
        var config = CreateValidServerConfig();
        config.Server.Auth.Method = "password";
        config.Server.Auth.Token = "";
        config.Server.Auth.PasswordHash = "$2a$10$hash";

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ValidateServerConfig_WithMultipleErrors_ShouldReportAll()
    {
        var config = new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "",
                BindPort = -1,
                DashboardPort = 99999,
                Auth = new AuthConfig
                {
                    Method = "invalid",
                    Token = "",
                    PasswordHash = "",
                },
                Metrics = new MetricsConfig
                {
                    BindPort = -1,
                },
                Services =
                [
                    new ServiceConfig
                    {
                        Name = "",
                        BindPort = -1,
                        LocalPort = -1,
                    },
                ],
            },
        };

        var result = _validator.ValidateServerConfig(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().HaveCountGreaterOrEqualTo(6);
    }
}
