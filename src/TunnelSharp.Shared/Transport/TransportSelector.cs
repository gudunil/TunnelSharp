using System.Net.Quic;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// 传输类型枚举
/// </summary>
public enum TransportType
{
    /// <summary>TCP 传输</summary>
    Tcp,
    /// <summary>QUIC 传输</summary>
    Quic
}

/// <summary>
/// 传输选择器，根据配置和平台支持自动选择最佳传输方式
/// 优先尝试 QUIC（原生多路复用、0-RTT、TLS 1.3），失败时回退到 TCP
/// </summary>
public sealed class TransportSelector : IAsyncDisposable
{
    private readonly ILogger _logger;
    private readonly ConnectionObjectPool _objectPool;
    private readonly TransportType[] _priority;
    private readonly QuicConfig _quicConfig;
    private bool _disposed;

    /// <summary>
    /// 创建传输选择器
    /// </summary>
    /// <param name="priority">传输优先级列表，默认 QUIC 优先</param>
    /// <param name="quicConfig">QUIC 配置，为 null 时使用默认配置</param>
    /// <param name="objectPool">连接对象池，为 null 时自动创建</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public TransportSelector(
        TransportType[]? priority = null,
        QuicConfig? quicConfig = null,
        ConnectionObjectPool? objectPool = null,
        ILogger<TransportSelector>? logger = null)
    {
        _priority = priority ?? new[] { TransportType.Quic, TransportType.Tcp };
        _quicConfig = quicConfig ?? new QuicConfig();
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<TransportSelector>.Instance;
    }

    /// <summary>
    /// 自动选择并建立传输连接
    /// 根据 preferQuic 参数决定优先级，QUIC 连接失败时自动回退到 TCP
    /// </summary>
    /// <param name="host">服务端地址</param>
    /// <param name="port">服务端端口</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="preferQuic">是否优先使用 QUIC，默认 true</param>
    /// <returns>已连接的传输实例</returns>
    /// <exception cref="QuicException">QUIC 连接失败且无回退选项时抛出</exception>
    /// <exception cref="PlatformNotSupportedException">平台不支持任何传输方式时抛出</exception>
    /// <exception cref="TimeoutException">连接超时时抛出</exception>
    public async Task<ITransport> ConnectAsync(
        string host,
        int port,
        CancellationToken ct,
        bool preferQuic = true)
    {
        ThrowIfDisposed();

        var order = preferQuic
            ? new[] { TransportType.Quic, TransportType.Tcp }
            : new[] { TransportType.Tcp, TransportType.Quic };

        Exception? lastException = null;

        foreach (var transportType in order)
        {
            try
            {
                var transport = await TryConnectAsync(transportType, host, port, ct);
                _logger.LogInformation("Connected using {TransportType} transport to {Host}:{Port}", transportType, host, port);
                return transport;
            }
            catch (Exception ex) when (ex is QuicException or PlatformNotSupportedException or TimeoutException)
            {
                lastException = ex;
                _logger.LogWarning(ex, "Failed to connect using {TransportType} to {Host}:{Port}, trying next transport", transportType, host, port);
            }
        }

        throw lastException ?? new InvalidOperationException("No transport available");
    }

    private async Task<ITransport> TryConnectAsync(
        TransportType transportType,
        string host,
        int port,
        CancellationToken ct)
    {
        return transportType switch
        {
            TransportType.Quic => await ConnectQuicAsync(host, port, ct),
            TransportType.Tcp => await ConnectTcpAsync(host, port, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(transportType), transportType, null)
        };
    }

    private async Task<ITransport> ConnectQuicAsync(string host, int port, CancellationToken ct)
    {
        if (!QuicConnection.IsSupported)
        {
            throw new PlatformNotSupportedException("QUIC is not supported on this platform");
        }

        var transport = new QuicTransport(
            host,
            port,
            _quicConfig.Alpn,
            _quicConfig.TlsInsecure,
            _objectPool,
            _logger as ILogger<QuicTransport>);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_quicConfig.ConnectTimeout);

        try
        {
            await transport.ConnectAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await transport.DisposeAsync();
            throw new TimeoutException($"QUIC connection to {host}:{port} timed out after {_quicConfig.ConnectTimeout}");
        }

        return transport;
    }

    private async Task<ITransport> ConnectTcpAsync(string host, int port, CancellationToken ct)
    {
        var transport = new TcpTransport(host, port, _objectPool);
        await transport.ConnectAsync(ct);
        return transport;
    }

    /// <summary>
    /// 当前平台是否支持 QUIC
    /// </summary>
    public bool IsQuicSupported => QuicConnection.IsSupported;

    /// <summary>
    /// 首选传输类型
    /// </summary>
    public TransportType PreferredTransport => _priority[0];

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// QUIC 传输配置
/// </summary>
public sealed class QuicConfig
{
    /// <summary>
    /// ALPN 协议标识，默认 "tunnelsharp"
    /// </summary>
    public string Alpn { get; set; } = "tunnelsharp";

    /// <summary>
    /// 是否跳过 TLS 证书验证，默认 false
    /// 仅用于开发/测试环境，生产环境必须为 false
    /// </summary>
    public bool TlsInsecure { get; set; } = false;

    /// <summary>
    /// 连接超时时间，默认 10 秒
    /// </summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 空闲超时时间，默认 30 秒
    /// </summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 每连接最大流数量，默认 100
    /// </summary>
    public int MaxStreamsPerConnection { get; set; } = 100;
}
