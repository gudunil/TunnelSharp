using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Models;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Tests.Protocol;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

/// <summary>
/// UDP 代理集成测试，验证端到端 UDP 代理功能
/// 测试 DNS 查询、游戏模拟、IoT 场景
/// </summary>
[Trait("Category", "Integration")]
public sealed class UdpProxyIntegrationTests : IAsyncLifetime
{
    private readonly Socket _testClient;
    private readonly IPEndPoint _proxyEndpoint;
    private UdpSessionManager? _sessionManager;
    private Multiplexer? _multiplexer;
    private UdpProxy? _udpProxy;

    public UdpProxyIntegrationTests()
    {
        _testClient = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _proxyEndpoint = new IPEndPoint(IPAddress.Loopback, 0);
    }

    public async Task InitializeAsync()
    {
        _sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        _multiplexer = new Multiplexer(transport);

        var bindEndpoint = new IPEndPoint(IPAddress.Loopback, 0);
        _udpProxy = new UdpProxy(bindEndpoint, _sessionManager, _multiplexer);

        await Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _testClient.Dispose();

        if (_udpProxy != null)
            await _udpProxy.DisposeAsync();

        if (_multiplexer != null)
            await _multiplexer.DisposeAsync();

        if (_sessionManager != null)
            await _sessionManager.DisposeAsync();
    }

