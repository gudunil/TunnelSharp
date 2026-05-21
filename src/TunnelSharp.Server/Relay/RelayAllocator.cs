using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Server.Relay;

/// <summary>
/// 中继分配记录，跟踪单个客户端的中继资源
/// </summary>
public sealed class RelayAllocationRecord
{
    /// <summary>分配唯一标识</summary>
    public Guid AllocationId { get; init; }

    /// <summary>客户端标识</summary>
    public string ClientId { get; init; } = string.Empty;

    /// <summary>中继地址</summary>
    public IPEndPoint RelayAddress { get; init; } = new(IPAddress.Any, 0);

    /// <summary>分配生命周期（秒）</summary>
    public uint Lifetime { get; set; }

    /// <summary>分配过期时间（UTC）</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>已用带宽（字节）</summary>
    public long BytesUsed { get; set; }

    /// <summary>带宽计量窗口起始时间</summary>
    public DateTime BandwidthWindowStart { get; set; }

    /// <summary>当前带宽窗口内已传输字节数</summary>
    public long CurrentWindowBytes { get; set; }

    /// <summary>已创建权限的对端地址集合</summary>
    public ConcurrentDictionary<string, IPEndPoint> Permissions { get; init; } = new();

    /// <summary>通道绑定映射：通道号 -> 对端地址</summary>
    public ConcurrentDictionary<ushort, IPEndPoint> ChannelBindings { get; init; } = new();

    /// <summary>分配是否已过期</summary>
    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
}

/// <summary>
/// 中继分配结果
/// </summary>
public readonly struct RelayAllocationResult
{
    /// <summary>是否分配成功</summary>
    public bool Success { get; init; }

    /// <summary>分配记录，失败时为 null</summary>
    public RelayAllocationRecord? Record { get; init; }

    /// <summary>失败原因</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 创建成功的分配结果
    /// </summary>
    public static RelayAllocationResult Ok(RelayAllocationRecord record) => new() { Success = true, Record = record };

    /// <summary>
    /// 创建失败的分配结果
    /// </summary>
    public static RelayAllocationResult Fail(string message) => new() { Success = false, ErrorMessage = message };
}

/// <summary>
/// 中继资源分配器，管理 TURN 中继资源的分配、带宽和生命周期
/// 使用 ConcurrentDictionary 实现线程安全的分配跟踪
/// 使用 PeriodicTimer 定期清理过期分配
/// </summary>
public sealed class RelayAllocator : IAsyncDisposable
{
    private readonly RelayConfig _config;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, RelayAllocationRecord> _allocations = new();
    private readonly ConcurrentDictionary<string, int> _clientAllocationCounts = new();
    private readonly ConcurrentDictionary<IPEndPoint, Guid> _relayAddressMap = new();
    private readonly PeriodicTimer _cleanupTimer;
    private int _disposed;

    /// <summary>当前活跃分配数</summary>
    public int ActiveAllocationCount => _allocations.Count;

    /// <summary>
    /// 创建中继资源分配器
    /// </summary>
    /// <param name="config">中继配置</param>
    /// <param name="logger">日志记录器</param>
    public RelayAllocator(RelayConfig config, ILogger<RelayAllocator> logger)
    {
        _config = config;
        _logger = logger;
        _cleanupTimer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        _ = CleanupLoopAsync();
    }

    /// <summary>
    /// 尝试为中继客户端分配资源
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="requestedPort">请求的中继端口，0 表示自动分配</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分配结果</returns>
    public RelayAllocationResult TryAllocate(string clientId, int requestedPort, CancellationToken ct)
    {
        var currentCount = _clientAllocationCounts.GetValueOrDefault(clientId, 0);
        if (currentCount >= _config.MaxAllocationsPerClient)
        {
            _logger.LogWarning("Client {ClientId} exceeded max allocations: {Count}/{Max}",
                clientId, currentCount, _config.MaxAllocationsPerClient);
            return RelayAllocationResult.Fail($"Max allocations reached ({_config.MaxAllocationsPerClient})");
        }

        var relayAddress = AllocateRelayAddress(requestedPort);
        if (relayAddress is null)
            return RelayAllocationResult.Fail("No available relay address");

        var record = new RelayAllocationRecord
        {
            AllocationId = Guid.NewGuid(),
            ClientId = clientId,
            RelayAddress = relayAddress,
            Lifetime = _config.DefaultLifetime,
            ExpiresAt = DateTime.UtcNow.AddSeconds(_config.DefaultLifetime),
            BandwidthWindowStart = DateTime.UtcNow
        };

        if (!_allocations.TryAdd(record.AllocationId, record))
            return RelayAllocationResult.Fail("Allocation ID conflict");

        _relayAddressMap[relayAddress] = record.AllocationId;
        _clientAllocationCounts.AddOrUpdate(clientId, 1, (_, count) => count + 1);

        _logger.LogInformation("Relay allocated: {AllocationId} for client {ClientId} at {RelayAddress}",
            record.AllocationId, clientId, relayAddress);

        return RelayAllocationResult.Ok(record);
    }

    /// <summary>
    /// 释放中继分配资源
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <returns>是否成功释放</returns>
    public bool Release(Guid allocationId)
    {
        if (!_allocations.TryRemove(allocationId, out var record))
            return false;

        _relayAddressMap.TryRemove(record.RelayAddress, out _);
        _clientAllocationCounts.AddOrUpdate(record.ClientId, 0, (_, count) => Math.Max(0, count - 1));

        _logger.LogInformation("Relay released: {AllocationId} from client {ClientId}", allocationId, record.ClientId);
        return true;
    }

