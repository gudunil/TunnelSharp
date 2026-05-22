using System.Net.Sockets;

namespace TunnelSharp.Shared.Extensions;

/// <summary>
/// Socket 高性能配置扩展方法
/// </summary>
public static class SocketExtensions
{
    /// <summary>
    /// 配置为高性能 TCP 服务端 Socket
    /// </summary>
    /// <param name="socket">目标 Socket</param>
    /// <param name="receiveBufferSize">接收缓冲区大小，默认 65536</param>
    /// <param name="sendBufferSize">发送缓冲区大小，默认 65536</param>
    public static void ConfigureAsServer(this Socket socket, int receiveBufferSize = 65536, int sendBufferSize = 65536)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay, true);
        socket.ReceiveBufferSize = receiveBufferSize;
        socket.SendBufferSize = sendBufferSize;
        if (OperatingSystem.IsLinux())
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }
    }

    /// <summary>
    /// 配置为高性能 TCP 客户端 Socket
    /// </summary>
    /// <param name="socket">目标 Socket</param>
    /// <param name="receiveBufferSize">接收缓冲区大小，默认 65536</param>
    /// <param name="sendBufferSize">发送缓冲区大小，默认 65536</param>
    public static void ConfigureAsClient(this Socket socket, int receiveBufferSize = 65536, int sendBufferSize = 65536)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay, true);
        socket.ReceiveBufferSize = receiveBufferSize;
        socket.SendBufferSize = sendBufferSize;
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
    }

    /// <summary>
    /// 配置为游戏优化 UDP Socket
    /// </summary>
    /// <param name="socket">目标 Socket</param>
    [Obsolete("Use UdpOptimizationSelector.ApplyOptimization instead")]
    public static void ConfigureForGame(this Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay, true);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.DontFragment, true);
        if (OperatingSystem.IsLinux())
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }
        socket.ReceiveBufferSize = 64 * 1024;
        socket.SendBufferSize = 64 * 1024;
    }

    /// <summary>
    /// 配置为 IoT 优化 UDP Socket
    /// </summary>
    /// <param name="socket">目标 Socket</param>
    [Obsolete("Use UdpOptimizationSelector.ApplyOptimization instead")]
    public static void ConfigureForIoT(this Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.ReceiveBufferSize = 4 * 1024;
        socket.SendBufferSize = 4 * 1024;
    }
}
