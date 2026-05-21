using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class ReconnectPolicyTests
{
    private readonly ILogger<ReconnectPolicy> _logger;

    public ReconnectPolicyTests()
    {
        _logger = Substitute.For<ILogger<ReconnectPolicy>>();
    }

    [Fact]
    public void GetDelay_DisabledReconnect_ReturnsInfiniteTimeSpan()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = false,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "60s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);
        var result = sut.GetDelay(1);

        result.Should().Be(Timeout.InfiniteTimeSpan);
    }

    [Fact]
    public void GetDelay_MaxAttemptsReached_ReturnsInfiniteTimeSpan()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "60s",
            ReconnectMaxAttempts = 3,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        sut.GetDelay(1).Should().BeGreaterThan(TimeSpan.Zero);
        sut.GetDelay(2).Should().BeGreaterThan(TimeSpan.Zero);
        sut.GetDelay(3).Should().BeGreaterThan(TimeSpan.Zero);
        sut.GetDelay(4).Should().Be(Timeout.InfiniteTimeSpan);
    }

    [Fact]
    public void GetDelay_ExponentialBackoff_CorrectCalculation()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "60s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        sut.GetDelay(1).Should().Be(TimeSpan.FromSeconds(1));
        sut.GetDelay(2).Should().Be(TimeSpan.FromSeconds(2));
        sut.GetDelay(3).Should().Be(TimeSpan.FromSeconds(4));
        sut.GetDelay(4).Should().Be(TimeSpan.FromSeconds(8));
        sut.GetDelay(5).Should().Be(TimeSpan.FromSeconds(16));
    }

    [Fact]
    public void GetDelay_DelayCap_AtMaxDelay()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "10s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        sut.GetDelay(1).Should().Be(TimeSpan.FromSeconds(1));
        sut.GetDelay(2).Should().Be(TimeSpan.FromSeconds(2));
        sut.GetDelay(3).Should().Be(TimeSpan.FromSeconds(4));
        sut.GetDelay(4).Should().Be(TimeSpan.FromSeconds(8));
        sut.GetDelay(5).Should().Be(TimeSpan.FromSeconds(10));
        sut.GetDelay(6).Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void GetDelay_JitterApplied_DelayVaries()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "60s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = true
        };

        var sut = new ReconnectPolicy(policy, _logger);

        var delays = new List<TimeSpan>();
        for (var i = 0; i < 10; i++)
        {
            delays.Add(sut.GetDelay(1));
        }

        delays.Should().HaveCount(10);
        delays.All(d => d >= TimeSpan.FromMilliseconds(500)).Should().BeTrue();
        delays.All(d => d <= TimeSpan.FromSeconds(1)).Should().BeTrue();

        var uniqueDelays = delays.Select(d => d.TotalMilliseconds).Distinct().ToList();
        uniqueDelays.Should().HaveCountGreaterThan(1, "jitter should produce varying delays");
    }

    [Fact]
    public void GetDelay_InitialDelayParsed_Correctly()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "2s",
            ReconnectMaxDelay = "30s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        sut.GetDelay(1).Should().Be(TimeSpan.FromSeconds(2));
        sut.GetDelay(2).Should().Be(TimeSpan.FromSeconds(4));
    }

    [Fact]
    public void GetDelay_MaxDelayParsed_Correctly()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "2m",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        sut.GetDelay(7).Should().BeLessOrEqualTo(TimeSpan.FromMinutes(2));
    }

    [Fact]
    public void GetDelay_AttemptOne_InitialDelay()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "500ms",
            ReconnectMaxDelay = "5s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        sut.GetDelay(1).Should().Be(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public void GetDelay_UnlimitedMaxAttempts_NeverReturnsInfinite()
    {
        var policy = new ConnectionPolicy
        {
            ReconnectEnabled = true,
            ReconnectInitialDelay = "1s",
            ReconnectMaxDelay = "60s",
            ReconnectMaxAttempts = 0,
            ReconnectJitter = false
        };

        var sut = new ReconnectPolicy(policy, _logger);

        for (var i = 1; i <= 100; i++)
        {
            sut.GetDelay(i).Should().NotBe(Timeout.InfiniteTimeSpan);
        }
    }
}