    /// <summary>
    /// 刷新分配生命周期
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <param name="requestedLifetime">请求的生命周期（秒），0 表示使用默认值</param>
    /// <returns>新的生命周期（秒），0 表示分配不存在</returns>
    public uint Refresh(Guid allocationId, uint requestedLifetime = 0)
    {
        if (!_allocations.TryGetValue(allocationId, out var record))
            return 0;

        var lifetime = requestedLifetime > 0
            ? Math.Min(requestedLifetime, _config.MaxLifetime)
            : _config.DefaultLifetime;

        record.Lifetime = lifetime;
        record.ExpiresAt = DateTime.UtcNow.AddSeconds(lifetime);

        _logger.LogDebug("Relay refreshed: {AllocationId}, new lifetime={Lifetime}s", allocationId, lifetime);
        return lifetime;
    }

    /// <summary>
    /// 获取分配记录
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <returns>分配记录，不存在时返回 null</returns>
    public RelayAllocationRecord? GetAllocation(Guid allocationId)
    {
        _allocations.TryGetValue(allocationId, out var record);
        return record;
    }

    /// <summary>
    /// 根据中继地址查找分配记录
    /// </summary>
    /// <param name="relayAddress">中继地址</param>
    /// <returns>分配记录，不存在时返回 null</returns>
    public RelayAllocationRecord? GetAllocationByRelayAddress(IPEndPoint relayAddress)
    {
        if (!_relayAddressMap.TryGetValue(relayAddress, out var allocationId))
            return null;

        return GetAllocation(allocationId);
    }

    /// <summary>
    /// 记录带宽使用并检查是否超限
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <param name="bytes">传输字节数</param>
    /// <returns>true 表示带宽未超限，false 表示超限</returns>
    public bool RecordBandwidthUsage(Guid allocationId, long bytes)
    {
        if (!_allocations.TryGetValue(allocationId, out var record))
            return false;

        var now = DateTime.UtcNow;
        if (now - record.BandwidthWindowStart >= TimeSpan.FromSeconds(1))
        {
            record.BandwidthWindowStart = now;
            record.CurrentWindowBytes = 0;
        }

        record.CurrentWindowBytes += bytes;
        record.BytesUsed += bytes;

        return record.CurrentWindowBytes <= _config.MaxRelayBandwidth;
    }

    /// <summary>
    /// 为分配添加对端权限
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <param name="peerAddress">对端地址</param>
    /// <returns>是否成功添加</returns>
    public bool AddPermission(Guid allocationId, IPEndPoint peerAddress)
    {
        if (!_allocations.TryGetValue(allocationId, out var record))
            return false;

        record.Permissions[$"{peerAddress.Address}:{peerAddress.Port}"] = peerAddress;
        return true;
    }

    /// <summary>
    /// 检查分配是否有对端权限
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <param name="peerAddress">对端地址</param>
    /// <returns>是否有权限</returns>
    public bool HasPermission(Guid allocationId, IPEndPoint peerAddress)
    {
        if (!_allocations.TryGetValue(allocationId, out var record))
            return false;

        return record.Permissions.ContainsKey($"{peerAddress.Address}:{peerAddress.Port}");
    }

    /// <summary>
    /// 添加通道绑定
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <param name="channelNumber">通道号</param>
    /// <param name="peerAddress">对端地址</param>
    /// <returns>是否成功添加</returns>
    public bool AddChannelBinding(Guid allocationId, ushort channelNumber, IPEndPoint peerAddress)
    {
        if (!_allocations.TryGetValue(allocationId, out var record))
            return false;

        if (channelNumber < 0x4000 || channelNumber > 0x7FFF)
            return false;

        record.ChannelBindings[channelNumber] = peerAddress;
        return true;
    }

    /// <summary>
    /// 根据通道号查找对端地址
    /// </summary>
    /// <param name="allocationId">分配标识</param>
    /// <param name="channelNumber">通道号</param>
    /// <returns>对端地址，不存在时返回 null</returns>
    public IPEndPoint? GetChannelPeer(Guid allocationId, ushort channelNumber)
    {
        if (!_allocations.TryGetValue(allocationId, out var record))
            return null;

        return record.ChannelBindings.GetValueOrDefault(channelNumber);
    }

    private IPEndPoint? AllocateRelayAddress(int requestedPort)
    {
        var bindAddr = IPAddress.Parse(_config.BindAddr);

        if (requestedPort > 0)
        {
            var candidate = new IPEndPoint(bindAddr, requestedPort);
            if (!_relayAddressMap.ContainsKey(candidate))
                return candidate;
        }

        var random = Random.Shared;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            int port = random.Next(49152, 65535);
            var candidate = new IPEndPoint(bindAddr, port);
            if (!_relayAddressMap.ContainsKey(candidate))
                return candidate;
        }

        return null;
    }

    private async Task CleanupLoopAsync()
    {
        try
        {
            while (await _cleanupTimer.WaitForNextTickAsync())
            {
                if (Volatile.Read(ref _disposed) != 0)
                    break;

                var now = DateTime.UtcNow;
                var expiredKeys = _allocations
                    .Where(kvp => kvp.Value.IsExpired)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in expiredKeys)
                {
                    if (Release(key))
                        _logger.LogDebug("Cleaned up expired allocation: {AllocationId}", key);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 异步释放分配器资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cleanupTimer.Dispose();

        foreach (var allocationId in _allocations.Keys.ToList())
            Release(allocationId);

        await ValueTask.CompletedTask;
    }
}
