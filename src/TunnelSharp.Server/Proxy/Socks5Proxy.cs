using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// SOCKS5 代理服务器实现。
/// </summary>
/// <remarks>
/// 实现完整的 SOCKS5 协议（RFC 1928），包括：
/// <list type="bullet">
///   <item><description>版本协商和方法选择</description></item>
///   <item><description>可扩展的认证方法（支持无认证和用户名密码认证）</description></item>
///   <item><description>CONNECT 命令（TCP 转发）</description></item>
///   <item><description>UDP ASSOCIATE 命令（UDP 中继）</description></item>
/// </list>
/// 使用 <see cref="ArrayPool{T}.Shared"/> 分配缓冲区以减少 GC 压力。
/// </remarks>
public sealed class Socks5Proxy : IAsyncDisposable
{
    private readonly Socket _listenSocket;
    private readonly Dictionary<byte, ISocks5Authentication> _authMethods = new();
    private readonly ILogger? _logger;
    private readonly Func<string, ushort, CancellationToken, ValueTask<Stream?>> _createUpstreamStream;
    private CancellationTokenSource? _cts;
    private bool _disposed;
    private int _activeConnections;

    /// <summary>
    /// 获取代理服务器监听的本地端点。
    /// </summary>
    public IPEndPoint LocalEndPoint => (IPEndPoint)_listenSocket.LocalEndPoint!;

    /// <summary>
    /// 获取当前活跃的客户端连接数。
    /// </summary>
    public int ActiveConnections => _activeConnections;

    /// <summary>
    /// 客户端连接时触发。
    /// </summary>
    /// <remarks>
    /// 参数：客户端端点、已认证的用户名（如果适用）。
    /// </remarks>
    public event Func<EndPoint?, string?, ValueTask>? OnClientConnected;

    /// <summary>
    /// 客户端断开时触发。
    /// </summary>
    /// <remarks>
    /// 参数：客户端端点、已认证的用户名（如果适用）。
    /// </remarks>
    public event Func<EndPoint?, string?, ValueTask>? OnClientDisconnected;

    /// <summary>
    /// 连接建立时触发（CONNECT 命令成功后）。
    /// </summary>
    /// <remarks>
    /// 参数：客户端端点、已认证的用户名、目标端点。
    /// </remarks>
    public event Func<EndPoint?, string?, EndPoint?, ValueTask>? OnConnectionEstablished;

