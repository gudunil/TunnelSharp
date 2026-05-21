using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using TunnelSharp.Server.Proxy;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class Socks5ProxyIntegrationTests : IAsyncLifetime
{
    private Socks5Proxy? _proxy;
    private TcpListener? _targetServer;
    private int _proxyPort;
    private int _targetPort;

    public async Task InitializeAsync()
    {
        _proxyPort = GetAvailablePort();
        _targetPort = GetAvailablePort();

        _targetServer = new TcpListener(IPAddress.Loopback, _targetPort);
        _targetServer.Start();
        _ = AcceptTargetConnectionsAsync();

        _proxy = new Socks5Proxy(
            new IPEndPoint(IPAddress.Loopback, _proxyPort),
            async (host, port, ct) =>
            {
                if (host == "target.example.com" || host == "127.0.0.1")
                {
                    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    await socket.ConnectAsync(IPAddress.Loopback, _targetPort, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                return null;
            });

        _proxy.AddAuthenticationMethod(new Socks5NoAuth());
        await _proxy.StartAsync(CancellationToken.None);

        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        if (_proxy != null)
            await _proxy.DisposeAsync();

        _targetServer?.Stop();
    }

    [Fact]
    public async Task ConnectCommand_WithNoAuth_ConnectsToTarget()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);

        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x00 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));
        handshakeResponse[0].Should().Be(0x05);
        handshakeResponse[1].Should().Be(0x00);

        var connectRequest = BuildConnectRequest("127.0.0.1", (ushort)_targetPort);
        await stream.WriteAsync(connectRequest);

        var connectResponse = new byte[10];
        await stream.ReadExactlyAsync(connectResponse.AsMemory(0, 10));
        connectResponse[0].Should().Be(0x05);
        connectResponse[1].Should().Be(0x00);

        var testData = Encoding.UTF8.GetBytes("Hello, SOCKS5!");
        await stream.WriteAsync(testData);

        var buffer = new byte[1024];
        var bytesRead = await stream.ReadAsync(buffer.AsMemory());
        var received = Encoding.UTF8.GetString(buffer, 0, bytesRead);
        received.Should().Be("Echo: Hello, SOCKS5!");
    }

    [Fact]
    public async Task ConnectCommand_WithDomainName_ConnectsToTarget()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);

        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x00 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));

        var connectRequest = BuildConnectRequestDomain("target.example.com", (ushort)_targetPort);
        await stream.WriteAsync(connectRequest);

        var connectResponse = new byte[10];
        await stream.ReadExactlyAsync(connectResponse.AsMemory(0, 10));
        connectResponse[1].Should().Be(0x00);
    }

    [Fact]
    public async Task Handshake_WithMultipleAuthMethods_SelectsNoAuth()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);

        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x02, 0x00, 0x02 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));

        handshakeResponse[0].Should().Be(0x05);
        handshakeResponse[1].Should().Be(0x00);
    }

    [Fact]
    public async Task Handshake_WithUnsupportedMethods_ReturnsNoAcceptableMethod()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);

        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x03 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));

        handshakeResponse[0].Should().Be(0x05);
        handshakeResponse[1].Should().Be(0xFF);
    }

    [Fact]
    public async Task ConnectCommand_WithUnreachableTarget_ReturnsConnectionRefused()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);

        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x00 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));

        var connectRequest = BuildConnectRequest("127.0.0.1", 9999);
        await stream.WriteAsync(connectRequest);

        var connectResponse = new byte[10];
        await stream.ReadExactlyAsync(connectResponse.AsMemory(0, 10));

        connectResponse[1].Should().NotBe(0x00);
    }

    private static byte[] BuildConnectRequest(string ipAddress, ushort port)
    {
        var addrBytes = IPAddress.Parse(ipAddress).GetAddressBytes();
        var request = new byte[10];
        request[0] = 0x05;
        request[1] = 0x01;
        request[2] = 0x00;
        request[3] = 0x01;
        Buffer.BlockCopy(addrBytes, 0, request, 4, 4);
        request[8] = (byte)(port >> 8);
        request[9] = (byte)(port & 0xFF);
        return request;
    }

    private static byte[] BuildConnectRequestDomain(string domain, ushort port)
    {
        var domainBytes = Encoding.UTF8.GetBytes(domain);
        var request = new byte[7 + domainBytes.Length];
        request[0] = 0x05;
        request[1] = 0x01;
        request[2] = 0x00;
        request[3] = 0x03;
        request[4] = (byte)domainBytes.Length;
        Buffer.BlockCopy(domainBytes, 0, request, 5, domainBytes.Length);
        request[5 + domainBytes.Length] = (byte)(port >> 8);
        request[6 + domainBytes.Length] = (byte)(port & 0xFF);
        return request;
    }

    private async Task AcceptTargetConnectionsAsync()
    {
        while (true)
        {
            try
            {
                var client = await _targetServer!.AcceptTcpClientAsync();
                _ = HandleTargetClientAsync(client);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
        }
    }

    private static async Task HandleTargetClientAsync(TcpClient client)
    {
        using var stream = client.GetStream();
        var buffer = new byte[4096];

        try
        {
            while (true)
            {
                var bytesRead = await stream.ReadAsync(buffer.AsMemory());
                if (bytesRead == 0) break;

                var response = Encoding.UTF8.GetBytes("Echo: " + Encoding.UTF8.GetString(buffer, 0, bytesRead));
                await stream.WriteAsync(response);
            }
        }
        catch { }
    }

    private static int GetAvailablePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }
}

