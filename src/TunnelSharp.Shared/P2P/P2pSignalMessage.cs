using System.Text;
using System.Text.Json;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 信令消息类型，用于控制通道中的候选地址交换和连接协商
/// </summary>
public enum P2pSignalType : byte
{
    /// <summary>候选地址交换：交换公网地址和 NAT 类型</summary>
    CandidateExchange = 0x01,

    /// <summary>连接请求：发起 P2P 连接</summary>
    ConnectRequest = 0x02,

    /// <summary>连接响应：接受或拒绝 P2P 连接</summary>
    ConnectResponse = 0x03,

    /// <summary>保活消息：维持 P2P 连接</summary>
    KeepAlive = 0x04
}

/// <summary>
/// P2P 信令消息，用于通过控制通道交换候选地址和协商 P2P 连接
/// 序列化后嵌入 Frame payload 传输
/// </summary>
public sealed class P2pSignalMessage
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>信令消息类型</summary>
    public P2pSignalType Type { get; init; }

    /// <summary>发送者标识</summary>
    public string SenderId { get; init; }

    /// <summary>消息负载（JSON 序列化内容）</summary>
    public string? Payload { get; init; }

    /// <summary>
    /// 创建 P2P 信令消息
    /// </summary>
    /// <param name="type">信令消息类型</param>
    /// <param name="senderId">发送者标识</param>
    /// <param name="payload">消息负载</param>
    public P2pSignalMessage(P2pSignalType type, string senderId, string? payload = null)
    {
        Type = type;
        SenderId = senderId;
        Payload = payload;
    }

    /// <summary>
    /// 将信令消息序列化为字节数组，用于嵌入 Frame payload
    /// 格式: [1 byte Type] [2 bytes SenderId length] [SenderId bytes] [4 bytes Payload length] [Payload bytes]
    /// </summary>
    /// <returns>序列化后的字节数组</returns>
    public byte[] Serialize()
    {
        var senderIdBytes = Encoding.UTF8.GetBytes(SenderId);
        var payloadBytes = Payload is not null ? Encoding.UTF8.GetBytes(Payload) : [];

        var result = new byte[1 + 2 + senderIdBytes.Length + 4 + payloadBytes.Length];
        var offset = 0;

        result[offset++] = (byte)Type;

        result[offset++] = (byte)((senderIdBytes.Length >> 8) & 0xFF);
        result[offset++] = (byte)(senderIdBytes.Length & 0xFF);
        senderIdBytes.CopyTo(result, offset);
        offset += senderIdBytes.Length;

        result[offset++] = (byte)((payloadBytes.Length >> 24) & 0xFF);
        result[offset++] = (byte)((payloadBytes.Length >> 16) & 0xFF);
        result[offset++] = (byte)((payloadBytes.Length >> 8) & 0xFF);
        result[offset++] = (byte)(payloadBytes.Length & 0xFF);
        payloadBytes.CopyTo(result, offset);

        return result;
    }

    /// <summary>
    /// 从字节数组反序列化信令消息
    /// </summary>
    /// <param name="data">包含信令消息的字节数组</param>
    /// <returns>解析后的信令消息</returns>
    /// <exception cref="InvalidDataException">数据格式无效时抛出</exception>
    public static P2pSignalMessage Deserialize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3)
            throw new InvalidDataException($"P2P signal message too short: {data.Length} < 3");

        var offset = 0;
        var type = (P2pSignalType)data[offset++];

        var senderIdLength = (data[offset] << 8) | data[offset + 1];
        offset += 2;

        if (data.Length < 3 + senderIdLength + 4)
            throw new InvalidDataException($"P2P signal message truncated: need {3 + senderIdLength + 4}, got {data.Length}");

        var senderId = Encoding.UTF8.GetString(data.Slice(offset, senderIdLength));
        offset += senderIdLength;

        var payloadLength = (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        offset += 4;

        if (data.Length < offset + payloadLength)
            throw new InvalidDataException($"P2P signal message payload truncated: need {offset + payloadLength}, got {data.Length}");

        string? payload = null;
        if (payloadLength > 0)
            payload = Encoding.UTF8.GetString(data.Slice(offset, payloadLength));

        return new P2pSignalMessage(type, senderId, payload);
    }

    /// <summary>
    /// 创建候选地址交换消息
    /// </summary>
    /// <param name="senderId">发送者标识</param>
    /// <param name="publicAddress">公网地址</param>
    /// <param name="natType">NAT 类型</param>
    /// <returns>候选地址交换信令消息</returns>
    public static P2pSignalMessage CreateCandidateExchange(string senderId, string publicAddress, NatType natType)
    {
        var candidate = new CandidateInfo(publicAddress, natType);
        var payload = JsonSerializer.Serialize(candidate, s_jsonOptions);
        return new P2pSignalMessage(P2pSignalType.CandidateExchange, senderId, payload);
    }

    /// <summary>
    /// 从候选地址交换消息中解析候选信息
    /// </summary>
    /// <returns>候选信息，解析失败返回 null</returns>
    public CandidateInfo? ParseCandidateInfo()
    {
        if (Type != P2pSignalType.CandidateExchange || Payload is null)
            return null;

        return JsonSerializer.Deserialize<CandidateInfo>(Payload, s_jsonOptions);
    }
}

/// <summary>
/// 候选地址信息，包含公网地址和 NAT 类型
/// </summary>
public sealed class CandidateInfo
{
    /// <summary>公网地址（IP:Port 格式）</summary>
    public string PublicAddress { get; init; }

    /// <summary>NAT 类型</summary>
    public NatType NatType { get; init; }

    /// <summary>
    /// 创建候选地址信息
    /// </summary>
    /// <param name="publicAddress">公网地址</param>
    /// <param name="natType">NAT 类型</param>
    public CandidateInfo(string publicAddress, NatType natType)
    {
        PublicAddress = publicAddress;
        NatType = natType;
    }
}
