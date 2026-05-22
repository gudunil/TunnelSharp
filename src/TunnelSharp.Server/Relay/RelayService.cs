using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Server.Relay;

/// <summary>
/// TURN 中继服务，在服务端监听 TURN 请求并处理 Allocate/Send/Data/ChannelBind 等操作
/// 实现 RFC 5766 服务端逻辑，转发中继对端之间的数据
/// </summary>
public sealed class RelayService : IAsyncDisposable
{
    private readonly RelayConfig _config;
    private readonly RelayAllocator _allocator;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<IPEndPoint, UdpClient> _relaySockets = new();
    private readonly ConcurrentDictionary<string, TurnAuth> _clientAuths = new();

    private UdpClient? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private int _disposed;

    /// <summary>
    /// 创建 TURN 中继服务
    /// </summary>
    /// <param name="config">中继配置</param>
    /// <param name="allocator">中继资源分配器</param>
    /// <param name="logger">日志记录器</param>
    public RelayService(RelayConfig config, RelayAllocator allocator, ILogger<RelayService> logger)
    {
        _config = config;
        _allocator = allocator;
        _logger = logger;
    }

    /// <summary>
    /// 启动中继服务，开始监听 TURN 请求
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public Task StartAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        if (!_config.Enabled)
        {
            _logger.LogInformation("TURN relay service is disabled");
            return Task.CompletedTask;
        }

        var bindAddress = IPAddress.Parse(_config.BindAddr);
        var endPoint = new IPEndPoint(bindAddress, _config.BindPort);

        _listener = new UdpClient(endPoint);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _listenTask = ListenAsync(_cts.Token);

