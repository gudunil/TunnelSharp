using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// ICE 代理，实现 RFC 5245 ICE 协议核心逻辑
/// 负责候选地址收集、候选对排序、连接性检查和最优路径选择
/// 状态机: New → Gathering → Checking → Connected/Failed
/// </summary>
public sealed class IceAgent
{
    private static readonly TimeSpan ConnectivityCheckTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TotalCheckTimeout = TimeSpan.FromSeconds(30);

    private readonly StunClient _stunClient;
    private readonly TurnClient? _turnClient;
    private readonly HolePuncher _holePuncher;
    private readonly ILogger _logger;

    private readonly ConcurrentDictionary<long, IceCandidatePair> _candidatePairs = new();
    private readonly List<IceCandidate> _localCandidates = [];
    private readonly List<IceCandidate> _remoteCandidates = [];

    private IceConnectionState _state = IceConnectionState.New;
    private NatInfo _localNatInfo;
    private NatInfo _remoteNatInfo;
    private bool _isControlling;

    /// <summary>当前 ICE 连接状态</summary>
    public IceConnectionState State => _state;

    /// <summary>已收集的本地候选地址列表</summary>
    public IReadOnlyList<IceCandidate> LocalCandidates => _localCandidates;

    /// <summary>已设置的远端候选地址列表</summary>
    public IReadOnlyList<IceCandidate> RemoteCandidates => _remoteCandidates;

    /// <summary>
    /// 创建 ICE 代理
    /// </summary>
    /// <param name="stunClient">STUN 客户端，用于获取公网映射地址</param>
    /// <param name="turnClient">TURN 客户端，用于中继候选，可为 null</param>
    /// <param name="holePuncher">UDP 打洞器，用于直接连接性检查</param>
    /// <param name="logger">日志记录器</param>
    public IceAgent(StunClient stunClient, TurnClient? turnClient, HolePuncher holePuncher, ILogger<IceAgent> logger)
    {
        _stunClient = stunClient ?? throw new ArgumentNullException(nameof(stunClient));
        _turnClient = turnClient;
        _holePuncher = holePuncher ?? throw new ArgumentNullException(nameof(holePuncher));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _localNatInfo = default;
        _remoteNatInfo = default;
    }

    /// <summary>
    /// 收集所有类型的候选地址（Host、ServerReflexive、Relay）
    /// 状态转换: New/Gathering → Gathering
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>收集到的候选地址列表</returns>
    /// <exception cref="InvalidOperationException">状态不正确时抛出</exception>
    public async Task<List<IceCandidate>> GatherCandidatesAsync(CancellationToken ct)
    {
        if (_state == IceConnectionState.Checking || _state == IceConnectionState.Connected)
            throw new InvalidOperationException($"Cannot gather candidates in state {_state}");

        TransitionTo(IceConnectionState.Gathering);
        _localCandidates.Clear();

        await GatherHostCandidatesAsync(ct);
        await GatherServerReflexiveCandidatesAsync(ct);
        await GatherRelayCandidatesAsync(ct);

        _logger.LogInformation(
            "Candidate gathering complete: {Count} candidates ({Host} host, {Srflx} srflx, {Relay} relay)",
            _localCandidates.Count,
            _localCandidates.Count(c => c.Type == IceCandidateType.Host),
            _localCandidates.Count(c => c.Type == IceCandidateType.ServerReflexive),
            _localCandidates.Count(c => c.Type == IceCandidateType.Relay));

        return [.. _localCandidates];
    }

    /// <summary>
    /// 设置远端候选地址列表
    /// </summary>
    /// <param name="candidates">远端候选地址列表</param>
    /// <param name="remoteNatInfo">远端 NAT 信息，用于打洞策略选择</param>
    /// <exception cref="ArgumentException">候选列表为空时抛出</exception>
    public void SetRemoteCandidates(IReadOnlyList<IceCandidate> candidates, NatInfo remoteNatInfo = default)
    {
        if (candidates is null || candidates.Count == 0)
            throw new ArgumentException("Remote candidates cannot be empty", nameof(candidates));

        _remoteCandidates.Clear();
        _remoteCandidates.AddRange(candidates);
        _remoteNatInfo = remoteNatInfo;

        _logger.LogInformation("Set {Count} remote candidates", candidates.Count);
    }

    /// <summary>
    /// 设置是否为控制方（控制方负责候选对提名）
    /// </summary>
    /// <param name="isControlling">是否为控制方</param>
    public void SetControlling(bool isControlling)
    {
        _isControlling = isControlling;
    }

