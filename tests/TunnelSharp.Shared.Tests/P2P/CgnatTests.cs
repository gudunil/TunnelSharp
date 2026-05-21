using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class CgnatTests
{
    [Fact]
    public void CgnatDetectionResult_Constructor_ClampsConfidence()
    {
        var result = new CgnatDetectionResult(true, 1.5f, IPAddress.Any, "test");
        result.Confidence.Should().Be(1f);

        var result2 = new CgnatDetectionResult(true, -0.5f, IPAddress.Any, "test");
        result2.Confidence.Should().Be(0f);
    }

    [Fact]
    public void CgnatDetectionResult_ToString_ContainsKeyInfo()
    {
        var result = new CgnatDetectionResult(true, 0.8f, IPAddress.Parse("100.64.0.1"), "IpRangeCheck");
        var str = result.ToString();
        str.Should().Contain("IsCgnat=True");
        str.Should().Contain("0.80");
        str.Should().Contain("100.64.0.1");
    }

    [Theory]
    [InlineData("100.64.0.1", true, 0.95f, "IpRangeCheck_RFC6598")]
    [InlineData("100.127.255.255", true, 0.95f, "IpRangeCheck_RFC6598")]
    [InlineData("100.63.0.1", false, 0f, "IpRangeCheck")]
    [InlineData("100.128.0.1", false, 0f, "IpRangeCheck")]
    [InlineData("64.0.0.1", true, 0.7f, "IpRangeCheck_CarrierGrade64")]
    [InlineData("71.255.255.255", true, 0.7f, "IpRangeCheck_CarrierGrade64")]
    [InlineData("72.0.0.1", true, 0.7f, "IpRangeCheck_CarrierGrade64")]
    [InlineData("95.255.255.255", true, 0.7f, "IpRangeCheck_CarrierGrade64")]
    [InlineData("96.0.0.1", false, 0f, "IpRangeCheck")]
    [InlineData("49.0.0.1", true, 0.3f, "IpRangeCheck_SharedCarrier")]
    [InlineData("50.0.0.1", true, 0.3f, "IpRangeCheck_SharedCarrier")]
    [InlineData("8.8.8.8", false, 0f, "IpRangeCheck")]
    [InlineData("192.168.1.1", false, 0f, "IpRangeCheck")]
    [InlineData("203.0.113.1", false, 0f, "IpRangeCheck")]
    public void CheckCgnatIpRange_KnownRanges_ReturnsExpected(string ip, bool expectedCgnat, float minConfidence, string expectedMethod)
    {
        var address = IPAddress.Parse(ip);
        var result = CgnatDetector.CheckCgnatIpRange(address);

        result.IsCgnat.Should().Be(expectedCgnat);
        if (expectedCgnat)
            result.Confidence.Should().BeGreaterOrEqualTo(minConfidence);
        result.Method.Should().Be(expectedMethod);
    }

    [Fact]
    public void CheckCgnatIpRange_IPv6_ReturnsNotCgnat()
    {
        var address = IPAddress.Parse("::1");
        var result = CgnatDetector.CheckCgnatIpRange(address);

        result.IsCgnat.Should().BeFalse();
        result.Method.Should().Be("IpRangeCheck");
    }

    [Fact]
    public void PortPredictor_LinearPattern_DetectsLinearAndPredicts()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([50000, 50002, 50004, 50006, 50008]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Linear);
        prediction.PredictedPort.Should().Be(50010);
        prediction.Confidence.Should().BeGreaterThan(0.5f);
    }

    [Fact]
    public void PortPredictor_LinearPattern_ConstantDelta()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([10000, 10100, 10200, 10300]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Linear);
        prediction.PredictedPort.Should().Be(10400);
        prediction.Confidence.Should().BeGreaterThan(0.7f);
    }

    [Fact]
    public void PortPredictor_RandomPattern_LowConfidence()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([10000, 55000, 20001, 40000, 30002]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Random);
        prediction.Confidence.Should().BeLessThan(0.3f);
    }

    [Fact]
    public void PortPredictor_NegativeDeltas_DetectedAsRandom()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        predictor.AnalyzeFromPorts([50000, 49990, 49980, 49970]);

        var prediction = predictor.PredictNextPort();
        prediction.Pattern.Should().Be(PortPattern.Random);
    }

    [Fact]
    public void PortPredictor_PredictNextPort_WithoutSamples_Throws()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        var act = () => predictor.PredictNextPort();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void PortPredictor_CollectMappingSamples_LessThan2_Throws()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        var act = async () => await predictor.CollectMappingSamplesAsync(0, 1, CancellationToken.None);
        act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void PortPredictor_GetPredictionConfidence_InitialValue()
    {
        var stunClient = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);
        var predictor = new PortPredictor(stunClient, NullLogger<PortPredictor>.Instance);

        predictor.GetPredictionConfidence().Should().Be(0f);
    }

    [Fact]
    public void PortPrediction_Constructor_ClampsConfidence()
    {
        var prediction = new PortPrediction(5000, 1024, 65535, 2.0f, PortPattern.Linear);
        prediction.Confidence.Should().Be(1f);

        var prediction2 = new PortPrediction(5000, 1024, 65535, -1.0f, PortPattern.Random);
        prediction2.Confidence.Should().Be(0f);
    }

    [Fact]
    public void PortPrediction_ToString_ContainsKeyInfo()
    {
        var prediction = new PortPrediction(50010, 50000, 50020, 0.9f, PortPattern.Linear);
        var str = prediction.ToString();
        str.Should().Contain("Port=50010");
        str.Should().Contain("50000-50020");
        str.Should().Contain("0.90");
        str.Should().Contain("Linear");
    }

    [Fact]
    public void CgnatFallbackStrategy_ConeNatWithoutCgnat_DirectHolePunch()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.FullCone, IPAddress.Parse("203.0.113.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.DirectHolePunch);
    }

    [Fact]
    public void CgnatFallbackStrategy_RestrictedConeNatWithoutCgnat_DirectHolePunch()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.RestrictedCone, IPAddress.Parse("203.0.113.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.DirectHolePunch);
    }

    [Fact]
    public void CgnatFallbackStrategy_PortRestrictedConeNatWithoutCgnat_DirectHolePunch()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.PortRestrictedCone, IPAddress.Parse("203.0.113.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.DirectHolePunch);
    }

    [Fact]
    public void CgnatFallbackStrategy_CgnatWithUpnp_UpnpMapping()
    {
        using var upnpClient = new UpnpClient(NullLogger<UpnpClient>.Instance);
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance, upnpClient);
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("100.64.0.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(true, 0.95f, IPAddress.Parse("100.64.0.1"), "IpRangeCheck_RFC6598");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.UpnpMapping);
    }

    [Fact]
    public void CgnatFallbackStrategy_SymmetricWithPredictablePorts_PortPredictionPunch()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("100.64.0.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(true, 0.8f, IPAddress.Parse("100.64.0.1"), "MappingConsistency");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult, portPredictionConfidence: 0.8f);

        result.Should().Be(P2pStrategy.PortPredictionPunch);
    }

    [Fact]
    public void CgnatFallbackStrategy_SymmetricWithRandomPorts_TurnRelay()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("100.64.0.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(true, 0.8f, IPAddress.Parse("100.64.0.1"), "MappingConsistency");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult, portPredictionConfidence: 0.1f);

        result.Should().Be(P2pStrategy.TurnRelay);
    }

    [Fact]
    public void CgnatFallbackStrategy_CgnatWithoutUpnp_SymmetricNat_TurnRelay()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("100.64.0.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(true, 0.8f, IPAddress.Parse("100.64.0.1"), "MappingConsistency");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult, portPredictionConfidence: 0.1f);

        result.Should().Be(P2pStrategy.TurnRelay);
    }

    [Fact]
    public void CgnatFallbackStrategy_OpenNat_DirectHolePunch()
    {
        var strategy = new CgnatFallbackStrategy(NullLogger<CgnatFallbackStrategy>.Instance);
        var natInfo = new NatInfo(NatType.Open, IPAddress.Parse("203.0.113.1"), 12345, null);
        var cgnatResult = new CgnatDetectionResult(false, 0f, IPAddress.Parse("203.0.113.1"), "IpRangeCheck");

        var result = strategy.DetermineStrategy(natInfo, cgnatResult);

        result.Should().Be(P2pStrategy.DirectHolePunch);
    }

    [Fact]
    public void UpnpClient_BuildSsdpSearchMessage_ContainsRequiredHeaders()
    {
        var message = UpnpClient.BuildSsdpSearchMessage();
        var messageStr = Encoding.UTF8.GetString(message);

        messageStr.Should().Contain("M-SEARCH * HTTP/1.1");
        messageStr.Should().Contain("HOST: 239.255.255.250:1900");
        messageStr.Should().Contain("ST: urn:schemas-upnp-org:device:InternetGatewayDevice:1");
        messageStr.Should().Contain("MAN: \"ssdp:discover\"");
        messageStr.Should().Contain("MX: 3");
    }

    [Fact]
    public void UpnpClient_ParseSsdpLocation_ExtractsLocation()
    {
        var response = "HTTP/1.1 200 OK\r\n" +
                       "LOCATION: http://192.168.1.1:49152/gateway.xml\r\n" +
                       "ST: urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n\r\n";

        var location = UpnpClient.ParseSsdpLocation(response);
        location.Should().Be("http://192.168.1.1:49152/gateway.xml");
    }

    [Fact]
    public void UpnpClient_ParseSsdpLocation_NoLocation_ReturnsNull()
    {
        var response = "HTTP/1.1 200 OK\r\nST: some:other:device\r\n\r\n";

        var location = UpnpClient.ParseSsdpLocation(response);
        location.Should().BeNull();
    }

    [Fact]
    public void UpnpClient_AddPortMapping_InvalidPort_Throws()
    {
        using var client = new UpnpClient(NullLogger<UpnpClient>.Instance);

        var act = async () => await client.AddPortMappingAsync(0, 8080, "TCP", "test", 3600, CancellationToken.None);
        act.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var act2 = async () => await client.AddPortMappingAsync(8080, 0, "TCP", "test", 3600, CancellationToken.None);
        act2.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var act3 = async () => await client.AddPortMappingAsync(8080, 8080, "ICMP", "test", 3600, CancellationToken.None);
        act3.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public void UpnpClient_DeletePortMapping_InvalidPort_Throws()
    {
        using var client = new UpnpClient(NullLogger<UpnpClient>.Instance);

        var act = async () => await client.DeletePortMappingAsync(0, "TCP", CancellationToken.None);
        act.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var act2 = async () => await client.DeletePortMappingAsync(8080, "ICMP", CancellationToken.None);
        act2.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public void UpnpClient_Dispose_CalledMultipleTimes_DoesNotThrow()
    {
        var client = new UpnpClient(NullLogger<UpnpClient>.Instance);
        client.Dispose();
        client.Dispose();
    }

    [Fact]
    public void UpnpClient_Dispose_ThenUse_ThrowsObjectDisposedException()
    {
        var client = new UpnpClient(NullLogger<UpnpClient>.Instance);
        client.Dispose();

        var act = async () => await client.DiscoverGatewayAsync(CancellationToken.None);
        act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void UpnpGatewayInfo_Constructor_SetsProperties()
    {
        var url = new Uri("http://192.168.1.1:49152/gateway.xml");
        var ip = IPAddress.Parse("203.0.113.1");

        var info = new UpnpGatewayInfo(url, ip, "TestGateway");

        info.GatewayUrl.Should().Be(url);
        info.ExternalIp.Should().Be(ip);
        info.FriendlyName.Should().Be("TestGateway");
    }

    [Fact]
    public void UpnpGatewayInfo_NullUrl_Throws()
    {
        var act = () => new UpnpGatewayInfo(null!, IPAddress.Any, "test");
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void UpnpGatewayInfo_NullFriendlyName_Throws()
    {
        var act = () => new UpnpGatewayInfo(new Uri("http://localhost"), IPAddress.Any, null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void UpnpGatewayInfo_ToString_ContainsKeyInfo()
    {
        var info = new UpnpGatewayInfo(
            new Uri("http://192.168.1.1:49152/gateway.xml"),
            IPAddress.Parse("203.0.113.1"),
            "MyRouter");

        var str = info.ToString();
        str.Should().Contain("192.168.1.1");
        str.Should().Contain("203.0.113.1");
        str.Should().Contain("MyRouter");
    }

    [Fact]
    public void NatPmpClient_BuildGetExternalAddressRequest_CorrectFormat()
    {
        var request = NatPmpClient.BuildGetExternalAddressRequest();

        request.Length.Should().Be(4);
        request[0].Should().Be(0);
        request[1].Should().Be(0);
        request[2].Should().Be(0);
        request[3].Should().Be(0);
    }

    [Fact]
    public void NatPmpClient_BuildMapPortRequest_Tcp_CorrectFormat()
    {
        var request = NatPmpClient.BuildMapPortRequest(2, 8080, 9090, 7200);

        request.Length.Should().Be(12);
        request[0].Should().Be(0);
        request[1].Should().Be(2);
        ((request[4] << 8) | request[5]).Should().Be(8080);
        ((request[6] << 8) | request[7]).Should().Be(9090);
        ((request[8] << 24) | (request[9] << 16) | (request[10] << 8) | request[11]).Should().Be(7200);
    }

    [Fact]
    public void NatPmpClient_BuildMapPortRequest_Udp_CorrectFormat()
    {
        var request = NatPmpClient.BuildMapPortRequest(1, 53, 53, 300);

        request.Length.Should().Be(12);
        request[0].Should().Be(0);
        request[1].Should().Be(1);
        ((request[4] << 8) | request[5]).Should().Be(53);
        ((request[6] << 8) | request[7]).Should().Be(53);
        ((request[8] << 24) | (request[9] << 16) | (request[10] << 8) | request[11]).Should().Be(300);
    }

    [Fact]
    public void NatPmpClient_ParseExternalAddressResponse_ValidResponse_ReturnsIp()
    {
        var response = new byte[12];
        response[0] = 0;
        response[1] = 0x80;
        response[2] = 0;
        response[3] = 0;
        response[4] = 0;
        response[5] = 0;
        response[6] = 0;
        response[7] = 0;
        response[8] = 203;
        response[9] = 0;
        response[10] = 113;
        response[11] = 1;

        var ip = NatPmpClient.ParseExternalAddressResponse(response);

        ip.Should().NotBeNull();
        ip.Should().Be(IPAddress.Parse("203.0.113.1"));
    }

    [Fact]
    public void NatPmpClient_ParseExternalAddressResponse_ErrorCode_ReturnsNull()
    {
        var response = new byte[12];
        response[0] = 0;
        response[1] = 0x80;
        response[2] = 0;
        response[3] = 3;

        var ip = NatPmpClient.ParseExternalAddressResponse(response);
        ip.Should().BeNull();
    }

    [Fact]
    public void NatPmpClient_ParseExternalAddressResponse_TooShort_ReturnsNull()
    {
        var response = new byte[8];

        var ip = NatPmpClient.ParseExternalAddressResponse(response);
        ip.Should().BeNull();
    }

    [Fact]
    public void NatPmpClient_ParseMapPortResponse_ValidResponse_ReturnsPort()
    {
        var response = new byte[16];
        response[0] = 0;
        response[1] = 0x82;
        response[2] = 0;
        response[3] = 0;
        response[8] = (byte)(8080 >> 8);
        response[9] = (byte)(8080 & 0xFF);
        response[10] = (byte)(9090 >> 8);
        response[11] = (byte)(9090 & 0xFF);

        var port = NatPmpClient.ParseMapPortResponse(response, 2);

        port.Should().Be(9090);
    }

    [Fact]
    public void NatPmpClient_ParseMapPortResponse_ErrorCode_ReturnsZero()
    {
        var response = new byte[16];
        response[0] = 0;
        response[1] = 0x82;
        response[2] = 0;
        response[3] = 4;

        var port = NatPmpClient.ParseMapPortResponse(response, 2);
        port.Should().Be(0);
    }

    [Fact]
    public void NatPmpClient_ParseMapPortResponse_TooShort_ReturnsZero()
    {
        var response = new byte[10];

        var port = NatPmpClient.ParseMapPortResponse(response, 2);
        port.Should().Be(0);
    }

    [Fact]
    public void NatPmpClient_MapPortAsync_InvalidPort_Throws()
    {
        using var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);

        var act = async () => await client.MapPortAsync(0, 8080, "TCP", 3600, CancellationToken.None);
        act.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var act2 = async () => await client.MapPortAsync(8080, -1, "TCP", 3600, CancellationToken.None);
        act2.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var act3 = async () => await client.MapPortAsync(8080, 8080, "ICMP", 3600, CancellationToken.None);
        act3.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public void NatPmpClient_Dispose_CalledMultipleTimes_DoesNotThrow()
    {
        var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);
        client.Dispose();
        client.Dispose();
    }

    [Fact]
    public void NatPmpClient_Dispose_ThenUse_ThrowsObjectDisposedException()
    {
        var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);
        client.Dispose();

        var act = async () => await client.GetExternalAddressAsync(CancellationToken.None);
        act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void P2pStrategy_Enum_HasExpectedValues()
    {
        Enum.GetValues<P2pStrategy>().Should().Contain([
            P2pStrategy.DirectHolePunch,
            P2pStrategy.PortPredictionPunch,
            P2pStrategy.UpnpMapping,
            P2pStrategy.TurnRelay]);
    }

    [Fact]
    public void PortPattern_Enum_HasExpectedValues()
    {
        Enum.GetValues<PortPattern>().Should().Contain([
            PortPattern.Linear,
            PortPattern.Random]);
    }
}
