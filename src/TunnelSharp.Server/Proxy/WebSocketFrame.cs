namespace TunnelSharp.Server.Proxy;

public enum WebSocketOpcode : byte
{
    Continuation = 0x0,
    Text = 0x1,
    Binary = 0x2,
    Close = 0x8,
    Ping = 0x9,
    Pong = 0xA
}

public readonly struct WebSocketFrame
{
    public readonly bool Fin;
    public readonly byte Rsv1;
    public readonly byte Rsv2;
    public readonly byte Rsv3;
    public readonly WebSocketOpcode Opcode;
    public readonly bool Masked;
    public readonly byte[] MaskingKey;
    public readonly ReadOnlyMemory<byte> Payload;

    public WebSocketFrame(bool fin, WebSocketOpcode opcode, ReadOnlyMemory<byte> payload, bool masked = false, byte[]? maskingKey = null, byte rsv1 = 0, byte rsv2 = 0, byte rsv3 = 0)
    {
        Fin = fin;
        Opcode = opcode;
        Payload = payload;
        Masked = masked;
        MaskingKey = maskingKey ?? [];
        Rsv1 = rsv1;
        Rsv2 = rsv2;
        Rsv3 = rsv3;
    }

    public bool IsControlFrame => Opcode is WebSocketOpcode.Close or WebSocketOpcode.Ping or WebSocketOpcode.Pong;

    public int TotalLength
    {
        get
        {
            var length = 2;
            var payloadLength = Payload.Length;

            if (payloadLength <= 125)
            {
            }
            else if (payloadLength <= 65535)
            {
                length += 2;
            }
            else
            {
                length += 8;
            }

            if (Masked)
            {
                length += 4;
            }

            length += payloadLength;
            return length;
        }
    }
}
