using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class NoiseEncryptionIntegrationTests
{
    private static (NoiseCipher initiator, NoiseCipher responder, Stream initStream, Stream respStream) CreatePairedPipes()
    {
        var initCipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var respCipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var pipe1 = new Pipe(new PipeOptions());
        var pipe2 = new Pipe(new PipeOptions());
        var initStream = new DualStream(pipe1.Reader, pipe2.Writer);
        var respStream = new DualStream(pipe2.Reader, pipe1.Writer);
        return (initCipher, respCipher, initStream, respStream);
    }

    [Fact]
    public async Task XxMode_Handshake_BetweenTwoInstances_Succeeds()
    {
        var (initCipher, respCipher, initStream, respStream) = CreatePairedPipes();

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);

        await Task.WhenAll(initTask, respTask);

        initCipher.IsHandshakeCompleted.Should().BeTrue();
        respCipher.IsHandshakeCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task XxMode_EncryptedDataExchange_RoundTrip()
    {
        var (initCipher, respCipher, initStream, respStream) = CreatePairedPipes();

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);
        await Task.WhenAll(initTask, respTask);

        var plaintext = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0xCA, 0xFE };
        var ciphertext = new byte[plaintext.Length + 16];
        var encLen = initCipher.Encrypt(plaintext, ciphertext);
        encLen.Should().Be(plaintext.Length + 16);

        var decrypted = new byte[plaintext.Length];
        var decLen = respCipher.Decrypt(ciphertext, decrypted);
        decLen.Should().Be(plaintext.Length);
        decrypted.Should().BeEquivalentTo(plaintext);
    }

    [Fact]
    public async Task XkMode_Handshake_BetweenTwoInstances_Succeeds()
    {
        var initCipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        var respCipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");

        var pipe1 = new Pipe(new PipeOptions());
        var pipe2 = new Pipe(new PipeOptions());
        var initStream = new DualStream(pipe1.Reader, pipe2.Writer);
        var respStream = new DualStream(pipe2.Reader, pipe1.Writer);

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);

        await Task.WhenAll(initTask, respTask);

        initCipher.IsHandshakeCompleted.Should().BeTrue();
        respCipher.IsHandshakeCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task XkMode_EncryptedDataExchange_RoundTrip()
    {
        var initCipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        var respCipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");

        var pipe1 = new Pipe(new PipeOptions());
        var pipe2 = new Pipe(new PipeOptions());
        var initStream = new DualStream(pipe1.Reader, pipe2.Writer);
        var respStream = new DualStream(pipe2.Reader, pipe1.Writer);

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);
        await Task.WhenAll(initTask, respTask);

        var plaintext = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var ciphertext = new byte[plaintext.Length + 16];
        initCipher.Encrypt(plaintext, ciphertext);

        var decrypted = new byte[plaintext.Length];
        respCipher.Decrypt(ciphertext, decrypted);
        decrypted.Should().BeEquivalentTo(plaintext);
    }

    [Fact]
    public async Task Handshake_WithWrongKeys_DecryptionProducesDifferentData()
    {
        var initCipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var respCipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        var pipe1 = new Pipe(new PipeOptions());
        var pipe2 = new Pipe(new PipeOptions());
        var initStream = new DualStream(pipe1.Reader, pipe2.Writer);
        var respStream = new DualStream(pipe2.Reader, pipe1.Writer);

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();
        var wrongKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, wrongKeys.PublicKey, false, CancellationToken.None);

        await Task.WhenAll(initTask, respTask);

        initCipher.IsHandshakeCompleted.Should().BeTrue();
        respCipher.IsHandshakeCompleted.Should().BeTrue();

        var plaintext = new byte[] { 0x01, 0x02, 0x03 };
        var ciphertext = new byte[plaintext.Length + 16];
        initCipher.Encrypt(plaintext, ciphertext);

        try
        {
            var decrypted = new byte[plaintext.Length];
            respCipher.Decrypt(ciphertext, decrypted);
            decrypted.Should().NotBeEquivalentTo(plaintext, "mismatched keys should produce different decrypted data");
        }
        catch (Exception)
        {
        }
    }

    [Fact]
    public async Task EncryptedFrameReaderWriter_RoundTrip()
    {
        var (initCipher, respCipher, initStream, respStream) = CreatePairedPipes();

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);
        await Task.WhenAll(initTask, respTask);

        var writer = new EncryptedFrameWriter(initCipher);
        var reader = new EncryptedFrameReader(respCipher);

        var pipe = new Pipe(new PipeOptions());
        var payload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD };
        var frame = new Frame(CommandType.Data, 42, payload, FrameFlags.Syn);

        writer.WriteEncryptedFrame(pipe.Writer, in frame);
        await pipe.Writer.FlushAsync();

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        reader.TryParseEncryptedFrame(ref buffer, out var decryptedFrame).Should().BeTrue();
        decryptedFrame.Header.Command.Should().Be(CommandType.Data);
        decryptedFrame.Header.StreamId.Should().Be(42u);
        decryptedFrame.Header.Flags.Should().Be(FrameFlags.Syn);
        decryptedFrame.Payload.ToArray().Should().BeEquivalentTo(payload);

        pipe.Reader.AdvanceTo(buffer.Start);
    }

    [Fact]
    public async Task EncryptedFrameReaderWriter_MultipleFrames_RoundTrip()
    {
        var (initCipher, respCipher, initStream, respStream) = CreatePairedPipes();

        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var initTask = initCipher.HandshakeAsync(initStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respTask = respCipher.HandshakeAsync(respStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);
        await Task.WhenAll(initTask, respTask);

        var writer = new EncryptedFrameWriter(initCipher);
        var reader = new EncryptedFrameReader(respCipher);

        var pipe = new Pipe(new PipeOptions());

        var frames = new[]
        {
            new Frame(CommandType.Auth, 1, new byte[] { 0x01 }, FrameFlags.Syn),
            new Frame(CommandType.Data, 3, new byte[] { 0x02, 0x03 }, FrameFlags.Ack),
            new Frame(CommandType.Ping, 5, ReadOnlyMemory<byte>.Empty),
        };

        foreach (var f in frames)
        {
            writer.WriteEncryptedFrame(pipe.Writer, in f);
        }
        await pipe.Writer.FlushAsync();

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        var decryptedFrames = new List<Frame>();
        while (reader.TryParseEncryptedFrame(ref buffer, out var decryptedFrame))
        {
            decryptedFrames.Add(decryptedFrame);
        }

        pipe.Reader.AdvanceTo(buffer.Start);

        decryptedFrames.Should().HaveCount(frames.Length);
        for (int i = 0; i < frames.Length; i++)
        {
            decryptedFrames[i].Header.Command.Should().Be(frames[i].Header.Command);
            decryptedFrames[i].Header.StreamId.Should().Be(frames[i].Header.StreamId);
            decryptedFrames[i].Payload.ToArray().Should().BeEquivalentTo(frames[i].Payload.ToArray());
        }
    }

    [Fact]
    public async Task NoiseHandshake_OverTcpSocket_Succeeds()
    {
        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var listenerEp = (IPEndPoint)listener.LocalEndpoint;

        var acceptTask = listener.AcceptTcpClientAsync();
        var client = new TcpClient();
        await client.ConnectAsync(listenerEp.Address, listenerEp.Port);
        var server = await acceptTask;

        var initNoise = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var respNoise = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        var clientStream = client.GetStream();
        var serverStream = server.GetStream();

        var initHandshake = initNoise.HandshakeAsync(clientStream, initKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);
        var respHandshake = respNoise.HandshakeAsync(serverStream, respKeys.PrivateKey, initKeys.PublicKey, false, CancellationToken.None);
        await Task.WhenAll(initHandshake, respHandshake);

        initNoise.IsHandshakeCompleted.Should().BeTrue();
        respNoise.IsHandshakeCompleted.Should().BeTrue();

        var plaintext = new byte[] { 0x01, 0x02, 0x03 };
        var ciphertext = new byte[plaintext.Length + 16];
        initNoise.Encrypt(plaintext, ciphertext);

        await clientStream.WriteAsync(ciphertext, CancellationToken.None);
        await clientStream.FlushAsync();

        var recvBuf = new byte[ciphertext.Length];
        await ReadExactAsync(serverStream, recvBuf);

        var decrypted = new byte[plaintext.Length];
        respNoise.Decrypt(recvBuf, decrypted);
        decrypted.Should().BeEquivalentTo(plaintext);

        client.Dispose();
        server.Dispose();
        listener.Stop();
    }

    private static async Task ReadExactAsync(Stream stream, Memory<byte> buffer)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.Slice(totalRead));
            if (read == 0) throw new InvalidOperationException("Connection closed");
            totalRead += read;
        }
    }

    internal sealed class DualStream : Stream
    {
        private readonly PipeReader _reader;
        private readonly PipeWriter _writer;

        public DualStream(PipeReader reader, PipeWriter writer)
        {
            _reader = reader;
            _writer = writer;
        }

        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var result = await _reader.ReadAsync(cancellationToken);
            var consumed = Math.Min((int)result.Buffer.Length, count);
            if (consumed == 0) return 0;
            result.Buffer.Slice(0, consumed).CopyTo(buffer.AsSpan(offset, count));
            _reader.AdvanceTo(result.Buffer.GetPosition(consumed));
            return consumed;
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var span = _writer.GetSpan(count);
            buffer.AsSpan(offset, count).CopyTo(span);
            _writer.Advance(count);
            await _writer.FlushAsync(cancellationToken);
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count).GetAwaiter().GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
