using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using Xunit;

namespace TunnelSharp.Server.Tests.Server;

public sealed class OpenTunnelPayloadTests
{
    [Fact]
    public void Parse_ValidRequest_ReturnsCorrectValues()
    {
        var payload = "web-service\n8080\n0.0.0.0\ntcp"u8.ToArray();

        var request = OpenTunnelRequest.Parse(payload);

        request.ServiceName.Should().Be("web-service");
        request.BindPort.Should().Be(8080);
        request.BindAddr.Should().Be("0.0.0.0");
        request.ServiceType.Should().Be("tcp");
    }

    [Fact]
    public void Parse_MinimalRequest_ReturnsWithDefaults()
    {
        var payload = "my-service\n9090"u8.ToArray();

        var request = OpenTunnelRequest.Parse(payload);

        request.ServiceName.Should().Be("my-service");
        request.BindPort.Should().Be(9090);
        request.BindAddr.Should().Be("0.0.0.0");
        request.ServiceType.Should().Be("tcp");
    }

    [Fact]
    public void Parse_EmptyServiceName_ThrowsFormatException()
    {
        var payload = "\n8080"u8.ToArray();

        var act = () => OpenTunnelRequest.Parse(payload);

        act.Should().Throw<FormatException>().WithMessage("*serviceName*");
    }

    [Fact]
    public void Parse_InvalidPort_ThrowsFormatException()
    {
        var payload = "service\nabc"u8.ToArray();

        var act = () => OpenTunnelRequest.Parse(payload);

        act.Should().Throw<FormatException>().WithMessage("*bindPort*");
    }

    [Fact]
    public void Parse_PortOutOfRange_ThrowsFormatException()
    {
        var payload = "service\n99999"u8.ToArray();

        var act = () => OpenTunnelRequest.Parse(payload);

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Parse_PortZero_IsValid()
    {
        var payload = "service\n0"u8.ToArray();

        var request = OpenTunnelRequest.Parse(payload);

        request.BindPort.Should().Be(0);
    }

    [Fact]
    public void Parse_UnsupportedServiceType_ThrowsFormatException()
    {
        var payload = "service\n8080\n0.0.0.0\nftp"u8.ToArray();

        var act = () => OpenTunnelRequest.Parse(payload);

        act.Should().Throw<FormatException>().WithMessage("*serviceType*");
    }

    [Fact]
    public void Parse_TooFewFields_ThrowsFormatException()
    {
        var payload = "service-only"u8.ToArray();

        var act = () => OpenTunnelRequest.Parse(payload);

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Serialize_RoundTrip_ProducesSameValues()
    {
        var original = new OpenTunnelRequest
        {
            ServiceName = "test-svc",
            BindPort = 3000,
            BindAddr = "192.168.1.1",
            ServiceType = "udp"
        };

        var serialized = original.Serialize();
        var parsed = OpenTunnelRequest.Parse(serialized);

        parsed.ServiceName.Should().Be(original.ServiceName);
        parsed.BindPort.Should().Be(original.BindPort);
        parsed.BindAddr.Should().Be(original.BindAddr);
        parsed.ServiceType.Should().Be(original.ServiceType);
    }

    [Fact]
    public void Response_Ok_SerializesAndParses()
    {
        var response = OpenTunnelResponse.Ok(8080);

        response.Success.Should().BeTrue();
        response.ActualPort.Should().Be(8080);
        response.ErrorCode.Should().Be(ErrorCode.None);

        var serialized = response.Serialize();
        var parsed = OpenTunnelResponse.Parse(serialized);

        parsed.Success.Should().BeTrue();
        parsed.ActualPort.Should().Be(8080);
    }

    [Fact]
    public void Response_Fail_SerializesAndParses()
    {
        var response = OpenTunnelResponse.Fail(ErrorCode.PortConflict, "Port 8080 is in use");

        response.Success.Should().BeFalse();
        response.ErrorCode.Should().Be(ErrorCode.PortConflict);
        response.ErrorMessage.Should().Be("Port 8080 is in use");

        var serialized = response.Serialize();
        var parsed = OpenTunnelResponse.Parse(serialized);

        parsed.Success.Should().BeFalse();
        parsed.ErrorCode.Should().Be(ErrorCode.PortConflict);
        parsed.ErrorMessage.Should().Be("Port 8080 is in use");
    }

    [Fact]
    public void Response_ParseInvalidFormat_ThrowsFormatException()
    {
        var payload = "UNKNOWN\nstuff"u8.ToArray();

        var act = () => OpenTunnelResponse.Parse(payload);

        act.Should().Throw<FormatException>();
    }
}
