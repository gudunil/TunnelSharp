using FluentAssertions;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Config.Validation;

namespace TunnelSharp.Shared.Tests.Config.Validation;

public sealed class ConfigValidationTests
{
    [Fact]
    public void RangeRule_WithValueInRange_ShouldPass()
    {
        var rule = new RangeRule("port", 0, 65535, "port must be between 0 and 65535");

        var result = rule.Validate("port", 8080, new object());

        result.Should().BeTrue();
    }

    [Fact]
    public void RangeRule_WithValueBelowMin_ShouldFail()
    {
        var rule = new RangeRule("port", 0, 65535, "port must be between 0 and 65535");

        var result = rule.Validate("port", -1, new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void RangeRule_WithValueAboveMax_ShouldFail()
    {
        var rule = new RangeRule("port", 0, 65535, "port must be between 0 and 65535");

        var result = rule.Validate("port", 70000, new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void RangeRule_WithStringValue_ShouldPass()
    {
        var rule = new RangeRule("port", 0, 65535, "port must be between 0 and 65535");

        var result = rule.Validate("port", "8080", new object());

        result.Should().BeTrue();
    }

    [Fact]
    public void RangeRule_WithNullValue_ShouldPass()
    {
        var rule = new RangeRule("port", 0, 65535, "port must be between 0 and 65535");

        var result = rule.Validate("port", null, new object());

        result.Should().BeTrue();
    }

    [Fact]
    public void RequiredRule_WithValue_ShouldPass()
    {
        var rule = new RequiredRule("name", "name is required");

        var result = rule.Validate("name", "test", new object());

        result.Should().BeTrue();
    }

    [Fact]
    public void RequiredRule_WithNullValue_ShouldFail()
    {
        var rule = new RequiredRule("name", "name is required");

        var result = rule.Validate("name", null, new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void RequiredRule_WithEmptyString_ShouldFail()
    {
        var rule = new RequiredRule("name", "name is required");

        var result = rule.Validate("name", "", new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void RequiredRule_WithWhitespaceString_ShouldFail()
    {
        var rule = new RequiredRule("name", "name is required");

        var result = rule.Validate("name", "   ", new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void RequiredRule_AppliesTo_ExactMatch_ShouldReturnTrue()
    {
        var rule = new RequiredRule("name", "name is required");

        rule.AppliesTo("name").Should().BeTrue();
    }

    [Fact]
    public void RequiredRule_AppliesTo_PartialMatch_ShouldReturnFalse()
    {
        var rule = new RequiredRule("name", "name is required");

        rule.AppliesTo("firstname").Should().BeFalse();
    }

    [Fact]
    public void RegexRule_WithMatchingValue_ShouldPass()
    {
        var rule = new RegexRule("log_level", "^(debug|info|warn|error)$", "Invalid log level");

        var result = rule.Validate("log_level", "info", new object());

        result.Should().BeTrue();
    }

    [Fact]
    public void RegexRule_WithNonMatchingValue_ShouldFail()
    {
        var rule = new RegexRule("log_level", "^(debug|info|warn|error)$", "Invalid log level");

        var result = rule.Validate("log_level", "verbose", new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void RegexRule_WithNullValue_ShouldPass()
    {
        var rule = new RegexRule("log_level", "^(debug|info|warn|error)$", "Invalid log level");

        var result = rule.Validate("log_level", null, new object());

        result.Should().BeTrue();
    }

    [Fact]
    public void RegexRule_WithEmptyValue_ShouldFail()
    {
        var rule = new RegexRule("log_level", "^.+$", "log_level must not be empty");

        var result = rule.Validate("log_level", "", new object());

        result.Should().BeFalse();
    }

    [Fact]
    public void CrossFieldRule_WithValidDependency_ShouldPass()
    {
        var config = new
        {
            AutoCert = false,
            CustomDomains = Array.Empty<string>(),
        };

        var rule = new CrossFieldRule(
            "AutoCert",
            "CustomDomains",
            (main, dependent) => main is false || (dependent is string[] arr && arr.Length > 0),
            "AutoCert requires CustomDomains"
        );

        var result = rule.Validate("AutoCert", false, config);

        result.Should().BeTrue();
    }

    [Fact]
    public void CrossFieldRule_WhenMainIsFalse_ShouldPass()
    {
        var config = new
        {
            AutoCert = false,
            CustomDomains = Array.Empty<string>(),
        };

        var rule = new CrossFieldRule(
            "AutoCert",
            "CustomDomains",
            (main, dependent) => main is false || (dependent is string[] arr && arr.Length > 0),
            "AutoCert requires CustomDomains"
        );

        rule.ValidateAll(config).Should().BeTrue();
    }

    [Fact]
    public void CustomRule_WithValidConfig_ShouldPass()
    {
        var config = new { TlsInsecure = false };

        var rule = new CustomRule(
            "TlsInsecure",
            c => c.GetType().GetProperty("TlsInsecure")?.GetValue(c) is false,
            "TlsInsecure should not be enabled"
        );

        var result = rule.Validate("TlsInsecure", false, config);

        result.Should().BeTrue();
    }

    [Fact]
    public void CustomRule_WithInvalidConfig_ShouldFail()
    {
        var config = new { TlsInsecure = true };

        var rule = new CustomRule(
            "TlsInsecure",
            c => c.GetType().GetProperty("TlsInsecure")?.GetValue(c) is false,
            "TlsInsecure should not be enabled"
        );

        var result = rule.Validate("TlsInsecure", true, config);

        result.Should().BeFalse();
    }

    [Fact]
    public void ConfigValidationService_ValidateField_ValidValue_ShouldPass()
    {
        var service = new ConfigValidationService();

        var config = new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "0.0.0.0",
                BindPort = 7000,
            },
        };

        var result = service.ValidateField("Server.BindPort", 7000, config);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ConfigValidationService_ValidateField_InvalidValue_ShouldFail()
    {
        var service = new ConfigValidationService();

        var config = new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "0.0.0.0",
                BindPort = 70000,
            },
        };

        var result = service.ValidateField("Server.BindPort", 70000, config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.Message.Contains("65535"));
    }

    [Fact]
    public void ConfigValidationService_ValidateAll_WithValidConfig_ShouldPass()
    {
        var service = new ConfigValidationService();

        var config = new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "0.0.0.0",
                BindPort = 7000,
                LogLevel = "info",
            },
        };

        var result = service.ValidateAll(config);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ConfigValidationService_ValidateAll_WithInvalidPortAndMissingAddr_ShouldReportMultipleErrors()
    {
        var service = new ConfigValidationService();
        var config = new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "",
                BindPort = -1,
                LogLevel = "invalid",
            },
        };

        var result = service.ValidateAll(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().HaveCountGreaterOrEqualTo(2);

        var portError = result.Errors.FirstOrDefault(e => e.Field.Contains("BindPort"));
        portError.Should().NotBeNull();
        portError!.Message.Should().Contain("65535");

        var addrError = result.Errors.FirstOrDefault(e => e.Field.Contains("BindAddr"));
        addrError.Should().NotBeNull();
        addrError!.Message.Should().Contain("required");
    }

    [Fact]
    public void ConfigValidationService_ValidateAll_ClientConfigWithInvalidValues_ShouldReportErrors()
    {
        var service = new ConfigValidationService();
        var config = new ClientConfig
        {
            Client = new ClientSection
            {
                Servers =
                [
                    new ServerEndpointConfig
                    {
                        Name = "",
                        Addr = "",
                        Port = 99999,
                    },
                ],
                Services =
                [
                    new ServiceConfig
                    {
                        Name = "",
                        Type = "invalid",
                        BindPort = -1,
                        LocalPort = 70000,
                    },
                ],
            },
        };

        var result = service.ValidateAll(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().HaveCountGreaterOrEqualTo(5);

        result.Errors.Should().Contain(e => e.Field.Contains("Port") && e.Message.Contains("65535"));
        result.Errors.Should().Contain(e => e.Field.Contains("BindPort"));
        result.Errors.Should().Contain(e => e.Field.Contains("LocalPort"));
    }

    [Fact]
    public void ConfigValidationService_ValidateAll_ClientConfigWithValidValues_ShouldPass()
    {
        var service = new ConfigValidationService();
        var config = new ClientConfig
        {
            Client = new ClientSection
            {
                Servers =
                [
                    new ServerEndpointConfig
                    {
                        Name = "primary",
                        Addr = "my-server.com",
                        Port = 7000,
                    },
                ],
                Services =
                [
                    new ServiceConfig
                    {
                        Name = "web",
                        Type = "tcp",
                        BindPort = 8080,
                        LocalPort = 3000,
                    },
                ],
            },
        };

        var result = service.ValidateAll(config);

        result.IsValid.Should().BeTrue();
    }
}
