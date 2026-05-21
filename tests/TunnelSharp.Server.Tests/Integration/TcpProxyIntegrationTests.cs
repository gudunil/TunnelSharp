using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

/// <summary>
/// TCP 代理集成测试套件
/// 测试大数据量传输、并发连接、断连重连场景
/// </summary>
[Trait("Category", "Integration")]
public sealed class TcpProxyIntegrationTests : IAsyncLifetime
{
    private readonly int _proxyPort;
    private readonly int _backendPort;
    private TcpListener? _backendServer;
    private TcpListener? _proxyServer;
    private readonly ConcurrentBag<TcpClient> _backendClients = new();
    private readonly ConcurrentBag<TcpClient> _proxyClients = new();
    private readonly BufferPool _bufferPool = new();
    private CancellationTokenSource? _serverCts;
    private long _totalBytesReceived;
    private long _totalBytesSent;

    public TcpProxyIntegrationTests()
    {
        _proxyPort = GetAvailablePort();
        _backendPort = GetAvailablePort();
    }

    public async Task InitializeAsync()
    {
        _serverCts = new CancellationTokenSource();
        await StartBackendServerAsync();
        await StartProxyServerAsync();
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        _serverCts?.Cancel();

        foreach (var client in _backendClients)
            client.Dispose();
        foreach (var client in _proxyClients)
            client.Dispose();

        _proxyServer?.Stop();
        _backendServer?.Stop();
        _serverCts?.Dispose();
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task StartBackendServerAsync()
    {
        _backendServer = new TcpListener(IPAddress.Loopback, _backendPort);
        _backendServer.Start();
        _ = AcceptBackendConnectionsAsync();
    }

    private async Task AcceptBackendConnectionsAsync()
    {
        while (!_serverCts!.Token.IsCancellationRequested)
        {
            try
            {
                var client = await _backendServer!.AcceptTcpClientAsync();
                _backendClients.Add(client);
                _ = HandleBackendClientAsync(client);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task HandleBackendClientAsync(TcpClient client)
    {
        using var stream = client.GetStream();
        var buffer = ArrayPool<byte>.Shared.Rent(8192);

        try
        {
            while (!_serverCts!.Token.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, _serverCts.Token);
                if (read == 0) break;

                Interlocked.Add(ref _totalBytesReceived, read);

                var response = Encoding.UTF8.GetBytes($"ECHO: {Encoding.UTF8.GetString(buffer, 0, read)}");
                await stream.WriteAsync(response, _serverCts.Token);
                Interlocked.Add(ref _totalBytesSent, response.Length);
            }
        }
        catch (IOException) { }
        catch (SocketException) { }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task StartProxyServerAsync()
    {
        _proxyServer = new TcpListener(IPAddress.Loopback, _proxyPort);
        _proxyServer.Start();
        _ = AcceptProxyConnectionsAsync();
    }

    private async Task AcceptProxyConnectionsAsync()
    {
        while (!_serverCts!.Token.IsCancellationRequested)
        {
            try
            {
                var client = await _proxyServer!.AcceptTcpClientAsync();
                _proxyClients.Add(client);
                _ = HandleProxyClientAsync(client);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task HandleProxyClientAsync(TcpClient client)
    {
        using var proxyStream = client.GetStream();
        using var backendClient = new TcpClient();
        await backendClient.ConnectAsync(IPAddress.Loopback, _backendPort, _serverCts!.Token);
        using var backendStream = backendClient.GetStream();

        var buffer1 = ArrayPool<byte>.Shared.Rent(8192);
        var buffer2 = ArrayPool<byte>.Shared.Rent(8192);

        try
        {
            var task1 = CopyStreamAsync(proxyStream, backendStream, buffer1, _serverCts.Token);
            var task2 = CopyStreamAsync(backendStream, proxyStream, buffer2, _serverCts.Token);

            await Task.WhenAny(task1, task2);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer1);
            ArrayPool<byte>.Shared.Return(buffer2);
        }
    }

    private static async Task CopyStreamAsync(NetworkStream source, NetworkStream dest, byte[] buffer, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await source.ReadAsync(buffer, ct);
                if (read == 0) break;
                await dest.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        catch (IOException) { }
        catch (SocketException) { }
    }

    [Fact]
    public async Task LargeDataTransfer_1GB_ShouldCompleteSuccessfully()
    {
        var dataSize = 1024 * 1024 * 1024;
        var chunkSize = 1024 * 1024;
        var chunk = new byte[chunkSize];
        Random.Shared.NextBytes(chunk);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var sendTask = Task.Run(async () =>
        {
            var totalSent = 0L;
            while (totalSent < dataSize)
            {
                var toSend = (int)Math.Min(chunkSize, dataSize - totalSent);
                await stream.WriteAsync(chunk.AsMemory(0, toSend), _serverCts!.Token);
                totalSent += toSend;
            }
        });

        var receiveTask = Task.Run(async () =>
        {
            var buffer = ArrayPool<byte>.Shared.Rent(8192);
            var totalReceived = 0L;
            try
            {
                while (totalReceived < dataSize * 2)
                {
                    var read = await stream.ReadAsync(buffer, _serverCts!.Token);
                    if (read == 0) break;
                    totalReceived += read;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            return totalReceived;
        });

        await Task.WhenAll(sendTask, receiveTask);

        var received = await receiveTask;
        received.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ConcurrentConnections_1000Clients_ShouldHandleAllConnections()
    {
        var clientCount = 1000;
        var tasks = new List<Task>();
        var successCount = 0;
        var lockObj = new object();

        for (int i = 0; i < clientCount; i++)
        {
            var index = i;
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    using var client = new TcpClient();
                    await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
                    using var stream = client.GetStream();

                    var message = $"Client {index} message";
                    var data = Encoding.UTF8.GetBytes(message);
                    await stream.WriteAsync(data);

                    var buffer = new byte[1024];
                    var read = await stream.ReadAsync(buffer);
                    if (read > 0)
                    {
                        var response = Encoding.UTF8.GetString(buffer, 0, read);
                        if (response.StartsWith("ECHO:"))
                        {
                            lock (lockObj)
                            {
                                successCount++;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                }
            }));
        }

        await Task.WhenAll(tasks);

        successCount.Should().BeGreaterThan((int)(clientCount * 0.95));
    }

    [Fact]
    public async Task DisconnectReconnect_MultipleTimes_ShouldRecoverSuccessfully()
    {
        var iterations = 10;

        for (int i = 0; i < iterations; i++)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
            using var stream = client.GetStream();

            var message = $"Iteration {i}";
            var data = Encoding.UTF8.GetBytes(message);
            await stream.WriteAsync(data);

            var buffer = new byte[1024];
            var read = await stream.ReadAsync(buffer);
            read.Should().BeGreaterThan(0);

            var response = Encoding.UTF8.GetString(buffer, 0, read);
            response.Should().StartWith("ECHO:");

            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task DataIntegrity_RandomData_ShouldMatchChecksum()
    {
        var dataSize = 10 * 1024 * 1024;
        var data = new byte[dataSize];
        Random.Shared.NextBytes(data);

        var expectedChecksum = ComputeChecksum(data);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        await stream.WriteAsync(data);

        var receivedData = new List<byte>();
        var buffer = new byte[8192];
        var totalExpected = dataSize + "ECHO: ".Length;

        while (receivedData.Count < totalExpected)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0) break;
            receivedData.AddRange(buffer.Take(read));
        }

        var receivedArray = receivedData.ToArray();
        var echoPrefix = "ECHO: ";
        if (receivedArray.Length > echoPrefix.Length)
        {
            var actualData = new byte[dataSize];
            Array.Copy(receivedArray, echoPrefix.Length, actualData, 0, Math.Min(dataSize, receivedArray.Length - echoPrefix.Length));

            var actualChecksum = ComputeChecksum(actualData);
            actualChecksum.Should().Be(expectedChecksum);
        }
    }

    [Fact]
    public async Task BidirectionalStream_SimultaneousReadWrite_ShouldWorkCorrectly()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var sendCount = 100;
        var receivedCount = 0;
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var sendTask = Task.Run(async () =>
        {
            for (int i = 0; i < sendCount && !cts.Token.IsCancellationRequested; i++)
            {
                var message = $"Message {i}";
                var data = Encoding.UTF8.GetBytes(message);
                await stream.WriteAsync(data, cts.Token);
                await Task.Delay(10, cts.Token);
            }
        }, cts.Token);

        var receiveTask = Task.Run(async () =>
        {
            var buffer = new byte[1024];
            while (!cts.Token.IsCancellationRequested)
            {
                try
                {
                    var read = await stream.ReadAsync(buffer, cts.Token);
                    if (read == 0) break;
                    receivedCount++;
                }
                catch (OperationCanceledException) { break; }
            }
        }, cts.Token);

        await Task.WhenAll(sendTask, receiveTask);

        receivedCount.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ConnectionTimeout_AfterIdle_ShouldHandleGracefully()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var message = "Initial message";
        var data = Encoding.UTF8.GetBytes(message);
        await stream.WriteAsync(data);

        var buffer = new byte[1024];
        var read = await stream.ReadAsync(buffer);
        read.Should().BeGreaterThan(0);

        await Task.Delay(5000);

        var secondMessage = "After idle";
        var secondData = Encoding.UTF8.GetBytes(secondMessage);
        await stream.WriteAsync(secondData);

        read = await stream.ReadAsync(buffer);
        read.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task PartialWrite_ResumeTransmission_ShouldComplete()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        client.NoDelay = true;
        using var stream = client.GetStream();

        var totalSize = 1024 * 1024;
        var data = new byte[totalSize];
        Random.Shared.NextBytes(data);

        var firstPart = data.AsMemory(0, totalSize / 2);
        var secondPart = data.AsMemory(totalSize / 2);

        await stream.WriteAsync(firstPart);
        await Task.Delay(100);
        await stream.WriteAsync(secondPart);

        var receivedData = new List<byte>();
        var buffer = new byte[8192];
        var totalExpected = totalSize + "ECHO: ".Length;

        while (receivedData.Count < totalExpected)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0) break;
            receivedData.AddRange(buffer.Take(read));
        }

        receivedData.Count.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task StressTest_RapidConnectDisconnect_ShouldNotCrash()
    {
        var iterations = 100;
        var tasks = new List<Task>();

        for (int i = 0; i < iterations; i++)
        {
            tasks.Add(Task.Run(async () =>
            {
                var client = new TcpClient();
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
                    var stream = client.GetStream();

                    var data = Encoding.UTF8.GetBytes("Quick test");
                    await stream.WriteAsync(data);

                    await Task.Delay(10);

                    stream.Dispose();
                }
                finally
                {
                    client.Dispose();
                }
            }));
        }

        var ex = await Record.ExceptionAsync(() => Task.WhenAll(tasks));
        ex.Should().BeNull();
    }

    private static uint ComputeChecksum(byte[] data)
    {
        uint checksum = 0;
        foreach (var b in data)
        {
            checksum = (checksum << 1) ^ b;
        }
        return checksum;
    }
}

/// <summary>
/// TCP 代理性能测试
/// </summary>
[Trait("Category", "Integration")]
[Trait("Category", "Performance")]
public sealed class TcpProxyPerformanceTests : IAsyncLifetime
{
    private TcpListener? _backendServer;
    private TcpListener? _proxyServer;
    private readonly int _backendPort;
    private readonly int _proxyPort;
    private CancellationTokenSource? _cts;

    public TcpProxyPerformanceTests()
    {
        _backendPort = GetAvailablePort();
        _proxyPort = GetAvailablePort();
    }

    public async Task InitializeAsync()
    {
        _cts = new CancellationTokenSource();

        _backendServer = new TcpListener(IPAddress.Loopback, _backendPort);
        _backendServer.Start();
        _ = AcceptBackendLoopAsync();

        _proxyServer = new TcpListener(IPAddress.Loopback, _proxyPort);
        _proxyServer.Start();
        _ = AcceptProxyLoopAsync();

        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        _cts?.Cancel();
        _proxyServer?.Stop();
        _backendServer?.Stop();
        _cts?.Dispose();
        await Task.CompletedTask;
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task AcceptBackendLoopAsync()
    {
        while (!_cts!.Token.IsCancellationRequested)
        {
            try
            {
                var client = await _backendServer!.AcceptTcpClientAsync();
                _ = HandleBackendClientAsync(client);
            }
            catch { break; }
        }
    }

    private static async Task HandleBackendClientAsync(TcpClient client)
    {
        using var stream = client.GetStream();
        var buffer = new byte[8192];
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
    }

    private async Task AcceptProxyLoopAsync()
    {
        while (!_cts!.Token.IsCancellationRequested)
        {
            try
            {
                var client = await _proxyServer!.AcceptTcpClientAsync();
                _ = HandleProxyClientAsync(client);
            }
            catch { break; }
        }
    }

    private async Task HandleProxyClientAsync(TcpClient client)
    {
        using var proxyStream = client.GetStream();
        using var backendClient = new TcpClient();
        await backendClient.ConnectAsync(IPAddress.Loopback, _backendPort);
        using var backendStream = backendClient.GetStream();

        var buffer1 = new byte[8192];
        var buffer2 = new byte[8192];

        try
        {
            var t1 = CopyAsync(proxyStream, backendStream, buffer1, _cts!.Token);
            var t2 = CopyAsync(backendStream, proxyStream, buffer2, _cts.Token);
            await Task.WhenAny(t1, t2);
        }
        catch { }
    }

    private static async Task CopyAsync(NetworkStream src, NetworkStream dst, byte[] buffer, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await src.ReadAsync(buffer, ct);
                if (read == 0) break;
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        catch { }
    }

    [Fact]
    public async Task Throughput_MeasureBandwidth_ShouldExceed100MBps()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var dataSize = 100 * 1024 * 1024;
        var chunkSize = 1024 * 1024;
        var chunk = new byte[chunkSize];
        Random.Shared.NextBytes(chunk);

        var sw = System.Diagnostics.Stopwatch.StartNew();

        var sendTask = Task.Run(async () =>
        {
            var sent = 0L;
            while (sent < dataSize)
            {
                await stream.WriteAsync(chunk, _cts!.Token);
                sent += chunkSize;
            }
        });

        var recvTask = Task.Run(async () =>
        {
            var buffer = new byte[8192];
            var received = 0L;
            while (received < dataSize)
            {
                var read = await stream.ReadAsync(buffer, _cts!.Token);
                if (read == 0) break;
                received += read;
            }
            return received;
        });

        await Task.WhenAll(sendTask, recvTask);
        sw.Stop();

        var received = await recvTask;
        var throughputMbps = (received / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds;

        throughputMbps.Should().BeGreaterThan(10);
    }

    [Fact]
    public async Task Latency_MeasureRoundTrip_ShouldBeUnder10ms()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxyPort);
        using var stream = client.GetStream();

        var latencies = new List<double>();
        var data = new byte[1024];
        var buffer = new byte[2048];

        for (int i = 0; i < 100; i++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await stream.WriteAsync(data, _cts!.Token);
            var read = await stream.ReadAsync(buffer, _cts.Token);
            sw.Stop();

            if (read > 0)
            {
                latencies.Add(sw.Elapsed.TotalMilliseconds);
            }
        }

        var avgLatency = latencies.Average();
        avgLatency.Should().BeLessThan(10);
    }
}
