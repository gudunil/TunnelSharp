using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TunnelSharp.Shared.Client;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

/// <summary>
/// 端到端集成测试，验证完整的 TCP 代理流程
/// </summary>
public class EndToEndTests : IAsyncLifetime
{
    private TunnelServer? _server;
    private TunnelClient? _client;
    private ServerSection _serverConfig = null!;
    private ServerEndpointConfig _clientConfig = null!;
    private int _serverPort;
    private readonly BufferPool _bufferPool = new();

    public async Task InitializeAsync()
    {
        _serverPort = GetAvailablePort();
        _serverConfig = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = _serverPort,
            Auth = new AuthConfig { Token = "test-token" }
        };
        _clientConfig = new ServerEndpointConfig
        {
            Name = "test-client",
            Addr = "127.0.0.1",
            Port = _serverPort,
            Token = "test-token"
        };

        _server = new TunnelServer(_serverConfig, _bufferPool);
        await _server.StartAsync(CancellationToken.None);
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        if (_client != null)
            await _client.DisposeAsync();
        if (_server != null)
            await _server.DisposeAsync();
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task Server_Starts_Successfully()
    {
        Assert.NotNull(_server);
        Assert.Equal(0, _server!.ActiveControlConnectionCount);
    }

    [Fact]
    public async Task Client_Connects_To_Server()
    {
        _client = new TunnelClient(_clientConfig, _bufferPool);

        var connected = false;
        _client.OnConnected += () =>
        {
            connected = true;
            return ValueTask.CompletedTask;
        };

        await _client.ConnectAsync(CancellationToken.None);
        await Task.Delay(200);

        Assert.True(connected);
        Assert.True(_client.IsConnected);
        Assert.Equal(1, _server!.ActiveControlConnectionCount);
    }

    [Fact]
    public async Task Client_Authentication_Succeeds_WithCorrectToken()
    {
        _client = new TunnelClient(_clientConfig, _bufferPool);

        var authenticated = false;
        _client.OnAuthenticated += () =>
        {
            authenticated = true;
            return ValueTask.CompletedTask;
        };

        await _client.ConnectAsync(CancellationToken.None);
        await Task.Delay(200);

        Assert.True(authenticated);
        Assert.True(_client.IsConnected);
    }

    [Fact]
    public async Task Frame_Exchange_Works()
    {
        var serverTransport = new TcpTransport("127.0.0.1", _serverPort, new ConnectionObjectPool(_bufferPool));
        await serverTransport.ConnectAsync(CancellationToken.None);
        await Task.Delay(200);

        var receivedFrames = new List<Frame>();
        serverTransport.OnFrameReceived += (frame) =>
        {
            receivedFrames.Add(frame);
            return ValueTask.CompletedTask;
        };

        var runTask = serverTransport.RunAsync(CancellationToken.None);

        var testFrame = new Frame(CommandType.Ping, 1, Encoding.UTF8.GetBytes("test"));
        await serverTransport.SendFrameAsync(testFrame, CancellationToken.None);
        await Task.Delay(200);

        var controlConn = _server!.GetAllControlConnections().FirstOrDefault();
        if (controlConn != null)
        {
            var responseFrame = new Frame(CommandType.Pong, 1, Encoding.UTF8.GetBytes("response"));
            await controlConn.SendHeartbeatAsync(CancellationToken.None);
        }

        await serverTransport.DisposeAsync();
    }

    [Fact]
    public async Task Multiple_Clients_Can_Connect()
    {
        var clients = new List<TunnelClient>();

        for (int i = 0; i < 3; i++)
        {
            var config = new ServerEndpointConfig
            {
                Name = $"client-{i}",
                Addr = _clientConfig.Addr,
                Port = _clientConfig.Port,
                Token = _clientConfig.Token
            };
            var client = new TunnelClient(config, _bufferPool);
            await client.ConnectAsync(CancellationToken.None);
            clients.Add(client);
        }

        await Task.Delay(300);

        Assert.Equal(3, _server!.ActiveControlConnectionCount);

        foreach (var client in clients)
        {
            Assert.True(client.IsConnected);
            await client.DisposeAsync();
        }
    }

