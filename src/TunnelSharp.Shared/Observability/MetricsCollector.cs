using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TunnelSharp.Shared.Observability;

/// <summary>
/// 指标收集器，基于 System.Diagnostics.Metrics
/// </summary>
public sealed class MetricsCollector : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _connectionsTotal;
    private readonly Counter<long> _connectionErrors;
    private readonly UpDownCounter<int> _connectionsActive;
    private readonly Counter<long> _bytesSent;
    private readonly Counter<long> _bytesReceived;
    private readonly Counter<long> _framesSent;
    private readonly Counter<long> _framesReceived;
    private readonly Histogram<double> _frameParseDuration;
    private readonly Histogram<double> _relayLatency;
    private bool _disposed;

    /// <summary>
    /// 创建指标收集器
    /// </summary>
    /// <param name="meterName">指标名称，默认 tunnelsharp</param>
    public MetricsCollector(string meterName = "tunnelsharp")
    {
        _meter = new Meter(meterName, "1.0.0");

        _connectionsTotal = _meter.CreateCounter<long>("tunnelsharp_connections_total", "次", "总连接数");
        _connectionErrors = _meter.CreateCounter<long>("tunnelsharp_connections_errors", "次", "连接错误数");
        _connectionsActive = _meter.CreateUpDownCounter<int>("tunnelsharp_connections_active", "个", "当前活跃连接");
        _bytesSent = _meter.CreateCounter<long>("tunnelsharp_bytes_sent", "字节", "发送字节数");
        _bytesReceived = _meter.CreateCounter<long>("tunnelsharp_bytes_received", "字节", "接收字节数");
        _framesSent = _meter.CreateCounter<long>("tunnelsharp_frames_sent", "帧", "发送帧数");
        _framesReceived = _meter.CreateCounter<long>("tunnelsharp_frames_received", "帧", "接收帧数");
        _frameParseDuration = _meter.CreateHistogram<double>("tunnelsharp_frame_parse_duration", "毫秒", "帧解析耗时");
        _relayLatency = _meter.CreateHistogram<double>("tunnelsharp_relay_latency", "毫秒", "中继延迟");
    }

    /// <summary>
    /// 记录连接打开
    /// </summary>
    public void RecordConnectionOpened()
    {
        _connectionsTotal.Add(1);
        _connectionsActive.Add(1);
    }

    /// <summary>
    /// 记录连接关闭
    /// </summary>
    public void RecordConnectionClosed() => _connectionsActive.Add(-1);

    /// <summary>
    /// 记录连接错误
    /// </summary>
    public void RecordConnectionError() => _connectionErrors.Add(1);

    /// <summary>
    /// 记录活跃连接数变化
    /// </summary>
    /// <param name="delta">变化量（正数增加，负数减少）</param>
    public void RecordActiveConnection(int delta) => _connectionsActive.Add(delta);

    /// <summary>
    /// 记录发送字节数
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <param name="serverName">服务名称标签（可选）</param>
    public void RecordBytesSent(long bytes, string? serverName = null)
    {
        if (serverName != null)
        {
            var tags = new TagList();
            tags.Add("server_name", serverName);
            _bytesSent.Add(bytes, tags);
        }
        else
        {
            _bytesSent.Add(bytes);
        }
    }

    /// <summary>
    /// 记录接收字节数
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <param name="serverName">服务名称标签（可选）</param>
    public void RecordBytesReceived(long bytes, string? serverName = null)
    {
        if (serverName != null)
        {
            var tags = new TagList();
            tags.Add("server_name", serverName);
            _bytesReceived.Add(bytes, tags);
        }
        else
        {
            _bytesReceived.Add(bytes);
        }
    }

    /// <summary>
    /// 记录帧发送
    /// </summary>
    public void RecordFrameSent() => _framesSent.Add(1);

    /// <summary>
    /// 记录帧接收
    /// </summary>
    public void RecordFrameReceived() => _framesReceived.Add(1);

    /// <summary>
    /// 记录帧解析耗时
    /// </summary>
    /// <param name="durationMs">耗时（毫秒）</param>
    public void RecordFrameParseDuration(double durationMs) => _frameParseDuration.Record(durationMs);

    /// <summary>
    /// 记录中继延迟
    /// </summary>
    /// <param name="latencyMs">延迟（毫秒）</param>
    public void RecordRelayLatency(double latencyMs) => _relayLatency.Record(latencyMs);

    /// <summary>
    /// 释放指标收集器资源
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _meter.Dispose();
    }
}
