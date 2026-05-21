using System.Buffers;
using System.IO.Pipelines;

namespace TunnelSharp.Server.Proxy;

public static class WebSocketFrameWriter
{
    public static void WriteFrame(PipeWriter writer, in WebSocketFrame frame)
    {
        var totalLength = frame.TotalLength;
        var span = writer.GetSpan(totalLength);

        var offset = 0;

        var firstByte = (byte)((frame.Fin ? 0x80 : 0) | ((frame.Rsv1 & 0x01) << 6) | ((frame.Rsv2 & 0x01) << 5) | ((frame.Rsv3 & 0x01) << 4) | ((byte)frame.Opcode & 0x0F));
        span[offset++] = firstByte;

        var payloadLength = frame.Payload.Length;
        byte secondByte;
        int extendedLengthSize;

        if (payloadLength <= 125)
        {
            secondByte = (byte)payloadLength;
            extendedLengthSize = 0;
        }
        else if (payloadLength <= 65535)
        {
            secondByte = 126;
            extendedLengthSize = 2;
        }
        else
        {
            secondByte = 127;
            extendedLengthSize = 8;
        }

        if (frame.Masked)
        {
            secondByte |= 0x80;
        }

        span[offset++] = secondByte;

        if (extendedLengthSize == 2)
        {
            span[offset++] = (byte)(payloadLength >> 8);
            span[offset++] = (byte)payloadLength;
        }
        else if (extendedLengthSize == 8)
        {
            span[offset++] = 0;
            span[offset++] = 0;
            span[offset++] = 0;
            span[offset++] = 0;
            span[offset++] = (byte)(payloadLength >> 24);
            span[offset++] = (byte)(payloadLength >> 16);
            span[offset++] = (byte)(payloadLength >> 8);
            span[offset++] = (byte)payloadLength;
        }

        if (frame.Masked && frame.MaskingKey.Length >= 4)
        {
            span[offset++] = frame.MaskingKey[0];
            span[offset++] = frame.MaskingKey[1];
            span[offset++] = frame.MaskingKey[2];
            span[offset++] = frame.MaskingKey[3];
        }

        if (payloadLength > 0)
        {
            frame.Payload.Span.CopyTo(span.Slice(offset));
            
            if (frame.Masked && frame.MaskingKey.Length >= 4)
            {
                for (var i = 0; i < payloadLength; i++)
                {
                    span[offset + i] ^= frame.MaskingKey[i % 4];
                }
            }
        }

        writer.Advance(totalLength);
    }

    public static async ValueTask WriteAndFlushAsync(PipeWriter writer, WebSocketFrame frame, CancellationToken ct)
    {
        WriteFrame(writer, in frame);
        await writer.FlushAsync(ct);
    }

    public static WebSocketFrame CreateTextFrame(ReadOnlyMemory<byte> data, bool fin = true)
    {
        return new WebSocketFrame(fin, WebSocketOpcode.Text, data);
    }

    public static WebSocketFrame CreateBinaryFrame(ReadOnlyMemory<byte> data, bool fin = true)
    {
        return new WebSocketFrame(fin, WebSocketOpcode.Binary, data);
    }

    public static WebSocketFrame CreatePingFrame(ReadOnlyMemory<byte> data = default)
    {
        return new WebSocketFrame(true, WebSocketOpcode.Ping, data);
    }

    public static WebSocketFrame CreatePongFrame(ReadOnlyMemory<byte> data = default)
    {
        return new WebSocketFrame(true, WebSocketOpcode.Pong, data);
    }

    public static WebSocketFrame CreateCloseFrame(ushort? code = null, string? reason = null)
    {
        ReadOnlyMemory<byte> payload;
        
        if (code.HasValue)
        {
            var reasonBytes = string.IsNullOrEmpty(reason) ? [] : System.Text.Encoding.UTF8.GetBytes(reason);
            var buffer = new byte[2 + reasonBytes.Length];
            buffer[0] = (byte)(code.Value >> 8);
            buffer[1] = (byte)code.Value;
            reasonBytes.CopyTo(buffer, 2);
            payload = buffer;
        }
        else
        {
            payload = ReadOnlyMemory<byte>.Empty;
        }

        return new WebSocketFrame(true, WebSocketOpcode.Close, payload);
    }
}
