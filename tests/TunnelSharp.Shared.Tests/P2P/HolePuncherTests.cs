using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class HolePuncherTests
{
    [Fact]
    public void CanPunch_BothConeNat_ReturnsTrue()
    {
        HolePuncher.CanPunch(NatType.FullCone, NatType.FullCone).Should().BeTrue();
        HolePuncher.CanPunch(NatType.RestrictedCone, NatType.PortRestrictedCone).Should().BeTrue();
        HolePuncher.CanPunch(NatType.FullCone, NatType.PortRestrictedCone).Should().BeTrue();
    }

    [Fact]
    public void CanPunch_SymmetricAndCone_ReturnsTrue()
    {
        HolePuncher.CanPunch(NatType.Symmetric, NatType.FullCone).Should().BeTrue();
        HolePuncher.CanPunch(NatType.FullCone, NatType.Symmetric).Should().BeTrue();
        HolePuncher.CanPunch(NatType.Symmetric, NatType.RestrictedCone).Should().BeTrue();
    }

    [Fact]
    public void CanPunch_BothSymmetric_ReturnsFalse()
    {
        HolePuncher.CanPunch(NatType.Symmetric, NatType.Symmetric).Should().BeFalse();
    }

    [Fact]
    public void CanPunch_UnknownNat_ReturnsFalse()
    {
        HolePuncher.CanPunch(NatType.Unknown, NatType.FullCone).Should().BeFalse();
        HolePuncher.CanPunch(NatType.FullCone, NatType.Unknown).Should().BeFalse();
        HolePuncher.CanPunch(NatType.Unknown, NatType.Unknown).Should().BeFalse();
    }

    [Fact]
    public void CanPunch_OpenNetwork_ReturnsTrue()
    {
        HolePuncher.CanPunch(NatType.Open, NatType.Open).Should().BeTrue();
        HolePuncher.CanPunch(NatType.Open, NatType.FullCone).Should().BeTrue();
    }

    [Fact]
    public void RequiresPortPrediction_SymmetricAndCone_ReturnsTrue()
    {
        HolePuncher.RequiresPortPrediction(NatType.Symmetric, NatType.FullCone).Should().BeTrue();
        HolePuncher.RequiresPortPrediction(NatType.FullCone, NatType.Symmetric).Should().BeTrue();
    }

    [Fact]
    public void RequiresPortPrediction_BothCone_ReturnsFalse()
    {
        HolePuncher.RequiresPortPrediction(NatType.FullCone, NatType.FullCone).Should().BeFalse();
    }

    [Fact]
    public void RequiresPortPrediction_BothSymmetric_ReturnsFalse()
    {
        HolePuncher.RequiresPortPrediction(NatType.Symmetric, NatType.Symmetric).Should().BeFalse();
    }

    [Fact]
    public void IsPunchMessage_ValidPunch_ReturnsTrue()
    {
        var data = Encoding.UTF8.GetBytes("PUNCH");
        HolePuncher.IsPunchMessage(data).Should().BeTrue();
    }

    [Fact]
    public void IsPunchMessage_InvalidData_ReturnsFalse()
    {
        var data = Encoding.UTF8.GetBytes("HELLO");
        HolePuncher.IsPunchMessage(data).Should().BeFalse();
    }

    [Fact]
    public void IsPunchAck_ValidAck_ReturnsTrue()
    {
        var data = Encoding.UTF8.GetBytes("PUNCH_ACK");
        HolePuncher.IsPunchAck(data).Should().BeTrue();
    }

    [Fact]
    public void IsPunchAck_InvalidData_ReturnsFalse()
    {
        var data = Encoding.UTF8.GetBytes("PUNCH");
        HolePuncher.IsPunchAck(data).Should().BeFalse();
    }

    [Fact]
    public void GeneratePredictionPorts_CentersOnKnownPort()
    {
        var ports = HolePuncher.GeneratePredictionPorts(5000, rangeSize: 5);

        ports.Should().Contain(5000);
        ports.Should().Contain(5001);
        ports.Should().Contain(4999);
        ports.Should().Contain(5005);
        ports.Should().Contain(4995);
    }

    [Fact]
    public void GeneratePredictionPorts_RespectsPortBounds()
    {
        var lowPorts = HolePuncher.GeneratePredictionPorts(1025, rangeSize: 5);
        lowPorts.Should().OnlyContain(p => p >= 1024);

        var highPorts = HolePuncher.GeneratePredictionPorts(65530, rangeSize: 5);
        highPorts.Should().OnlyContain(p => p <= 65535);
    }

    [Fact]
    public async Task PunchAsync_BothSymmetricNat_ReturnsFailure()
    {
        var logger = Substitute.For<ILogger<HolePuncher>>();
        var puncher = new HolePuncher(logger);

        var localEP = new IPEndPoint(IPAddress.Loopback, 10000);
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 20000);

        var result = await puncher.PunchAsync(
            localEP, remoteEP,
            NatType.Symmetric, NatType.Symmetric,
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("Symmetric NAT");
    }

    [Fact]
    public async Task PunchAsync_UnknownNat_ReturnsFailure()
    {
        var logger = Substitute.For<ILogger<HolePuncher>>();
        var puncher = new HolePuncher(logger);

        var localEP = new IPEndPoint(IPAddress.Loopback, 10001);
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 20001);

        var result = await puncher.PunchAsync(
            localEP, remoteEP,
            NatType.Unknown, NatType.FullCone,
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("Unknown NAT type");
    }
}

