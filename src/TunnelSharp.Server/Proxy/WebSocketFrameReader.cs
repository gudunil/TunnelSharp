using System.Buffers;
using System.IO.Pipelines;

namespace TunnelSharp.Server.Proxy;

public static class WebSocketFrameReader
{
    private const int MaxFrameSize = 16 * 1024 * 1024;

    public static async ValueTask<WebSocketFrame?> ReadFrameAsync(PipeReader reader, CancellationToken ct)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            var buffer = result.Buffer;

            if (TryParseFrame(ref buffer, out var frame, out var consumed))
            {
                reader.AdvanceTo(buffer.GetPosition(consumed));
                return frame;
            }

            if (result.IsCompleted)
            {
                reader.AdvanceTo(buffer.End);
                return null;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    public static bool TryParseFrame(ref ReadOnlySequence<byte> buffer, out WebSocketFrame frame, out int consumed)
    {
        frame = default;
        consumed = 0;

        if (buffer.Length < 2)
            return false;

        Span<byte> headerBytes = stackalloc byte[2];
        buffer.Slice(0, 2).CopyTo(headerBytes);

        var firstByte = headerBytes[0];
        var secondByte = headerBytes[1];

        var fin = (firstByte & 0x80) != 0;
        var rsv1 = (byte)((firstByte >> 6) & 0x01);
        var rsv2 = (byte)((firstByte >> 5) & 0x01);
        var rsv3 = (byte)((firstByte >> 4) & 0x01);
        var opcode = (WebSocketOpcode)(firstByte & 0x0F);
        var masked = (secondByte & 0x80) != 0;
        var payloadLength = (long)(secondByte & 0x7F);

        var headerLength = 2;

        if (payloadLength == 126)
        {
            if (buffer.Length < 4)
                return false;
            
            Span<byte> extendedLength = stackalloc byte[2];
            buffer.Slice(2, 2).CopyTo(extendedLength);
            payloadLength = (extendedLength[0] << 8) | extendedLength[1];
            headerLength = 4;
        }
        else if (payloadLength == 127)
        {
            if (buffer.Length < 10)
                return false;
            
            Span<byte> extendedLength = stackalloc byte[8];
            buffer.Slice(2, 8).CopyTo(extendedLength);
            payloadLength = 0;
            for (var i = 0; i < 8; i++)
            {
                payloadLength = (payloadLength << 8) | extendedLength[i];
            }
            headerLength = 10;
        }

        if (payloadLength > MaxFrameSize)
            throw new InvalidOperationException($"Frame payload too large: {payloadLength} bytes");

        var maskLength = masked ? 4 : 0;
        var totalLength = headerLength + maskLength + payloadLength;

        if (buffer.Length < totalLength)
            return false;

        byte[] maskingKey = [];
        if (masked)
        {
            maskingKey = ArrayPool<byte>.Shared.Rent(4);
            buffer.Slice(headerLength, 4).CopyTo(maskingKey.AsSpan(0, 4));
        }

        var payloadSlice = buffer.Slice(headerLength + maskLength, (int)payloadLength);
        byte[] payload;
        
        if (masked && payloadLength > 0)
        {
            payload = ArrayPool<byte>.Shared.Rent((int)payloadLength);
            var payloadSpan = payload.AsSpan(0, (int)payloadLength);
            payloadSlice.CopyTo(payloadSpan);
            
            for (var i = 0; i < payloadLength; i++)
            {
                payloadSpan[i] ^= maskingKey[i % 4];
            }
            
            ArrayPool<byte>.Shared.Return(maskingKey);
        }
        else
        {
            payload = payloadSlice.ToArray();
        }

        frame = new WebSocketFrame(fin, opcode, payload, masked, maskingKey, rsv1, rsv2, rsv3);
        consumed = (int)totalLength;
        
        return true;
    }
}
