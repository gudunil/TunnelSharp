using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.Client;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class TcpProxyE2ETests : IAsyncLifetime
{
    private readonly int _controlPort;
    private readonly int _proxyPort;
    private readonly int _localServicePort;
    private TunnelServer? _server;
    private TunnelClient? _client;
    private TcpListener? _localService;
    private CancellationTokenSource? _cts;

    public TcpProxyE2ETests()
    {
        _controlPort = GetAvailablePort();
        _proxyPort = GetAvailablePort();
        _localServicePort = GetAvailablePort();
    }

    public async Task InitializeAsync()
    {
        _cts = new CancellationTokenSource();
        await StartLocalServiceAsync();
    }

    public async Task DisposeAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();

        if (_client != null) await _client.DisposeAsync();
        if (_server != null) await _server.DisposeAsync();
        _localService?.Stop();
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task StartLocalServiceAsync()
    {
        _localService = new TcpListener(IPAddress.Loopback, _localServicePort);
        _localService.Start();
        _ = AcceptLocalServiceConnectionsAsync();
        await Task.CompletedTask;
    }

    private async Task AcceptLocalServiceConnectionsAsync()
    {
        while (_localService != null && !_cts!.Token.IsCancellationRequested)
        {
            try
            {
                var client = await _localService.AcceptTcpClientAsync(_cts.Token);
                _ = HandleLocalServiceClientAsync(client);
            }
            catch { break; }
        }
    }

    private static async Task HandleLocalServiceClientAsync(TcpClient client)
    {
        using var stream = client.GetStream();
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer);
                if (read == 0) break;
                await stream.WriteAsync(buffer.AsMemory(0, read));
            }
        }
        catch { }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<(TunnelServer server, TunnelClient client)> SetupServerAndClientAsync()
    {
        var serverConfig = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = _controlPort,
            Auth = new AuthConfig { Method = "token", Token = "test-token-e2e" }
        };

        var server = new TunnelServer(serverConfig);
        await server.StartAsync(_cts!.Token);
        await Task.Delay(100);

        var clientConfig = new ServerEndpointConfig
        {
            Name = "e2e-client",
            Addr = "127.0.0.1",
            Port = _controlPort,
            Token = "test-token-e2e"
        };

        var client = new TunnelClient(clientConfig);

        var authTcs = new TaskCompletionSource();
        client.OnAuthenticated += () =>
        {
            authTcs.TrySetResult();
            return ValueTask.CompletedTask;
        };

        _ = client.ConnectAsync(_cts.Token);
        await authTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        return (server, client);
    }

    [Fact]
    public async Task E2E_ServerStarts_ControlPortListening()
    {
        var serverConfig = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = _controlPort,
            Auth = new AuthConfig { Method = "token", Token = "test-token" }
        };

        _server = new TunnelServer(serverConfig);
        await _server.StartAsync(_cts!.Token);
        await Task.Delay(100);

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, _controlPort);
        tcpClient.Connected.Should().BeTrue();
    }

    [Fact]
    public async Task E2E_ClientConnects_AuthenticatesSuccessfully()
    {
        var (server, client) = await SetupServerAndClientAsync();

        _server = server;
        _client = client;

        _client.IsConnected.Should().BeTrue();
        _server.ActiveControlConnectionCount.Should().Be(1);
    }

    [Fact]
    public async Task E2E_OpenTunnel_CreatesProxyListener()
    {
        var (server, client) = await SetupServerAndClientAsync();
        _server = server;
        _client = client;

        await _client.OpenTunnelAsync("test-service", _localServicePort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);
        await Task.Delay(200);

        _server.ProxyListenerManager.IsPortInUse(_proxyPort).Should().BeTrue();
        _server.ServiceMappingTable.Count.Should().Be(1);
    }

    [Fact]
    public async Task E2E_ExternalConnection_DataRelayedCorrectly()
    {
        var (server, client) = await SetupServerAndClientAsync();
        _server = server;
        _client = client;

        await _client.OpenTunnelAsync("echo-service", _localServicePort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);
        await Task.Delay(1000);

        using var externalClient = new TcpClient();
        await externalClient.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = externalClient.GetStream();
        stream.ReadTimeout = 5000;
        stream.WriteTimeout = 5000;

        var message = "Hello, TunnelSharp!";
        var data = Encoding.UTF8.GetBytes(message);
        await stream.WriteAsync(data, _cts!.Token);

        await Task.Delay(500);

        var buffer = new byte[1024];
        var read = await stream.ReadAsync(buffer, _cts.Token);
        read.Should().BeGreaterThan(0);

        var response = Encoding.UTF8.GetString(buffer, 0, read);
        response.Should().Be(message);
    }

    [Fact]
    public async Task E2E_CloseTunnel_StopsProxyListener()
    {
        var (server, client) = await SetupServerAndClientAsync();
        _server = server;
        _client = client;

        await _client.OpenTunnelAsync("close-test", _localServicePort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);
        await Task.Delay(200);

        _server.ProxyListenerManager.IsPortInUse(_proxyPort).Should().BeTrue();

        await _client.CloseTunnelAsync("close-test", _cts!.Token);
        await Task.Delay(200);

        _server.ProxyListenerManager.IsPortInUse(_proxyPort).Should().BeFalse();
        _server.ServiceMappingTable.Count.Should().Be(0);
    }

    [Fact]
    public async Task E2E_ClientDisconnect_ReleasesAllResources()
    {
        var (server, client) = await SetupServerAndClientAsync();
        _server = server;

        await client.OpenTunnelAsync("resource-test", _localServicePort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);
        await Task.Delay(200);

        _server.ProxyListenerManager.IsPortInUse(_proxyPort).Should().BeTrue();
        _server.ServiceMappingTable.Count.Should().Be(1);

        await client.DisposeAsync();
        await Task.Delay(500);

        _server.ProxyListenerManager.IsPortInUse(_proxyPort).Should().BeFalse();
        _server.ServiceMappingTable.Count.Should().Be(0);
    }
}