public sealed class P2pSignalMessageTests
{
    [Fact]
    public void Serialize_Deserialize_RoundTrips()
    {
        var message = new P2pSignalMessage(
            P2pSignalType.CandidateExchange,
            "client-1",
            "{\"publicAddress\":\"1.2.3.4:5000\",\"natType\":\"FullCone\"}");

        var data = message.Serialize();
        var parsed = P2pSignalMessage.Deserialize(data);

        parsed.Type.Should().Be(P2pSignalType.CandidateExchange);
        parsed.SenderId.Should().Be("client-1");
        parsed.Payload.Should().Be(message.Payload);
    }

    [Fact]
    public void Serialize_Deserialize_WithNullPayload_RoundTrips()
    {
        var message = new P2pSignalMessage(P2pSignalType.KeepAlive, "client-2");

        var data = message.Serialize();
        var parsed = P2pSignalMessage.Deserialize(data);

        parsed.Type.Should().Be(P2pSignalType.KeepAlive);
        parsed.SenderId.Should().Be("client-2");
        parsed.Payload.Should().BeNull();
    }

    [Fact]
    public void Deserialize_TooShort_ThrowsInvalidDataException()
    {
        var data = new byte[2];

        var act = () => P2pSignalMessage.Deserialize(data);

        act.Should().Throw<InvalidDataException>()
           .WithMessage("*too short*");
    }

    [Fact]
    public void Deserialize_TruncatedSenderId_ThrowsInvalidDataException()
    {
        var data = new byte[3];
        data[0] = (byte)P2pSignalType.CandidateExchange;
        data[1] = 0;
        data[2] = 10;

        var act = () => P2pSignalMessage.Deserialize(data);

        act.Should().Throw<InvalidDataException>()
           .WithMessage("*truncated*");
    }

    [Fact]
    public void CreateCandidateExchange_CreatesValidMessage()
    {
        var message = P2pSignalMessage.CreateCandidateExchange(
            "sender-1", "10.0.0.1:5000", NatType.FullCone);

        message.Type.Should().Be(P2pSignalType.CandidateExchange);
        message.SenderId.Should().Be("sender-1");
        message.Payload.Should().NotBeNull();
    }

    [Fact]
    public void ParseCandidateInfo_ReturnsCorrectInfo()
    {
        var message = P2pSignalMessage.CreateCandidateExchange(
            "sender-1", "10.0.0.1:5000", NatType.PortRestrictedCone);

        var info = message.ParseCandidateInfo();

        info.Should().NotBeNull();
        info!.PublicAddress.Should().Be("10.0.0.1:5000");
        info.NatType.Should().Be(NatType.PortRestrictedCone);
    }

    [Fact]
    public void ParseCandidateInfo_WrongType_ReturnsNull()
    {
        var message = new P2pSignalMessage(P2pSignalType.ConnectRequest, "sender-1", "test");

        message.ParseCandidateInfo().Should().BeNull();
    }

