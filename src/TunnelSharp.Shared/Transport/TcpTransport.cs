using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Extensions;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// TCP 传输层，基于 System.IO.Pipelines + SocketAsyncEventArgs
/// 实现读写循环和帧级数据传输
/// 支持可选的 Noise Protocol 加密
/// </summary>
public sealed class TcpTransport : ITransport
{
    private Socket? _socket;
    private PipeReader? _reader;
    private PipeWriter? _writer;
    private readonly Channel<Frame> _outboundFrames;
    private readonly ConnectionObjectPool _objectPool;
    private readonly IPEndPoint _endPoint;
    private readonly bool _isClient;
    private bool _disposed;
    private int _isRunning;

    private readonly NoiseCipher? _noiseCipher;
    private readonly byte[]? _staticPrivateKey;
    private readonly byte[]? _remoteStaticPublicKey;
    private readonly bool _isInitiator;
    private readonly NoiseDowngradePolicy _downgradePolicy;
    private EncryptedFrameReader? _encryptedReader;
    private EncryptedFrameWriter? _encryptedWriter;
    private bool _handshakeFailed;
    private EncryptionType _activeEncryptionType;

    /// <summary>
    /// 帧接收事件
    /// </summary>
    public event Func<Frame, ValueTask>? OnFrameReceived;

    /// <summary>
    /// 连接关闭事件
    /// </summary>
    public event Func<ValueTask>? OnClosed;

    /// <summary>
    /// 是否已连接
    /// </summary>
    public bool IsConnected => _socket?.Connected ?? false;

    /// <summary>
    /// 远端端点
    /// </summary>
    public string? RemoteEndPoint => _socket?.RemoteEndPoint?.ToString();

    /// <summary>
    /// 传输层是否已加密
    /// </summary>
    public bool IsEncrypted => _activeEncryptionType != EncryptionType.None;

    /// <summary>
    /// 传输层加密类型
    /// </summary>
    public EncryptionType EncryptionType => _activeEncryptionType;

    /// <summary>
    /// 创建客户端 TCP 传输
    /// </summary>
    /// <param name="host">服务端地址</param>
    /// <param name="port">服务端端口</param>
    /// <param name="objectPool">连接对象池</param>
    /// <param name="noiseCipher">Noise 加密器，为 null 时不加密</param>
    /// <param name="staticPrivateKey">本地静态私钥（32 字节），启用 Noise 时必须提供</param>
    /// <param name="remoteStaticPublicKey">远端静态公钥（64 字节），XK 模式下必须提供</param>
    /// <param name="downgradePolicy">Noise 握手失败时的降级策略，默认不允许降级</param>
    public TcpTransport(
        string host,
        int port,
        ConnectionObjectPool? objectPool = null,
        NoiseCipher? noiseCipher = null,
        byte[]? staticPrivateKey = null,
        byte[]? remoteStaticPublicKey = null,
        NoiseDowngradePolicy downgradePolicy = NoiseDowngradePolicy.None)
    {
        _isClient = true;
        _isInitiator = true;
        _endPoint = new IPEndPoint(IPAddress.Parse(host), port);
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
        _noiseCipher = noiseCipher;
        _staticPrivateKey = staticPrivateKey;
        _remoteStaticPublicKey = remoteStaticPublicKey;
        _downgradePolicy = downgradePolicy;
        _activeEncryptionType = noiseCipher != null ? EncryptionType.Noise : EncryptionType.None;
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    /// <summary>
    /// 创建服务端 TCP 传输（已接受的连接）
    /// </summary>
    /// <param name="socket">已接受的 Socket</param>
    /// <param name="objectPool">连接对象池</param>
    /// <param name="noiseCipher">Noise 加密器，为 null 时不加密</param>
    /// <param name="staticPrivateKey">本地静态私钥（32 字节），启用 Noise 时必须提供</param>
    /// <param name="remoteStaticPublicKey">远端静态公钥（64 字节），XK 模式下必须提供</param>
    /// <param name="downgradePolicy">Noise 握手失败时的降级策略，默认不允许降级</param>
    public TcpTransport(
        Socket socket,
        ConnectionObjectPool? objectPool = null,
        NoiseCipher? noiseCipher = null,
        byte[]? staticPrivateKey = null,
        byte[]? remoteStaticPublicKey = null,
        NoiseDowngradePolicy downgradePolicy = NoiseDowngradePolicy.None)
    {
        _isClient = false;
        _isInitiator = false;
        _socket = socket;
        _endPoint = (IPEndPoint)socket.RemoteEndPoint!;
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
        _noiseCipher = noiseCipher;
        _staticPrivateKey = staticPrivateKey;
        _remoteStaticPublicKey = remoteStaticPublicKey;
        _downgradePolicy = downgradePolicy;
        _activeEncryptionType = noiseCipher != null ? EncryptionType.Noise : EncryptionType.None;
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    /// <summary>
    /// 连接到远端
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">在服务端传输上调用时抛出</exception>
    public async Task ConnectAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (!_isClient)
            throw new InvalidOperationException("Cannot connect on a server-side transport");

        _socket = new Socket(_endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        _socket.ConfigureAsClient();
        await _socket.ConnectAsync(_endPoint, ct);
    }

    /// <summary>
    /// 运行读写循环
    /// 使用 Task.WhenAny 检测任一方向断开即触发关闭
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">传输已在运行时抛出</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (Interlocked.CompareExchange(ref _isRunning, 1, 0) != 0)
            throw new InvalidOperationException("Transport is already running");

        var stream = new NetworkStream(_socket!, ownsSocket: false);

        if (_noiseCipher != null && !_handshakeFailed)
        {
            try
            {
                await PerformNoiseHandshakeAsync(stream, ct);
            }
            catch (Exception) when (_downgradePolicy != NoiseDowngradePolicy.None)
            {
                _handshakeFailed = true;
                ApplyDowngradePolicy();
            }
        }

        _reader = PipeReader.Create(stream);
        _writer = PipeWriter.Create(stream);

        if (_noiseCipher != null && !_handshakeFailed && _noiseCipher.IsHandshakeCompleted)
        {
            _encryptedReader = new EncryptedFrameReader(_noiseCipher);
            _encryptedWriter = new EncryptedFrameWriter(_noiseCipher);
        }

        var readTask = ReadLoopAsync(ct);
        var writeTask = WriteLoopAsync(ct);

        await Task.WhenAny(readTask, writeTask);

        await CloseAsync();
    }

    /// <summary>
    /// 发送帧
    /// 帧被写入出站 Channel，由写循环异步发送
    /// </summary>
    /// <param name="frame">要发送的帧</param>
    /// <param name="ct">取消令牌</param>
    public ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        ThrowIfDisposed();
        return _outboundFrames.Writer.WriteAsync(frame, ct);
    }