[Trait("Category", "Integration")]
public sealed class Socks5UdpAssociateIntegrationTests : IAsyncLifetime
{
    private Socks5Proxy? _proxy;
    private UdpClient? _udpTargetServer;
    private int _proxyPort;
    private int _udpTargetPort;

    public async Task InitializeAsync()
    {
        _proxyPort = GetAvailablePort();
        _udpTargetPort = GetAvailableUdpPort();

        _udpTargetServer = new UdpClient(_udpTargetPort);

        _proxy = new Socks5Proxy(
            new IPEndPoint(IPAddress.Loopback, _proxyPort),
            async (host, port, ct) =>
            {
                if (host == "127.0.0.1" || host == "udp.target.example.com")
                {
                    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    socket.Connect(IPAddress.Loopback, _udpTargetPort);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                return null;
            });

        _proxy.AddAuthenticationMethod(new Socks5NoAuth());
        await _proxy.StartAsync(CancellationToken.None);

        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        if (_proxy != null)
            await _proxy.DisposeAsync();

        _udpTargetServer?.Dispose();
    }

    [Fact]
    public async Task UdpAssociate_ReturnsValidRelayPort()
    {
        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = tcpClient.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x00 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));
        handshakeResponse[1].Should().Be(0x00);

        var udpAssociateRequest = BuildUdpAssociateRequest();
        await stream.WriteAsync(udpAssociateRequest);

        var udpAssociateResponse = new byte[10];
        await stream.ReadExactlyAsync(udpAssociateResponse.AsMemory(0, 10));
        udpAssociateResponse[0].Should().Be(0x05);
        udpAssociateResponse[1].Should().Be(0x00);

        var relayPort = (ushort)((udpAssociateResponse[8] << 8) | udpAssociateResponse[9]);
        relayPort.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task UdpAssociate_SendsUdpPacketToTarget()
    {
        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = tcpClient.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x00 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));

        var udpAssociateRequest = BuildUdpAssociateRequest();
        await stream.WriteAsync(udpAssociateRequest);

        var udpAssociateResponse = new byte[10];
        await stream.ReadExactlyAsync(udpAssociateResponse.AsMemory(0, 10));

        var relayPort = (ushort)((udpAssociateResponse[8] << 8) | udpAssociateResponse[9]);

        using var udpClient = new UdpClient();
        var testData = Encoding.UTF8.GetBytes("Hello, UDP SOCKS5!");
        var udpPacket = BuildSocks5UdpPacket("127.0.0.1", (ushort)_udpTargetPort, testData);

        await udpClient.SendAsync(udpPacket, new IPEndPoint(IPAddress.Loopback, relayPort));

        var receiveTask = _udpTargetServer!.ReceiveAsync();
        var completedTask = await Task.WhenAny(receiveTask, Task.Delay(5000));

        completedTask.Should().Be(receiveTask, "UDP packet should be received by target server");

        var result = await receiveTask;
        var receivedData = Encoding.UTF8.GetString(result.Buffer);
        receivedData.Should().Be("Hello, UDP SOCKS5!");
    }

    [Fact]
    public async Task UdpAssociate_WithDomainName_SendsUdpPacketToTarget()
    {
        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = tcpClient.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x00 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));

        var udpAssociateRequest = BuildUdpAssociateRequest();
        await stream.WriteAsync(udpAssociateRequest);

        var udpAssociateResponse = new byte[10];
        await stream.ReadExactlyAsync(udpAssociateResponse.AsMemory(0, 10));

        var relayPort = (ushort)((udpAssociateResponse[8] << 8) | udpAssociateResponse[9]);

        using var udpClient = new UdpClient();
        var testData = Encoding.UTF8.GetBytes("Domain UDP test");
        var udpPacket = BuildSocks5UdpPacketDomain("udp.target.example.com", (ushort)_udpTargetPort, testData);

        await udpClient.SendAsync(udpPacket, new IPEndPoint(IPAddress.Loopback, relayPort));

        var receiveTask = _udpTargetServer!.ReceiveAsync();
        var completedTask = await Task.WhenAny(receiveTask, Task.Delay(5000));

        completedTask.Should().Be(receiveTask, "UDP packet should be received by target server");

        var result = await receiveTask;
        var receivedData = Encoding.UTF8.GetString(result.Buffer);
        receivedData.Should().Be("Domain UDP test");
    }

    private static byte[] BuildUdpAssociateRequest()
    {
        var request = new byte[10];
        request[0] = 0x05;
        request[1] = 0x03;
        request[2] = 0x00;
        request[3] = 0x01;
        request[4] = 0x00;
        request[5] = 0x00;
        request[6] = 0x00;
        request[7] = 0x00;
        request[8] = 0x00;
        request[9] = 0x00;
        return request;
    }

    private static byte[] BuildSocks5UdpPacket(string targetHost, ushort targetPort, byte[] payload)
    {
        var addrBytes = IPAddress.Parse(targetHost).GetAddressBytes();
        var packet = new byte[10 + payload.Length];

        packet[0] = 0x00;
        packet[1] = 0x00;
        packet[2] = 0x00;
        packet[3] = 0x01;
        Buffer.BlockCopy(addrBytes, 0, packet, 4, 4);
        packet[8] = (byte)(targetPort >> 8);
        packet[9] = (byte)(targetPort & 0xFF);
        Buffer.BlockCopy(payload, 0, packet, 10, payload.Length);

        return packet;
    }

    private static byte[] BuildSocks5UdpPacketDomain(string domain, ushort targetPort, byte[] payload)
    {
        var domainBytes = Encoding.UTF8.GetBytes(domain);
        var packet = new byte[7 + domainBytes.Length + payload.Length];

        packet[0] = 0x00;
        packet[1] = 0x00;
        packet[2] = 0x00;
        packet[3] = 0x03;
        packet[4] = (byte)domainBytes.Length;
        Buffer.BlockCopy(domainBytes, 0, packet, 5, domainBytes.Length);
        packet[5 + domainBytes.Length] = (byte)(targetPort >> 8);
        packet[6 + domainBytes.Length] = (byte)(targetPort & 0xFF);
        Buffer.BlockCopy(payload, 0, packet, 7 + domainBytes.Length, payload.Length);

        return packet;
    }

    private static int GetAvailablePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static int GetAvailableUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }
}