    /// <summary>
    /// 启动连接性检查，按优先级排序候选对并逐一检查
    /// 状态转换: Gathering/Checking → Checking → Connected/Failed
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>ICE 协商结果</returns>
    /// <exception cref="InvalidOperationException">状态不正确或候选不足时抛出</exception>
    public async Task<IceResult> StartConnectivityChecksAsync(CancellationToken ct)
    {
        if (_localCandidates.Count == 0)
            throw new InvalidOperationException("No local candidates gathered");
        if (_remoteCandidates.Count == 0)
            throw new InvalidOperationException("No remote candidates set");

        TransitionTo(IceConnectionState.Checking);

        BuildCandidatePairs();
        var sortedPairs = SortCandidatePairs();

        _logger.LogInformation(
            "Starting connectivity checks: {PairCount} pairs, controlling={IsControlling}",
            sortedPairs.Count, _isControlling);

        using var totalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        totalCts.CancelAfter(TotalCheckTimeout);

        IceCandidatePair? bestSuccessfulPair = null;

        foreach (var pair in sortedPairs)
        {
            if (totalCts.Token.IsCancellationRequested)
                break;

            try
            {
                var result = await CheckCandidatePairAsync(pair, totalCts.Token);
                if (result is not null)
                {
                    pair.State = IceCandidatePairState.Succeeded;
                    pair.Result = result;

                    if (bestSuccessfulPair is null || pair.Priority > bestSuccessfulPair.Priority)
                        bestSuccessfulPair = pair;

                    break;
                }
                else
                {
                    pair.State = IceCandidatePairState.Failed;
                }
            }
            catch (OperationCanceledException) when (totalCts.Token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Connectivity check failed for pair {Local} ↔ {Remote}",
                    pair.Local, pair.Remote);
                pair.State = IceCandidatePairState.Failed;
            }
        }

        if (bestSuccessfulPair is not null)
        {
            TransitionTo(IceConnectionState.Connected);
            _logger.LogInformation(
                "ICE connected: {Local} ↔ {Remote} (priority={Priority})",
                bestSuccessfulPair.Local, bestSuccessfulPair.Remote, bestSuccessfulPair.Priority);

            return bestSuccessfulPair.Result!;
        }

        TransitionTo(IceConnectionState.Failed);
        _logger.LogWarning("ICE connectivity checks failed: no successful pair");

