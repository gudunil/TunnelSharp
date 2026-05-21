using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 连接保活机制，使用 PeriodicTimer 定期发送 KEEPALIVE 消息
/// 连续 3 次未收到对端响应则判定连接断开
/// </summary>
public sealed class P2pKeepAlive : IAsyncDisposable
{
    private const string KeepAliveMessage = "KEEPALIVE";
    private const string KeepAliveAckMessage = "KEEPALIVE_ACK";
    private const int MaxMissedKeepAlives = 3;

    private static readonly byte[] s_keepAliveBytes = System.Text.Encoding.UTF8.GetBytes(KeepAliveMessage);
    private static readonly byte[] s_keepAliveAckBytes = System.Text.Encoding.UTF8.GetBytes(KeepAliveAckMessage);

    private readonly UdpClient _udp;
    private readonly IPEndPoint _peerEndPoint;
    private readonly ILogger _logger;
    private readonly TimeSpan _interval;
    private readonly CancellationTokenSource _cts = new();
    private int _missedCount;
    private int _disposed;
    private Task? _sendLoopTask;

    /// <summary>
    /// 对端超时事件，连续 3 次未收到保活响应时触发
    /// </summary>
    public event EventHandler? PeerTimeout;

    /// <summary>
    /// 创建 P2P 保活机制
    /// </summary>
    /// <param name="udp">已建立 P2P 连接的 UDP 客户端</param>
    /// <param name="peerEndPoint">对端地址</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="interval">保活间隔，默认 15 秒</param>
    public P2pKeepAlive(UdpClient udp, IPEndPoint peerEndPoint, ILogger logger, TimeSpan? interval = null)
    {
        _udp = udp;
        _peerEndPoint = peerEndPoint;
        _logger = logger;
        _interval = interval ?? TimeSpan.FromSeconds(15);
    }

    /// <summary>
    /// 启动保活循环
    /// </summary>
    public void Start()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(P2pKeepAlive));

        _sendLoopTask = RunSendLoopAsync(_cts.Token);
    }

    /// <summary>
    /// 停止保活循环
    /// </summary>
    public void Stop()
    {
        _cts.Cancel();
    }

    /// <summary>
    /// 处理接收到的保活消息，如果是 KEEPALIVE 则回复 ACK，如果是 ACK 则重置丢失计数
    /// </summary>
    /// <param name="data">接收到的数据</param>
    /// <param name="remoteEndPoint">发送方地址</param>
    /// <returns>是否为保活消息</returns>
    public bool HandleMessage(ReadOnlySpan<byte> data, IPEndPoint remoteEndPoint)
    {
        if (data.SequenceEqual(s_keepAliveBytes))
        {
            _ = SendAckAsync(remoteEndPoint);
            return true;
        }

        if (data.SequenceEqual(s_keepAliveAckBytes))
        {
            Interlocked.Exchange(ref _missedCount, 0);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 判断数据是否为保活消息（静态方法，无需实例）
    /// </summary>
    /// <param name="data">接收到的数据</param>
    /// <returns>是否为保活消息</returns>
    public static bool IsKeepAliveMessage(ReadOnlySpan<byte> data)
    {
        return data.SequenceEqual(s_keepAliveBytes) || data.SequenceEqual(s_keepAliveAckBytes);
    }

    private async Task RunSendLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_interval);

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                var missed = Interlocked.Increment(ref _missedCount);

                if (missed > MaxMissedKeepAlives)
                {
                    _logger.LogWarning("Peer {Peer} timed out: {Missed} missed keepalives", _peerEndPoint, missed);
                    PeerTimeout?.Invoke(this, EventArgs.Empty);
                    break;
                }

                try
                {
                    await _udp.SendAsync(s_keepAliveBytes, _peerEndPoint, ct);
                }
                catch (SocketException ex)
                {
                    _logger.LogDebug(ex, "Failed to send keepalive to {Peer}", _peerEndPoint);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async ValueTask SendAckAsync(IPEndPoint remoteEndPoint)
    {
        try
        {
            await _udp.SendAsync(s_keepAliveAckBytes, remoteEndPoint);
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "Failed to send keepalive ACK to {Peer}", remoteEndPoint);
        }
    }

    /// <summary>
    /// 异步释放保活机制资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cts.Cancel();

        if (_sendLoopTask is not null)
        {
            try
            {
                await _sendLoopTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        _cts.Dispose();
    }
}
