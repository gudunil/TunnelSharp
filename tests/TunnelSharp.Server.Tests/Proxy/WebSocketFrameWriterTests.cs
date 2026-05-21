using System.IO.Pipelines;
using FluentAssertions;
using TunnelSharp.Server.Proxy;

namespace TunnelSharp.Server.Tests.Proxy;

public sealed class WebSocketFrameWriterTests
{
    [Fact]
    public async Task WriteFrame_ShortPayload_WritesCorrectly()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var frame = WebSocketFrameWriter.CreateBinaryFrame(payload);

        WebSocketFrameWriter.WriteFrame(pipe.Writer, in frame);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        buffer.Length.Should().Be(6);
        
        var firstByte = buffer.FirstSpan[0];
        firstByte.Should().Be(0x82);
        
        var secondByte = buffer.FirstSpan[1];
        secondByte.Should().Be(4);

        pipe.Reader.AdvanceTo(buffer.End);
    }

    [Fact]
    public async Task WriteFrame_TextFrame_SetsCorrectOpcode()
    {
        var pipe = new Pipe();
        var payload = System.Text.Encoding.UTF8.GetBytes("Hello");
        var frame = WebSocketFrameWriter.CreateTextFrame(payload);

        WebSocketFrameWriter.WriteFrame(pipe.Writer, in frame);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        var firstByte = buffer.FirstSpan[0];
        firstByte.Should().Be(0x81);

        pipe.Reader.AdvanceTo(buffer.End);
    }

    [Fact]
    public async Task WriteFrame_MediumPayload_UsesExtendedLength()
    {
        var pipe = new Pipe();
        var payload = new byte[200];
        var frame = WebSocketFrameWriter.CreateBinaryFrame(payload);

        WebSocketFrameWriter.WriteFrame(pipe.Writer, in frame);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        buffer.Length.Should().Be(204);
        
        var secondByte = buffer.FirstSpan[1];
        secondByte.Should().Be(126);

        pipe.Reader.AdvanceTo(buffer.End);
    }

    [Fact]
    public async Task WriteFrame_LargePayload_Uses64BitLength()
    {
        var pipe = new Pipe();
        var payload = new byte[70000];
        var frame = WebSocketFrameWriter.CreateBinaryFrame(payload);

        WebSocketFrameWriter.WriteFrame(pipe.Writer, in frame);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        buffer.Length.Should().Be(70010);
        
        var secondByte = buffer.FirstSpan[1];
        secondByte.Should().Be(127);

        pipe.Reader.AdvanceTo(buffer.End);
    }

    [Fact]
    public async Task WriteFrame_FragmentedFrame_FinIsFalse()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x01, 0x02, 0x03 };
        var frame = new WebSocketFrame(false, WebSocketOpcode.Binary, payload);

        WebSocketFrameWriter.WriteFrame(pipe.Writer, in frame);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        var firstByte = buffer.FirstSpan[0];
        firstByte.Should().Be(0x02);

        pipe.Reader.AdvanceTo(buffer.End);
    }

    [Fact]
    public void CreatePingFrame_CreatesCorrectFrame()
    {
        var payload = new byte[] { 0x01, 0x02 };
        var frame = WebSocketFrameWriter.CreatePingFrame(payload);

        frame.Opcode.Should().Be(WebSocketOpcode.Ping);
        frame.Fin.Should().BeTrue();
        frame.Payload.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public void CreatePongFrame_CreatesCorrectFrame()
    {
        var payload = new byte[] { 0x03, 0x04 };
        var frame = WebSocketFrameWriter.CreatePongFrame(payload);

        frame.Opcode.Should().Be(WebSocketOpcode.Pong);
        frame.Fin.Should().BeTrue();
        frame.Payload.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public void CreateCloseFrame_WithCode_WritesCodeCorrectly()
    {
        var frame = WebSocketFrameWriter.CreateCloseFrame(1000);

        frame.Opcode.Should().Be(WebSocketOpcode.Close);
        frame.Fin.Should().BeTrue();
        frame.Payload.Length.Should().Be(2);
        frame.Payload.Span[0].Should().Be(0x03);
        frame.Payload.Span[1].Should().Be(0xE8);
    }

    [Fact]
    public void CreateCloseFrame_WithCodeAndReason_WritesCorrectly()
    {
        var reason = "Going Away";
        var frame = WebSocketFrameWriter.CreateCloseFrame(1001, reason);

        frame.Opcode.Should().Be(WebSocketOpcode.Close);
        frame.Fin.Should().BeTrue();
        frame.Payload.Length.Should().Be(2 + reason.Length);
        
        var decodedReason = System.Text.Encoding.UTF8.GetString(frame.Payload.Span.Slice(2));
        decodedReason.Should().Be(reason);
    }

    [Fact]
    public async Task WriteAndFlushAsync_FlushesData()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x01, 0x02, 0x03 };
        var frame = WebSocketFrameWriter.CreateBinaryFrame(payload);

        await WebSocketFrameWriter.WriteAndFlushAsync(pipe.Writer, frame, CancellationToken.None);

        var readResult = await pipe.Reader.ReadAsync();
        readResult.Buffer.Length.Should().Be(5);
        
        pipe.Reader.AdvanceTo(readResult.Buffer.End);
    }

    [Fact]
    public async Task WriteFrame_MaskedFrame_AppliesMask()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x48, 0x65, 0x6C, 0x6C, 0x6F };
        var maskingKey = new byte[] { 0x37, 0xFA, 0x21, 0x3D };
        var frame = new WebSocketFrame(true, WebSocketOpcode.Text, payload, true, maskingKey);

        WebSocketFrameWriter.WriteFrame(pipe.Writer, in frame);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        var secondByte = buffer.FirstSpan[1];
        secondByte.Should().Be(0x85);

        pipe.Reader.AdvanceTo(buffer.End);
    }
}