    private async Task PerformNoiseHandshakeAsync(Stream stream, CancellationToken ct)
    {
        if (_staticPrivateKey == null)
            throw new InvalidOperationException("Static private key is required for Noise handshake");

        await _noiseCipher!.HandshakeAsync(
            stream,
            _staticPrivateKey,
            _remoteStaticPublicKey ?? [],
            _isInitiator,
            ct);
    }

    private void ApplyDowngradePolicy()
    {
        _activeEncryptionType = _downgradePolicy switch
        {
            NoiseDowngradePolicy.AllowTls => EncryptionType.Tls,
            NoiseDowngradePolicy.AllowPlain => EncryptionType.None,
            _ => EncryptionType.None
        };
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await _reader!.ReadAsync(ct);
                var buffer = result.Buffer;

                if (_encryptedReader != null)
                {
                    while (_encryptedReader.TryParseEncryptedFrame(ref buffer, out var frame))
                    {
                        if (OnFrameReceived != null)
                        {
                            await OnFrameReceived(frame);
                        }
                    }
                }
                else
                {
                    while (FrameReader.TryParseFrame(ref buffer, out var frame))
                    {
                        if (OnFrameReceived != null)
                        {
                            await OnFrameReceived(frame);
                        }
                    }
                }

                _reader.AdvanceTo(buffer.Start, buffer.End);

                if (result.IsCompleted)
                    break;
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (IOException) { } // Expected on connection shutdown
        catch (SocketException) { } // Expected on connection shutdown
        finally
        {
            _outboundFrames.Writer.TryComplete();
        }
    }

    private async Task WriteLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var frame in _outboundFrames.Reader.ReadAllAsync(ct))
            {
                if (_encryptedWriter != null)
                {
                    _encryptedWriter.WriteEncryptedFrame(_writer!, in frame);
                }
                else
                {
                    FrameWriter.WriteFrame(_writer!, in frame);
                }
                await _writer!.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (IOException) { } // Expected on connection shutdown
        catch (SocketException) { } // Expected on connection shutdown
        finally
        {
            await _writer!.CompleteAsync();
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
            _socket?.Shutdown(SocketShutdown.Both);
            _socket?.Close();
        }
        catch (SocketException) { } // Expected on connection shutdown
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _outboundFrames.Writer.TryComplete();

        try
        {
            if (_reader != null)
                await _reader.CompleteAsync();
            if (_writer != null)
                await _writer.CompleteAsync();
        }
        catch { } // Expected on connection shutdown

        _noiseCipher?.Dispose();
        _socket?.Dispose();
    }
}