    [Fact]
    public void ParseCandidateInfo_NullPayload_ReturnsNull()
    {
        var message = new P2pSignalMessage(P2pSignalType.CandidateExchange, "sender-1");

        message.ParseCandidateInfo().Should().BeNull();
    }

    [Fact]
    public void Serialize_AllSignalTypes_RoundTrips()
    {
        foreach (var type in Enum.GetValues<P2pSignalType>())
        {
            var message = new P2pSignalMessage(type, "test-sender", "test-payload");
            var data = message.Serialize();
            var parsed = P2pSignalMessage.Deserialize(data);

            parsed.Type.Should().Be(type);
            parsed.SenderId.Should().Be("test-sender");
            parsed.Payload.Should().Be("test-payload");
        }
    }
}

public sealed class PortPredictorTests
{
    private static PortPredictor CreatePredictor()
    {
        var servers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(servers, stunLogger);
        var logger = Substitute.For<ILogger<PortPredictor>>();
        return new PortPredictor(stunClient, logger);
    }

    [Fact]
    public void PredictNextPort_LessThan2Samples_ThrowsInvalidOperationException()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000]);

        var act = () => predictor.PredictNextPort();

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void PredictNextPort_ConsistentDelta_ReturnsLinearPattern()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000, 10002, 10004]);

        var result = predictor.PredictNextPort();

        result.Pattern.Should().Be(PortPattern.Linear);
        result.PredictedPort.Should().Be(10006);
    }

    [Fact]
    public void PredictNextPort_LargeConsistentDelta_ReturnsLinearPattern()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000, 10100, 10200]);

        var result = predictor.PredictNextPort();

        result.Pattern.Should().Be(PortPattern.Linear);
        result.PredictedPort.Should().Be(10300);
    }

    [Fact]
    public void PredictNextPort_RandomPorts_ReturnsRandomPattern()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000, 55000, 20000]);

        var result = predictor.PredictNextPort();

        result.Pattern.Should().Be(PortPattern.Random);
    }

    [Fact]
    public void PredictNextPort_IncrementalWithSmallVariance_ReturnsLinear()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000, 10010, 10019, 10031]);

        var result = predictor.PredictNextPort();

        result.Pattern.Should().Be(PortPattern.Linear);
    }

    [Fact]
    public void GetPredictionConfidence_AfterAnalysis_ReturnsValue()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000, 10002, 10004]);

        var confidence = predictor.GetPredictionConfidence();

        confidence.Should().BeGreaterThan(0f);
    }

    [Fact]
    public void PredictNextPort_RangeIsWithinValidPortBounds()
    {
        var predictor = CreatePredictor();
        predictor.AnalyzeFromPorts([10000, 10002, 10004]);

        var result = predictor.PredictNextPort();

        result.RangeMin.Should().BeGreaterOrEqualTo(1024);
        result.RangeMax.Should().BeLessOrEqualTo(65535);
    }
}

public sealed class P2pKeepAliveTests
{
    [Fact]
    public void IsKeepAliveMessage_KeepAlive_ReturnsTrue()
    {
        var data = Encoding.UTF8.GetBytes("KEEPALIVE");
        P2pKeepAlive.IsKeepAliveMessage(data).Should().BeTrue();
    }

    [Fact]
    public void IsKeepAliveMessage_KeepAliveAck_ReturnsTrue()
    {
        var data = Encoding.UTF8.GetBytes("KEEPALIVE_ACK");
        P2pKeepAlive.IsKeepAliveMessage(data).Should().BeTrue();
    }

    [Fact]
    public void IsKeepAliveMessage_OtherData_ReturnsFalse()
    {
        var data = Encoding.UTF8.GetBytes("PUNCH");
        P2pKeepAlive.IsKeepAliveMessage(data).Should().BeFalse();
    }