    [Fact]
    public async Task UdpProxy_ReceivesDatagram_CreatesSession()
    {
        var localEndpoint = new IPEndPoint(IPAddress.Loopback, 12345);
        using var proxySocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        proxySocket.Bind(localEndpoint);

        var sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        var multiplexer = new Multiplexer(transport);
        await using var proxy = new UdpProxy(localEndpoint, sessionManager, multiplexer);

        await Task.Delay(100);

        var clientEndpoint = new IPEndPoint(IPAddress.Loopback, 54321);
        using var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        clientSocket.Bind(clientEndpoint);

        var testData = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        await clientSocket.SendToAsync(testData, SocketFlags.None, localEndpoint);

        await Task.Delay(200);

        sessionManager.ActiveSessionCount.Should().Be(1);

        var session = sessionManager.FindSession(clientEndpoint);
        session.Should().NotBeNull();
        session!.Value.ClientEndpoint.Port.Should().Be(54321);

        await multiplexer.DisposeAsync();
        await sessionManager.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task UdpProxy_MultipleClients_CreatesMultipleSessions()
    {
        var localEndpoint = new IPEndPoint(IPAddress.Loopback, 12346);
        using var proxySocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        proxySocket.Bind(localEndpoint);

        var sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        var multiplexer = new Multiplexer(transport);
        await using var proxy = new UdpProxy(localEndpoint, sessionManager, multiplexer);

        await Task.Delay(100);

        var client1 = new IPEndPoint(IPAddress.Loopback, 54321);
        var client2 = new IPEndPoint(IPAddress.Loopback, 54322);
        var client3 = new IPEndPoint(IPAddress.Loopback, 54323);

        using var socket1 = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        using var socket2 = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        using var socket3 = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        socket1.Bind(client1);
        socket2.Bind(client2);
        socket3.Bind(client3);

        var testData = new byte[] { 0x01 };

        await socket1.SendToAsync(testData, SocketFlags.None, localEndpoint);
        await socket2.SendToAsync(testData, SocketFlags.None, localEndpoint);
        await socket3.SendToAsync(testData, SocketFlags.None, localEndpoint);

        await Task.Delay(300);

        sessionManager.ActiveSessionCount.Should().Be(3);

        await multiplexer.DisposeAsync();
        await sessionManager.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task UdpProxy_SessionTimeout_CleansUpSession()
    {
        var shortTimeout = TimeSpan.FromMilliseconds(100);
        var cleanupInterval = TimeSpan.FromMilliseconds(50);

        var localEndpoint = new IPEndPoint(IPAddress.Loopback, 12347);
        using var proxySocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        proxySocket.Bind(localEndpoint);

        var sessionManager = new UdpSessionManager(shortTimeout, cleanupInterval);
        var transport = new MockTransport();
        var multiplexer = new Multiplexer(transport);
        await using var proxy = new UdpProxy(localEndpoint, sessionManager, multiplexer);

        await Task.Delay(100);

        var clientEndpoint = new IPEndPoint(IPAddress.Loopback, 54324);
        using var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        clientSocket.Bind(clientEndpoint);

        await clientSocket.SendToAsync(new byte[] { 0x01 }, SocketFlags.None, localEndpoint);

        await Task.Delay(100);
        sessionManager.ActiveSessionCount.Should().Be(1);

        await Task.Delay(300);

        sessionManager.ActiveSessionCount.Should().Be(0);

        await multiplexer.DisposeAsync();
        await sessionManager.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task UdpProxy_DnsQuery_ForwardsCorrectly()
    {
        var localEndpoint = new IPEndPoint(IPAddress.Loopback, 12348);
        using var proxySocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        proxySocket.Bind(localEndpoint);

        var sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        var multiplexer = new Multiplexer(transport);
        await using var proxy = new UdpProxy(localEndpoint, sessionManager, multiplexer);

        await Task.Delay(100);

        var clientEndpoint = new IPEndPoint(IPAddress.Loopback, 54325);
        using var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        clientSocket.Bind(clientEndpoint);

        var dnsQuery = new byte[]
        {
            0x12, 0x34,
            0x01, 0x00,
            0x00, 0x01,
            0x00, 0x00,
            0x00, 0x00,
            0x00, 0x00,
            0x07, 0x65, 0x78, 0x61, 0x6d, 0x70, 0x6c, 0x65,
            0x03, 0x63, 0x6f, 0x6d,
            0x00,
            0x00, 0x01,
            0x00, 0x01
        };

        await clientSocket.SendToAsync(dnsQuery, SocketFlags.None, localEndpoint);

        await Task.Delay(200);

        sessionManager.ActiveSessionCount.Should().Be(1);

        var session = sessionManager.FindSession(clientEndpoint);
        session.Should().NotBeNull();

        await multiplexer.DisposeAsync();
        await sessionManager.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public void UdpProxy_ParseUdpFramePayload_ParsesCorrectly()
    {
        var address = IPAddress.Parse("8.8.8.8");
        var port = 53;
        var data = new byte[] { 0x01, 0x02, 0x03, 0x04 };

        var addressBytes = address.GetAddressBytes();
        var portBytes = new byte[] { 0x00, 0x35 };

        var payload = new byte[1 + 1 + addressBytes.Length + 2 + data.Length];
        var offset = 0;

        payload[offset++] = 0x01;
        payload[offset++] = (byte)addressBytes.Length;
        Array.Copy(addressBytes, 0, payload, offset, addressBytes.Length);
        offset += addressBytes.Length;
        payload[offset++] = portBytes[0];
        payload[offset++] = portBytes[1];
        Array.Copy(data, 0, payload, offset, data.Length);

        var (endpoint, parsedData) = UdpFrameCodec.ParseUdpFramePayload(payload);

        endpoint.Address.Should().Be(address);
        endpoint.Port.Should().Be(port);
        parsedData.ToArray().Should().BeEquivalentTo(data);
    }

    [Fact]
    public async Task UdpProxy_SendResponse_SendsToCorrectClient()
    {
        var localEndpoint = new IPEndPoint(IPAddress.Loopback, 12349);
        using var proxySocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        proxySocket.Bind(localEndpoint);

        var sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        var multiplexer = new Multiplexer(transport);
        await using var proxy = new UdpProxy(localEndpoint, sessionManager, multiplexer);

        await Task.Delay(100);

        var clientEndpoint = new IPEndPoint(IPAddress.Loopback, 54326);
        using var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        clientSocket.Bind(clientEndpoint);
        clientSocket.ReceiveTimeout = 1000;

        await clientSocket.SendToAsync(new byte[] { 0x01 }, SocketFlags.None, localEndpoint);
        await Task.Delay(100);

        var session = sessionManager.FindSession(clientEndpoint);
        session.Should().NotBeNull();

        var responseData = new byte[] { 0x05, 0x06, 0x07, 0x08 };
        await proxy.SendResponseAsync(session!.Value.SessionId, responseData, CancellationToken.None);

        var buffer = new byte[1024];
        var receiveResult = await clientSocket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0));

        receiveResult.ReceivedBytes.Should().Be(4);
        buffer.AsSpan(0, 4).ToArray().Should().BeEquivalentTo(responseData);

        await multiplexer.DisposeAsync();
        await sessionManager.DisposeAsync();
        await transport.DisposeAsync();
    }
}

/// <summary>
/// UDP DNS 查询集成测试
/// </summary>
[Trait("Category", "Integration")]
public sealed class UdpDnsIntegrationTests : IAsyncLifetime
{
    private UdpClient? _dnsServer;
    private UdpClient? _proxyClient;
    private UdpSessionManager? _sessionManager;
    private Multiplexer? _multiplexer;
    private UdpProxy? _udpProxy;
    private int _dnsPort;
    private int _proxyPort;
    private CancellationTokenSource? _cts;

    public async Task InitializeAsync()
    {
        _dnsPort = GetAvailableUdpPort();
        _proxyPort = GetAvailableUdpPort();
        _cts = new CancellationTokenSource();

        _dnsServer = new UdpClient(_dnsPort);
        _ = DnsServerLoopAsync();

        _sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        _multiplexer = new Multiplexer(transport);

        var bindEndpoint = new IPEndPoint(IPAddress.Loopback, _proxyPort);
        _udpProxy = new UdpProxy(bindEndpoint, _sessionManager, _multiplexer);

        _proxyClient = new UdpClient();
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        _cts?.Cancel();

        _proxyClient?.Dispose();
        _dnsServer?.Dispose();

        if (_udpProxy != null)
            await _udpProxy.DisposeAsync();
        if (_multiplexer != null)
            await _multiplexer.DisposeAsync();
        if (_sessionManager != null)
            await _sessionManager.DisposeAsync();

        _cts?.Dispose();
    }

    private static int GetAvailableUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private async Task DnsServerLoopAsync()
    {
        while (!_cts!.Token.IsCancellationRequested)
        {
            try
            {
                var result = await _dnsServer!.ReceiveAsync();
                var query = result.Buffer;

                var response = BuildDnsResponse(query);
                await _dnsServer.SendAsync(response, response.Length, result.RemoteEndPoint);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
        }
    }

    private static byte[] BuildDnsResponse(byte[] query)
    {
        var response = new byte[query.Length + 16];
        Array.Copy(query, response, query.Length);

        response[2] = 0x81;
        response[3] = 0x80;

        var offset = query.Length;

        response[offset++] = 0xC0;
        response[offset++] = 0x0C;
        response[offset++] = 0x00;
        response[offset++] = 0x01;
        response[offset++] = 0x00;
        response[offset++] = 0x01;
        response[offset++] = 0x00;
        response[offset++] = 0x00;
        response[offset++] = 0x00;
        response[offset++] = 0x3C;
        response[offset++] = 0x00;
        response[offset++] = 0x04;
        response[offset++] = 127;
        response[offset++] = 0;
        response[offset++] = 0;
        response[offset++] = 1;

        return response;
    }

    [Fact]
    public async Task DnsQuery_ARecord_ShouldReturnResponse()
    {
        var dnsQuery = new byte[]
        {
            0x12, 0x34,
            0x01, 0x00,
            0x00, 0x01,
            0x00, 0x00,
            0x00, 0x00,
            0x00, 0x00,
            0x07, 0x65, 0x78, 0x61, 0x6d, 0x70, 0x6c, 0x65,
            0x03, 0x63, 0x6f, 0x6d,
            0x00,
            0x00, 0x01,
            0x00, 0x01
        };

        var serverEndpoint = new IPEndPoint(IPAddress.Loopback, _dnsPort);
        await _proxyClient!.SendAsync(dnsQuery, dnsQuery.Length, "127.0.0.1", _proxyPort);

        var receiveTask = _proxyClient.ReceiveAsync();
        var completedTask = await Task.WhenAny(receiveTask, Task.Delay(5000));

        completedTask.Should().Be(receiveTask, "DNS response should be received");
    }

    [Fact]
    public async Task DnsQuery_MultipleQueries_ShouldHandleAll()
    {
        var queryCount = 10;
        var tasks = new List<Task>();

        for (int i = 0; i < queryCount; i++)
        {
            var id = (ushort)(0x1234 + i);
            tasks.Add(Task.Run(async () =>
            {
                var query = BuildDnsQuery(id, $"test{i}.example.com");
                await _proxyClient!.SendAsync(query, query.Length, "127.0.0.1", _proxyPort);
            }));
        }

        await Task.WhenAll(tasks);

        var responses = 0;
        var timeout = DateTime.UtcNow.AddSeconds(5);

        while (responses < queryCount && DateTime.UtcNow < timeout)
        {
            try
            {
                _proxyClient!.Client.ReceiveTimeout = 1000;
                var result = await _proxyClient.ReceiveAsync();
                if (result.Buffer.Length > 0)
                    responses++;
            }
            catch { break; }
        }

        responses.Should().BeGreaterThan(0);
    }

    private static byte[] BuildDnsQuery(ushort id, string domain)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write((byte)(id >> 8));
        writer.Write((byte)(id & 0xFF));
        writer.Write((byte)0x01);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x01);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        var parts = domain.Split('.');
        foreach (var part in parts)
        {
            var bytes = Encoding.ASCII.GetBytes(part);
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }

        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x01);
        writer.Write((byte)0x00);
        writer.Write((byte)0x01);

        return ms.ToArray();
    }
}

