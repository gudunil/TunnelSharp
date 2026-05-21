using System.Buffers;
using System.Net;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// STUN 消息类型，定义 RFC 5389 中的消息类型编码
/// </summary>
public enum StunMessageType : ushort
{
    /// <summary>Binding 请求，用于获取映射地址</summary>
    BindingRequest = 0x0001,

    /// <summary>Binding 成功响应，包含映射地址属性</summary>
    BindingResponse = 0x0101,

    /// <summary>Binding 错误响应</summary>
    BindingErrorResponse = 0x0111
}

/// <summary>
/// STUN 属性类型，定义 RFC 5389 中的属性类型编码
/// </summary>
public enum StunAttributeType : ushort
{
    /// <summary>MAPPED-ADDRESS 属性 (0x0001)，非 XOR 编码的映射地址</summary>
    MappedAddress = 0x0001,

    /// <summary>XOR-MAPPED-ADDRESS 属性 (0x0020)，XOR 编码的映射地址</summary>
    XorMappedAddress = 0x0020,

    /// <summary>SOFTWARE 属性 (0x8022)，服务器软件信息</summary>
    Software = 0x8022
}

/// <summary>
/// STUN 属性，包含属性类型和值
/// </summary>
public sealed class StunAttribute
{
    /// <summary>属性类型</summary>
    public ushort Type { get; init; }

    /// <summary>属性值</summary>
    public byte[] Value { get; init; }

    /// <summary>
    /// 创建 STUN 属性
    /// </summary>
    /// <param name="type">属性类型</param>
    /// <param name="value">属性值</param>
    public StunAttribute(ushort type, byte[] value)
    {
        Type = type;
        Value = value;
    }
}

/// <summary>
/// STUN 消息，实现 RFC 5389 消息格式：
/// 2 字节消息类型 + 2 字节消息长度 + 4 字节 Magic Cookie + 12 字节 Transaction ID
/// </summary>
public sealed class StunMessage
{
    /// <summary>STUN Magic Cookie，固定值 0x2112A442</summary>
    public const uint MagicCookie = 0x2112A442;

    /// <summary>STUN 消息头固定大小 = 20 字节</summary>
    public const int HeaderSize = 20;

    /// <summary>Transaction ID 长度 = 12 字节</summary>
    public const int TransactionIdLength = 12;

    /// <summary>消息类型</summary>
    public StunMessageType MessageType { get; init; }

    /// <summary>Transaction ID，12 字节随机标识</summary>
    public byte[] TransactionId { get; init; }

    /// <summary>属性列表</summary>
    public List<StunAttribute> Attributes { get; init; }

    /// <summary>
    /// 创建 STUN 消息
    /// </summary>
    /// <param name="messageType">消息类型</param>
    /// <param name="transactionId">Transaction ID，必须为 12 字节</param>
    /// <param name="attributes">属性列表</param>
    public StunMessage(StunMessageType messageType, byte[] transactionId, List<StunAttribute>? attributes = null)
    {
        if (transactionId.Length != TransactionIdLength)
            throw new ArgumentException($"Transaction ID must be {TransactionIdLength} bytes, got {transactionId.Length}", nameof(transactionId));

        MessageType = messageType;
        TransactionId = transactionId;
        Attributes = attributes ?? [];
    }

    /// <summary>
    /// 创建 Binding Request 消息，包含随机生成的 Transaction ID
    /// </summary>
    /// <returns>新的 Binding Request 消息</returns>
    public static StunMessage CreateBindingRequest()
    {
        var transactionId = new byte[TransactionIdLength];
        Random.Shared.NextBytes(transactionId);
        return new StunMessage(StunMessageType.BindingRequest, transactionId);
    }