    [Fact]
    public async Task Start_Stop_CompletesCleanly()
    {
        using var udp = new UdpClient(0);
        var peerEP = new IPEndPoint(IPAddress.Loopback, 19999);
        var logger = Substitute.For<ILogger>();

        var keepAlive = new P2pKeepAlive(udp, peerEP, logger, TimeSpan.FromMilliseconds(100));
        keepAlive.Start();

        await Task.Delay(50);
        keepAlive.Stop();

        await keepAlive.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_DoesNotThrow()
    {
        using var udp = new UdpClient(0);
        var peerEP = new IPEndPoint(IPAddress.Loopback, 19998);
        var logger = Substitute.For<ILogger>();

        var keepAlive = new P2pKeepAlive(udp, peerEP, logger);

        await keepAlive.DisposeAsync();
        var act = async () => await keepAlive.DisposeAsync();
        await act.Should().NotThrowAsync();
    }

    [Fact]
#pragma warning disable xUnit1031
    public async Task Start_WhenDisposed_ThrowsObjectDisposedException()
#pragma warning restore xUnit1031
    {
        using var udp = new UdpClient(0);
        var peerEP = new IPEndPoint(IPAddress.Loopback, 19997);
        var logger = Substitute.For<ILogger>();

        var keepAlive = new P2pKeepAlive(udp, peerEP, logger);
        await keepAlive.DisposeAsync();

        var act = () => keepAlive.Start();
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
#pragma warning disable xUnit1031
    public async Task HandleMessage_KeepAlive_ReturnsTrue()
#pragma warning restore xUnit1031
    {
        using var udp = new UdpClient(0);
        var peerEP = new IPEndPoint(IPAddress.Loopback, 19996);
        var logger = Substitute.For<ILogger>();

        var keepAlive = new P2pKeepAlive(udp, peerEP, logger);
        var data = Encoding.UTF8.GetBytes("KEEPALIVE");
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 19995);

        keepAlive.HandleMessage(data, remoteEP).Should().BeTrue();
        await keepAlive.DisposeAsync();
    }

    [Fact]
#pragma warning disable xUnit1031
    public async Task HandleMessage_KeepAliveAck_ReturnsTrue()
#pragma warning restore xUnit1031
    {
        using var udp = new UdpClient(0);
        var peerEP = new IPEndPoint(IPAddress.Loopback, 19994);
        var logger = Substitute.For<ILogger>();

        var keepAlive = new P2pKeepAlive(udp, peerEP, logger);
        var data = Encoding.UTF8.GetBytes("KEEPALIVE_ACK");
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 19993);

        keepAlive.HandleMessage(data, remoteEP).Should().BeTrue();
        await keepAlive.DisposeAsync();
    }

    [Fact]
#pragma warning disable xUnit1031
    public async Task HandleMessage_OtherData_ReturnsFalse()
#pragma warning restore xUnit1031
    {
        using var udp = new UdpClient(0);
        var peerEP = new IPEndPoint(IPAddress.Loopback, 19992);
        var logger = Substitute.For<ILogger>();

        var keepAlive = new P2pKeepAlive(udp, peerEP, logger);
        var data = Encoding.UTF8.GetBytes("HELLO");
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 19991);

        keepAlive.HandleMessage(data, remoteEP).Should().BeFalse();
        await keepAlive.DisposeAsync();
    }
}

public sealed class HolePunchResultTests
{
    [Fact]
    public void SuccessResult_HasCorrectProperties()
    {
        using var udp = new UdpClient(0);
        var result = new HolePunchResult(true, udpClient: udp);

        result.Success.Should().BeTrue();
        result.UdpClient.Should().BeSameAs(udp);
        result.Error.Should().BeNull();
    }

    [Fact]
    public void FailureResult_HasCorrectProperties()
    {
        var result = new HolePunchResult(false, error: "timeout");

        result.Success.Should().BeFalse();
        result.UdpClient.Should().BeNull();
        result.Error.Should().Be("timeout");
    }

    [Fact]
    public void ToString_Success_ReturnsExpectedFormat()
    {
        var result = new HolePunchResult(true);
        result.ToString().Should().Contain("Success");
    }

    [Fact]
    public void ToString_Failure_ReturnsExpectedFormat()
    {
        var result = new HolePunchResult(false, error: "test error");
        result.ToString().Should().Contain("Failed").And.Contain("test error");
    }
}