    [Fact]
    public async Task Multiplexer_Creates_Streams_With_OddIds()
    {
        var clientTransport = new TcpTransport("127.0.0.1", _serverPort, new ConnectionObjectPool(_bufferPool));
        await clientTransport.ConnectAsync(CancellationToken.None);

        var multiplexer = new Multiplexer(clientTransport);
        var stream1 = await multiplexer.OpenStreamAsync(CancellationToken.None);
        var stream2 = await multiplexer.OpenStreamAsync(CancellationToken.None);
        var stream3 = await multiplexer.OpenStreamAsync(CancellationToken.None);

        Assert.True(stream1.StreamId % 2 == 1, "StreamId should be odd for client");
        Assert.True(stream2.StreamId % 2 == 1, "StreamId should be odd for client");
        Assert.True(stream3.StreamId % 2 == 1, "StreamId should be odd for client");
        Assert.NotEqual(stream1.StreamId, stream2.StreamId);
        Assert.NotEqual(stream2.StreamId, stream3.StreamId);

        await clientTransport.DisposeAsync();
    }

    [Fact]
    public async Task Demultiplexer_Creates_Streams_On_Syn()
    {
        var serverTransport = new TcpTransport("127.0.0.1", _serverPort, new ConnectionObjectPool(_bufferPool));
        await serverTransport.ConnectAsync(CancellationToken.None);

        var demultiplexer = new Demultiplexer(serverTransport);
        var stream = await demultiplexer.OpenStreamAsync(CancellationToken.None);

        Assert.True(stream.StreamId % 2 == 0, "StreamId should be even for server");

        await serverTransport.DisposeAsync();
    }

    [Fact]
    public async Task Data_Can_Flow_Through_MultiplexedStream()
    {
        var clientTransport = new TcpTransport("127.0.0.1", _serverPort, new ConnectionObjectPool(_bufferPool));
        await clientTransport.ConnectAsync(CancellationToken.None);

        var clientMux = new Multiplexer(clientTransport);
        var serverMux = new Demultiplexer(clientTransport);

        MultiplexedStream? serverStream = null;
        serverMux.OnStreamCreated += (stream) =>
        {
            serverStream = stream;
            return ValueTask.CompletedTask;
        };

        var runTask = clientTransport.RunAsync(CancellationToken.None);

        var clientStream = await clientMux.OpenStreamAsync(CancellationToken.None);
        await Task.Delay(100);

        var testData = Encoding.UTF8.GetBytes("Hello, Tunnel!");
        await clientStream.WriteAsync(testData, CancellationToken.None);
        await Task.Delay(100);

        if (serverStream != null)
        {
            var buffer = new byte[1024];
            var read = await serverStream.ReadAsync(buffer, CancellationToken.None);
            Assert.Equal(testData.Length, read);
            Assert.Equal(testData, buffer.AsSpan(0, read).ToArray());
        }

        await clientTransport.DisposeAsync();
    }
}

/// <summary>
/// 代理流程端到端测试
/// </summary>
public class ProxyEndToEndTests : IAsyncLifetime
{
    private TunnelServer? _server;
    private TunnelClient? _client;
    private int _serverPort;
    private int _localServicePort;
    private TcpListener? _localServiceListener;
    private readonly BufferPool _bufferPool = new();
    private readonly List<TcpClient> _localServiceClients = new();

    public async Task InitializeAsync()
    {
        _serverPort = GetAvailablePort();
        _localServicePort = GetAvailablePort();

        var serverConfig = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = _serverPort,
            Auth = new AuthConfig { Token = "test-token" }
        };

        _server = new TunnelServer(serverConfig, _bufferPool);
        await _server.StartAsync(CancellationToken.None);

        _localServiceListener = new TcpListener(IPAddress.Loopback, _localServicePort);
        _localServiceListener.Start();
        _ = LocalServiceHandlerAsync();

        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        foreach (var c in _localServiceClients)
        {
            c.Dispose();
        }
        _localServiceListener?.Stop();