    /// <summary>
    /// 将 STUN 消息序列化为字节数组
    /// </summary>
    /// <returns>序列化后的字节数组</returns>
    public byte[] Serialize()
    {
        int attributesLength = 0;
        foreach (var attr in Attributes)
        {
            attributesLength += 4 + attr.Value.Length;
            var padding = (4 - (attr.Value.Length % 4)) % 4;
            attributesLength += padding;
        }

        int totalLength = HeaderSize + attributesLength;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(totalLength);
        try
        {
            var span = buffer.AsSpan(0, totalLength);

            span[0] = (byte)(((ushort)MessageType >> 8) & 0xFF);
            span[1] = (byte)((ushort)MessageType & 0xFF);

            span[2] = (byte)((attributesLength >> 8) & 0xFF);
            span[3] = (byte)(attributesLength & 0xFF);

            span[4] = (byte)((MagicCookie >> 24) & 0xFF);
            span[5] = (byte)((MagicCookie >> 16) & 0xFF);
            span[6] = (byte)((MagicCookie >> 8) & 0xFF);
            span[7] = (byte)(MagicCookie & 0xFF);

            TransactionId.AsSpan().CopyTo(span.Slice(8, TransactionIdLength));

            int offset = HeaderSize;
            foreach (var attr in Attributes)
            {
                span[offset] = (byte)((attr.Type >> 8) & 0xFF);
                span[offset + 1] = (byte)(attr.Type & 0xFF);
                span[offset + 2] = (byte)((attr.Value.Length >> 8) & 0xFF);
                span[offset + 3] = (byte)(attr.Value.Length & 0xFF);
                offset += 4;

                attr.Value.AsSpan().CopyTo(span.Slice(offset, attr.Value.Length));
                offset += attr.Value.Length;

                var padding = (4 - (attr.Value.Length % 4)) % 4;
                if (padding > 0)
                {
                    span.Slice(offset, padding).Clear();
                    offset += padding;
                }
            }

            return span.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 从字节数组反序列化 STUN 消息
    /// </summary>
    /// <param name="data">包含 STUN 消息的字节数组</param>
    /// <returns>解析后的 STUN 消息</returns>
    /// <exception cref="InvalidDataException">数据格式无效时抛出</exception>
    public static StunMessage Deserialize(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
            throw new InvalidDataException($"STUN message too short: {data.Length} < {HeaderSize}");

        var messageType = (StunMessageType)((data[0] << 8) | data[1]);
        var length = (data[2] << 8) | data[3];
        var cookie = (uint)((data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7]);

        if (cookie != MagicCookie)
            throw new InvalidDataException($"Invalid STUN magic cookie: 0x{cookie:X8}, expected 0x{MagicCookie:X8}");

        if (data.Length < HeaderSize + length)
            throw new InvalidDataException($"STUN message truncated: {data.Length} < {HeaderSize + length}");

        var transactionId = data.Slice(8, TransactionIdLength).ToArray();

        var attributes = new List<StunAttribute>();
        int offset = HeaderSize;
        int end = HeaderSize + length;

        while (offset + 4 <= end)
        {
            var attrType = (ushort)((data[offset] << 8) | data[offset + 1]);
            var attrLength = (ushort)((data[offset + 2] << 8) | data[offset + 3]);
            offset += 4;

            if (offset + attrLength > end)
                throw new InvalidDataException($"STUN attribute truncated: type=0x{attrType:X4}, length={attrLength}");

            var attrValue = data.Slice(offset, attrLength).ToArray();
            attributes.Add(new StunAttribute(attrType, attrValue));

            offset += attrLength;
            var padding = (4 - (attrLength % 4)) % 4;
            offset += padding;
        }

        return new StunMessage(messageType, transactionId, attributes);
    }

    /// <summary>
    /// 获取 XOR-MAPPED-ADDRESS 属性，解码 XOR 编码的 IP 和端口
    /// </summary>
    /// <returns>解码后的 IPEndPoint，未找到时返回 null</returns>
    public IPEndPoint? GetXorMappedAddress()
    {
        var attr = Attributes.FirstOrDefault(a => a.Type == (ushort)StunAttributeType.XorMappedAddress);
        if (attr is null)
            return null;

        return DecodeXorAddress(attr.Value, TransactionId);
    }

    /// <summary>
    /// 获取 MAPPED-ADDRESS 属性（非 XOR 编码），作为 XOR-MAPPED-ADDRESS 的回退
    /// </summary>
    /// <returns>解码后的 IPEndPoint，未找到时返回 null</returns>
    public IPEndPoint? GetMappedAddress()
    {
        var attr = Attributes.FirstOrDefault(a => a.Type == (ushort)StunAttributeType.MappedAddress);
        if (attr is null)
            return null;

        return DecodeMappedAddress(attr.Value);
    }

    /// <summary>
    /// 获取 SOFTWARE 属性，返回服务器软件信息
    /// </summary>
    /// <returns>服务器软件字符串，未找到时返回 null</returns>
    public string? GetSoftware()
    {
        var attr = Attributes.FirstOrDefault(a => a.Type == (ushort)StunAttributeType.Software);
        if (attr is null)
            return null;

        return System.Text.Encoding.UTF8.GetString(attr.Value);
    }

    /// <summary>
    /// 优先获取 XOR-MAPPED-ADDRESS，回退到 MAPPED-ADDRESS
    /// </summary>
    /// <returns>解码后的 IPEndPoint，均未找到时返回 null</returns>
    public IPEndPoint? GetMappedEndpoint() => GetXorMappedAddress() ?? GetMappedAddress();

    private static IPEndPoint DecodeXorAddress(byte[] value, byte[] transactionId)
    {
        if (value.Length < 4)
            throw new InvalidDataException($"XOR-MAPPED-ADDRESS value too short: {value.Length}");

        byte family = value[1];
        ushort xorPort = (ushort)((value[2] << 8) | value[3]);
        ushort port = (ushort)(xorPort ^ (MagicCookie >> 16));

        if (family == 0x01)
        {
            if (value.Length < 8)
                throw new InvalidDataException($"IPv4 XOR-MAPPED-ADDRESS value too short: {value.Length}");

            var cookieBytes = new byte[4];
            cookieBytes[0] = (byte)((MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(MagicCookie & 0xFF);

            var ipBytes = new byte[4];
            for (int i = 0; i < 4; i++)
                ipBytes[i] = (byte)(value[4 + i] ^ cookieBytes[i]);

            var address = new IPAddress(ipBytes);
            return new IPEndPoint(address, port);
        }

        if (family == 0x02)
        {
            if (value.Length < 20)
                throw new InvalidDataException($"IPv6 XOR-MAPPED-ADDRESS value too short: {value.Length}");

            var xorBytes = new byte[16];
            Array.Copy(value, 4, xorBytes, 0, 16);

            var cookieBytes = new byte[16];
            cookieBytes[0] = (byte)((MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(MagicCookie & 0xFF);
            Array.Copy(transactionId, 0, cookieBytes, 4, TransactionIdLength);

            var ipBytes = new byte[16];
            for (int i = 0; i < 16; i++)
                ipBytes[i] = (byte)(xorBytes[i] ^ cookieBytes[i]);

            var address = new IPAddress(ipBytes);
            return new IPEndPoint(address, port);
        }

        throw new InvalidDataException($"Unknown address family: 0x{family:X2}");
    }

    private static IPEndPoint DecodeMappedAddress(byte[] value)
    {
        if (value.Length < 4)
            throw new InvalidDataException($"MAPPED-ADDRESS value too short: {value.Length}");

        byte family = value[1];
        ushort port = (ushort)((value[2] << 8) | value[3]);

        if (family == 0x01)
        {
            if (value.Length < 8)
                throw new InvalidDataException($"IPv4 MAPPED-ADDRESS value too short: {value.Length}");

            var ipBytes = new byte[4];
            Array.Copy(value, 4, ipBytes, 0, 4);
            var address = new IPAddress(ipBytes);
            return new IPEndPoint(address, port);
        }

        if (family == 0x02)
        {
            if (value.Length < 20)
                throw new InvalidDataException($"IPv6 MAPPED-ADDRESS value too short: {value.Length}");

            var ipBytes = new byte[16];
            Array.Copy(value, 4, ipBytes, 0, 16);
            var address = new IPAddress(ipBytes);
            return new IPEndPoint(address, port);
        }

        throw new InvalidDataException($"Unknown address family: 0x{family:X2}");
    }
}
