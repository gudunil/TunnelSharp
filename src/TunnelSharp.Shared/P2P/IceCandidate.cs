using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// ICE 候选地址类型，定义 RFC 5245 中的候选地址分类
/// </summary>
public enum IceCandidateType
{
    /// <summary>主机候选：本地网络接口地址，直接可达</summary>
    Host,

    /// <summary>服务器反射候选：通过 STUN 服务器获取的公网映射地址</summary>
    ServerReflexive,

    /// <summary>对等反射候选：连接性检查过程中发现的公网映射地址</summary>
    PeerReflexive,

    /// <summary>中继候选：通过 TURN 服务器分配的中继地址</summary>
    Relay
}

/// <summary>
/// ICE 候选地址，实现 RFC 5245 候选地址模型
/// 包含地址、优先级、基础（Foundation）等属性，支持 SDP 格式序列化
/// </summary>
public sealed class IceCandidate
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>候选地址类型</summary>
    public IceCandidateType Type { get; init; }

    /// <summary>候选地址 IP</summary>
    public IPAddress Address { get; init; }

    /// <summary>候选地址端口</summary>
    public int Port { get; init; }

    /// <summary>
    /// 候选优先级，按 RFC 5245 公式计算：
    /// priority = (typePreference * 2^24) + (localPreference * 2^8) + (256 - componentId)
    /// </summary>
    public long Priority { get; init; }

    /// <summary>
    /// 基础标识，相同基础表示从同一网络接口获取的候选地址
    /// 格式: "type-protocol-address"
    /// </summary>
    public string Foundation { get; init; }

    /// <summary>
    /// 组件 ID，1 表示 RTP（数据传输），2 表示 RTCP
    /// 本项目仅使用组件 1
    /// </summary>
    public int ComponentId { get; init; }

    /// <summary>
    /// 关联地址，用于 ServerReflexive 和 Relay 候选
    /// 指向生成此候选的本地地址
    /// </summary>
    public IPAddress? RelatedAddress { get; init; }

    /// <summary>
    /// 关联端口，用于 ServerReflexive 和 Relay 候选
    /// 指向生成此候选的本地端口
    /// </summary>
    public int? RelatedPort { get; init; }

    /// <summary>
    /// 创建 ICE 候选地址
    /// </summary>
    /// <param name="type">候选地址类型</param>
    /// <param name="address">候选地址 IP</param>
    /// <param name="port">候选地址端口</param>
    /// <param name="priority">优先级</param>
    /// <param name="foundation">基础标识</param>
    /// <param name="componentId">组件 ID，默认 1</param>
    /// <param name="relatedAddress">关联地址</param>
    /// <param name="relatedPort">关联端口</param>
    public IceCandidate(
        IceCandidateType type,
        IPAddress address,
        int port,
        long priority,
        string foundation,
        int componentId = 1,
        IPAddress? relatedAddress = null,
        int? relatedPort = null)
    {
        Type = type;
        Address = address;
        Port = port;
        Priority = priority;
        Foundation = foundation;
        ComponentId = componentId;
        RelatedAddress = relatedAddress;
        RelatedPort = relatedPort;
    }

    /// <summary>
    /// 按 RFC 5245 Section 4.1.2.1 计算候选优先级
    /// 公式: priority = (typePreference * 2^24) + (localPreference * 2^8) + (256 - componentId)
    /// </summary>
    /// <param name="type">候选地址类型</param>
    /// <param name="localPreference">本地优先级，范围 0-65535，Host 候选默认 65535</param>
    /// <param name="componentId">组件 ID，1=RTP, 2=RTCP</param>
    /// <returns>计算后的优先级值</returns>
    public static long ComputePriority(IceCandidateType type, int localPreference, int componentId)
    {
        var typePreference = GetTypePreference(type);
        return (typePreference << 24) + ((long)localPreference << 8) + (256 - componentId);
    }

    /// <summary>
    /// 按 RFC 5245 Section 5.7.2 计算候选对优先级
    /// 公式: pairPriority = min(G,D) * 2^32 + max(G,D) * 2 + (G > D ? 1 : 0)
    /// 其中 G = 控制方候选优先级，D = 受控方候选优先级
    /// </summary>
    /// <param name="controllingPriority">控制方候选优先级</param>
    /// <param name="controlledPriority">受控方候选优先级</param>
    /// <returns>候选对优先级值</returns>
    public static long ComputePairPriority(long controllingPriority, long controlledPriority)
    {
        long min = Math.Min(controllingPriority, controlledPriority);
        long max = Math.Max(controllingPriority, controlledPriority);
        long tieBreaker = controllingPriority > controlledPriority ? 1 : 0;
        return (min << 32) + (max << 1) + tieBreaker;
    }

    /// <summary>
    /// 获取候选地址类型偏好值
    /// Host=126, PeerReflexive=110, ServerReflexive=100, Relay=0
    /// </summary>
    /// <param name="type">候选地址类型</param>
    /// <returns>类型偏好值</returns>
    public static int GetTypePreference(IceCandidateType type) => type switch
    {
        IceCandidateType.Host => 126,
        IceCandidateType.PeerReflexive => 110,
        IceCandidateType.ServerReflexive => 100,
        IceCandidateType.Relay => 0,
        _ => 0
    };

    /// <summary>
    /// 获取候选地址类型的本地优先级默认值
    /// Host/Srflx/PeerReflexive=65535, Relay=0
    /// </summary>
    /// <param name="type">候选地址类型</param>
    /// <returns>本地优先级默认值</returns>
    public static int GetDefaultLocalPreference(IceCandidateType type) => type switch
    {
        IceCandidateType.Relay => 0,
        _ => 65535
    };

    /// <summary>
    /// 生成基础标识字符串
    /// 格式: "type-protocol-address"（相同基础表示可互换的候选）
    /// </summary>
    /// <param name="type">候选地址类型</param>
    /// <param name="address">候选地址</param>
    /// <returns>基础标识字符串</returns>
    public static string ComputeFoundation(IceCandidateType type, IPAddress address)
    {
        return $"{(int)type}-udp-{address}";
    }

    /// <summary>
    /// 将候选地址转换为 SDP a=candidate 行格式
    /// 格式: a=candidate:foundation componentId udp priority address port typ type [raddr relatedAddress rport relatedPort]
    /// </summary>
    /// <returns>SDP 格式字符串</returns>
    public string ToSdpString()
    {
        var typeStr = Type switch
        {
            IceCandidateType.Host => "host",
            IceCandidateType.ServerReflexive => "srflx",
            IceCandidateType.PeerReflexive => "prflx",
            IceCandidateType.Relay => "relay",
            _ => "host"
        };

        var result = $"a=candidate:{Foundation} {ComponentId} udp {Priority} {Address} {Port} typ {typeStr}";

        if (RelatedAddress is not null && RelatedPort is not null)
        {
            result += $" raddr {RelatedAddress} rport {RelatedPort}";
        }

        return result;
    }

    /// <summary>
    /// 从 SDP a=candidate 行解析候选地址
    /// </summary>
    /// <param name="sdp">SDP 格式字符串</param>
    /// <returns>解析后的候选地址，格式无效时返回 null</returns>
    public static IceCandidate? FromSdpString(string sdp)
    {
        var line = sdp.Trim();
        if (line.StartsWith("a=candidate:", StringComparison.OrdinalIgnoreCase))
            line = line["a=candidate:".Length..];

        var parts = line.Split(' ');
        if (parts.Length < 7)
            return null;

        var foundation = parts[0];
        if (!int.TryParse(parts[1], out var componentId))
            return null;
        if (!parts[2].Equals("udp", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!long.TryParse(parts[3], out var priority))
            return null;
        if (!IPAddress.TryParse(parts[4], out var address))
            return null;
        if (!int.TryParse(parts[5], out var port))
            return null;
        if (!parts[6].Equals("typ", StringComparison.OrdinalIgnoreCase))
            return null;

        if (parts.Length < 8)
            return null;

        var typeStr = parts[7];
        var type = typeStr switch
        {
            "host" => IceCandidateType.Host,
            "srflx" => IceCandidateType.ServerReflexive,
            "prflx" => IceCandidateType.PeerReflexive,
            "relay" => IceCandidateType.Relay,
            _ => (IceCandidateType?)null
        };

        if (type is null)
            return null;

        IPAddress? relatedAddress = null;
        int? relatedPort = null;

        for (int i = 8; i < parts.Length - 1; i++)
        {
            if (parts[i] == "raddr" && i + 1 < parts.Length)
                IPAddress.TryParse(parts[i + 1], out relatedAddress);
            if (parts[i] == "rport" && i + 1 < parts.Length)
            {
                if (int.TryParse(parts[i + 1], out var rp))
                    relatedPort = rp;
            }
        }

        return new IceCandidate(type.Value, address, port, priority, foundation, componentId, relatedAddress, relatedPort);
    }

    /// <summary>
    /// 将候选地址列表序列化为 JSON 字节数组，用于 P2pSignalMessage 负载
    /// </summary>
    /// <param name="candidates">候选地址列表</param>
    /// <returns>JSON 序列化后的字节数组</returns>
    public static byte[] SerializeCandidates(IReadOnlyList<IceCandidate> candidates)
    {
        var dtos = new List<IceCandidateDto>(candidates.Count);
        foreach (var c in candidates)
        {
            dtos.Add(new IceCandidateDto
            {
                Type = c.Type,
                Address = c.Address.ToString(),
                Port = c.Port,
                Priority = c.Priority,
                Foundation = c.Foundation,
                ComponentId = c.ComponentId,
                RelatedAddress = c.RelatedAddress?.ToString(),
                RelatedPort = c.RelatedPort
            });
        }

        return JsonSerializer.SerializeToUtf8Bytes(dtos, s_jsonOptions);
    }

    /// <summary>
    /// 从 JSON 字节数组反序列化候选地址列表
    /// </summary>
    /// <param name="data">JSON 序列化数据</param>
    /// <returns>候选地址列表</returns>
    public static List<IceCandidate> DeserializeCandidates(ReadOnlySpan<byte> data)
    {
        var dtos = JsonSerializer.Deserialize<List<IceCandidateDto>>(data, s_jsonOptions);
        if (dtos is null)
            return [];

        var candidates = new List<IceCandidate>(dtos.Count);
        foreach (var d in dtos)
        {
            if (!IPAddress.TryParse(d.Address, out var address))
                continue;

            IPAddress? relatedAddress = null;
            if (d.RelatedAddress is not null)
                IPAddress.TryParse(d.RelatedAddress, out relatedAddress);

            candidates.Add(new IceCandidate(
                d.Type,
                address,
                d.Port,
                d.Priority,
                d.Foundation,
                d.ComponentId,
                relatedAddress,
                d.RelatedPort));
        }

        return candidates;
    }

    /// <summary>返回候选地址的字符串表示</summary>
    public override string ToString() => $"IceCandidate({Type} {Address}:{Port} prio={Priority})";

    private sealed class IceCandidateDto
    {
        public IceCandidateType Type { get; set; }
        public string Address { get; set; } = string.Empty;
        public int Port { get; set; }
        public long Priority { get; set; }
        public string Foundation { get; set; } = string.Empty;
        public int ComponentId { get; set; }
        public string? RelatedAddress { get; set; }
        public int? RelatedPort { get; set; }
    }
}
