using System.Buffers;
using System.Net;
using System.Net.Sockets;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// UDP 帧编解码器，处理 UDP 数据报与多路复用帧之间的转换
/// 帧格式: [AddressType:1][AddressLength:1][Address:Variable][Port:2][Data:Variable]
/// AddressType: 0x01 = IPv4, 0x02 = IPv6
/// </summary>
public static class UdpFrameCodec
{
    /// <summary>
    /// 构建 UDP 帧载荷，将数据和源端点编码为帧格式
    /// </summary>
    /// <param name="data">UDP 数据</param>
    /// <param name="endpoint">源/目标端点</param>
    /// <returns>编码后的帧载荷（从 ArrayPool 租用，调用方负责归还）</returns>
    public static ReadOnlyMemory<byte> BuildUdpFramePayload(ReadOnlyMemory<byte> data, IPEndPoint endpoint)
    {
        var addressBytes = endpoint.Address.GetAddressBytes();
        var addressType = endpoint.Address.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x02;
        var portBytes = BitConverter.GetBytes((ushort)endpoint.Port);
        if (BitConverter.IsLittleEndian)
        {
            portBytes = [portBytes[1], portBytes[0]];
        }

        var totalLength = 1 + 1 + addressBytes.Length + 2 + data.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(totalLength);
        var span = buffer.AsSpan(0, totalLength);

        var offset = 0;
        span[offset++] = addressType;
        span[offset++] = (byte)addressBytes.Length;
        addressBytes.CopyTo(span.Slice(offset, addressBytes.Length));
        offset += addressBytes.Length;
        span[offset++] = portBytes[0];
        span[offset++] = portBytes[1];
        data.Span.CopyTo(span.Slice(offset, data.Length));

        return buffer.AsMemory(0, totalLength);
    }

    /// <summary>
    /// 解析 UDP 帧载荷，提取目标端点和数据
    /// </summary>
    /// <param name="payload">帧载荷</param>
    /// <returns>解析结果包含目标端点和数据</returns>
    public static (IPEndPoint Endpoint, ReadOnlyMemory<byte> Data) ParseUdpFramePayload(ReadOnlyMemory<byte> payload)
    {
        var span = payload.Span;
        var offset = 0;

        var addressType = span[offset++];
        var addressLength = span[offset++];

        var addressBytes = span.Slice(offset, addressLength).ToArray();
        offset += addressLength;

        var port = (ushort)((span[offset] << 8) | span[offset + 1]);
        offset += 2;

        IPAddress address = addressType switch
        {
            0x01 => new IPAddress(addressBytes),
            0x02 => new IPAddress(addressBytes),
            _ => throw new ArgumentException($"Unknown address type: {addressType}")
        };

        var data = payload.Slice(offset);

        return (new IPEndPoint(address, port), data);
    }
}
