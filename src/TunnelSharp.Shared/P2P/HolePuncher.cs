using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// UDP 打洞器，实现 NAT 穿透的打洞逻辑
/// 支持以下 NAT 组合的打洞：
/// - 双端锥形 NAT → 直接打洞
/// - 对称 NAT + 锥形 NAT → 端口预测打洞
/// - 双端对称 NAT → 无法打洞，需回退到 TURN 中继
/// </summary>
public sealed class HolePuncher
{
    private const string PunchMessage = "PUNCH";
    private const string PunchAckMessage = "PUNCH_ACK";
    private const int PunchPacketCount = 50;
    private static readonly TimeSpan PunchTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PunchInterval = TimeSpan.FromMilliseconds(20);

    private static readonly byte[] s_punchBytes = System.Text.Encoding.UTF8.GetBytes(PunchMessage);
    private static readonly byte[] s_punchAckBytes = System.Text.Encoding.UTF8.GetBytes(PunchAckMessage);

    private readonly ILogger _logger;

    /// <summary>
    /// 创建 UDP 打洞器
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public HolePuncher(ILogger<HolePuncher> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 判断两个 NAT 类型组合是否可以打洞
    /// </summary>
    /// <param name="localNat">本地 NAT 类型</param>
    /// <param name="remoteNat">远端 NAT 类型</param>
    /// <returns>是否可以打洞</returns>
    public static bool CanPunch(NatType localNat, NatType remoteNat)
    {
        if (localNat == NatType.Symmetric && remoteNat == NatType.Symmetric)
            return false;

        if (localNat == NatType.Unknown || remoteNat == NatType.Unknown)
            return false;

        return true;
    }

    /// <summary>
    /// 判断是否需要端口预测打洞（一端为对称 NAT，另一端为锥形 NAT）
    /// </summary>
    /// <param name="localNat">本地 NAT 类型</param>
    /// <param name="remoteNat">远端 NAT 类型</param>
    /// <returns>是否需要端口预测</returns>
    public static bool RequiresPortPrediction(NatType localNat, NatType remoteNat)
    {
        return (localNat == NatType.Symmetric) != (remoteNat == NatType.Symmetric);
    }

    /// <summary>
    /// 执行 UDP 打洞
    /// 根据 NAT 类型组合选择打洞策略：
    /// - 双端锥形 NAT → 直接打洞
    /// - 对称 NAT + 锥形 NAT → 端口预测打洞
    /// - 双端对称 NAT → 失败，需回退到 TURN
    /// </summary>
    /// <param name="localEndPoint">本地终结点</param>
    /// <param name="remoteEndPoint">远端公网终结点</param>
    /// <param name="localNat">本地 NAT 类型</param>
    /// <param name="remoteNat">远端 NAT 类型</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>打洞结果，失败时 Success 为 false</returns>
    public async Task<HolePunchResult> PunchAsync(
        IPEndPoint localEndPoint,
        IPEndPoint remoteEndPoint,
        NatType localNat,
        NatType remoteNat,
        CancellationToken ct)
    {
        if (!CanPunch(localNat, remoteNat))
        {
            if (localNat == NatType.Symmetric && remoteNat == NatType.Symmetric)
            {
                _logger.LogWarning(
                    "Cannot punch: both sides are Symmetric NAT (Local={LocalNat}, Remote={RemoteNat})",
                    localNat, remoteNat);
                return new HolePunchResult(false, error: "Both sides are Symmetric NAT, cannot punch");
            }

            _logger.LogWarning(
                "Cannot punch: unknown NAT type (Local={LocalNat}, Remote={RemoteNat})",
                localNat, remoteNat);
            return new HolePunchResult(false, error: "Unknown NAT type, cannot punch");
        }

        try
        {
            var udp = new UdpClient(localEndPoint)
            {
                Client = { ReceiveTimeout = (int)PunchTimeout.TotalMilliseconds }
            };

            if (RequiresPortPrediction(localNat, remoteNat))
            {
                _logger.LogInformation(
                    "Starting port prediction punch: Local={LocalNat}, Remote={RemoteNat}",
                    localNat, remoteNat);
                return await PunchWithPortPredictionAsync(udp, remoteEndPoint, localNat, remoteNat, ct);
            }

            _logger.LogInformation(
                "Starting direct cone NAT punch: Local={LocalNat}, Remote={RemoteNat}",
                localNat, remoteNat);
            return await PunchConeAsync(udp, remoteEndPoint, ct);
        }
        catch (SocketException ex)
        {
            _logger.LogError(ex, "Socket error during hole punch");
            return new HolePunchResult(false, error: $"Socket error: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Hole punch cancelled");
            return new HolePunchResult(false, error: "Cancelled");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during hole punch");
            return new HolePunchResult(false, error: $"Unexpected error: {ex.Message}");
        }
    }

    /// <summary>
    /// 执行锥形 NAT 打洞流程
    /// 双端同时发送 PUNCH 消息（50 个快速包），等待 PUNCH_ACK 响应
    /// </summary>
    /// <param name="udp">UDP 客户端</param>
    /// <param name="remoteEndPoint">远端公网地址</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>打洞结果</returns>
    internal async Task<HolePunchResult> PunchConeAsync(UdpClient udp, IPEndPoint remoteEndPoint, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PunchTimeout);

        var sendTask = SendPunchPacketsAsync(udp, remoteEndPoint, cts.Token);
        var receiveTask = WaitForPunchAckAsync(udp, remoteEndPoint, cts.Token);

        var completedTask = await Task.WhenAny(sendTask, receiveTask);

        if (completedTask == receiveTask)
        {
            var result = await receiveTask;
            if (result)
            {
                _logger.LogInformation("Cone NAT punch succeeded to {Remote}", remoteEndPoint);
                await SendPunchAckAsync(udp, remoteEndPoint);
                return new HolePunchResult(true, udpClient: udp);
            }
        }

        await sendTask;

        var ackResult = await receiveTask;
        if (ackResult)
        {
            _logger.LogInformation("Cone NAT punch succeeded (late ACK) to {Remote}", remoteEndPoint);
            await SendPunchAckAsync(udp, remoteEndPoint);
            return new HolePunchResult(true, udpClient: udp);
        }

        _logger.LogWarning("Cone NAT punch failed: no ACK received from {Remote}", remoteEndPoint);
        udp.Dispose();
        return new HolePunchResult(false, error: "Punch timeout: no ACK received");
    }