    /// <summary>
    /// 初始化 <see cref="Socks5Proxy"/> 的新实例。
    /// </summary>
    /// <param name="listenEndPoint">监听的本地端点。</param>
    /// <param name="createUpstreamStream">
    /// 创建上游流的委托。接收目标主机、端口和取消令牌，返回到目标的流。
    /// 在隧道场景中，此委托应创建到客户端的多路复用流。
    /// </param>
    /// <param name="logger">可选的日志记录器。</param>
    /// <exception cref="ArgumentNullException"><paramref name="createUpstreamStream"/> 为 null。</exception>
    public Socks5Proxy(
        IPEndPoint listenEndPoint,
        Func<string, ushort, CancellationToken, ValueTask<Stream?>> createUpstreamStream,
        ILogger? logger = null)
    {
        _createUpstreamStream = createUpstreamStream ?? throw new ArgumentNullException(nameof(createUpstreamStream));
        _logger = logger;
        _listenSocket = new Socket(listenEndPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        _listenSocket.Bind(listenEndPoint);
        _listenSocket.Listen(1024);
    }

    /// <summary>
    /// 添加认证方法。
    /// </summary>
    /// <param name="authMethod">要添加的认证方法。</param>
    /// <remarks>
    /// 如果已存在相同方法代码的认证方法，将被替换。
    /// </remarks>
    public void AddAuthenticationMethod(ISocks5Authentication authMethod)
    {
        _authMethods[authMethod.MethodCode] = authMethod;
    }

    /// <summary>
    /// 移除认证方法。
    /// </summary>
    /// <param name="methodCode">要移除的认证方法代码。</param>
    public void RemoveAuthenticationMethod(byte methodCode)
    {
        _authMethods.Remove(methodCode);
    }

    /// <summary>
    /// 启动代理服务器。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <returns>表示异步操作的任务。</returns>
    /// <exception cref="ObjectDisposedException">对象已释放。</exception>
    public async Task StartAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        _ = AcceptLoopAsync(_cts.Token);
        await Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var clientSocket = await _listenSocket.AcceptAsync(ct);
                _ = HandleClientAsync(clientSocket, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                continue;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error accepting SOCKS5 connection");
            }
        }
    }

    private async Task HandleClientAsync(Socket clientSocket, CancellationToken ct)
    {
        var remoteEndPoint = clientSocket.RemoteEndPoint;
        string? username = null;

        Interlocked.Increment(ref _activeConnections);

        try
        {
            if (OnClientConnected != null)
                await OnClientConnected(remoteEndPoint, null);

            using var networkStream = new NetworkStream(clientSocket, ownsSocket: true);

            var handshakeResult = await PerformHandshakeAsync(networkStream, ct);
            if (!handshakeResult.IsSuccess)
            {
                _logger?.LogWarning("SOCKS5 handshake failed from {RemoteEndPoint}: {Error}",
                    remoteEndPoint, handshakeResult.ErrorMessage);
                return;
            }

            if (handshakeResult.RequiresAuthentication && handshakeResult.SelectedMethod.HasValue)
            {
                var authResult = await PerformAuthenticationAsync(networkStream, handshakeResult.SelectedMethod.Value, ct);
                if (!authResult.IsSuccess)
                {
                    _logger?.LogWarning("SOCKS5 authentication failed from {RemoteEndPoint}: {Error}",
                        remoteEndPoint, authResult.ErrorMessage);
                    return;
                }
                username = authResult.Username;
            }

            if (OnClientConnected != null)
                await OnClientConnected(remoteEndPoint, username);

            var commandResult = await HandleCommandAsync(networkStream, username, ct);
            if (!commandResult.IsSuccess)
            {
                _logger?.LogWarning("SOCKS5 command failed from {RemoteEndPoint}: {Error}",
                    remoteEndPoint, commandResult.ErrorMessage);
            }
        }
        catch (OperationCanceledException) { } // Expected on proxy connection shutdown
        catch (SocketException) { } // Expected on proxy connection shutdown
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error handling SOCKS5 client {RemoteEndPoint}", remoteEndPoint);
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);

            if (OnClientDisconnected != null)
                await OnClientDisconnected(remoteEndPoint, username);

            try { clientSocket.Dispose(); } catch { } // Expected on proxy connection shutdown
        }
    }

    private async Task<Socks5HandshakeResult> PerformHandshakeAsync(Stream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(257);
        try
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, 257), ct);
            if (bytesRead < 2)
            {
                return Socks5HandshakeResult.Fail("Handshake request too short");
            }

            var version = buffer[0];
            if (version != 0x05)
            {
                return Socks5HandshakeResult.Fail($"Unsupported SOCKS version: {version}");
            }

            var methodCount = buffer[1];
            if (bytesRead < 2 + methodCount)
            {
                return Socks5HandshakeResult.Fail("Handshake request truncated");
            }

            var offeredMethods = new HashSet<byte>();
            for (var i = 0; i < methodCount; i++)
            {
                offeredMethods.Add(buffer[2 + i]);
            }

            byte? selectedMethod = null;
            foreach (var method in offeredMethods)
            {
                if (_authMethods.ContainsKey(method))
                {
                    selectedMethod = method;
                    break;
                }
            }

            var response = new byte[] { 0x05, (byte)(selectedMethod ?? 0xFF) };
            await stream.WriteAsync(response, ct);

            if (selectedMethod == null)
            {
                return Socks5HandshakeResult.Fail("No acceptable authentication method");
            }

            return Socks5HandshakeResult.Ok(selectedMethod.Value, selectedMethod.Value != 0x00);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<Socks5AuthResult> PerformAuthenticationAsync(
        Stream stream,
        byte methodCode,
        CancellationToken ct)
    {
        if (!_authMethods.TryGetValue(methodCode, out var authMethod))
        {
            return Socks5AuthResult.Failed($"Unknown authentication method: {methodCode}");
        }

        return await authMethod.AuthenticateAsync(stream, ct);
    }

    private async Task<Socks5CommandResult> HandleCommandAsync(
        Stream stream,
        string? username,
        CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(262);
        try
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, 262), ct);
            if (bytesRead < 4)
            {
                return Socks5CommandResult.Fail("Command request too short");
            }

            var version = buffer[0];
            if (version != 0x05)
            {
                return Socks5CommandResult.Fail($"Unsupported SOCKS version: {version}");
            }

            var command = buffer[1];
            var reserved = buffer[2];
            var addressType = buffer[3];

            string? targetHost;
            ushort targetPort;

            int offset;
            switch (addressType)
            {
                case 0x01:
                    if (bytesRead < 10)
                    {
                        return Socks5CommandResult.Fail("IPv4 address truncated");
                    }
                    var ipv4 = new IPAddress(new byte[] { buffer[4], buffer[5], buffer[6], buffer[7] });
                    targetHost = ipv4.ToString();
                    targetPort = (ushort)((buffer[8] << 8) | buffer[9]);
                    offset = 10;
                    break;

                case 0x03:
                    var domainLen = buffer[4];
                    if (bytesRead < 7 + domainLen)
                    {
                        return Socks5CommandResult.Fail("Domain address truncated");
                    }
                    targetHost = Encoding.UTF8.GetString(buffer, 5, domainLen);
                    targetPort = (ushort)((buffer[5 + domainLen] << 8) | buffer[6 + domainLen]);
                    offset = 7 + domainLen;
                    break;

                case 0x04:
                    if (bytesRead < 22)
                    {
                        return Socks5CommandResult.Fail("IPv6 address truncated");
                    }
                    var ipv6Bytes = new byte[16];
                    Buffer.BlockCopy(buffer, 4, ipv6Bytes, 0, 16);
                    var ipv6 = new IPAddress(ipv6Bytes);
                    targetHost = ipv6.ToString();
                    targetPort = (ushort)((buffer[20] << 8) | buffer[21]);
                    offset = 22;
                    break;

                default:
                    await SendReplyAsync(stream, 0x08, null, 0, ct);
                    return Socks5CommandResult.Fail($"Unsupported address type: {addressType}");
            }

            _logger?.LogDebug("SOCKS5 command {Command} from {Username} to {TargetHost}:{TargetPort}",
                command, username ?? "anonymous", targetHost, targetPort);

            switch (command)
            {
                case 0x01:
                    return await HandleConnectCommandAsync(stream, targetHost, targetPort, ct);

                case 0x02:
                    await SendReplyAsync(stream, 0x07, null, 0, ct);
                    return Socks5CommandResult.Fail("BIND command not supported");

                case 0x03:
                    return await HandleUdpAssociateCommandAsync(stream, targetHost, targetPort, ct);

                default:
                    await SendReplyAsync(stream, 0x07, null, 0, ct);
                    return Socks5CommandResult.Fail($"Unknown command: {command}");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<Socks5CommandResult> HandleConnectCommandAsync(
        Stream clientStream,
        string targetHost,
        ushort targetPort,
        CancellationToken ct)
    {
        try
        {
            var upstreamStream = await _createUpstreamStream(targetHost, targetPort, ct);
            if (upstreamStream == null)
            {
                await SendReplyAsync(clientStream, 0x05, null, 0, ct);
                return Socks5CommandResult.Fail("Failed to create upstream connection");
            }

            await SendReplyAsync(clientStream, 0x00, null, 0, ct);

            if (OnConnectionEstablished != null)
            {
                var targetEndPoint = new DnsEndPoint(targetHost, targetPort);
                await OnConnectionEstablished(null, null, targetEndPoint);
            }

            await using var _ = upstreamStream;

            var receiveTask = CopyStreamAsync(upstreamStream, clientStream, ct);
            var sendTask = CopyStreamAsync(clientStream, upstreamStream, ct);

            await Task.WhenAny(receiveTask, sendTask);

            return Socks5CommandResult.Ok();
        }
        catch (SocketException ex)
        {
            var replyCode = ex.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => 0x05,
                SocketError.NetworkUnreachable => 0x03,
                SocketError.HostUnreachable => 0x04,
                SocketError.TimedOut => 0x06,
                _ => 0x01
            };
            await SendReplyAsync(clientStream, (byte)replyCode, null, 0, ct);
            return Socks5CommandResult.Fail($"Connection failed: {ex.SocketErrorCode}");
        }
        catch (Exception ex)
        {
            await SendReplyAsync(clientStream, 0x01, null, 0, ct);
            return Socks5CommandResult.Fail($"Connection failed: {ex.Message}");
        }
    }

    private async Task<Socks5CommandResult> HandleUdpAssociateCommandAsync(
        Stream clientStream,
        string clientHost,
        ushort clientPort,
        CancellationToken ct)
    {
        var udpRelay = new Socks5UdpRelay(_createUpstreamStream, _logger);
        try
        {
            var relayPort = await udpRelay.StartAsync(ct);

            await SendReplyAsync(clientStream, 0x00, IPAddress.Loopback, (ushort)relayPort, ct);

            _logger?.LogInformation("SOCKS5 UDP ASSOCIATE started on port {Port}", relayPort);

            await udpRelay.WaitForCompletionAsync(ct);

            return Socks5CommandResult.Ok();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "UDP ASSOCIATE error");
            await SendReplyAsync(clientStream, 0x01, null, 0, ct);
            return Socks5CommandResult.Fail($"UDP ASSOCIATE failed: {ex.Message}");
        }
        finally
        {
            await udpRelay.DisposeAsync();
        }
    }

    private static async Task CopyStreamAsync(Stream source, Stream destination, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            int bytesRead;
            while ((bytesRead = await source.ReadAsync(buffer.AsMemory(), ct)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                await destination.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) { } // Expected on proxy connection shutdown
        catch (SocketException) { } // Expected on proxy connection shutdown
        catch (IOException) { } // Expected on proxy connection shutdown
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task SendReplyAsync(
        Stream stream,
        byte replyCode,
        IPAddress? bindAddress,
        ushort bindPort,
        CancellationToken ct)
    {
        var response = new byte[10];
        response[0] = 0x05;
        response[1] = replyCode;
        response[2] = 0x00;
        response[3] = 0x01;

        if (bindAddress != null)
        {
            var addrBytes = bindAddress.GetAddressBytes();
            if (addrBytes.Length == 4)
            {
                response[3] = 0x01;
                Buffer.BlockCopy(addrBytes, 0, response, 4, 4);
            }
            else if (addrBytes.Length == 16)
            {
                var extendedResponse = new byte[22];
                extendedResponse[0] = 0x05;
                extendedResponse[1] = replyCode;
                extendedResponse[2] = 0x00;
                extendedResponse[3] = 0x04;
                Buffer.BlockCopy(addrBytes, 0, extendedResponse, 4, 16);
                extendedResponse[20] = (byte)(bindPort >> 8);
                extendedResponse[21] = (byte)(bindPort & 0xFF);
                await stream.WriteAsync(extendedResponse, ct);
                return;
            }
        }
        else
        {
            response[3] = 0x01;
            response[4] = 0;
            response[5] = 0;
            response[6] = 0;
            response[7] = 0;
        }

        response[8] = (byte)(bindPort >> 8);
        response[9] = (byte)(bindPort & 0xFF);

        await stream.WriteAsync(response, ct);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放代理服务器资源。
    /// </summary>
    /// <returns>表示异步操作的任务。</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _cts?.Cancel();
        _cts?.Dispose();

        _listenSocket.Dispose();
    }
}

/// <summary>
/// 表示 SOCKS5 握手结果。
/// </summary>
public readonly struct Socks5HandshakeResult
{
    /// <summary>
    /// 获取握手是否成功。
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// 获取选中的认证方法代码。
    /// </summary>
    public byte? SelectedMethod { get; init; }

    /// <summary>
    /// 获取是否需要认证。
    /// </summary>
    public bool RequiresAuthentication { get; init; }

    /// <summary>
    /// 获取错误信息（如果握手失败）。
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 创建成功的握手结果。
    /// </summary>
    /// <param name="selectedMethod">选中的认证方法代码。</param>
    /// <param name="requiresAuth">是否需要认证。</param>
    /// <returns>成功的握手结果。</returns>
    public static Socks5HandshakeResult Ok(byte selectedMethod, bool requiresAuth) => new()
    {
        IsSuccess = true,
        SelectedMethod = selectedMethod,
        RequiresAuthentication = requiresAuth
    };

    /// <summary>
    /// 创建失败的握手结果。
    /// </summary>
    /// <param name="errorMessage">错误信息。</param>
    /// <returns>失败的握手结果。</returns>
    public static Socks5HandshakeResult Fail(string errorMessage) => new()
    {
        IsSuccess = false,
        ErrorMessage = errorMessage
    };
}

/// <summary>
/// 表示 SOCKS5 命令处理结果。
/// </summary>
public readonly struct Socks5CommandResult
{
    /// <summary>
    /// 获取命令处理是否成功。
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// 获取错误信息（如果命令处理失败）。
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 创建成功的命令结果。
    /// </summary>
    /// <returns>成功的命令结果。</returns>
    public static Socks5CommandResult Ok() => new() { IsSuccess = true };

    /// <summary>
    /// 创建失败的命令结果。
    /// </summary>
    /// <param name="errorMessage">错误信息。</param>
    /// <returns>失败的命令结果。</returns>
    public static Socks5CommandResult Fail(string errorMessage) => new()
    {
        IsSuccess = false,
        ErrorMessage = errorMessage
    };
}