        _logger.LogInformation("TURN relay service started on {EndPoint}", endPoint);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止中继服务
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync();
            _cts.Dispose();
            _cts = null;
        }

        if (_listenTask is not null)
        {
            try
            {
                await _listenTask;
            }
            catch (OperationCanceledException)
            {
            }
            _listenTask = null;
        }

        _listener?.Dispose();
        _listener = null;

        foreach (var socket in _relaySockets.Values)
            socket.Dispose();
        _relaySockets.Clear();

        _logger.LogInformation("TURN relay service stopped");
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_listener is null, this);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await _listener.ReceiveAsync(ct);
                _ = ProcessMessageAsync(result.RemoteEndPoint, result.Buffer, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException ex)
            {
                _logger.LogWarning(ex, "Socket error receiving TURN message");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing TURN message");
            }
        }
    }

    private async Task ProcessMessageAsync(IPEndPoint clientEndpoint, byte[] data, CancellationToken ct)
    {
        if (data.Length < 4)
            return;

        ushort firstTwoBytes = (ushort)((data[0] << 8) | data[1]);

        if (firstTwoBytes >= 0x4000 && firstTwoBytes <= 0x7FFF)
        {
            await ProcessChannelDataAsync(clientEndpoint, data, ct);
            return;
        }

        try
        {
            var message = StunMessage.Deserialize(data);
            var messageType = (TurnMessageType)message.MessageType;

            switch (messageType)
            {
                case TurnMessageType.AllocateRequest:
                    await HandleAllocateAsync(clientEndpoint, message, ct);
                    break;
                case TurnMessageType.RefreshRequest:
                    await HandleRefreshAsync(clientEndpoint, message, ct);
                    break;
                case TurnMessageType.CreatePermissionRequest:
                    await HandleCreatePermissionAsync(clientEndpoint, message, ct);
                    break;
                case TurnMessageType.ChannelBindRequest:
                    await HandleChannelBindAsync(clientEndpoint, message, ct);
                    break;
                case TurnMessageType.SendIndication:
                    await HandleSendIndicationAsync(clientEndpoint, message, ct);
                    break;
                default:
                    _logger.LogWarning("Unknown TURN message type: {Type} from {Endpoint}", messageType, clientEndpoint);
                    break;
            }
        }
        catch (InvalidDataException ex)
        {
            _logger.LogWarning(ex, "Invalid STUN/TURN message from {Endpoint}", clientEndpoint);
        }
    }

    private async Task HandleAllocateAsync(IPEndPoint clientEndpoint, StunMessage request, CancellationToken ct)
    {
        var clientId = clientEndpoint.ToString();

        if (RequiresAuth(request))
        {
            var auth = GetOrCreateAuth(clientId);
            var errorResponse = BuildErrorResponse(request, 401, auth);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var auth2 = GetOrCreateAuth(clientId);
        if (!ValidateAuth(request, auth2))
        {
            var errorResponse = BuildErrorResponse(request, 401, auth2);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var result = _allocator.TryAllocate(clientId, 0, ct);
        if (!result.Success)
        {
            var errorResponse = BuildErrorResponse(request, 486, auth2, result.ErrorMessage);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var record = result.Record!;
        var response = BuildAllocateSuccessResponse(request, record, auth2);
        await SendAsync(clientEndpoint, response, ct);

        _logger.LogInformation("TURN Allocate granted for {ClientId}: {RelayAddress}", clientId, record.RelayAddress);
    }

    private async Task HandleRefreshAsync(IPEndPoint clientEndpoint, StunMessage request, CancellationToken ct)
    {
        var clientId = clientEndpoint.ToString();
        var auth = GetOrCreateAuth(clientId);

        if (!ValidateAuth(request, auth))
        {
            var errorResponse = BuildErrorResponse(request, 401, auth);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var requestedLifetime = GetRequestedLifetime(request);
        if (requestedLifetime == 0)
        {
            var errorResponse = BuildErrorResponse(request, 0, auth);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var allocationId = FindAllocationIdByClient(clientId);
        if (allocationId is null)
        {
            var errorResponse = BuildErrorResponse(request, 437, auth, "Allocation not found");
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var newLifetime = _allocator.Refresh(allocationId.Value, requestedLifetime);
        var response = BuildRefreshSuccessResponse(request, newLifetime, auth);
        await SendAsync(clientEndpoint, response, ct);
    }

    private async Task HandleCreatePermissionAsync(IPEndPoint clientEndpoint, StunMessage request, CancellationToken ct)
    {
        var clientId = clientEndpoint.ToString();
        var auth = GetOrCreateAuth(clientId);

        if (!ValidateAuth(request, auth))
        {
            var errorResponse = BuildErrorResponse(request, 401, auth);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var allocationId = FindAllocationIdByClient(clientId);
        if (allocationId is null)
        {
            var errorResponse = BuildErrorResponse(request, 437, auth, "Allocation not found");
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var peerAddress = DecodeXorPeerAddress(request);
        if (peerAddress is not null)
            _allocator.AddPermission(allocationId.Value, peerAddress);

        var response = BuildSuccessResponse(request, (ushort)TurnMessageType.CreatePermissionSuccessResponse, auth);
        await SendAsync(clientEndpoint, response, ct);
    }

    private async Task HandleChannelBindAsync(IPEndPoint clientEndpoint, StunMessage request, CancellationToken ct)
    {
        var clientId = clientEndpoint.ToString();
        var auth = GetOrCreateAuth(clientId);

        if (!ValidateAuth(request, auth))
        {
            var errorResponse = BuildErrorResponse(request, 401, auth);
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var allocationId = FindAllocationIdByClient(clientId);
        if (allocationId is null)
        {
            var errorResponse = BuildErrorResponse(request, 437, auth, "Allocation not found");
            await SendAsync(clientEndpoint, errorResponse, ct);
            return;
        }

        var channelNumber = GetChannelNumber(request);
        var peerAddress = DecodeXorPeerAddress(request);

        if (channelNumber is not null && peerAddress is not null)
        {
            _allocator.AddPermission(allocationId.Value, peerAddress);
            _allocator.AddChannelBinding(allocationId.Value, channelNumber.Value, peerAddress);
        }

        var response = BuildSuccessResponse(request, (ushort)TurnMessageType.ChannelBindSuccessResponse, auth);
        await SendAsync(clientEndpoint, response, ct);
    }

    private async Task HandleSendIndicationAsync(IPEndPoint clientEndpoint, StunMessage request, CancellationToken ct)
    {
        var clientId = clientEndpoint.ToString();
        var allocationId = FindAllocationIdByClient(clientId);
        if (allocationId is null)
            return;

        var peerAddress = DecodeXorPeerAddress(request);
        var dataAttr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Data);

        if (peerAddress is null || dataAttr is null)
            return;

        if (!_allocator.HasPermission(allocationId.Value, peerAddress))
            return;

        if (!_allocator.RecordBandwidthUsage(allocationId.Value, dataAttr.Value.Length))
            return;

        var record = _allocator.GetAllocation(allocationId.Value);
        if (record is null)
            return;

        var dataIndication = BuildDataIndication(peerAddress, dataAttr.Value, clientEndpoint);
        await SendAsync(clientEndpoint, dataIndication, ct);
    }

    private async Task ProcessChannelDataAsync(IPEndPoint clientEndpoint, byte[] data, CancellationToken ct)
    {
        if (data.Length < 4) return;

        ushort channelNumber = (ushort)((data[0] << 8) | data[1]);
        ushort length = (ushort)((data[2] << 8) | data[3]);

        if (data.Length < 4 + length) return;

        var clientId = clientEndpoint.ToString();
        var allocationId = FindAllocationIdByClient(clientId);
        if (allocationId is null) return;

        var peerAddress = _allocator.GetChannelPeer(allocationId.Value, channelNumber);
        if (peerAddress is null) return;

        if (!_allocator.RecordBandwidthUsage(allocationId.Value, length))
            return;

        var payload = new byte[length];
        Array.Copy(data, 4, payload, 0, length);

        var dataIndication = BuildDataIndication(peerAddress, payload, clientEndpoint);
        await SendAsync(clientEndpoint, dataIndication, ct);
    }

    private StunMessage BuildAllocateSuccessResponse(StunMessage request, RelayAllocationRecord record, TurnAuth auth)
    {
        var xorRelayedAddr = EncodeXorAddress(record.RelayAddress, request.TransactionId);
        var lifetimeValue = new byte[4];
        lifetimeValue[0] = (byte)(record.Lifetime >> 24);
        lifetimeValue[1] = (byte)((record.Lifetime >> 16) & 0xFF);
        lifetimeValue[2] = (byte)((record.Lifetime >> 8) & 0xFF);
        lifetimeValue[3] = (byte)(record.Lifetime & 0xFF);

        var response = new StunMessage(
            (StunMessageType)TurnMessageType.AllocateSuccessResponse,
            request.TransactionId,
            [
                new StunAttribute((ushort)TurnAttributeType.XorRelayedAddress, xorRelayedAddr),
                new StunAttribute((ushort)TurnAttributeType.Lifetime, lifetimeValue)
            ]);

        AddAuthToResponse(response, auth);
        return response;
    }

    private StunMessage BuildRefreshSuccessResponse(StunMessage request, uint lifetime, TurnAuth auth)
    {
        var lifetimeValue = new byte[4];
        lifetimeValue[0] = (byte)(lifetime >> 24);
        lifetimeValue[1] = (byte)((lifetime >> 16) & 0xFF);
        lifetimeValue[2] = (byte)((lifetime >> 8) & 0xFF);
        lifetimeValue[3] = (byte)(lifetime & 0xFF);

        var response = new StunMessage(
            (StunMessageType)TurnMessageType.RefreshSuccessResponse,
            request.TransactionId,
            [new StunAttribute((ushort)TurnAttributeType.Lifetime, lifetimeValue)]);

        AddAuthToResponse(response, auth);
        return response;
    }

    private StunMessage BuildSuccessResponse(StunMessage request, ushort responseType, TurnAuth auth)
    {
        var response = new StunMessage((StunMessageType)responseType, request.TransactionId);
        AddAuthToResponse(response, auth);
        return response;
    }

    private StunMessage BuildErrorResponse(StunMessage request, int errorCode, TurnAuth auth, string? reason = null)
    {
        var errorCodeValue = new byte[4];
        errorCodeValue[2] = (byte)(errorCode / 100);
        errorCodeValue[3] = (byte)(errorCode % 100);

        var attrs = new List<StunAttribute>
        {
            new(0x0009, errorCodeValue)
        };

        if (!string.IsNullOrEmpty(reason))
        {
            var reasonBytes = Encoding.UTF8.GetBytes(reason);
            attrs.Add(new StunAttribute(0x000B, reasonBytes));
        }

        if (auth.HasAuthParameters)
        {
            attrs.Add(new StunAttribute((ushort)TurnAttributeType.Nonce, auth.GetNonceBytes()));
            attrs.Add(new StunAttribute((ushort)TurnAttributeType.Realm, auth.GetRealmBytes()));
        }

        var errorType = (ushort)(((ushort)request.MessageType & 0x000F) | 0x0110);
        return new StunMessage((StunMessageType)errorType, request.TransactionId, attrs);
    }

    private StunMessage BuildDataIndication(IPEndPoint peerAddress, byte[] data, IPEndPoint clientEndpoint)
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var xorPeerAddr = EncodeXorAddress(peerAddress, transactionId);

        return new StunMessage(
            (StunMessageType)TurnMessageType.DataIndication,
            transactionId,
            [
                new StunAttribute((ushort)TurnAttributeType.XorPeerAddress, xorPeerAddr),
                new StunAttribute((ushort)TurnAttributeType.Data, data)
            ]);
    }

    private void AddAuthToResponse(StunMessage response, TurnAuth auth)
    {
        if (!auth.HasAuthParameters)
            return;

        response.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.Nonce, auth.GetNonceBytes()));
        response.Attributes.Add(new StunAttribute((ushort)TurnAttributeType.Realm, auth.GetRealmBytes()));
    }

    private TurnAuth GetOrCreateAuth(string clientId)
    {
        return _clientAuths.GetOrAdd(clientId, id =>
        {
            var nonce = GenerateNonce();
            var auth = new TurnAuth("server", "server-secret");
            auth.UpdateFromUnauthorized(
            [
                new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("tunnelsharp.local")),
                new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes(nonce))
            ]);
            return auth;
        });
    }

    private static bool RequiresAuth(StunMessage request)
    {
        return !request.Attributes.Any(a => a.Type == (ushort)TurnAttributeType.Username) ||
               !request.Attributes.Any(a => a.Type == (ushort)TurnAttributeType.MessageIntegrity);
    }

    private static bool ValidateAuth(StunMessage request, TurnAuth auth)
    {
        if (!auth.HasAuthParameters)
            return false;

        var usernameAttr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Username);
        var realmAttr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Realm);
        var nonceAttr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Nonce);
        var integrityAttr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.MessageIntegrity);

        if (usernameAttr is null || realmAttr is null || nonceAttr is null || integrityAttr is null)
            return false;

        var realm = Encoding.UTF8.GetString(realmAttr.Value);
        var nonce = Encoding.UTF8.GetString(nonceAttr.Value);

        return realm == auth.Realm && nonce == auth.Nonce;
    }

    private static byte[] EncodeXorAddress(IPEndPoint endpoint, byte[] transactionId)
    {
        var ipBytes = endpoint.Address.GetAddressBytes();
        bool isIPv4 = ipBytes.Length == 4;

        int valueLength = isIPv4 ? 8 : 20;
        var value = new byte[valueLength];

        ushort xorPort = (ushort)(endpoint.Port ^ (StunMessage.MagicCookie >> 16));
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

    private static IPEndPoint? DecodeXorPeerAddress(StunMessage message)
    {
        var attr = message.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.XorPeerAddress);
        if (attr is null) return null;

        if (attr.Value.Length < 4) return null;

        byte family = attr.Value[1];
        ushort xorPort = (ushort)((attr.Value[2] << 8) | attr.Value[3]);
        ushort port = (ushort)(xorPort ^ (StunMessage.MagicCookie >> 16));

        if (family == 0x01)
        {
            if (attr.Value.Length < 8) return null;
            var cookieBytes = new byte[4];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

            var ipBytes = new byte[4];
            for (int i = 0; i < 4; i++)
                ipBytes[i] = (byte)(attr.Value[4 + i] ^ cookieBytes[i]);

            return new IPEndPoint(new IPAddress(ipBytes), port);
        }

        return null;
    }

    private static uint GetRequestedLifetime(StunMessage request)
    {
        var attr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.Lifetime);
        if (attr is not null && attr.Value.Length >= 4)
        {
            return (uint)((attr.Value[0] << 24) | (attr.Value[1] << 16) | (attr.Value[2] << 8) | attr.Value[3]);
        }
        return 600;
    }

    private static ushort? GetChannelNumber(StunMessage request)
    {
        var attr = request.Attributes.FirstOrDefault(a => a.Type == (ushort)TurnAttributeType.ChannelNumber);
        if (attr is not null && attr.Value.Length >= 4)
        {
            return (ushort)((attr.Value[0] << 8) | attr.Value[1]);
        }
        return null;
    }

    private static string GenerateNonce()
    {
        var bytes = new byte[16];
        Random.Shared.NextBytes(bytes);
        return Convert.ToBase64String(bytes);
    }

    private Guid? FindAllocationIdByClient(string clientId)
    {
        var allocation = _allocator.GetType()
            .GetField("_allocations", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.GetValue(_allocator) as ConcurrentDictionary<Guid, RelayAllocationRecord>;

        if (allocation is null) return null;

        foreach (var kvp in allocation)
        {
            if (kvp.Value.ClientId == clientId && !kvp.Value.IsExpired)
                return kvp.Key;
        }

        return null;
    }

    private async ValueTask SendAsync(IPEndPoint endpoint, StunMessage message, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_listener is null, this);

        var data = message.Serialize();
        await _listener.SendAsync(data.AsMemory(), endpoint, ct);
    }

    private void EnsureNotDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(RelayService));
    }

    /// <summary>
    /// 异步释放中继服务资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await StopAsync();
    }
}
