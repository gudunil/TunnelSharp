using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Configuration;

namespace TunnelSharp.Benchmarks.Proxy;

/// <summary>
/// UDP IoT 场景基准测试
/// 验证目标：单连接内存占用 &lt; 10KB
/// </summary>
[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
public class UdpIoTBenchmark
{
    private Socket _serverSocket = null!;
    private Socket _clientSocket = null!;
    private IPEndPoint _serverEndpoint = null!;
    private UdpOptimizationSelector _optimizationSelector = null!;
    private byte[] _sendBuffer = null!;
    private byte[] _receiveBuffer = null!;

    /// <summary>
    /// 数据包大小（字节）
    /// IoT 场景通常使用小包：16-256 字节
    /// </summary>
    [Params(16, 32, 64, 128, 256)]
    public int PacketSize { get; set; }

    /// <summary>
    /// 全局初始化
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _optimizationSelector = new UdpOptimizationSelector(
            GameSocketOptions.CreateDefault(),
            IoTSocketOptions.CreateMinimalMemory());

        _serverEndpoint = new IPEndPoint(IPAddress.Loopback, 0);

        _serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _serverSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _optimizationSelector.ApplyOptimization(_serverSocket, UdpOptimizationMode.IoT);
        _serverSocket.Bind(_serverEndpoint);
        _serverEndpoint = (IPEndPoint)_serverSocket.LocalEndPoint!;

        _clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _clientSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _optimizationSelector.ApplyOptimization(_clientSocket, UdpOptimizationMode.IoT);

        _sendBuffer = ArrayPool<byte>.Shared.Rent(PacketSize);
        _receiveBuffer = ArrayPool<byte>.Shared.Rent(PacketSize);

        Random.Shared.NextBytes(_sendBuffer);

        Task.Run(async () =>
        {
            var buffer = ArrayPool<byte>.Shared.Rent(2048);
            try
            {
                while (true)
                {
                    var result = await _serverSocket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0));
                    var clientEndpoint = result.RemoteEndPoint;
                    await _serverSocket.SendToAsync(buffer.AsMemory(0, result.ReceivedBytes), SocketFlags.None, clientEndpoint!);
                }
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        });
    }

    /// <summary>
    /// 全局清理
    /// </summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _serverSocket?.Dispose();
        _clientSocket?.Dispose();

        if (_sendBuffer != null!)
            ArrayPool<byte>.Shared.Return(_sendBuffer);
        if (_receiveBuffer != null!)
            ArrayPool<byte>.Shared.Return(_receiveBuffer);
    }

    /// <summary>
    /// 测试单连接内存占用
    /// 目标：&lt; 10KB
    /// </summary>
    [Benchmark(Description = "单连接内存占用（字节）")]
    public long MeasureMemoryPerConnection()
    {
        var sockets = new List<Socket>();
        var baselineMemory = GC.GetTotalMemory(true);

        try
        {
            for (var i = 0; i < 100; i++)
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _optimizationSelector.ApplyOptimization(socket, UdpOptimizationMode.IoT);
                sockets.Add(socket);
            }

            var currentMemory = GC.GetTotalMemory(false);
            var memoryPerConnection = (currentMemory - baselineMemory) / 100;

            return memoryPerConnection;
        }
        finally
        {
            foreach (var socket in sockets)
            {
                socket.Dispose();
            }
        }
    }

    /// <summary>
    /// 测试小包吞吐量
    /// </summary>
    [Benchmark(Description = "小包吞吐量（包/秒）")]
    public async Task<int> MeasureSmallPacketThroughput()
    {
        var packetCount = 0;
        var duration = TimeSpan.FromSeconds(1);
        var sw = Stopwatch.StartNew();

        while (sw.Elapsed < duration)
        {
            await _clientSocket.SendToAsync(_sendBuffer.AsMemory(0, PacketSize), SocketFlags.None, _serverEndpoint);
            await _clientSocket.ReceiveFromAsync(_receiveBuffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0));
            packetCount++;
        }

        return packetCount;
    }

    /// <summary>
    /// 测试缓冲区大小影响
    /// </summary>
    [Benchmark(Description = "缓冲区大小影响")]
    public async Task<long> MeasureBufferSizeImpact()
    {
        var sendBufferSize = _clientSocket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendBuffer);
        var receiveBufferSize = _clientSocket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveBuffer);

        var totalBufferSize = (int)sendBufferSize! + (int)receiveBufferSize!;

        var sw = Stopwatch.StartNew();

        for (var i = 0; i < 1000; i++)
        {
            await _clientSocket.SendToAsync(_sendBuffer.AsMemory(0, PacketSize), SocketFlags.None, _serverEndpoint);
        }

        sw.Stop();

        return totalBufferSize;
    }

    /// <summary>
    /// 测试内存分配
    /// </summary>
    [Benchmark(Description = "内存分配（字节/操作）")]
    public async Task<long> MeasureMemoryAllocation()
    {
        var beforeMemory = GC.GetTotalMemory(true);

        for (var i = 0; i < 100; i++)
        {
            await _clientSocket.SendToAsync(_sendBuffer.AsMemory(0, PacketSize), SocketFlags.None, _serverEndpoint);
            await _clientSocket.ReceiveFromAsync(_receiveBuffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0));
        }

        var afterMemory = GC.GetTotalMemory(false);
        var allocatedMemory = afterMemory - beforeMemory;

        return allocatedMemory / 100;
    }

    /// <summary>
    /// 测试多连接内存占用
    /// </summary>
    [Benchmark(Description = "100 连接内存占用（KB）")]
    public long MeasureMultipleConnectionsMemory()
    {
        var sockets = new List<Socket>();
        var baselineMemory = GC.GetTotalMemory(true);

        try
        {
            for (var i = 0; i < 100; i++)
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _optimizationSelector.ApplyOptimization(socket, UdpOptimizationMode.IoT);
                sockets.Add(socket);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var currentMemory = GC.GetTotalMemory(true);
            var totalMemory = currentMemory - baselineMemory;

            return totalMemory / 1024;
        }
        finally
        {
            foreach (var socket in sockets)
            {
                socket.Dispose();
            }
        }
    }

    /// <summary>
    /// 测试 IoT 场景往返延迟
    /// </summary>
    [Benchmark(Description = "IoT 往返延迟（ms）")]
    public async Task<double> MeasureIoTRoundTripTime()
    {
        var totalTicks = 0L;

        for (var i = 0; i < 100; i++)
        {
            var sw = Stopwatch.StartNew();

            await _clientSocket.SendToAsync(_sendBuffer.AsMemory(0, PacketSize), SocketFlags.None, _serverEndpoint);
            await _clientSocket.ReceiveFromAsync(_receiveBuffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0));

            sw.Stop();
            totalTicks += sw.ElapsedTicks;
        }

        return (double)totalTicks / 100 / Stopwatch.Frequency * 1000;
    }
}