/// <summary>
/// UDP 游戏模拟集成测试
/// 测试低延迟、高频率小包传输场景
/// </summary>
[Trait("Category", "Integration")]
public sealed class UdpGameSimulationTests : IAsyncLifetime
{
    private UdpClient? _gameServer;
    private UdpClient? _proxyClient;
    private UdpSessionManager? _sessionManager;
    private Multiplexer? _multiplexer;
    private UdpProxy? _udpProxy;
    private int _gameServerPort;
    private int _proxyPort;
    private CancellationTokenSource? _cts;
    private readonly List<double> _latencies = new();

    public async Task InitializeAsync()
    {
        _gameServerPort = GetAvailableUdpPort();
        _proxyPort = GetAvailableUdpPort();
        _cts = new CancellationTokenSource();

        _gameServer = new UdpClient(_gameServerPort);
        _ = GameServerLoopAsync();

        _sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        _multiplexer = new Multiplexer(transport);

        var bindEndpoint = new IPEndPoint(IPAddress.Loopback, _proxyPort);
        _udpProxy = new UdpProxy(bindEndpoint, _sessionManager, _multiplexer);

        _proxyClient = new UdpClient();
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        _cts?.Cancel();

        _proxyClient?.Dispose();
        _gameServer?.Dispose();

        if (_udpProxy != null)
            await _udpProxy.DisposeAsync();
        if (_multiplexer != null)
            await _multiplexer.DisposeAsync();
        if (_sessionManager != null)
            await _sessionManager.DisposeAsync();

        _cts?.Dispose();
    }