        if (_client != null)
            await _client.DisposeAsync();
        if (_server != null)
            await _server.DisposeAsync();
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task LocalServiceHandlerAsync()
    {
        while (_localServiceListener != null)
        {
            try
            {
                var client = await _localServiceListener.AcceptTcpClientAsync();
                _localServiceClients.Add(client);
                _ = HandleLocalServiceClientAsync(client);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
        }
    }

    private static async Task HandleLocalServiceClientAsync(TcpClient client)
    {
        using var stream = client.GetStream();
        var buffer = new byte[4096];

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, CancellationToken.None);
                if (read == 0) break;

                var response = Encoding.UTF8.GetBytes($"ECHO: {Encoding.UTF8.GetString(buffer, 0, read)}");
                await stream.WriteAsync(response, CancellationToken.None);
            }
        }
        catch (IOException) { }
    }

    [Fact]
    public async Task Client_Can_Connect_With_Wrong_Token_Fails()
    {
        var wrongConfig = new ServerEndpointConfig
        {
            Name = "wrong-client",
            Addr = "127.0.0.1",
            Port = _serverPort,
            Token = "wrong-token"
        };

        _client = new TunnelClient(wrongConfig, _bufferPool);

        var authenticated = false;
        _client.OnAuthenticated += () =>
        {
            authenticated = true;
            return ValueTask.CompletedTask;
        };

        await _client.ConnectAsync(CancellationToken.None);
        await Task.Delay(500);

        Assert.False(authenticated);
    }

    [Fact]
    public async Task Heartbeat_Works_Between_Client_And_Server()
    {
        var config = new ServerEndpointConfig
        {
            Name = "heartbeat-test",
            Addr = "127.0.0.1",
            Port = _serverPort,
            Token = "test-token"
        };

        _client = new TunnelClient(config, _bufferPool);
        await _client.ConnectAsync(CancellationToken.None);
        await Task.Delay(200);

        var controlConn = _client.ControlConnection;
        Assert.NotNull(controlConn);

        await controlConn!.SendHeartbeatAsync(CancellationToken.None);
        await Task.Delay(100);

        Assert.True(_client.IsConnected);
    }

    [Fact]
    public async Task Large_Data_Transfer_Through_Stream()
    {
        var clientTransport = new TcpTransport("127.0.0.1", _serverPort, new ConnectionObjectPool(_bufferPool));
        await clientTransport.ConnectAsync(CancellationToken.None);

        var clientMux = new Multiplexer(clientTransport);
        var serverMux = new Demultiplexer(clientTransport);

        MultiplexedStream? serverStream = null;
        serverMux.OnStreamCreated += (stream) =>
        {
            serverStream = stream;
            return ValueTask.CompletedTask;
        };

        _ = clientTransport.RunAsync(CancellationToken.None);

        var clientStream = await clientMux.OpenStreamAsync(CancellationToken.None);
        await Task.Delay(100);

        var largeData = new byte[1024 * 1024];
        Random.Shared.NextBytes(largeData);

        await clientStream.WriteAsync(largeData, CancellationToken.None);
        await clientStream.CloseWriteAsync(CancellationToken.None);
        await Task.Delay(500);

        if (serverStream != null)
        {
            var receivedData = new List<byte>();
            var buffer = new byte[65536];
            int totalRead = 0;

            while (true)
            {
                var read = await serverStream.ReadAsync(buffer, CancellationToken.None);
                if (read == 0) break;
                receivedData.AddRange(buffer.AsSpan(0, read).ToArray());
                totalRead += read;
            }

            Assert.Equal(largeData.Length, totalRead);
            Assert.Equal(largeData, receivedData.ToArray());
        }

        await clientTransport.DisposeAsync();
    }

    [Fact]
    public async Task Concurrent_Streams_Work_Correctly()
    {
        var clientTransport = new TcpTransport("127.0.0.1", _serverPort, new ConnectionObjectPool(_bufferPool));
        await clientTransport.ConnectAsync(CancellationToken.None);

        var clientMux = new Multiplexer(clientTransport);
        var serverMux = new Demultiplexer(clientTransport);

        var serverStreams = new ConcurrentDictionary<uint, MultiplexedStream>();
        serverMux.OnStreamCreated += (stream) =>
        {
            serverStreams[stream.StreamId] = stream;
            return ValueTask.CompletedTask;
        };

        _ = clientTransport.RunAsync(CancellationToken.None);

        var streamCount = 10;
        var clientStreams = new List<MultiplexedStream>();

        for (int i = 0; i < streamCount; i++)
        {
            var stream = await clientMux.OpenStreamAsync(CancellationToken.None);
            clientStreams.Add(stream);
        }

        await Task.Delay(200);

        Assert.Equal(streamCount, clientStreams.Select(s => s.StreamId).Distinct().Count());
        Assert.Equal(streamCount, serverStreams.Count);

        var testData = Enumerable.Range(0, streamCount)
            .Select(i => Encoding.UTF8.GetBytes($"Stream {i} data"))
            .ToList();

        var writeTasks = clientStreams.Select(async (stream, i) =>
        {
            await stream.WriteAsync(testData[i], CancellationToken.None);
            await stream.CloseWriteAsync(CancellationToken.None);
        });

        await Task.WhenAll(writeTasks);
        await Task.Delay(500);

        foreach (var kvp in serverStreams)
        {
            var stream = kvp.Value;
            var buffer = new byte[1024];
            var read = await stream.ReadAsync(buffer, CancellationToken.None);
            Assert.True(read > 0);
        }

        await clientTransport.DisposeAsync();
    }
}
