using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Configuration;

namespace TunnelSharp.Benchmarks.Proxy;

/// <summary>
/// UDP 游戏场景基准测试
/// 验证目标：往返延迟 &lt; 1ms
/// </summary>
[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class UdpGameBenchmark
{
    private Socket _serverSocket = null!;
    private Socket _clientSocket = null!;
    private IPEndPoint _serverEndpoint = null!;
    private UdpOptimizationSelector _optimizationSelector = null!;
    private byte[] _sendBuffer = null!;
    private byte[] _receiveBuffer = null!;

    /// <summary>
    /// 数据包大小（字节）
    /// 游戏场景通常使用小包：64-512 字节
    /// </summary>
    [Params(64, 128, 256, 512, 1024)]
    public int PacketSize { get; set; }

    /// <summary>
    /// 全局初始化
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _optimizationSelector = new UdpOptimizationSelector(
            GameSocketOptions.CreateLowLatency(),
            IoTSocketOptions.CreateDefault());

        _serverEndpoint = new IPEndPoint(IPAddress.Loopback, 0);

        _serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _serverSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _optimizationSelector.ApplyOptimization(_serverSocket, UdpOptimizationMode.Game);
        _serverSocket.Bind(_serverEndpoint);
        _serverEndpoint = (IPEndPoint)_serverSocket.LocalEndPoint!;

        _clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _clientSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _optimizationSelector.ApplyOptimization(_clientSocket, UdpOptimizationMode.Game);

        _sendBuffer = ArrayPool<byte>.Shared.Rent(PacketSize);
        _receiveBuffer = ArrayPool<byte>.Shared.Rent(PacketSize);

        Random.Shared.NextBytes(_sendBuffer);

        Task.Run(async () =>
        {
            var buffer = ArrayPool<byte>.Shared.Rent(65536);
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
    /// 测试往返延迟（Round-Trip Time）
    /// 目标：&lt; 1ms
    /// </summary>
    [Benchmark(Description = "UDP 往返延迟")]
    public async Task<long> MeasureRoundTripTime()
    {
        var sw = Stopwatch.StartNew();

        await _clientSocket.SendToAsync(_sendBuffer.AsMemory(0, PacketSize), SocketFlags.None, _serverEndpoint);

        var result = await _clientSocket.ReceiveFromAsync(_receiveBuffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0));

        sw.Stop();
        return sw.ElapsedTicks;
    }

    /// <summary>
    /// 测试吞吐量
    /// </summary>
    [Benchmark(Description = "UDP 吞吐量（包/秒）")]
    public async Task<int> MeasureThroughput()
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
    /// 测试连续发送延迟
    /// </summary>
    [Benchmark(Description = "连续发送延迟")]
    public async Task<long> MeasureContinuousSendLatency()
    {
        var sw = Stopwatch.StartNew();

        for (var i = 0; i < 100; i++)
        {
            await _clientSocket.SendToAsync(_sendBuffer.AsMemory(0, PacketSize), SocketFlags.None, _serverEndpoint);
        }

        sw.Stop();
        return sw.ElapsedTicks / 100;
    }

    /// <summary>
    /// 测试连续往返延迟
    /// </summary>
    [Benchmark(Description = "连续往返延迟（100次平均）")]
    public async Task<double> MeasureAverageRoundTripTime()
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