    /// <summary>
    /// 执行端口预测打洞流程
    /// 当一端为对称 NAT 时，通过端口预测尝试打洞
    /// </summary>
    /// <param name="udp">UDP 客户端</param>
    /// <param name="remoteEndPoint">远端公网地址</param>
    /// <param name="localNat">本地 NAT 类型</param>
    /// <param name="remoteNat">远端 NAT 类型</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>打洞结果</returns>
    internal async Task<HolePunchResult> PunchWithPortPredictionAsync(
        UdpClient udp,
        IPEndPoint remoteEndPoint,
        NatType localNat,
        NatType remoteNat,
        CancellationToken ct)
    {
        var symmetricSide = localNat == NatType.Symmetric ? "local" : "remote";
        _logger.LogInformation("Port prediction punch: symmetric side is {Side}", symmetricSide);

        var targetPorts = GeneratePredictionPorts(remoteEndPoint.Port);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PunchTimeout);

        foreach (var port in targetPorts)
        {
            if (cts.Token.IsCancellationRequested)
                break;

            var target = new IPEndPoint(remoteEndPoint.Address, port);

            for (int i = 0; i < 5; i++)
            {
                await udp.SendAsync(s_punchBytes, target, cts.Token);
            }

            try
            {
                var result = await udp.ReceiveAsync(cts.Token);
                var data = result.Buffer;

                if (IsPunchAck(data))
                {
                    _logger.LogInformation("Port prediction punch succeeded to {Address}:{Port}", remoteEndPoint.Address, port);
                    await SendPunchAckAsync(udp, target);
                    return new HolePunchResult(true, udpClient: udp);
                }

                if (IsPunchMessage(data))
                {
                    _logger.LogInformation("Received PUNCH from peer at {Address}:{Port}", remoteEndPoint.Address, port);
                    await SendPunchAckAsync(udp, target);
                    return new HolePunchResult(true, udpClient: udp);
                }
            }
            catch (SocketException)
            {
                continue;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogWarning("Port prediction punch failed: no response from {Remote}", remoteEndPoint);
        udp.Dispose();
        return new HolePunchResult(false, error: "Port prediction punch failed");
    }

    /// <summary>
    /// 判断数据是否为 PUNCH 消息
    /// </summary>
    /// <param name="data">接收到的数据</param>
    /// <returns>是否为 PUNCH 消息</returns>
    public static bool IsPunchMessage(ReadOnlySpan<byte> data) => data.SequenceEqual(s_punchBytes);

    /// <summary>
    /// 判断数据是否为 PUNCH_ACK 消息
    /// </summary>
    /// <param name="data">接收到的数据</param>
    /// <returns>是否为 PUNCH_ACK 消息</returns>
    public static bool IsPunchAck(ReadOnlySpan<byte> data) => data.SequenceEqual(s_punchAckBytes);

    /// <summary>
    /// 生成端口预测的目标端口列表
    /// 以已知端口为中心，向两侧扩展
    /// </summary>
    /// <param name="knownPort">已知的远端端口</param>
    /// <param name="rangeSize">预测范围大小</param>
    /// <returns>预测端口列表</returns>
    internal static int[] GeneratePredictionPorts(int knownPort, int rangeSize = 20)
    {
        var ports = new List<int>(rangeSize * 2 + 1);

        for (int delta = 0; delta <= rangeSize; delta++)
        {
            if (delta == 0)
            {
                if (knownPort > 0 && knownPort <= 65535)
                    ports.Add(knownPort);
                continue;
            }

            var higher = knownPort + delta;
            var lower = knownPort - delta;

            if (higher <= 65535)
                ports.Add(higher);

            if (lower >= 1024)
                ports.Add(lower);
        }

        return ports.ToArray();
    }

    private async Task SendPunchPacketsAsync(UdpClient udp, IPEndPoint remoteEndPoint, CancellationToken ct)
    {
        for (int i = 0; i < PunchPacketCount; i++)
        {
            if (ct.IsCancellationRequested)
                break;

            try
            {
                await udp.SendAsync(s_punchBytes, remoteEndPoint, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            if (i < PunchPacketCount - 1)
                await Task.Delay(PunchInterval, ct);
        }
    }

    private async Task<bool> WaitForPunchAckAsync(UdpClient udp, IPEndPoint remoteEndPoint, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(ct);
                var data = result.Buffer;

                if (IsPunchAck(data))
                    return true;

                if (IsPunchMessage(data))
                {
                    await SendPunchAckAsync(udp, remoteEndPoint);
                    return true;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException)
        {
        }

        return false;
    }

    private async ValueTask SendPunchAckAsync(UdpClient udp, IPEndPoint remoteEndPoint)
    {
        try
        {
            await udp.SendAsync(s_punchAckBytes, remoteEndPoint);
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "Failed to send PUNCH_ACK to {Remote}", remoteEndPoint);
        }
    }
}