        return new IceResult(
            _localCandidates[0],
            _remoteCandidates[0],
            IceConnectionState.Failed);
    }

    /// <summary>
    /// 收集 Host 候选地址：枚举本地网络接口
    /// 过滤条件：运行中、非回环、IPv4 单播地址
    /// 优先级: type=Host → localPref=65535
    /// </summary>
    /// <param name="ct">取消令牌</param>
    internal async Task GatherHostCandidatesAsync(CancellationToken ct)
    {
        await Task.Run(() =>
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                var properties = ni.GetIPProperties();
                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;
                    if (unicast.Address.Equals(IPAddress.Loopback))
                        continue;

                    var port = GetAvailableUdpPort();
                    var localPref = IceCandidate.GetDefaultLocalPreference(IceCandidateType.Host);
                    var priority = IceCandidate.ComputePriority(IceCandidateType.Host, localPref, 1);
                    var foundation = IceCandidate.ComputeFoundation(IceCandidateType.Host, unicast.Address);

                    var candidate = new IceCandidate(
                        IceCandidateType.Host,
                        unicast.Address,
                        port,
                        priority,
                        foundation);

                    _localCandidates.Add(candidate);
                    _logger.LogDebug("Gathered Host candidate: {Address}:{Port}", unicast.Address, port);
                }
            }
        }, ct);
    }

    /// <summary>
    /// 收集 Server Reflexive 候选地址：通过 STUN 服务器获取公网映射地址
    /// RelatedAddress/RelatedPort 指向本地 Host 候选地址
    /// 优先级: type=Srflx → localPref=65535
    /// </summary>
    /// <param name="ct">取消令牌</param>
    internal async Task GatherServerReflexiveCandidatesAsync(CancellationToken ct)
    {
        try
        {
            var publicEndpoint = await _stunClient.GetPublicAddressAsync(ct);
            var natInfo = await _stunClient.DetectNatTypeAsync(ct);
            _localNatInfo = natInfo;

            var localHost = _localCandidates
                .FirstOrDefault(c => c.Type == IceCandidateType.Host);

            var localPref = IceCandidate.GetDefaultLocalPreference(IceCandidateType.ServerReflexive);
            var priority = IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, localPref, 1);
            var foundation = IceCandidate.ComputeFoundation(IceCandidateType.ServerReflexive, publicEndpoint.Address);

            var candidate = new IceCandidate(
                IceCandidateType.ServerReflexive,
                publicEndpoint.Address,
                publicEndpoint.Port,
                priority,
                foundation,
                relatedAddress: localHost?.Address,
                relatedPort: localHost?.Port);

            _localCandidates.Add(candidate);
            _logger.LogInformation(
                "Gathered Srflx candidate: {Address}:{Port} (NAT={NatType})",
                publicEndpoint.Address, publicEndpoint.Port, natInfo.Type);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to gather Server Reflexive candidate");
        }
    }

    /// <summary>
    /// 收集 Relay 候选地址：通过 TURN 服务器分配中继地址
    /// 仅在 TurnClient 可用时收集
    /// 优先级: type=Relay → localPref=0
    /// </summary>
    /// <param name="ct">取消令牌</param>
    internal async Task GatherRelayCandidatesAsync(CancellationToken ct)
    {
        if (_turnClient is null)
        {
            _logger.LogDebug("No TURN client available, skipping Relay candidate gathering");
            return;
        }

        try
        {
            var allocation = await _turnClient.AllocateAsync(ct);
            if (allocation.RelayAddress is null)
            {
                _logger.LogWarning("TURN allocation returned null relay address");
                return;
            }

            var localHost = _localCandidates
                .FirstOrDefault(c => c.Type == IceCandidateType.Host);

            var localPref = IceCandidate.GetDefaultLocalPreference(IceCandidateType.Relay);
            var priority = IceCandidate.ComputePriority(IceCandidateType.Relay, localPref, 1);
            var foundation = IceCandidate.ComputeFoundation(IceCandidateType.Relay, allocation.RelayAddress.Address);

            var candidate = new IceCandidate(
                IceCandidateType.Relay,
                allocation.RelayAddress.Address,
                allocation.RelayAddress.Port,
                priority,
                foundation,
                relatedAddress: localHost?.Address,
                relatedPort: localHost?.Port);

            _localCandidates.Add(candidate);
            _logger.LogInformation(
                "Gathered Relay candidate: {Address}:{Port}",
                allocation.RelayAddress.Address, allocation.RelayAddress.Port);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to gather Relay candidate");
        }
    }

    /// <summary>
    /// 构建候选对：本地候选 × 远端候选的笛卡尔积
    /// 排除不兼容的候选对（如不同地址族的组合）
    /// </summary>
    internal void BuildCandidatePairs()
    {
        _candidatePairs.Clear();

        foreach (var local in _localCandidates)
        {
            foreach (var remote in _remoteCandidates)
            {
                if (local.Address.AddressFamily != remote.Address.AddressFamily)
                    continue;

                var controllingPriority = _isControlling ? local.Priority : remote.Priority;
                var controlledPriority = _isControlling ? remote.Priority : local.Priority;
                var pairPriority = IceCandidate.ComputePairPriority(controllingPriority, controlledPriority);

                var pair = new IceCandidatePair(local, remote, pairPriority);
                _candidatePairs.TryAdd(pairPriority, pair);
            }
        }

        _logger.LogDebug("Built {Count} candidate pairs", _candidatePairs.Count);
    }

    /// <summary>
    /// 按 RFC 5245 Section 5.7.2 对候选对排序
    /// 按候选对优先级降序排列（最高优先级优先检查）
    /// </summary>
    /// <returns>排序后的候选对列表</returns>
    internal List<IceCandidatePair> SortCandidatePairs()
    {
        return _candidatePairs.Values
            .OrderByDescending(p => p.Priority)
            .ToList();
    }

    /// <summary>
    /// 对单个候选对执行连接性检查
    /// 检查策略：
    /// - 双端 Host/Srflx → 使用 HolePuncher 打洞
    /// - 任一端 Relay → 使用 TURN 中继
    /// </summary>
    /// <param name="pair">候选对</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>成功时返回 IceResult，失败返回 null</returns>
    internal async Task<IceResult?> CheckCandidatePairAsync(IceCandidatePair pair, CancellationToken ct)
    {
        using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        checkCts.CancelAfter(ConnectivityCheckTimeout);

        _logger.LogDebug(
            "Checking pair: {LocalType} {LocalAddr}:{LocalPort} ↔ {RemoteType} {RemoteAddr}:{RemotePort} (prio={Priority})",
            pair.Local.Type, pair.Local.Address, pair.Local.Port,
            pair.Remote.Type, pair.Remote.Address, pair.Remote.Port,
            pair.Priority);

        if (pair.Local.Type == IceCandidateType.Relay || pair.Remote.Type == IceCandidateType.Relay)
        {
            return await CheckRelayPairAsync(pair, checkCts.Token);
        }

        return await CheckDirectPairAsync(pair, checkCts.Token);
    }

    /// <summary>
    /// 检查直接连接候选对（Host/Srflx），使用 UDP 打洞
    /// </summary>
    /// <param name="pair">候选对</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>成功时返回 IceResult，失败返回 null</returns>
    internal async Task<IceResult?> CheckDirectPairAsync(IceCandidatePair pair, CancellationToken ct)
    {
        var localNat = _localNatInfo.Type != NatType.Unknown ? _localNatInfo.Type : NatType.FullCone;
        var remoteNat = _remoteNatInfo.Type != NatType.Unknown ? _remoteNatInfo.Type : NatType.FullCone;

        if (!HolePuncher.CanPunch(localNat, remoteNat))
        {
            _logger.LogDebug(
                "Cannot punch through NAT combination: Local={LocalNat}, Remote={RemoteNat}",
                localNat, remoteNat);
            return null;
        }

        var localEP = new IPEndPoint(pair.Local.Address, pair.Local.Port);
        var remoteEP = new IPEndPoint(pair.Remote.Address, pair.Remote.Port);

        var punchResult = await _holePuncher.PunchAsync(localEP, remoteEP, localNat, remoteNat, ct);

        if (!punchResult.Success)
        {
            _logger.LogDebug("Direct punch failed: {Error}", punchResult.Error);
            return null;
        }

        return new IceResult(
            pair.Local,
            pair.Remote,
            IceConnectionState.Connected,
            connectedUdpClient: punchResult.UdpClient);
    }

    /// <summary>
    /// 检查中继候选对，使用 TURN 中继转发
    /// </summary>
    /// <param name="pair">候选对</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>成功时返回 IceResult，失败返回 null</returns>
    internal async Task<IceResult?> CheckRelayPairAsync(IceCandidatePair pair, CancellationToken ct)
    {
        var relayClient = pair.Local.Type == IceCandidateType.Relay ? _turnClient : null;

        if (relayClient is null)
        {
            _logger.LogDebug("No local relay client available for relay pair check");
            return null;
        }

        if (!relayClient.IsAllocated)
        {
            _logger.LogDebug("TURN client not allocated for relay pair check");
            return null;
        }

        try
        {
            var peerEP = new IPEndPoint(pair.Remote.Address, pair.Remote.Port);
            await relayClient.CreatePermissionAsync(peerEP, ct);
            await relayClient.ChannelBindAsync(peerEP, ct: ct);

            _logger.LogInformation("Relay pair check succeeded via TURN");

            return new IceResult(
                pair.Local,
                pair.Remote,
                IceConnectionState.Connected,
                relayTurnClient: relayClient);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Relay pair check failed");
            return null;
        }
    }

    private void TransitionTo(IceConnectionState newState)
    {
        var oldState = _state;
        _state = newState;
        _logger.LogDebug("ICE state transition: {OldState} → {NewState}", oldState, newState);
    }

    private static int GetAvailableUdpPort()
    {
        using var udp = new UdpClient(0);
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }
}

