using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class CgnatIntegrationTests
{
    [Trait("Category", "Integration")]
    [Fact]
    public async Task UpnpClient_DiscoverGatewayAsync_NoGateway_ReturnsNull()
    {
        using var client = new UpnpClient(NullLogger<UpnpClient>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await client.DiscoverGatewayAsync(cts.Token);

        result.Should().BeNull();
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task UpnpClient_DiscoverGatewayAsync_WithMockSsdpServer_ReturnsGateway()
    {
        using var ssdpServer = new UdpClient(new IPEndPoint(IPAddress.Any, 1900));
        var serverTask = Task.Run(async () =>
        {
            var receiveResult = await ssdpServer.ReceiveAsync();
            var request = Encoding.UTF8.GetString(receiveResult.Buffer);
            request.Should().Contain("M-SEARCH");
            request.Should().Contain("InternetGatewayDevice");

            var response = "HTTP/1.1 200 OK\r\n" +
                           "CACHE-CONTROL: max-age=1800\r\n" +
                           "LOCATION: http://127.0.0.1:49152/gateway.xml\r\n" +
                           "ST: urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n" +
                           "USN: uuid:upnp-IGD::urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n\r\n";

            var responseBytes = Encoding.UTF8.GetBytes(response);
            await ssdpServer.SendAsync(responseBytes, responseBytes.Length, receiveResult.RemoteEndPoint);
        });

        using var client = new UpnpClient(NullLogger<UpnpClient>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await client.DiscoverGatewayAsync(cts.Token);

        await serverTask;

        result.Should().NotBeNull();
        result!.FriendlyName.Should().NotBeNullOrEmpty();
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task NatPmpClient_GetExternalAddressAsync_NoGateway_ReturnsNull()
    {
        using var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await client.GetExternalAddressAsync(cts.Token);

        result.Should().BeNull();
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task NatPmpClient_MapPortAsync_NoGateway_ReturnsZero()
    {
        using var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await client.MapPortAsync(8080, 9090, "TCP", 3600, cts.Token);

        result.Should().Be(0);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task NatPmpClient_WithMockServer_GetExternalAddress_ReturnsIp()
    {
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 5351));
        var serverEndpoint = (IPEndPoint)mockServer.Client.LocalEndPoint!;

        var serverTask = Task.Run(async () =>
        {
            var receiveResult = await mockServer.ReceiveAsync();
            var request = receiveResult.Buffer;

            request.Length.Should().Be(4);
            request[0].Should().Be(0);
            request[1].Should().Be(0);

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

            await mockServer.SendAsync(response, response.Length, receiveResult.RemoteEndPoint);
        });

        using var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var result = await client.GetExternalAddressAsync(cts.Token);

        await serverTask;

        result.Should().NotBeNull();
        result.Should().Be(IPAddress.Parse("203.0.113.1"));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task NatPmpClient_WithMockServer_MapPort_ReturnsMappedPort()
    {
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 5351));

        var serverTask = Task.Run(async () =>
        {
            var receiveResult = await mockServer.ReceiveAsync();
            var request = receiveResult.Buffer;

            request.Length.Should().Be(12);
            request[0].Should().Be(0);
            request[1].Should().Be(2);

            var response = new byte[16];
            response[0] = 0;
            response[1] = 0x82;
            response[2] = 0;
            response[3] = 0;
            response[8] = (byte)(8080 >> 8);
            response[9] = (byte)(8080 & 0xFF);
            response[10] = (byte)(9090 >> 8);
            response[11] = (byte)(9090 & 0xFF);
            response[12] = (byte)(3600 >> 24);
            response[13] = (byte)((3600 >> 16) & 0xFF);
            response[14] = (byte)((3600 >> 8) & 0xFF);
            response[15] = (byte)(3600 & 0xFF);

            await mockServer.SendAsync(response, response.Length, receiveResult.RemoteEndPoint);
        });

        using var client = new NatPmpClient(IPAddress.Loopback, NullLogger<NatPmpClient>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var result = await client.MapPortAsync(8080, 9090, "TCP", 3600, cts.Token);

        await serverTask;

        result.Should().Be(9090);
    }
}
