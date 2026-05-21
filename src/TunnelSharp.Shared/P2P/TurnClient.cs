using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// TURN 客户端，实现 RFC 5766 定义的 TURN 协议
/// 支持 Allocate/Refresh/CreatePermission/ChannelBind/Send/Data 等操作
/// ChannelBind 将 36 字节 Send 头替换为 4 字节 ChannelData 头，提高传输效率
/// </summary>
public sealed class TurnClient : IAsyncDisposable
{
    private readonly IPEndPoint _serverEndpoint;
    private readonly TurnAuth _auth;
    private readonly ILogger _logger;
    private readonly TimeSpan _timeout;
    private readonly ConcurrentDictionary<IPEndPoint, ushort> _channelBindings = new();
    private readonly ConcurrentDictionary<IPEndPoint, bool> _permissions = new();

    private UdpClient? _udp;
    private TurnAllocation _allocation;
    private PeriodicTimer? _refreshTimer;
    private int _nextChannelNumber = 0x4000;
    private int _disposed;

    /// <summary>当前 TURN 分配信息</summary>
    public TurnAllocation Allocation => _allocation;

    /// <summary>是否已分配中继资源</summary>
    public bool IsAllocated => _allocation.RelayAddress is not null && !_allocation.IsExpired;

    /// <summary>
    /// 创建 TURN 客户端
    /// </summary>
    /// <param name="serverHost">TURN 服务器主机名或 IP</param>
    /// <param name="serverPort">TURN 服务器端口，默认 3478</param>
    /// <param name="username">长期凭证用户名</param>
    /// <param name="credential">长期凭证密码</param>
    /// <param name="logger">日志记录器</param>
    public TurnClient(string serverHost, int serverPort, string username, string credential, ILogger logger)
    {
        var addresses = Dns.GetHostAddresses(serverHost);
        var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
        _serverEndpoint = new IPEndPoint(address, serverPort);
        _auth = new TurnAuth(username, credential);
        _logger = logger;
        _timeout = TimeSpan.FromSeconds(5);
        _allocation = default;
    }

    /// <summary>
    /// 向 TURN 服务器请求分配中继资源
    /// 首次请求可能收到 401，需自动重试并附带认证信息
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>分配结果，包含中继地址和生命周期</returns>
    /// <exception cref="InvalidOperationException">分配失败时抛出</exception>
    public async ValueTask<TurnAllocation> AllocateAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        _udp ??= new UdpClient();
        _udp.Client.ReceiveTimeout = (int)_timeout.TotalMilliseconds;

        var transactionId = GenerateTransactionId();
        var request = BuildAllocateRequest(transactionId);
        var response = await SendAndReceiveAsync(request, transactionId, ct);

        if (IsErrorResponse(response, out var errorCode) && errorCode == 401)
        {
            _auth.UpdateFromUnauthorized(response.Attributes);

            transactionId = GenerateTransactionId();
            request = BuildAllocateRequest(transactionId);
            AddAuthAttributes(request, transactionId);
            response = await SendAndReceiveAsync(request, transactionId, ct);
        }

        if (IsErrorResponse(response, out var finalErrorCode))
            throw new InvalidOperationException($"TURN Allocate failed with error code {finalErrorCode}");

        var relayAddress = DecodeXorRelayedAddress(response);
        if (relayAddress is null)
            throw new InvalidOperationException("TURN Allocate response missing XOR-RELAYED-ADDRESS");

        var lifetime = GetLifetime(response);

        _allocation = new TurnAllocation(Guid.NewGuid(), relayAddress, lifetime);

        _refreshTimer = new PeriodicTimer(TimeSpan.FromSeconds(lifetime * 0.75));
        _ = RefreshLoopAsync(ct);

