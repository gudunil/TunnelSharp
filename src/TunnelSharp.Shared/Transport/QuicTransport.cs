using System.IO.Pipelines;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// QUIC 传输层，基于 System.Net.Quic 实现多路复用传输
/// 利用 QUIC 原生多路复用能力，每个帧通过独立的 QuicStream 传输
/// 支持 TLS 1.3 加密，0-RTT 连接恢复
/// </summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macOS")]
[SupportedOSPlatform("windows")]
public sealed class QuicTransport : ITransport
{
    private QuicConnection? _connection;
    private readonly Channel<Frame> _outboundFrames;
    private readonly ConnectionObjectPool _objectPool;
    private readonly DnsEndPoint _endPoint;
    private readonly bool _isClient;
    private readonly string _alpn;
    private readonly bool _tlsInsecure;
    private readonly ILogger _logger;
    private bool _disposed;
    private int _isRunning;

    /// <summary>
    /// 帧接收事件，当从 QUIC 流中解析到完整帧时触发
    /// </summary>
    public event Func<Frame, ValueTask>? OnFrameReceived;

    /// <summary>
    /// 连接关闭事件，当传输层关闭时触发
    /// </summary>
    public event Func<ValueTask>? OnClosed;

    /// <summary>
    /// 是否已连接
    /// </summary>
    public bool IsConnected => _connection != null;

    /// <summary>
    /// 远端端点地址
    /// </summary>
    public string? RemoteEndPoint => _connection?.RemoteEndPoint?.ToString();

    /// <summary>
    /// 传输层是否已加密（QUIC 内置 TLS 1.3，始终为 true）
    /// </summary>
    public bool IsEncrypted => true;

    /// <summary>
    /// 传输层加密类型（QUIC 使用 TLS 1.3）
    /// </summary>
    public EncryptionType EncryptionType => EncryptionType.Tls;

    /// <summary>
    /// 创建客户端 QUIC 传输
    /// </summary>
    /// <param name="host">服务端地址</param>
    /// <param name="port">服务端端口</param>
    /// <param name="alpn">ALPN 协议标识，默认 "tunnelsharp"</param>
    /// <param name="tlsInsecure">是否跳过 TLS 证书验证，默认 false</param>
    /// <param name="objectPool">连接对象池，为 null 时自动创建</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public QuicTransport(string host, int port, string alpn, bool tlsInsecure = false, ConnectionObjectPool? objectPool = null, ILogger<QuicTransport>? logger = null)
    {
        _isClient = true;
        _endPoint = new DnsEndPoint(host, port);
        _alpn = alpn;
        _tlsInsecure = tlsInsecure;
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<QuicTransport>.Instance;
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    /// <summary>
    /// 创建服务端 QUIC 传输（已接受的连接）
    /// </summary>
    /// <param name="connection">已接受的 QuicConnection</param>
    /// <param name="objectPool">连接对象池，为 null 时自动创建</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public QuicTransport(QuicConnection connection, ConnectionObjectPool? objectPool = null, ILogger<QuicTransport>? logger = null)
    {
        _isClient = false;
        _connection = connection;
        _alpn = string.Empty;
        _tlsInsecure = false;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<QuicTransport>.Instance;
        _endPoint = new DnsEndPoint(connection.RemoteEndPoint?.ToString() ?? "unknown", 0);
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    /// <summary>
    /// 连接到远端 QUIC 服务
    /// 使用 TLS 1.3 和指定 ALPN 建立加密连接
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">在服务端传输上调用时抛出</exception>
    /// <exception cref="QuicException">QUIC 连接失败时抛出</exception>
    public async Task ConnectAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (!_isClient)
            throw new InvalidOperationException("Cannot connect on a server-side transport");

        var options = new QuicClientConnectionOptions
        {
            RemoteEndPoint = _endPoint,
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls13,
                RemoteCertificateValidationCallback = _tlsInsecure
                    ? delegate { return true; }
                    : null,
                ApplicationProtocols = new List<SslApplicationProtocol> { new(_alpn) }
            },
            DefaultStreamErrorCode = 0x0A,
            DefaultCloseErrorCode = 0x0B
        };

        _connection = await QuicConnection.ConnectAsync(options, ct);
        _logger.LogInformation("QUIC connection established to {RemoteEndPoint}", _connection.RemoteEndPoint);
    }