    private static int GetAvailableUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private async Task GameServerLoopAsync()
    {
        while (!_cts!.Token.IsCancellationRequested)
        {
            try
            {
                var result = await _gameServer!.ReceiveAsync();
                var packet = result.Buffer;

                var response = BuildGameServerResponse(packet);
                await _gameServer.SendAsync(response, response.Length, result.RemoteEndPoint);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
        }
    }

    private static byte[] BuildGameServerResponse(byte[] clientPacket)
    {
        var response = new byte[clientPacket.Length + 8];
        Array.Copy(clientPacket, response, clientPacket.Length);

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        response[clientPacket.Length] = (byte)(timestamp >> 56);
        response[clientPacket.Length + 1] = (byte)(timestamp >> 48);
        response[clientPacket.Length + 2] = (byte)(timestamp >> 40);
        response[clientPacket.Length + 3] = (byte)(timestamp >> 32);
        response[clientPacket.Length + 4] = (byte)(timestamp >> 24);
        response[clientPacket.Length + 5] = (byte)(timestamp >> 16);
        response[clientPacket.Length + 6] = (byte)(timestamp >> 8);
        response[clientPacket.Length + 7] = (byte)timestamp;

        return response;
    }

    [Fact]
    public async Task GameSimulation_HighFrequencyPackets_ShouldMaintainLowLatency()
    {
        var packetCount = 1000;
        var packetInterval = TimeSpan.FromMilliseconds(10);

        var sendTasks = new List<Task>();
        var latencies = new ConcurrentBag<double>();

        for (int i = 0; i < packetCount; i++)
        {
            var index = i;
            sendTasks.Add(Task.Run(async () =>
            {
                await Task.Delay(index * (int)packetInterval.TotalMilliseconds);

                var packet = BuildGamePacket(index);
                var sendTime = Stopwatch.GetTimestamp();

                await _proxyClient!.SendAsync(packet, packet.Length, "127.0.0.1", _proxyPort);

                var result = await _proxyClient.ReceiveAsync();
                var receiveTime = Stopwatch.GetTimestamp();

                var latency = Stopwatch.GetElapsedTime(sendTime, receiveTime).TotalMilliseconds;
                latencies.Add(latency);
            }));
        }

        await Task.WhenAll(sendTasks);

        var avgLatency = latencies.Average();
        var maxLatency = latencies.Max();
        var p95Latency = latencies.OrderBy(l => l).Skip((int)(latencies.Count * 0.95)).First();

        avgLatency.Should().BeLessThan(50);
        p95Latency.Should().BeLessThan(100);
    }

    [Fact]
    public async Task GameSimulation_SmallPackets_ShouldHaveLowOverhead()
    {
        var smallPacket = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var iterations = 100;
        var latencies = new List<double>();

        for (int i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            await _proxyClient!.SendAsync(smallPacket, smallPacket.Length, "127.0.0.1", _proxyPort);
            var result = await _proxyClient.ReceiveAsync();
            sw.Stop();

            latencies.Add(sw.Elapsed.TotalMilliseconds);
        }

        var avgLatency = latencies.Average();
        avgLatency.Should().BeLessThan(20);
    }

    [Fact]
    public async Task GameSimulation_BurstTraffic_ShouldHandleGracefully()
    {
        var burstSize = 100;
        var packets = Enumerable.Range(0, burstSize)
            .Select(i => BuildGamePacket(i))
            .ToArray();

        var sendTasks = packets.Select(p =>
            _proxyClient!.SendAsync(p, p.Length, "127.0.0.1", _proxyPort));

        await Task.WhenAll(sendTasks);

        var receivedCount = 0;
        var timeout = DateTime.UtcNow.AddSeconds(5);

        while (receivedCount < burstSize && DateTime.UtcNow < timeout)
        {
            try
            {
                _proxyClient!.Client.ReceiveTimeout = 500;
                var result = await _proxyClient.ReceiveAsync();
                receivedCount++;
            }
            catch { break; }
        }

        receivedCount.Should().BeGreaterThan((int)(burstSize * 0.8));
    }

    private static byte[] BuildGamePacket(int sequence)
    {
        var packet = new byte[64];
        packet[0] = 0x47;
        packet[1] = 0x41;
        packet[2] = 0x4D;
        packet[3] = 0x45;

        packet[4] = (byte)(sequence >> 24);
        packet[5] = (byte)(sequence >> 16);
        packet[6] = (byte)(sequence >> 8);
        packet[7] = (byte)sequence;

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (int i = 0; i < 8; i++)
            packet[8 + i] = (byte)(timestamp >> (56 - i * 8));

        Random.Shared.NextBytes(packet.AsSpan(16, 48));

        return packet;
    }
}

/// <summary>
/// UDP IoT 模拟集成测试
/// 测试小包传输、低功耗场景
/// </summary>
[Trait("Category", "Integration")]
public sealed class UdpIoTSimulationTests : IAsyncLifetime
{
    private UdpClient? _iotGateway;
    private UdpClient? _proxyClient;
    private UdpSessionManager? _sessionManager;
    private Multiplexer? _multiplexer;
    private UdpProxy? _udpProxy;
    private int _gatewayPort;
    private int _proxyPort;
    private CancellationTokenSource? _cts;

