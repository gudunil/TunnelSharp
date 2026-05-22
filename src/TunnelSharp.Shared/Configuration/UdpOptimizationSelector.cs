using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.Configuration;

/// <summary>
/// UDP 优化选择器
/// 根据配置或流量特征自动选择 UDP Socket 优化模式
/// </summary>
public sealed class UdpOptimizationSelector
{
    private readonly ILogger<UdpOptimizationSelector>? _logger;
    private readonly GameSocketOptions _gameOptions;
    private readonly IoTSocketOptions _iotOptions;

    /// <summary>
    /// 创建 UDP 优化选择器
    /// </summary>
    /// <param name="gameOptions">游戏场景 Socket 选项</param>
    /// <param name="iotOptions">IoT 场景 Socket 选项</param>
    /// <param name="logger">日志记录器</param>
    public UdpOptimizationSelector(
        GameSocketOptions? gameOptions = null,
        IoTSocketOptions? iotOptions = null,
        ILogger<UdpOptimizationSelector>? logger = null)
    {
        _gameOptions = gameOptions ?? GameSocketOptions.CreateDefault();
        _iotOptions = iotOptions ?? IoTSocketOptions.CreateDefault();
        _logger = logger;
    }

    /// <summary>
    /// 应用优化模式到 Socket
    /// </summary>
    /// <param name="socket">目标 Socket</param>
    /// <param name="mode">优化模式</param>
    /// <exception cref="ArgumentNullException">socket 为 null</exception>
    public void ApplyOptimization(Socket socket, UdpOptimizationMode mode)
    {
        ArgumentNullException.ThrowIfNull(socket);

        try
        {
            switch (mode)
            {
                case UdpOptimizationMode.Game:
                    ApplyGameOptimization(socket);
                    break;
                case UdpOptimizationMode.IoT:
                    ApplyIoTOptimization(socket);
                    break;
                default:
                    ApplyDefaultOptimization(socket);
                    break;
            }

            _logger?.LogDebug("Applied {Mode} optimization to socket", mode);
        }
        catch (SocketException ex)
        {
            _logger?.LogWarning(ex, "Failed to apply {Mode} optimization to socket", mode);
        }
    }

    /// <summary>
    /// 应用游戏场景优化
    /// 目标：往返延迟 &lt; 1ms
    /// </summary>
    private void ApplyGameOptimization(Socket socket)
    {
        if (_gameOptions.NoDelay)
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.NoDelay, true);
        }

        if (_gameOptions.DontFragment)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.DontFragment, true);
            }
        }

        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendBuffer, _gameOptions.SendBufferSize);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveBuffer, _gameOptions.ReceiveBufferSize);

        if (_gameOptions.QuickAck && RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            try
            {
                const int TCP_QUICKACK = 12;
                socket.SetSocketOption(SocketOptionLevel.Tcp, (SocketOptionName)TCP_QUICKACK, 1);
            }
            catch (SocketException)
            {
                // QuickAck/KeepAlive not supported on this platform
            }
        }
    }

    /// <summary>
    /// 应用 IoT 场景优化
    /// 目标：单连接内存占用 &lt; 10KB
    /// </summary>
    private void ApplyIoTOptimization(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendBuffer, _iotOptions.SendBufferSize);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveBuffer, _iotOptions.ReceiveBufferSize);

        if (_iotOptions.EnableKeepAlive)
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var sioKeepAliveVals = unchecked((int)0x98000004);
                var keepAliveValues = new byte[12];
                BitConverter.GetBytes(1).CopyTo(keepAliveValues, 0);
                BitConverter.GetBytes(_iotOptions.KeepAliveIdle * 1000).CopyTo(keepAliveValues, 4);
                BitConverter.GetBytes(_iotOptions.KeepAliveInterval * 1000).CopyTo(keepAliveValues, 8);
                socket.IOControl(sioKeepAliveVals, keepAliveValues, null);
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                try
                {
                    const int TCP_KEEPIDLE = 4;
                    const int TCP_KEEPINTVL = 5;
                    const int TCP_KEEPCNT = 6;

                    socket.SetSocketOption(SocketOptionLevel.Tcp, (SocketOptionName)TCP_KEEPIDLE, _iotOptions.KeepAliveIdle);
                    socket.SetSocketOption(SocketOptionLevel.Tcp, (SocketOptionName)TCP_KEEPINTVL, _iotOptions.KeepAliveInterval);
                    socket.SetSocketOption(SocketOptionLevel.Tcp, (SocketOptionName)TCP_KEEPCNT, _iotOptions.KeepAliveCount);
                }
                catch (SocketException)
                {
                    // QuickAck/KeepAlive not supported on this platform
                }
            }
        }

        if (_iotOptions.NoDelay)
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.NoDelay, true);
        }
    }

    /// <summary>
    /// 应用默认优化
    /// 平衡延迟、吞吐量和内存占用
    /// </summary>
    private void ApplyDefaultOptimization(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendBuffer, 65536);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveBuffer, 65536);
    }

    /// <summary>
    /// 根据流量特征自动选择优化模式
    /// </summary>
    /// <param name="averagePacketSize">平均包大小（字节）</param>
    /// <param name="packetsPerSecond">每秒包数量</param>
    /// <param name="connectionDuration">连接持续时间（秒）</param>
    /// <returns>推荐的优化模式</returns>
    public UdpOptimizationMode SelectOptimizationMode(
        double averagePacketSize,
        double packetsPerSecond,
        double connectionDuration)
    {
        if (averagePacketSize < 512 && packetsPerSecond < 10 && connectionDuration > 60)
        {
            _logger?.LogDebug(
                "Selected IoT mode: avgPacketSize={AvgPacketSize}, pps={Pps}, duration={Duration}",
                averagePacketSize,
                packetsPerSecond,
                connectionDuration);
            return UdpOptimizationMode.IoT;
        }

        if (packetsPerSecond > 30 || (averagePacketSize < 1400 && packetsPerSecond > 10))
        {
            _logger?.LogDebug(
                "Selected Game mode: avgPacketSize={AvgPacketSize}, pps={Pps}, duration={Duration}",
                averagePacketSize,
                packetsPerSecond,
                connectionDuration);
            return UdpOptimizationMode.Game;
        }

        _logger?.LogDebug(
            "Selected Default mode: avgPacketSize={AvgPacketSize}, pps={Pps}, duration={Duration}",
            averagePacketSize,
            packetsPerSecond,
            connectionDuration);
        return UdpOptimizationMode.Default;
    }

    /// <summary>
    /// 获取当前游戏配置
    /// </summary>
    /// <returns>游戏 Socket 选项</returns>
    public GameSocketOptions GetGameOptions() => _gameOptions;

    /// <summary>
    /// 获取当前 IoT 配置
    /// </summary>
    /// <returns>IoT Socket 选项</returns>
    public IoTSocketOptions GetIoTOptions() => _iotOptions;
}
