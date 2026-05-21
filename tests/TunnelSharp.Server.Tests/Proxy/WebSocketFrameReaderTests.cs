using System.Buffers;
using System.IO.Pipelines;
using FluentAssertions;
using TunnelSharp.Server.Proxy;

namespace TunnelSharp.Server.Tests.Proxy;

public sealed class WebSocketFrameReaderTests
{
    private static byte[] BuildWebSocketFrame(WebSocketOpcode opcode, byte[] payload, bool fin = true, bool masked = false, byte[]? maskingKey = null)
    {
        using var stream = new MemoryStream();
        
        var firstByte = (byte)((fin ? 0x80 : 0) | ((byte)opcode & 0x0F));
        stream.WriteByte(firstByte);

        var payloadLength = payload.Length;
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

        if (masked)
        {
            secondByte |= 0x80;
        }

        stream.WriteByte(secondByte);

        if (extendedLengthSize == 2)
        {
            stream.WriteByte((byte)(payloadLength >> 8));
            stream.WriteByte((byte)payloadLength);
        }
        else if (extendedLengthSize == 8)
        {
            stream.WriteByte(0);
            stream.WriteByte(0);
            stream.WriteByte(0);
            stream.WriteByte(0);
            stream.WriteByte((byte)(payloadLength >> 24));
            stream.WriteByte((byte)(payloadLength >> 16));
            stream.WriteByte((byte)(payloadLength >> 8));
            stream.WriteByte((byte)payloadLength);
        }

        if (masked)
        {
            var key = maskingKey ?? new byte[] { 0x01, 0x02, 0x03, 0x04 };
            stream.Write(key);

            for (var i = 0; i < payloadLength; i++)
            {
                stream.WriteByte((byte)(payload[i] ^ key[i % 4]));
            }
        }
        else
        {
            stream.Write(payload);
        }

        return stream.ToArray();
    }

    [Fact]
    public void TryParseFrame_ShortPayload_ParsesCorrectly()
    {
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, payload);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeTrue();
        frame.Fin.Should().BeTrue();
        frame.Opcode.Should().Be(WebSocketOpcode.Binary);
        frame.Masked.Should().BeFalse();
        frame.Payload.ToArray().Should().BeEquivalentTo(payload);
        consumed.Should().Be(6);
    }

    [Fact]
    public void TryParseFrame_MaskedPayload_UnmasksCorrectly()
    {
        var originalPayload = new byte[] { 0x48, 0x65, 0x6C, 0x6C, 0x6F };
        var maskingKey = new byte[] { 0x37, 0xFA, 0x21, 0x3D };
        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Text, originalPayload, masked: true, maskingKey: maskingKey);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeTrue();
        frame.Masked.Should().BeTrue();
        frame.Payload.ToArray().Should().BeEquivalentTo(originalPayload);
    }

    [Fact]
    public void TryParseFrame_MediumPayload_UsesExtendedLength()
    {
        var payload = new byte[200];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i % 256);

        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, payload);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeTrue();
        frame.Payload.Length.Should().Be(200);
        frame.Payload.ToArray().Should().BeEquivalentTo(payload);
        consumed.Should().Be(4 + 200);
    }

    [Fact]
    public void TryParseFrame_LargePayload_Uses64BitLength()
    {
        var payload = new byte[70000];
        var random = new Random(42);
        random.NextBytes(payload);

        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, payload);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeTrue();
        frame.Payload.Length.Should().Be(70000);
        consumed.Should().Be(10 + 70000);
    }

    [Fact]
    public void TryParseFrame_InsufficientHeaderData_ReturnsFalse()
    {
        var data = new byte[] { 0x82 };
        var buffer = new ReadOnlySequence<byte>(data);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeFalse();
        frame.Should().Be(default);
        consumed.Should().Be(0);
    }

    [Fact]
    public void TryParseFrame_InsufficientPayloadData_ReturnsFalse()
    {
        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, new byte[100]);
        var truncated = frameBytes.Take(10).ToArray();
        var buffer = new ReadOnlySequence<byte>(truncated);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeFalse();
    }

    [Fact]
    public void TryParseFrame_FragmentedFrame_FinIsFalse()
    {
        var payload = new byte[] { 0x01, 0x02, 0x03 };
        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, payload, fin: false);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out var consumed);

        result.Should().BeTrue();
        frame.Fin.Should().BeFalse();
        frame.Opcode.Should().Be(WebSocketOpcode.Binary);
    }

    [Fact]
    public void TryParseFrame_ControlFrames_ParsesCorrectly()
    {
        foreach (var opcode in new[] { WebSocketOpcode.Ping, WebSocketOpcode.Pong, WebSocketOpcode.Close })
        {
            var payload = opcode == WebSocketOpcode.Close ? new byte[] { 0x03, 0xE8 } : new byte[] { 0x01, 0x02 };
            var frameBytes = BuildWebSocketFrame(opcode, payload);
            var buffer = new ReadOnlySequence<byte>(frameBytes);

            var result = WebSocketFrameReader.TryParseFrame(ref buffer, out var frame, out _);

            result.Should().BeTrue();
            frame.Opcode.Should().Be(opcode);
            frame.IsControlFrame.Should().BeTrue();
        }
    }

    [Fact]
    public async Task ReadFrameAsync_CompleteFrame_ReturnsFrame()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, payload);

        await pipe.Writer.WriteAsync(frameBytes);
        await pipe.Writer.CompleteAsync();

        var frame = await WebSocketFrameReader.ReadFrameAsync(pipe.Reader, CancellationToken.None);

        frame.Should().NotBeNull();
        frame!.Value.Opcode.Should().Be(WebSocketOpcode.Binary);
        frame.Value.Payload.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public async Task ReadFrameAsync_DataArrivingInChunks_ReturnsFrame()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
        var frameBytes = BuildWebSocketFrame(WebSocketOpcode.Binary, payload);

        var writeTask = Task.Run(async () =>
        {
            await pipe.Writer.WriteAsync(frameBytes[..3]);
            await Task.Delay(50);
            await pipe.Writer.WriteAsync(frameBytes[3..]);
            await pipe.Writer.CompleteAsync();
        });

        var frame = await WebSocketFrameReader.ReadFrameAsync(pipe.Reader, CancellationToken.None);

        frame.Should().NotBeNull();
        frame!.Value.Payload.ToArray().Should().BeEquivalentTo(payload);

        await writeTask;
    }
}