    public async Task InitializeAsync()
    {
        _gatewayPort = GetAvailableUdpPort();
        _proxyPort = GetAvailableUdpPort();
        _cts = new CancellationTokenSource();

        _iotGateway = new UdpClient(_gatewayPort);
        _ = IotGatewayLoopAsync();

        _sessionManager = new UdpSessionManager();
        var transport = new MockTransport();
        _multiplexer = new Multiplexer(transport);

        var bindEndpoint = new IPEndPoint(IPAddress.Loopback, _proxyPort);
        _udpProxy = new UdpProxy(bindEndpoint, _sessionManager, _multiplexer);

        _proxyClient = new UdpClient();
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        _cts?.Cancel();

        _proxyClient?.Dispose();
        _iotGateway?.Dispose();

        if (_udpProxy != null)
            await _udpProxy.DisposeAsync();
        if (_multiplexer != null)
            await _multiplexer.DisposeAsync();
        if (_sessionManager != null)
            await _sessionManager.DisposeAsync();

        _cts?.Dispose();
    }

    private static int GetAvailableUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private async Task IotGatewayLoopAsync()
    {
        while (!_cts!.Token.IsCancellationRequested)
        {
            try
            {
                var result = await _iotGateway!.ReceiveAsync();
                var packet = result.Buffer;

                var ack = BuildIotAck(packet);
                await _iotGateway.SendAsync(ack, ack.Length, result.RemoteEndPoint);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
        }
    }

    private static byte[] BuildIotAck(byte[] sensorData)
    {
        var ack = new byte[4];
        ack[0] = 0x41;
        ack[1] = 0x43;
        ack[2] = 0x4B;

        var checksum = (byte)0;
        foreach (var b in sensorData)
            checksum ^= b;
        ack[3] = checksum;

        return ack;
    }

    [Fact]
    public async Task IoT_SensorDataTransmission_ShouldBeReliable()
    {
        var sensorCount = 10;
        var readingsPerSensor = 100;
        var successCount = 0;

        for (int s = 0; s < sensorCount; s++)
        {
            for (int r = 0; r < readingsPerSensor; r++)
            {
                var packet = BuildSensorPacket(s, r);
                await _proxyClient!.SendAsync(packet, packet.Length, "127.0.0.1", _proxyPort);

                try
                {
                    _proxyClient.Client.ReceiveTimeout = 1000;
                    var result = await _proxyClient.ReceiveAsync();
                    if (result.Buffer.Length == 4 && result.Buffer[0] == 0x41)
                        successCount++;
                }
                catch { }
            }
        }

        var successRate = (double)successCount / (sensorCount * readingsPerSensor);
        successRate.Should().BeGreaterThan(0.95);
    }

    [Fact]
    public async Task IoT_SmallPackets_ShouldNotFragment()
    {
        var tinyPackets = new byte[][]
        {
            new byte[] { 0x01 },
            new byte[] { 0x01, 0x02 },
            new byte[] { 0x01, 0x02, 0x03 },
            new byte[] { 0x01, 0x02, 0x03, 0x04 },
        };

        foreach (var packet in tinyPackets)
        {
            await _proxyClient!.SendAsync(packet, packet.Length, "127.0.0.1", _proxyPort);

            var result = await _proxyClient.ReceiveAsync();
            result.Buffer.Length.Should().Be(4);
        }
    }

    [Fact]
    public async Task IoT_LowPowerMode_InfrequentTransmission_ShouldWork()
    {
        var transmissionIntervals = new[]
        {
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5),
        };

        foreach (var interval in transmissionIntervals)
        {
            var packet = BuildSensorPacket(0, 0);
            await _proxyClient!.SendAsync(packet, packet.Length, "127.0.0.1", _proxyPort);

            var result = await _proxyClient.ReceiveAsync();
            result.Buffer.Length.Should().Be(4);

            await Task.Delay(interval);
        }
    }