[Trait("Category", "Integration")]
public sealed class Socks5UsernamePasswordIntegrationTests : IAsyncLifetime
{
    private Socks5Proxy? _proxy;
    private int _proxyPort;

    public async Task InitializeAsync()
    {
        _proxyPort = GetAvailablePort();

        _proxy = new Socks5Proxy(
            new IPEndPoint(IPAddress.Loopback, _proxyPort),
            (_, _, _) => ValueTask.FromResult<Stream?>(null));

        _proxy.AddAuthenticationMethod(new Socks5NoAuth());
        _proxy.AddAuthenticationMethod(new Socks5UsernamePasswordAuth(
            (username, password) => username == "admin" && password == "secret"));

        await _proxy.StartAsync(CancellationToken.None);
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        if (_proxy != null)
            await _proxy.DisposeAsync();
    }

    [Fact]
    public async Task Authenticate_WithValidCredentials_ReturnsSuccess()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x02 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));
        handshakeResponse[1].Should().Be(0x02);

        var authRequest = BuildAuthRequest("admin", "secret");
        await stream.WriteAsync(authRequest);

        var authResponse = new byte[2];
        await stream.ReadExactlyAsync(authResponse.AsMemory(0, 2));
        authResponse[0].Should().Be(0x01);
        authResponse[1].Should().Be(0x00);
    }

    [Fact]
    public async Task Authenticate_WithInvalidCredentials_ReturnsFailure()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var handshakeRequest = new byte[] { 0x05, 0x01, 0x02 };
        await stream.WriteAsync(handshakeRequest);

        var handshakeResponse = new byte[2];
        await stream.ReadExactlyAsync(handshakeResponse.AsMemory(0, 2));
        handshakeResponse[1].Should().Be(0x02);

        var authRequest = BuildAuthRequest("wrong", "wrong");
        await stream.WriteAsync(authRequest);

        var authResponse = new byte[2];
        await stream.ReadExactlyAsync(authResponse.AsMemory(0, 2));
        authResponse[0].Should().Be(0x01);
        authResponse[1].Should().Be(0x01);
    }

    private static byte[] BuildAuthRequest(string username, string password)
    {
        var usernameBytes = Encoding.UTF8.GetBytes(username);
        var passwordBytes = Encoding.UTF8.GetBytes(password);

        var request = new byte[3 + usernameBytes.Length + passwordBytes.Length];
        request[0] = 0x01;
        request[1] = (byte)usernameBytes.Length;
        Buffer.BlockCopy(usernameBytes, 0, request, 2, usernameBytes.Length);
        request[2 + usernameBytes.Length] = (byte)passwordBytes.Length;
        Buffer.BlockCopy(passwordBytes, 0, request, 3 + usernameBytes.Length, passwordBytes.Length);

        return request;
    }

    private static int GetAvailablePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }
}
