using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 连接管理器，协调 NAT 发现、CGNAT 检测和 ICE 协商建立 P2P 连接
/// 管理连接生命周期、状态转换和事件通知
/// </summary>
public sealed class P2pManager : IAsyncDisposable
{
    private readonly StunClient _stunClient;
    private readonly TurnClient? _turnClient;
    private readonly HolePuncher _holePuncher;
    private readonly CgnatDetector _cgnatDetector;
    private readonly ILogger _logger;
    private readonly ILoggerFactory _loggerFactory;

    private readonly ConcurrentDictionary<string, P2pConnectionInfo> _connections = new();
    private readonly Channel<P2pConnectionEvent> _eventChannel =
        Channel.CreateBounded<P2pConnectionEvent>(new BoundedChannelOptions(1024)
        {
            SingleWriter = false,
            SingleReader = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });

    private int _holePunchAttemptCount;
    private int _holePunchSuccessCount;
    private readonly ConcurrentBag<TimeSpan> _connectionTimes = [];
    private int _disposed;

    /// <summary>
    /// 创建 P2P 连接管理器
    /// </summary>
    /// <param name="stunClient">STUN 客户端，用于 NAT 类型检测和公网地址获取</param>
    /// <param name="turnClient">TURN 客户端，用于中继回退，可为 null</param>
    /// <param name="holePuncher">UDP 打洞器，用于直接 P2P 连接</param>
    /// <param name="cgnatDetector">CGNAT 检测器，用于检测运营商级 NAT</param>
    /// <param name="loggerFactory">日志工厂，用于创建子组件日志记录器</param>
    /// <param name="logger">日志记录器</param>
    /// <exception cref="ArgumentNullException">必填参数为 null 时抛出</exception>
    public P2pManager(
        StunClient stunClient,
        TurnClient? turnClient,
        HolePuncher holePuncher,
        CgnatDetector cgnatDetector,
        ILoggerFactory loggerFactory,
        ILogger<P2pManager> logger)
    {
        _stunClient = stunClient ?? throw new ArgumentNullException(nameof(stunClient));
        _turnClient = turnClient;
        _holePuncher = holePuncher ?? throw new ArgumentNullException(nameof(holePuncher));
        _cgnatDetector = cgnatDetector ?? throw new ArgumentNullException(nameof(cgnatDetector));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 建立 P2P 连接，执行 NAT 发现 → CGNAT 检测 → ICE 协商完整流程
    /// </summary>
    /// <param name="remoteClientId">远端客户端标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>P2P 连接信息，包含连接状态和元数据</returns>
    /// <exception cref="ObjectDisposedException">管理器已释放时抛出</exception>
    /// <exception cref="InvalidOperationException">连接已存在时抛出</exception>
    public async Task<P2pConnectionInfo> ConnectAsync(string remoteClientId, CancellationToken ct)
    {
        EnsureNotDisposed();

        var connectionId = Guid.NewGuid().ToString("N");
        var info = new P2pConnectionInfo
        {
            ConnectionId = connectionId,
            RemoteClientId = remoteClientId,
            State = P2pConnectionState.Idle
        };

        if (!_connections.TryAdd(connectionId, info))
            throw new InvalidOperationException($"Connection {connectionId} already exists");

        Interlocked.Increment(ref _holePunchAttemptCount);

        try
        {
            TransitionState(info, P2pConnectionState.Discovering);
            info.DiscoveryStartedAt = DateTime.UtcNow;

            var natInfo = await _stunClient.DetectNatTypeAsync(ct);
            _logger.LogInformation(
                "NAT discovery complete for {RemoteClientId}: NatType={NatType}",
                remoteClientId, natInfo.Type);

            var cgnatResult = await _cgnatDetector.DetectCgnatAsync(ct);
            _logger.LogInformation(
                "CGNAT detection complete for {RemoteClientId}: IsCgnat={IsCgnat}, Confidence={Confidence:F2}",
                remoteClientId, cgnatResult.IsCgnat, cgnatResult.Confidence);

            TransitionState(info, P2pConnectionState.Negotiating);
            info.NegotiationStartedAt = DateTime.UtcNow;

            var iceAgent = new IceAgent(_stunClient, _turnClient, _holePuncher, _loggerFactory.CreateLogger<IceAgent>());
            var localCandidates = await iceAgent.GatherCandidatesAsync(ct);

            iceAgent.SetControlling(true);

            var iceResult = await iceAgent.StartConnectivityChecksAsync(ct);

            if (iceResult.ConnectionState == IceConnectionState.Connected)
            {
                if (iceResult.IsDirectConnection)
                {
                    TransitionState(info, P2pConnectionState.Connected);
                    info.LocalCandidateType = iceResult.SelectedLocalCandidate.Type;
                    info.RemoteCandidateType = iceResult.SelectedRemoteCandidate.Type;
                    info.ConnectedAt = DateTime.UtcNow;
                    info.Method = "direct";

                    Interlocked.Increment(ref _holePunchSuccessCount);

                    _logger.LogInformation(
                        "P2P direct connection established: {ConnectionId} to {RemoteClientId} " +
                        "(Local={LocalType}, Remote={RemoteType})",
                        connectionId, remoteClientId,
                        iceResult.SelectedLocalCandidate.Type, iceResult.SelectedRemoteCandidate.Type);
                }
                else if (iceResult.IsRelayConnection)
                {
                    TransitionState(info, P2pConnectionState.Relaying);
                    info.LocalCandidateType = iceResult.SelectedLocalCandidate.Type;
                    info.RemoteCandidateType = iceResult.SelectedRemoteCandidate.Type;
                    info.ConnectedAt = DateTime.UtcNow;
                    info.Method = "relay";

                    _logger.LogInformation(
                        "P2P relay connection established: {ConnectionId} to {RemoteClientId}",
                        connectionId, remoteClientId);
                }

                RecordConnectionTime(info);
            }
            else
            {
                TransitionState(info, P2pConnectionState.Failed);

                _logger.LogWarning(
                    "P2P connection failed: {ConnectionId} to {RemoteClientId}",
                    connectionId, remoteClientId);
            }
        }
        catch (OperationCanceledException)
        {
            TransitionState(info, P2pConnectionState.Failed);
            _logger.LogWarning("P2P connection cancelled: {ConnectionId} to {RemoteClientId}", connectionId, remoteClientId);
            throw;
        }
        catch (Exception ex)
        {
            TransitionState(info, P2pConnectionState.Failed);
            _logger.LogError(ex, "P2P connection error: {ConnectionId} to {RemoteClientId}", connectionId, remoteClientId);
        }

        return info;
    }

    /// <summary>
    /// 关闭 P2P 连接并释放关联资源
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">管理器已释放时抛出</exception>
    /// <exception cref="KeyNotFoundException">连接不存在时抛出</exception>
    public Task DisconnectAsync(string connectionId, CancellationToken ct)
    {
        EnsureNotDisposed();

        if (!_connections.TryGetValue(connectionId, out var info))
            throw new KeyNotFoundException($"Connection {connectionId} not found");

        var oldState = info.State;
        if (oldState is P2pConnectionState.Connected or P2pConnectionState.Relaying)
        {
            TransitionState(info, P2pConnectionState.Idle);
        }

        _connections.TryRemove(connectionId, out _);

        _logger.LogInformation("P2P connection disconnected: {ConnectionId}", connectionId);

        return Task.CompletedTask;
    }

    /// <summary>
    /// 获取指定连接的信息
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <returns>连接信息，不存在时返回 null</returns>
    public P2pConnectionInfo? GetConnection(string connectionId)
    {
        _connections.TryGetValue(connectionId, out var info);
        return info;
    }

    /// <summary>
    /// 获取所有 P2P 连接信息
    /// </summary>
    /// <returns>连接信息只读列表</returns>
    public IReadOnlyList<P2pConnectionInfo> GetAllConnections()
    {
        return _connections.Values.ToList();
    }

    /// <summary>
    /// 获取 P2P 连接统计信息
    /// </summary>
    /// <returns>P2P 统计快照</returns>
    public P2pStatistics GetStatistics()
    {
        var connections = _connections.Values.ToList();
        var totalConnections = connections.Count;
        var directConnections = connections.Count(c => c.State == P2pConnectionState.Connected);
        var relayConnections = connections.Count(c => c.State == P2pConnectionState.Relaying);

        var directRate = totalConnections > 0
            ? (double)(directConnections + relayConnections) > 0
                ? (double)directConnections / (directConnections + relayConnections)
                : 0.0
            : 0.0;

        var punchAttempt = Volatile.Read(ref _holePunchAttemptCount);
        var punchSuccess = Volatile.Read(ref _holePunchSuccessCount);
        var punchSuccessRate = punchAttempt > 0 ? (double)punchSuccess / punchAttempt : 0.0;

        var avgConnectionTime = _connectionTimes.Count > 0
            ? TimeSpan.FromTicks((long)_connectionTimes.Average(t => t.Ticks))
            : TimeSpan.Zero;

        return new P2pStatistics
        {
            TotalConnections = totalConnections,
            DirectConnections = directConnections,
            RelayConnections = relayConnections,
            DirectRate = directRate,
            HolePunchSuccessCount = punchSuccess,
            HolePunchAttemptCount = punchAttempt,
            HolePunchSuccessRate = punchSuccessRate,
            AverageConnectionTime = avgConnectionTime
        };
    }

    /// <summary>
    /// 订阅 P2P 连接状态变更事件
    /// </summary>
    /// <returns>异步可枚举的事件流</returns>
    public IAsyncEnumerable<P2pConnectionEvent> SubscribeAsync(CancellationToken ct)
    {
        return _eventChannel.Reader.ReadAllAsync(ct);
    }

    private void TransitionState(P2pConnectionInfo info, P2pConnectionState newState)
    {
        var oldState = info.State;
        if (oldState == newState)
            return;

        info.State = newState;

        var evt = new P2pConnectionEvent
        {
            ConnectionId = info.ConnectionId,
            OldState = oldState,
            NewState = newState,
            RemoteClientId = info.RemoteClientId
        };

        if (!_eventChannel.Writer.TryWrite(evt))
        {
            _logger.LogDebug("Failed to publish P2P connection event: channel full");
        }

        _logger.LogDebug(
            "P2P connection state transition: {ConnectionId} {OldState} → {NewState}",
            info.ConnectionId, oldState, newState);
    }

    private void RecordConnectionTime(P2pConnectionInfo info)
    {
        if (info.DiscoveryStartedAt.HasValue && info.ConnectedAt.HasValue)
        {
            var elapsed = info.ConnectedAt.Value - info.DiscoveryStartedAt.Value;
            _connectionTimes.Add(elapsed);
        }
    }

    private void EnsureNotDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(P2pManager));
    }

    /// <summary>
    /// 异步释放 P2P 管理器资源，关闭所有连接并完成事件通道
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _eventChannel.Writer.TryComplete();

        var connectionIds = _connections.Keys.ToList();
        foreach (var connectionId in connectionIds)
        {
            try
            {
                _connections.TryRemove(connectionId, out _);
            }
            catch
            {
            }
        }

        await Task.CompletedTask;
    }
}