    [Fact]
    public async Task IoT_ConcurrentDevices_ShouldNotInterfere()
    {
        var deviceCount = 50;
        var tasks = new List<Task<int>>();

        for (int d = 0; d < deviceCount; d++)
        {
            var deviceId = d;
            tasks.Add(Task.Run(async () =>
            {
                var client = new UdpClient();
                var success = 0;

                for (int r = 0; r < 10; r++)
                {
                    var packet = BuildSensorPacket(deviceId, r);
                    await client.SendAsync(packet, packet.Length, "127.0.0.1", _proxyPort);

                    try
                    {
                        client.Client.ReceiveTimeout = 500;
                        var result = await client.ReceiveAsync();
                        if (result.Buffer.Length == 4)
                            success++;
                    }
                    catch { }
                }

                client.Dispose();
                return success;
            }));
        }

        var results = await Task.WhenAll(tasks);
        var totalSuccess = results.Sum();
        var expectedTotal = deviceCount * 10;

        var successRate = (double)totalSuccess / expectedTotal;
        successRate.Should().BeGreaterThan(0.90);
    }

    private static byte[] BuildSensorPacket(int deviceId, int readingId)
    {
        var packet = new byte[16];

        packet[0] = 0x49;
        packet[1] = 0x6F;
        packet[2] = 0x54;

        packet[3] = (byte)deviceId;
        packet[4] = (byte)(readingId >> 8);
        packet[5] = (byte)readingId;

        var temp = 20.0 + Random.Shared.NextDouble() * 10.0;
        var tempBytes = BitConverter.GetBytes(temp);
        Array.Copy(tempBytes, 0, packet, 6, 8);

        var humidity = 40.0 + Random.Shared.NextDouble() * 30.0;
        var humidityBytes = BitConverter.GetBytes(humidity);
        packet[14] = (byte)humidity;
        packet[15] = (byte)((humidity - (int)humidity) * 100);

        return packet;
    }
}