[Trait("Category", "Integration")]
public sealed class TcpProxyErrorTests : IAsyncLifetime
{
    private readonly int _controlPort;
    private readonly int _proxyPort;
    private readonly int _localServicePort;
    private TunnelServer? _server;
    private TunnelClient? _client;
    private CancellationTokenSource? _cts;

    public TcpProxyErrorTests()
    {
        _controlPort = GetAvailablePort();
        _proxyPort = GetAvailablePort();
        _localServicePort = GetAvailablePort();
    }

    public async Task InitializeAsync()
    {
        _cts = new CancellationTokenSource();
    }

    public async Task DisposeAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        if (_client != null) await _client.DisposeAsync();
        if (_server != null) await _server.DisposeAsync();
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task<(TunnelServer server, TunnelClient client)> SetupServerAndClientAsync()
    {
        var serverConfig = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = _controlPort,
            Auth = new AuthConfig { Method = "token", Token = "test-token" }
        };

        var server = new TunnelServer(serverConfig);
        await server.StartAsync(_cts!.Token);
        await Task.Delay(100);

        var clientConfig = new ServerEndpointConfig
        {
            Name = "error-test-client",
            Addr = "127.0.0.1",
            Port = _controlPort,
            Token = "test-token"
        };

        var client = new TunnelClient(clientConfig);

        var authTcs = new TaskCompletionSource();
        client.OnAuthenticated += () =>
        {
            authTcs.TrySetResult();
            return ValueTask.CompletedTask;
        };

        _ = client.ConnectAsync(_cts.Token);
        await authTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        return (server, client);
    }

    [Fact]
    public async Task Error_PortConflict_ReturnsErrorResponse()
    {
        var (server, client) = await SetupServerAndClientAsync();
        _server = server;
        _client = client;

        await client.OpenTunnelAsync("first-service", _localServicePort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);
        await Task.Delay(200);

        var otherLocalPort = GetAvailablePort();
        var act = async () => await client.OpenTunnelAsync("second-service", otherLocalPort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);

        var ex = await act.Should().ThrowAsync<TunnelException>();
        ex.Which.ErrorCode.Should().Be(ErrorCode.PortConflict);
    }

    [Fact]
    public async Task Error_ServiceNameConflict_ReturnsErrorResponse()
    {
        var (server, client) = await SetupServerAndClientAsync();
        _server = server;
        _client = client;

        var otherPort = GetAvailablePort();
        var otherLocalPort = GetAvailablePort();
        await client.OpenTunnelAsync("same-name", _localServicePort, _proxyPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);
        await Task.Delay(200);

        var act = async () => await client.OpenTunnelAsync("same-name", otherLocalPort, otherPort, "127.0.0.1", "127.0.0.1", "tcp", _cts!.Token);

        var ex = await act.Should().ThrowAsync<TunnelException>();
        ex.Which.ErrorCode.Should().Be(ErrorCode.ServiceNameConflict);
    }

    [Fact]
    public async Task Error_AuthFailed_WrongToken()
    {
        var serverConfig = new ServerSection
        {
            BindAddr = "127.0.0.1",
            BindPort = _controlPort,
            Auth = new AuthConfig { Method = "token", Token = "correct-token" }
        };

        _server = new TunnelServer(serverConfig);
        await _server.StartAsync(_cts!.Token);
        await Task.Delay(100);

        var clientConfig = new ServerEndpointConfig
        {
            Name = "bad-auth-client",
            Addr = "127.0.0.1",
            Port = _controlPort,
            Token = "wrong-token"
        };

        _client = new TunnelClient(clientConfig);
        await _client.ConnectAsync(_cts.Token);
        await Task.Delay(500);

        _client.IsConnected.Should().BeFalse();
    }
}