    /// <summary>
    /// 运行读写循环
    /// 接收入站流循环和出站写入循环并行运行，任一方向断开即触发关闭
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">传输已在运行时抛出</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (Interlocked.CompareExchange(ref _isRunning, 1, 0) != 0)
            throw new InvalidOperationException("Transport is already running");

        var acceptTask = AcceptStreamsLoopAsync(ct);
        var writeTask = WriteLoopAsync(ct);

        await Task.WhenAny(acceptTask, writeTask);

        await CloseAsync();
    }

    /// <summary>
    /// 发送帧
    /// 帧被写入出站 Channel，由写循环通过出站 QuicStream 异步发送
    /// </summary>
    /// <param name="frame">要发送的帧</param>
    /// <param name="ct">取消令牌</param>
    public ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        ThrowIfDisposed();
        return _outboundFrames.Writer.WriteAsync(frame, ct);
    }

    private async Task AcceptStreamsLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var stream = await _connection!.AcceptInboundStreamAsync(ct);
                _logger.LogDebug("Accepted inbound QUIC stream {StreamId}", stream.Id);
                _ = ProcessStreamAsync(stream, ct);
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (QuicException ex)
        {
            _logger.LogWarning(ex, "QUIC accept stream loop terminated");
        }
        finally
        {
            _outboundFrames.Writer.TryComplete();
        }
    }

    private async Task ProcessStreamAsync(QuicStream stream, CancellationToken ct)
    {
        try
        {
            var reader = PipeReader.Create(stream);

            while (!ct.IsCancellationRequested)
            {
                var result = await reader.ReadAsync(ct);
                var buffer = result.Buffer;

                while (FrameReader.TryParseFrame(ref buffer, out var frame))
                {
                    if (OnFrameReceived != null)
                    {
                        await OnFrameReceived(frame);
                    }
                }

                reader.AdvanceTo(buffer.Start, buffer.End);

                if (result.IsCompleted)
                    break;
            }

            await reader.CompleteAsync();
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (QuicException ex)
        {
            _logger.LogDebug(ex, "QUIC stream {StreamId} read terminated", stream.Id);
        }
        catch (IOException) { } // Expected on connection shutdown
        finally
        {
            await stream.DisposeAsync();
        }
    }

    private async Task WriteLoopAsync(CancellationToken ct)
    {
        QuicStream? stream = null;
        PipeWriter? writer = null;

        try
        {
            stream = await _connection!.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);
            _logger.LogDebug("Opened outbound QUIC stream {StreamId}", stream.Id);
            writer = PipeWriter.Create(stream);

            await foreach (var frame in _outboundFrames.Reader.ReadAllAsync(ct))
            {
                FrameWriter.WriteFrame(writer, in frame);
                await writer.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (QuicException ex)
        {
            _logger.LogWarning(ex, "QUIC write loop terminated");
        }
        catch (IOException) { } // Expected on connection shutdown
        finally
        {
            if (writer != null)
                await writer.CompleteAsync();
            if (stream != null)
                await stream.DisposeAsync();
        }
    }

    private async Task CloseAsync()
    {
        if (OnClosed != null)
        {
            await OnClosed();
        }

        try
        {
            if (_connection != null)
            {
                await _connection.CloseAsync(0x0C);
                _logger.LogInformation("QUIC connection closed");
            }
        }
        catch (QuicException) { } // Expected on connection shutdown
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源，关闭 QUIC 连接和所有流
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _outboundFrames.Writer.TryComplete();

        try
        {
            if (_connection != null)
            {
                await _connection.CloseAsync(0x0C);
                await _connection.DisposeAsync();
            }
        }
        catch { } // Expected on connection shutdown
    }
}
