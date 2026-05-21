using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Observability;

namespace TunnelSharp.Shared.Tests.Observability;

public sealed class StructuredLoggerTests
{
    private readonly ILogger _logger;

    public StructuredLoggerTests()
    {
        _logger = Substitute.For<ILogger>();
    }

    [Fact]
    public void LogConnectionEstablished_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogConnectionEstablished("192.168.1.1:12345"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogConnectionEstablished_WithServerName_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogConnectionEstablished("192.168.1.1:12345", "my-server"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogConnectionClosed_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogConnectionClosed("192.168.1.1:12345"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogConnectionClosed_WithReason_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogConnectionClosed("192.168.1.1:12345", "timeout"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogFrameSent_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogFrameSent("Data", 42, 100));
        Assert.Null(ex);
    }

    [Fact]
    public void LogFrameReceived_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogFrameReceived("Connect", 1, 0));
        Assert.Null(ex);
    }

    [Fact]
    public void LogAuthSucceeded_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogAuthSucceeded("10.0.0.1:54321", "token"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogAuthFailed_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogAuthFailed("10.0.0.1:54321", "password"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogHeartbeatTimeout_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogHeartbeatTimeout("session-abc123"));
        Assert.Null(ex);
    }

    [Fact]
    public void LogServiceRegistered_DoesNotThrow()
    {
        var ex = Record.Exception(() => _logger.LogServiceRegistered("web", "http", "127.0.0.1", 8080));
        Assert.Null(ex);
    }

    [Fact]
    public void LogError_WithException_DoesNotThrow()
    {
        var exception = new InvalidOperationException("test error");
        var ex = Record.Exception(() => StructuredLogger.LogStructuredError(_logger, exception, "Something failed: {Message}", exception.Message));
        Assert.Null(ex);
    }
}