/// <summary>
/// ICE 候选对，表示本地候选与远端候选的配对
/// </summary>
public sealed class IceCandidatePair
{
    /// <summary>本地候选地址</summary>
    public IceCandidate Local { get; init; }

    /// <summary>远端候选地址</summary>
    public IceCandidate Remote { get; init; }

    /// <summary>候选对优先级，按 RFC 5245 计算</summary>
    public long Priority { get; init; }

    /// <summary>候选对状态</summary>
    public IceCandidatePairState State { get; set; } = IceCandidatePairState.Waiting;

    /// <summary>连接性检查结果</summary>
    public IceResult? Result { get; set; }

    /// <summary>
    /// 创建候选对
    /// </summary>
    /// <param name="local">本地候选地址</param>
    /// <param name="remote">远端候选地址</param>
    /// <param name="priority">候选对优先级</param>
    public IceCandidatePair(IceCandidate local, IceCandidate remote, long priority)
    {
        Local = local;
        Remote = remote;
        Priority = priority;
    }
}

/// <summary>
/// ICE 候选对状态
/// </summary>
public enum IceCandidatePairState
{
    /// <summary>等待检查</summary>
    Waiting,

    /// <summary>正在检查</summary>
    InProgress,

    /// <summary>检查成功</summary>
    Succeeded,

    /// <summary>检查失败</summary>
    Failed
}
