namespace TunnelSharp.Shared.Server;

/// <summary>
/// 代理监控快照，记录某一时刻的代理连接统计数据
/// </summary>
public readonly struct ProxySnapshot
{
    public long TotalConnections { get; init; }
    public long ActiveConnections { get; init; }
    public long FailedConnections { get; init; }
    public long BytesSent { get; init; }
    public long BytesReceived { get; init; }
    public long PeakConnections { get; init; }
    public double ErrorRate => TotalConnections > 0 ? (double)FailedConnections / TotalConnections : 0;
}

/// <summary>
/// 代理监控器，线程安全地统计代理连接数、字节数和错误率
/// 使用 Interlocked 实现无锁并发计数
/// </summary>
public sealed class ProxyMonitor
{
    private long _totalConnections;
    private long _activeConnections;
    private long _failedConnections;
    private long _bytesSent;
    private long _bytesReceived;
    private long _peakConnections;

    public void OnConnectionEstablished()
    {
        Interlocked.Increment(ref _totalConnections);
        var current = Interlocked.Increment(ref _activeConnections);
        UpdatePeak(current);
    }

    public void OnConnectionClosed()
    {
        Interlocked.Decrement(ref _activeConnections);
    }

    public void OnConnectionFailed()
    {
        Interlocked.Increment(ref _failedConnections);
    }

    public void OnBytesSent(long count)
    {
        Interlocked.Add(ref _bytesSent, count);
    }

    public void OnBytesReceived(long count)
    {
        Interlocked.Add(ref _bytesReceived, count);
    }

    public ProxySnapshot GetSnapshot()
    {
        var total = Interlocked.Read(ref _totalConnections);
        var failed = Interlocked.Read(ref _failedConnections);
        return new ProxySnapshot
        {
            TotalConnections = total,
            ActiveConnections = Interlocked.Read(ref _activeConnections),
            FailedConnections = failed,
            BytesSent = Interlocked.Read(ref _bytesSent),
            BytesReceived = Interlocked.Read(ref _bytesReceived),
            PeakConnections = Interlocked.Read(ref _peakConnections)
        };
    }

    private void UpdatePeak(long current)
    {
        long peak;
        do
        {
            peak = Interlocked.Read(ref _peakConnections);
            if (current <= peak) return;
        }
        while (Interlocked.CompareExchange(ref _peakConnections, current, peak) != peak);
    }
}
