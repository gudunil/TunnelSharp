using System.IO.Pipelines;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Extensions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// TLS 1.3 传输层，基于 SslStream + System.IO.Pipelines
/// 在 TCP 连接上建立 TLS 加密通道，支持 mTLS 双向认证
/// </summary>
public sealed class TlsTransport : ITransport
{
    private Socket? _socket;
    private SslStream? _sslStream;
    private PipeReader? _reader;
    private PipeWriter? _writer;
    private readonly Channel<Frame> _outboundFrames;
    private readonly bool _isClient;
    private bool _disposed;
    private int _isRunning;

    private readonly string? _host;
    private readonly int _port;
    private readonly bool _skipCertValidation;
    private readonly X509Certificate2? _clientCert;

    private readonly X509Certificate2? _serverCert;
    private readonly bool _requireClientCert;

    private readonly RemoteCertificateValidationCallback _clientCertValidationCallback;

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
    public bool IsEncrypted => true;

    /// <summary>
    /// 传输层加密类型
    /// </summary>
    public EncryptionType EncryptionType => EncryptionType.Tls;

    /// <summary>
    /// 创建客户端 TLS 传输
    /// </summary>
    /// <param name="host">服务端地址</param>
    /// <param name="port">服务端端口</param>
    /// <param name="skipCertValidation">是否跳过证书验证（仅用于测试）</param>
    /// <param name="clientCert">客户端证书（mTLS），为 null 时不发送客户端证书</param>
    public TlsTransport(
        string host,
        int port,
        bool skipCertValidation = false,
        X509Certificate2? clientCert = null)
    {
        _isClient = true;
        _host = host;
        _port = port;
        _skipCertValidation = skipCertValidation;
        _clientCert = clientCert;
        _clientCertValidationCallback = TlsHelper.ValidateServerCertificate;
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    /// <summary>
    /// 创建服务端 TLS 传输（已接受的连接）
    /// </summary>
    /// <param name="acceptedSocket">已接受的 Socket</param>
    /// <param name="serverCert">服务端证书</param>
    /// <param name="requireClientCert">是否要求客户端证书（mTLS）</param>
    public TlsTransport(
        Socket acceptedSocket,
        X509Certificate2 serverCert,
        bool requireClientCert = false)
    {
        _isClient = false;
        _socket = acceptedSocket;
        _serverCert = serverCert ?? throw new ArgumentNullException(nameof(serverCert));
        _requireClientCert = requireClientCert;
        _clientCertValidationCallback = ValidateClientCertificate;
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    /// <summary>
    /// 连接到远端并执行 TLS 握手
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">在服务端传输上调用时抛出</exception>
    public async Task ConnectAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (!_isClient)
            throw new InvalidOperationException("Cannot connect on a server-side transport");

        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _socket.ConfigureAsClient();
        var endPoint = new IPEndPoint(IPAddress.Parse(_host!), _port);
        await _socket.ConnectAsync(endPoint, ct);

        var networkStream = new NetworkStream(_socket, ownsSocket: false);
        var options = TlsHelper.CreateClientOptions(_host!, _skipCertValidation, _clientCert);
        options.EnabledSslProtocols = SslProtocols.Tls13;

        _sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false);
        await _sslStream.AuthenticateAsClientAsync(options, ct);
    }

    /// <summary>
    /// 运行读写循环
    /// 服务端在调用前应已通过构造函数传入已接受的 Socket
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">传输已在运行时抛出</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (Interlocked.CompareExchange(ref _isRunning, 1, 0) != 0)
            throw new InvalidOperationException("Transport is already running");

        if (!_isClient && _sslStream == null)
        {
            var networkStream = new NetworkStream(_socket!, ownsSocket: false);
            var options = TlsHelper.CreateServerOptions(_serverCert!, _requireClientCert);
            options.EnabledSslProtocols = SslProtocols.Tls13;

            _sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false, _clientCertValidationCallback);
            await _sslStream.AuthenticateAsServerAsync(options, ct);
        }

        _reader = PipeReader.Create(_sslStream!);
        _writer = PipeWriter.Create(_sslStream!);

        var readTask = ReadLoopAsync(ct);
        var writeTask = WriteLoopAsync(ct);

        await Task.WhenAny(readTask, writeTask);

        await CloseAsync();
    }

    /// <summary>
    /// 发送帧
    /// </summary>
    /// <param name="frame">要发送的帧</param>
    /// <param name="ct">取消令牌</param>
    public ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        ThrowIfDisposed();
        return _outboundFrames.Writer.WriteAsync(frame, ct);
    }

    /// <summary>
    /// 获取 TLS 协议版本
    /// </summary>
    public SslProtocols SslProtocol => _sslStream?.SslProtocol ?? SslProtocols.None;

    /// <summary>
    /// 获取远端证书
    /// </summary>
    public X509Certificate2? RemoteCertificate => _sslStream?.RemoteCertificate as X509Certificate2;

    /// <summary>
    /// 是否已完成 TLS 握手
    /// </summary>
    public bool IsTlsHandshakeCompleted => _sslStream?.IsAuthenticated ?? false;

    private static bool ValidateClientCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        if (sslPolicyErrors == SslPolicyErrors.None)
            return true;

        if (sslPolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            return true;

        return false;
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await _reader!.ReadAsync(ct);
                var buffer = result.Buffer;

                while (FrameReader.TryParseFrame(ref buffer, out var frame))
                {
                    if (OnFrameReceived != null)
                    {
                        await OnFrameReceived(frame);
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
                FrameWriter.WriteFrame(_writer!, in frame);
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

        try
        {
            if (_sslStream != null)
                await _sslStream.DisposeAsync();
        }
        catch { } // Expected on connection shutdown

        _clientCert?.Dispose();
        _serverCert?.Dispose();
        _socket?.Dispose();
    }
}
