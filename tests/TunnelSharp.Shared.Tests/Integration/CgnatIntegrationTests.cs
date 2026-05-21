using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.P2P;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class CgnatIntegrationTests
{
    [Fact]
    public void CgnatDetector_Rfc6598Range_DetectedWithHighConfidence()
    {
        var result = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("100.64.0.1"));

        result.IsCgnat.Should().BeTrue();
        result.Confidence.Should().BeGreaterOrEqualTo(0.9f);
        result.Method.Should().Contain("RFC6598");
    }

    [Fact]
    public void CgnatDetector_Rfc6598Range_FullRange()
    {
        var result1 = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("100.64.0.0"));
        result1.IsCgnat.Should().BeTrue();

        var result2 = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("100.127.255.255"));
        result2.IsCgnat.Should().BeTrue();
    }

    [Fact]
    public void CgnatDetector_CarrierGrade64Range_Detected()
    {
        var result = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("64.0.0.1"));

        result.IsCgnat.Should().BeTrue();
        result.Confidence.Should().BeGreaterOrEqualTo(0.5f);
    }

    [Fact]
    public void CgnatDetector_SharedCarrierRange_DetectedWithLowConfidence()
    {
        var result49 = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("49.0.0.1"));
        result49.IsCgnat.Should().BeTrue();
        result49.Confidence.Should().BeLessThan(0.5f);

        var result50 = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("50.0.0.1"));
        result50.IsCgnat.Should().BeTrue();
        result50.Confidence.Should().BeLessThan(0.5f);
    }

    [Fact]
    public void CgnatDetector_PublicIp_NotDetected()
    {
        var result = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("8.8.8.8"));

        result.IsCgnat.Should().BeFalse();
        result.Confidence.Should().Be(0f);
    }

    [Fact]
    public void CgnatDetector_Loopback_NotDetected()
    {
        var result = CgnatDetector.CheckCgnatIpRange(IPAddress.Loopback);

        result.IsCgnat.Should().BeFalse();
    }

    [Fact]
    public void CgnatDetector_PrivateRange_NotCgnat()
    {
        var result = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("192.168.1.1"));
        result.IsCgnat.Should().BeFalse();

        var result2 = CgnatDetector.CheckCgnatIpRange(IPAddress.Parse("10.0.0.1"));
        result2.IsCgnat.Should().BeFalse();
    }

    [Fact]
    public void CgnatFallbackStrategy_ConeNatNoCgnat_DirectHolePunch()
    {
        var strategy = new CgnatFallbackStrategy(
            NullLogger<CgnatFallbackStrategy>.Instance, upnpClient: null);

        var natInfo = new NatInfo { Type = NatType.FullCone, PublicAddress = IPAddress.Parse("203.0.113.1") };
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.DirectHolePunch);
    }

    [Fact]
    public void CgnatFallbackStrategy_CgnatWithoutUpnp_TurnRelay()
    {
        var strategy = new CgnatFallbackStrategy(
            NullLogger<CgnatFallbackStrategy>.Instance, upnpClient: null);

        var natInfo = new NatInfo { Type = NatType.PortRestrictedCone, PublicAddress = IPAddress.Parse("100.64.0.1") };
        var cgnatResult = new CgnatDetectionResult(true, 0.9f, IPAddress.Parse("100.64.0.1"), "IpRangeCheck_RFC6598");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.TurnRelay);
    }

    [Fact]
    public void CgnatFallbackStrategy_SymmetricNatWithPrediction_PortPredictionPunch()
    {
        var strategy = new CgnatFallbackStrategy(
            NullLogger<CgnatFallbackStrategy>.Instance, upnpClient: null);

        var natInfo = new NatInfo { Type = NatType.Symmetric, PublicAddress = IPAddress.Parse("203.0.113.1") };
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult, portPredictionConfidence: 0.8f);

        result.Should().Be(P2pStrategy.PortPredictionPunch);
    }

    [Fact]
    public void CgnatFallbackStrategy_SymmetricNatNoPrediction_TurnRelay()
    {
        var strategy = new CgnatFallbackStrategy(
            NullLogger<CgnatFallbackStrategy>.Instance, upnpClient: null);

        var natInfo = new NatInfo { Type = NatType.Symmetric, PublicAddress = IPAddress.Parse("203.0.113.1") };
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult, portPredictionConfidence: 0.1f);

        result.Should().Be(P2pStrategy.TurnRelay);
    }

    [Fact]
    public void CgnatFallbackStrategy_OpenNat_DirectHolePunch()
    {
        var strategy = new CgnatFallbackStrategy(
            NullLogger<CgnatFallbackStrategy>.Instance, upnpClient: null);

        var natInfo = new NatInfo { Type = NatType.Open, PublicAddress = IPAddress.Parse("1.2.3.4") };
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("1.2.3.4"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.DirectHolePunch);
    }

    [Fact]
    public void PortPredictor_LinearPattern_DetectedCorrectly()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var predictor = new PortPredictor(
            new StunClient(stunServers, NullLogger<StunClient>.Instance),
            NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([10000, 10010, 10020, 10030, 10040]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Linear);
        prediction.PredictedPort.Should().Be(10050);
        prediction.Confidence.Should().BeGreaterThan(0.5f);
    }

    [Fact]
    public void PortPredictor_RandomPattern_DetectedCorrectly()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var predictor = new PortPredictor(
            new StunClient(stunServers, NullLogger<StunClient>.Instance),
            NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([10000, 45000, 20001, 55000, 30000]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Random);
        prediction.Confidence.Should().BeLessThan(0.5f);
    }

    [Fact]
    public void PortPredictor_InsufficientSamples_Throws()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var predictor = new PortPredictor(
            new StunClient(stunServers, NullLogger<StunClient>.Instance),
            NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([10000]);

        var act = () => predictor.PredictNextPort();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void PortPredictor_ConstantIncrement_HighConfidence()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var predictor = new PortPredictor(
            new StunClient(stunServers, NullLogger<StunClient>.Instance),
            NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([50000, 50001, 50002, 50003, 50004, 50005]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Linear);
        prediction.PredictedPort.Should().Be(50006);
        prediction.Confidence.Should().BeGreaterThan(0.8f);
    }

    [Fact]
    public void CgnatDetectionResult_DefaultValues()
    {
        var result = new CgnatDetectionResult(true, 0.9f, IPAddress.Parse("100.64.0.1"), "IpRangeCheck_RFC6598");

        result.IsCgnat.Should().BeTrue();
        result.Confidence.Should().Be(0.9f);
        result.PublicIp.Should().Be(IPAddress.Parse("100.64.0.1"));
        result.DetectionMethod.Should().Be("IpRangeCheck_RFC6598");
    }
}