        _logger.LogInformation("TURN allocation created: {RelayAddress}, lifetime={Lifetime}s", relayAddress, lifetime);
        return _allocation;
    }

    /// <summary>
    /// 通过 TURN Send Indication 向对端发送数据
    /// Send Indication 不需要认证，但头部开销 36 字节
    /// 优先使用 ChannelBind 通道发送以减少开销
    /// </summary>
    /// <param name="peerAddress">对端地址</param>
    /// <param name="data">待发送数据</param>
    /// <param name="ct">取消令牌</param>
    public async ValueTask SendDataAsync(IPEndPoint peerAddress, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        EnsureNotDisposed();
        ObjectDisposedException.ThrowIf(_udp is null, this);

        if (_channelBindings.TryGetValue(peerAddress, out var channelNumber))
        {
            await SendChannelDataAsync(channelNumber, data, ct);
            return;
        }

        var transactionId = GenerateTransactionId();
        var request = BuildSendIndication(transactionId, peerAddress, data);
        var bytes = request.Serialize();
        await _udp.SendAsync(bytes.AsMemory(), _serverEndpoint, ct);
    }

    /// <summary>
    /// 刷新 TURN 分配，延长生命周期
    /// 应在分配过期前调用，通常在 75% 生命周期时自动刷新
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>新的生命周期（秒）</returns>
    public async ValueTask<uint> RefreshAsync(CancellationToken ct)
    {
        EnsureNotDisposed();
        ObjectDisposedException.ThrowIf(_udp is null, this);

        var transactionId = GenerateTransactionId();
        var request = BuildRefreshRequest(transactionId);
        AddAuthAttributes(request, transactionId);

        var response = await SendAndReceiveAsync(request, transactionId, ct);

        if (IsErrorResponse(response, out var errorCode))
            throw new InvalidOperationException($"TURN Refresh failed with error code {errorCode}");

        var lifetime = GetLifetime(response);
        _allocation = new TurnAllocation(_allocation.AllocationId, _allocation.RelayAddress, lifetime);

        _logger.LogDebug("TURN allocation refreshed, new lifetime={Lifetime}s", lifetime);
        return lifetime;
    }

    /// <summary>
    /// 为对端地址创建转发权限
    /// TURN 服务器仅转发具有权限的对端数据
    /// </summary>
    /// <param name="peerAddress">对端地址</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">权限创建失败时抛出</exception>
    public async ValueTask CreatePermissionAsync(IPEndPoint peerAddress, CancellationToken ct)
    {
        EnsureNotDisposed();
        ObjectDisposedException.ThrowIf(_udp is null, this);

        if (_permissions.ContainsKey(peerAddress))
            return;

        var transactionId = GenerateTransactionId();
        var request = BuildCreatePermissionRequest(transactionId, peerAddress);
        AddAuthAttributes(request, transactionId);

        var response = await SendAndReceiveAsync(request, transactionId, ct);

        if (IsErrorResponse(response, out var errorCode))
            throw new InvalidOperationException($"TURN CreatePermission failed with error code {errorCode}");

        _permissions[peerAddress] = true;
        _logger.LogDebug("TURN permission created for {PeerAddress}", peerAddress);
    }

    /// <summary>
    /// 绑定通道号，将 36 字节 Send 头替换为 4 字节 ChannelData 头
    /// 通道号范围：0x4000-0x7FFF，绑定生命周期 10 分钟
    /// </summary>
    /// <param name="peerAddress">对端地址</param>
    /// <param name="channelNumber">通道号，0 表示自动分配</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>绑定的通道号</returns>
    /// <exception cref="InvalidOperationException">通道绑定失败时抛出</exception>
    public async ValueTask<ushort> ChannelBindAsync(IPEndPoint peerAddress, ushort channelNumber = 0, CancellationToken ct = default)
    {
        EnsureNotDisposed();
        ObjectDisposedException.ThrowIf(_udp is null, this);

        if (_channelBindings.TryGetValue(peerAddress, out var existing))
            return existing;

        if (channelNumber == 0)
        {
            channelNumber = (ushort)Interlocked.Increment(ref _nextChannelNumber);
            if (channelNumber > 0x7FFF)
                throw new InvalidOperationException("Channel number exhausted (max 0x7FFF)");
        }

        if (channelNumber < 0x4000)
            throw new ArgumentException($"Channel number must be >= 0x4000, got 0x{channelNumber:X4}", nameof(channelNumber));

        await CreatePermissionAsync(peerAddress, ct);

        var transactionId = GenerateTransactionId();
        var request = BuildChannelBindRequest(transactionId, peerAddress, channelNumber);
        AddAuthAttributes(request, transactionId);

        var response = await SendAndReceiveAsync(request, transactionId, ct);

        if (IsErrorResponse(response, out var errorCode))
            throw new InvalidOperationException($"TURN ChannelBind failed with error code {errorCode}");

        _channelBindings[peerAddress] = channelNumber;
        _logger.LogInformation("TURN channel bound: {PeerAddress} -> 0x{Channel:X4}", peerAddress, channelNumber);
        return channelNumber;
    }

    /// <summary>
    /// 通过 ChannelData 发送数据，头部仅 4 字节（2 字节通道号 + 2 字节长度）
    /// 相比 Send Indication 的 36 字节头部，显著减少开销
    /// </summary>
    /// <param name="channelNumber">通道号</param>
    /// <param name="data">待发送数据</param>
    /// <param name="ct">取消令牌</param>
    public async ValueTask SendChannelDataAsync(ushort channelNumber, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        EnsureNotDisposed();
        ObjectDisposedException.ThrowIf(_udp is null, this);

        int headerSize = 4;
        int padding = (4 - (data.Length % 4)) % 4;
        int totalSize = headerSize + data.Length + padding;

        byte[] buffer = ArrayPool<byte>.Shared.Rent(totalSize);
        try
        {
            var span = buffer.AsSpan(0, totalSize);
            span[0] = (byte)(channelNumber >> 8);
            span[1] = (byte)(channelNumber & 0xFF);
            span[2] = (byte)(data.Length >> 8);
            span[3] = (byte)(data.Length & 0xFF);
            data.Span.CopyTo(span.Slice(4));
            if (padding > 0)
                span.Slice(4 + data.Length, padding).Clear();

            await _udp.SendAsync(span.ToArray(), _serverEndpoint, ct);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 接收 TURN 服务器转发的数据
    /// 支持 Data Indication 和 ChannelData 两种格式
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>接收到的数据和对端地址，null 表示超时</returns>
    public async ValueTask<(ReadOnlyMemory<byte> Data, IPEndPoint Peer)?> ReceiveAsync(CancellationToken ct)
    {
        EnsureNotDisposed();
        ObjectDisposedException.ThrowIf(_udp is null, this);

        try
        {
            var result = await _udp.ReceiveAsync(ct);
            var data = result.Buffer;

            if (data.Length < 4)
                return null;

            ushort firstTwoBytes = (ushort)((data[0] << 8) | data[1]);

            if (firstTwoBytes >= 0x4000 && firstTwoBytes <= 0x7FFF)
            {
                return DecodeChannelData(data);
            }

            var message = StunMessage.Deserialize(data);
            if (message.MessageType == (StunMessageType)TurnMessageType.DataIndication)
            {
                return DecodeDataIndication(message);
            }

            return null;
        }
        catch (SocketException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private StunMessage BuildAllocateRequest(byte[] transactionId)
    {
        var transportValue = new byte[4];
        transportValue[0] = 17;

        var lifetimeValue = new byte[4];
        lifetimeValue[0] = (byte)(600 >> 24);
        lifetimeValue[1] = (byte)((600 >> 16) & 0xFF);
        lifetimeValue[2] = (byte)((600 >> 8) & 0xFF);
        lifetimeValue[3] = (byte)(600 & 0xFF);

        return new StunMessage(
            (StunMessageType)TurnMessageType.AllocateRequest,
            transactionId,
            [
                new StunAttribute((ushort)TurnAttributeType.RequestedTransport, transportValue),
                new StunAttribute((ushort)TurnAttributeType.Lifetime, lifetimeValue)
            ]);
    }

    private StunMessage BuildRefreshRequest(byte[] transactionId)
    {
        var lifetimeValue = new byte[4];
        lifetimeValue[0] = (byte)(600 >> 24);
        lifetimeValue[1] = (byte)((600 >> 16) & 0xFF);
        lifetimeValue[2] = (byte)((600 >> 8) & 0xFF);
        lifetimeValue[3] = (byte)(600 & 0xFF);

        return new StunMessage(
            (StunMessageType)TurnMessageType.RefreshRequest,
            transactionId,
            [new StunAttribute((ushort)TurnAttributeType.Lifetime, lifetimeValue)]);
    }

    private StunMessage BuildCreatePermissionRequest(byte[] transactionId, IPEndPoint peerAddress)
    {
        var xorPeerAddr = EncodeXorPeerAddress(peerAddress, transactionId);
        return new StunMessage(
            (StunMessageType)TurnMessageType.CreatePermissionRequest,
            transactionId,
            [new StunAttribute((ushort)TurnAttributeType.XorPeerAddress, xorPeerAddr)]);
    }

    private StunMessage BuildChannelBindRequest(byte[] transactionId, IPEndPoint peerAddress, ushort channelNumber)
    {
        var xorPeerAddr = EncodeXorPeerAddress(peerAddress, transactionId);
        var channelValue = new byte[4];
        channelValue[0] = (byte)(channelNumber >> 8);
        channelValue[1] = (byte)(channelNumber & 0xFF);

        return new StunMessage(
            (StunMessageType)TurnMessageType.ChannelBindRequest,
            transactionId,
            [
                new StunAttribute((ushort)TurnAttributeType.ChannelNumber, channelValue),
                new StunAttribute((ushort)TurnAttributeType.XorPeerAddress, xorPeerAddr)
            ]);
    }

    private StunMessage BuildSendIndication(byte[] transactionId, IPEndPoint peerAddress, ReadOnlyMemory<byte> data)
    {
        var xorPeerAddr = EncodeXorPeerAddress(peerAddress, transactionId);
        var dataAttr = data.ToArray();

        return new StunMessage(
            (StunMessageType)TurnMessageType.SendIndication,
            transactionId,
            [
                new StunAttribute((ushort)TurnAttributeType.XorPeerAddress, xorPeerAddr),
                new StunAttribute((ushort)TurnAttributeType.Data, dataAttr)
            ]);
    }

    private void AddAuthAttributes(StunMessage request, byte[] transactionId)
    {
        if (!_auth.HasAuthParameters)
            return;

        request.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.Username, _auth.GetUsernameBytes()));
        request.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.Realm, _auth.GetRealmBytes()));
        request.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.Nonce, _auth.GetNonceBytes()));

        var serialized = request.Serialize();
        var integrityOffset = StunMessage.HeaderSize;
        foreach (var attr in request.Attributes)
        {
            if (attr.Type == (ushort)TurnAttributeType.MessageIntegrity)
                break;
            integrityOffset += 4 + attr.Value.Length + ((4 - (attr.Value.Length % 4)) % 4);
        }

        var integrity = _auth.ComputeMessageIntegrity(serialized);
        request.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.MessageIntegrity, integrity));
    }

    private async Task<StunMessage> SendAndReceiveAsync(StunMessage request, byte[] expectedTransactionId, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_udp is null, this);

        var data = request.Serialize();
        await _udp.SendAsync(data.AsMemory(), _serverEndpoint, ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        var result = await _udp.ReceiveAsync(cts.Token);
        var response = StunMessage.Deserialize(result.Buffer);

        if (!expectedTransactionId.AsSpan().SequenceEqual(response.TransactionId.AsSpan()))
            throw new InvalidOperationException("Transaction ID mismatch in TURN response");

        return response;
    }

    private async Task RefreshLoopAsync(CancellationToken ct)
    {
        if (_refreshTimer is null) return;

        try
        {
            while (await _refreshTimer.WaitForNextTickAsync(ct))
            {
                if (_allocation.IsExpired) break;
                try
                {
                    await RefreshAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "TURN refresh failed, allocation may expire");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static byte[] GenerateTransactionId()
    {
        var id = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(id);
        return id;
    }

    private static bool IsErrorResponse(StunMessage response, out int errorCode)
    {
        errorCode = 0;
        var type = (ushort)response.MessageType;
        if ((type & 0x0110) != 0x0100)
            return false;

        var errorAttr = response.Attributes.FirstOrDefault(a => a.Type == 0x0009);
        if (errorAttr is not null && errorAttr.Value.Length >= 4)
        {
            errorCode = (errorAttr.Value[2] << 8) | errorAttr.Value[3];
            return true;
        }

        return (type & 0x0100) != 0 && (type & 0x0010) != 0;
    }

    private static IPEndPoint? DecodeXorRelayedAddress(StunMessage response)
    {
        var attr = response.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.XorRelayedAddress);
        if (attr is null) return null;

        return DecodeXorAddress(attr.Value, response.TransactionId);
    }

    private static IPEndPoint? DecodeXorAddress(byte[] value, byte[] transactionId)
    {
        if (value.Length < 4) return null;

        byte family = value[1];
        ushort xorPort = (ushort)((value[2] << 8) | value[3]);
        ushort port = (ushort)(xorPort ^ (StunMessage.MagicCookie >> 16));

        if (family == 0x01)
        {
            if (value.Length < 8) return null;
            var cookieBytes = new byte[4];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

            var ipBytes = new byte[4];
            for (int i = 0; i < 4; i++)
                ipBytes[i] = (byte)(value[4 + i] ^ cookieBytes[i]);

            return new IPEndPoint(new IPAddress(ipBytes), port);
        }

        if (family == 0x02)
        {
            if (value.Length < 20) return null;
            var cookieBytes = new byte[16];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);
            Array.Copy(transactionId, 0, cookieBytes, 4, StunMessage.TransactionIdLength);

            var ipBytes = new byte[16];
            for (int i = 0; i < 16; i++)
                ipBytes[i] = (byte)(value[4 + i] ^ cookieBytes[i]);

            return new IPEndPoint(new IPAddress(ipBytes), port);
        }

        return null;
    }

    private static byte[] EncodeXorPeerAddress(IPEndPoint peer, byte[] transactionId)
    {
        var ipBytes = peer.Address.GetAddressBytes();
        bool isIPv4 = ipBytes.Length == 4;

        int valueLength = isIPv4 ? 8 : 20;
        var value = new byte[valueLength];

        ushort xorPort = (ushort)(peer.Port ^ (StunMessage.MagicCookie >> 16));
        value[0] = 0x00;
        value[1] = isIPv4 ? (byte)0x01 : (byte)0x02;
        value[2] = (byte)(xorPort >> 8);
        value[3] = (byte)(xorPort & 0xFF);

        if (isIPv4)
        {
            var cookieBytes = new byte[4];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

            for (int i = 0; i < 4; i++)
                value[4 + i] = (byte)(ipBytes[i] ^ cookieBytes[i]);
        }
        else
        {
            var cookieBytes = new byte[16];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);
            Array.Copy(transactionId, 0, cookieBytes, 4, StunMessage.TransactionIdLength);

            for (int i = 0; i < 16; i++)
                value[4 + i] = (byte)(ipBytes[i] ^ cookieBytes[i]);
        }

        return value;
    }

    private static uint GetLifetime(StunMessage response)
    {
        var attr = response.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Lifetime);
        if (attr is not null && attr.Value.Length >= 4)
        {
            return (uint)((attr.Value[0] << 24) | (attr.Value[1] << 16) | (attr.Value[2] << 8) | attr.Value[3]);
        }
        return 600;
    }

    private static (ReadOnlyMemory<byte>, IPEndPoint)? DecodeChannelData(byte[] data)
    {
        if (data.Length < 4) return null;

        ushort channelNumber = (ushort)((data[0] << 8) | data[1]);
        ushort length = (ushort)((data[2] << 8) | data[3]);

        if (data.Length < 4 + length) return null;

        var payload = new byte[length];
        Array.Copy(data, 4, payload, 0, length);

        return (payload, new IPEndPoint(IPAddress.Any, channelNumber));
    }

    private static (ReadOnlyMemory<byte>, IPEndPoint)? DecodeDataIndication(StunMessage message)
    {
        var dataAttr = message.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Data);
        var peerAttr = message.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.XorPeerAddress);

        if (dataAttr is null) return null;

        IPEndPoint? peer = null;
        if (peerAttr is not null)
            peer = DecodeXorAddress(peerAttr.Value, message.TransactionId);

        return (dataAttr.Value, peer ?? new IPEndPoint(IPAddress.Any, 0));
    }

    private void EnsureNotDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(TurnClient));
    }

    /// <summary>
    /// 异步释放 TURN 客户端资源，取消自动刷新定时器
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _refreshTimer?.Dispose();

        if (_udp is not null && IsAllocated)
        {
            try
            {
                var transactionId = GenerateTransactionId();
                var request = BuildRefreshRequest(transactionId);
                var lifetimeValue = new byte[4];
                request.Attributes.Clear();
                request.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.Lifetime, lifetimeValue));
                AddAuthAttributes(request, transactionId);
                var data = request.Serialize();
                await _udp.SendAsync(data.AsMemory(), _serverEndpoint);
            }
            catch
            {
            }
        }

        _udp?.Dispose();
    }
}
