using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class StunClientTests
{
    [Fact]
    public void ParseStunServerAddress_StunPrefix_ParsesCorrectly()
    {
        var endpoint = StunClient.ParseStunServerAddress("stun:stun.l.google.com:19302");

        endpoint.Port.Should().Be(19302);
        endpoint.Address.Should().NotBe(IPAddress.None);
    }

    [Fact]
    public void ParseStunServerAddress_HostPort_ParsesCorrectly()
    {
        var endpoint = StunClient.ParseStunServerAddress("stun.l.google.com:19302");

        endpoint.Port.Should().Be(19302);
        endpoint.Address.Should().NotBe(IPAddress.None);
    }

    [Fact]
    public void ParseStunServerAddress_HostOnly_UsesDefaultPort()
    {
        var endpoint = StunClient.ParseStunServerAddress("stun.l.google.com");

        endpoint.Port.Should().Be(3478);
        endpoint.Address.Should().NotBe(IPAddress.None);
    }

    [Fact]
    public void ParseStunServerAddress_EmptyString_ThrowsFormatException()
    {
        var act = () => StunClient.ParseStunServerAddress("");

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void ParseStunServerAddress_NullString_ThrowsFormatException()
    {
        var act = () => StunClient.ParseStunServerAddress(null!);

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void ParseStunServerAddress_StunPrefixWithSlashes_ParsesCorrectly()
    {
        var endpoint = StunClient.ParseStunServerAddress("stun://stun.l.google.com:19302");

        endpoint.Port.Should().Be(19302);
        endpoint.Address.Should().NotBe(IPAddress.None);
    }

    [Fact]
    public void ParseStunServers_MultipleServers_ParsesAll()
    {
        var servers = new[] { "stun:stun.l.google.com:19302", "stun:stun1.l.google.com:3478" };

        var endpoints = StunClient.ParseStunServers(servers);

        endpoints.Should().HaveCount(2);
        endpoints[0].Port.Should().Be(19302);
        endpoints[1].Port.Should().Be(3478);
    }

    [Fact]
    public void Constructor_EmptyServers_ThrowsArgumentException()
    {
        var act = () => new StunClient([], NullLogger<StunClient>.Instance);

        act.Should().Throw<ArgumentException>()
           .WithMessage("*At least one STUN server*");
    }

    [Fact]
    public void Constructor_NullServers_ThrowsArgumentException()
    {
        var act = () => new StunClient(null!, NullLogger<StunClient>.Instance);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Dispose_CalledOnce_ThrowsObjectDisposedException()
    {
        var client = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);

        client.Dispose();

        var act = async () => await client.GetPublicAddressAsync(CancellationToken.None);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void Dispose_CalledMultipleTimes_DoesNotThrow()
    {
        var client = new StunClient(
            [new IPEndPoint(IPAddress.Loopback, 3478)],
            NullLogger<StunClient>.Instance);

        client.Dispose();
        client.Dispose();
    }

    [Fact]
    public async Task GetPublicAddressAsync_AllServersFail_ThrowsInvalidOperationException()
    {
        using var client = new StunClient(
            [new IPEndPoint(IPAddress.Parse("192.0.2.1"), 3478)],
            NullLogger<StunClient>.Instance,
            TimeSpan.FromMilliseconds(100));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var act = async () => await client.GetPublicAddressAsync(cts.Token);

        await act.Should().ThrowAsync<InvalidOperationException>()
           .WithMessage("*All STUN servers failed*");
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task StunClient_WithMockServer_ReturnsPublicAddress()
    {
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverEndpoint = (IPEndPoint)mockServer.Client.LocalEndPoint!;

        var serverTask = Task.Run(async () =>
        {
            var receiveResult = await mockServer.ReceiveAsync();
            var request = StunMessage.Deserialize(receiveResult.Buffer);
            request.MessageType.Should().Be(StunMessageType.BindingRequest);

            var response = BuildBindingResponse(request.TransactionId, IPAddress.Parse("203.0.113.1"), 12345);
            var responseData = response.Serialize();
            await mockServer.SendAsync(responseData, responseData.Length, receiveResult.RemoteEndPoint);
        });

        using var client = new StunClient(
            [serverEndpoint],
            NullLogger<StunClient>.Instance,
            TimeSpan.FromSeconds(5));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await client.GetPublicAddressAsync(cts.Token);

        result.Address.Should().Be(IPAddress.Parse("203.0.113.1"));
        result.Port.Should().Be(12345);

        await serverTask;
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task StunClient_ServerFailover_TriesNextServer()
    {
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var workingEndpoint = (IPEndPoint)mockServer.Client.LocalEndPoint!;
        var failingEndpoint = new IPEndPoint(IPAddress.Parse("192.0.2.1"), 3478);

        var serverTask = Task.Run(async () =>
        {
            var receiveResult = await mockServer.ReceiveAsync();
            var request = StunMessage.Deserialize(receiveResult.Buffer);

            var response = BuildBindingResponse(request.TransactionId, IPAddress.Parse("198.51.100.1"), 54321);
            var responseData = response.Serialize();
            await mockServer.SendAsync(responseData, responseData.Length, receiveResult.RemoteEndPoint);
        });

        using var client = new StunClient(
            [failingEndpoint, workingEndpoint],
            NullLogger<StunClient>.Instance,
            TimeSpan.FromMilliseconds(500));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var result = await client.GetPublicAddressAsync(cts.Token);

        result.Address.Should().Be(IPAddress.Parse("198.51.100.1"));
        result.Port.Should().Be(54321);

        await serverTask;
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task NatDetector_WithMockServer_DetectsNatType()
    {
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverEndpoint = (IPEndPoint)mockServer.Client.LocalEndPoint!;

        var serverTask = Task.Run(async () =>
        {
            var receiveResult = await mockServer.ReceiveAsync();
            var request = StunMessage.Deserialize(receiveResult.Buffer);

            var response = BuildBindingResponse(request.TransactionId, IPAddress.Parse("203.0.113.1"), 12345);
            var responseData = response.Serialize();
            await mockServer.SendAsync(responseData, responseData.Length, receiveResult.RemoteEndPoint);
        });

        var detector = new NatDetector(NullLogger<NatDetector>.Instance, TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await detector.DetectAsync(serverEndpoint, null, cts.Token);

        result.Type.Should().NotBe(NatType.Unknown);
        result.PublicAddress.Should().NotBeNull();

        await serverTask;
    }

    private static StunMessage BuildBindingResponse(byte[] transactionId, IPAddress mappedIp, int mappedPort)
    {
        var xorPort = (ushort)(mappedPort ^ (StunMessage.MagicCookie >> 16));
        var ipBytes = mappedIp.GetAddressBytes();

        var cookieBytes = new byte[4];
        cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
        cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
        cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
        cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

        var xorIpBytes = new byte[4];
        for (int i = 0; i < 4; i++)
            xorIpBytes[i] = (byte)(ipBytes[i] ^ cookieBytes[i]);

        var xorMappedValue = new byte[8];
        xorMappedValue[1] = 0x01;
        xorMappedValue[2] = (byte)(xorPort >> 8);
        xorMappedValue[3] = (byte)(xorPort & 0xFF);
        Array.Copy(xorIpBytes, 0, xorMappedValue, 4, 4);

        var softwareValue = Encoding.UTF8.GetBytes("MockSTUN/1.0");

        return new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [
                new StunAttribute((ushort)StunAttributeType.XorMappedAddress, xorMappedValue),
                new StunAttribute((ushort)StunAttributeType.Software, softwareValue)
            ]);
    }
}
