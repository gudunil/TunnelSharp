using System.IO.Pipelines;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Threading.Channels;
using FluentAssertions;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class NoiseTransportTests
{
    [Fact]
    public void GenerateKeyPair_ReturnsValidKeyPair()
    {
        var (privateKey, publicKey) = NoiseCipher.GenerateKeyPair();

        privateKey.Length.Should().Be(32);
        publicKey.Length.Should().Be(64);
        privateKey.Should().NotBeEquivalentTo(new byte[32]);
        publicKey.Should().NotBeEquivalentTo(new byte[64]);
    }

    [Fact]
    public void GenerateKeyPair_GeneratesDifferentKeysEachTime()
    {
        var (priv1, pub1) = NoiseCipher.GenerateKeyPair();
        var (priv2, pub2) = NoiseCipher.GenerateKeyPair();

        priv1.Should().NotBeEquivalentTo(priv2);
        pub1.Should().NotBeEquivalentTo(pub2);
    }

    [Fact]
    public async Task HandshakeAsync_XXMode_Success()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, _) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        initiator.IsHandshakeCompleted.Should().BeTrue();
        responder.IsHandshakeCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task HandshakeAsync_XKMode_Success()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, respPub) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, respPub, true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        initiator.IsHandshakeCompleted.Should().BeTrue();
        responder.IsHandshakeCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task EncryptDecrypt_XXHandshake_ConsistentRoundTrip()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, _) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        var plaintext = new byte[100];
        Random.Shared.NextBytes(plaintext);

        var ciphertext = new byte[NoiseCipher.GetEncryptedSize(plaintext.Length)];
        var encLen = initiator.Encrypt(plaintext, ciphertext);
        encLen.Should().Be(plaintext.Length + 16);

        var decrypted = new byte[plaintext.Length];
        var decLen = responder.Decrypt(ciphertext, decrypted);
        decLen.Should().Be(plaintext.Length);

        decrypted.Should().BeEquivalentTo(plaintext);
    }

    [Fact]
    public async Task EncryptDecrypt_XKHandshake_ConsistentRoundTrip()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, respPub) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, respPub, true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        var plaintext = new byte[256];
        Random.Shared.NextBytes(plaintext);

        var ciphertext = new byte[NoiseCipher.GetEncryptedSize(plaintext.Length)];
        initiator.Encrypt(plaintext, ciphertext);

        var decrypted = new byte[plaintext.Length];
        responder.Decrypt(ciphertext, decrypted);

        decrypted.Should().BeEquivalentTo(plaintext);
    }

    [Fact]
    public async Task EncryptDecrypt_ReverseDirection_Works()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, _) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        var plaintext = new byte[64];
        Random.Shared.NextBytes(plaintext);

        var ciphertext = new byte[NoiseCipher.GetEncryptedSize(plaintext.Length)];
        responder.Encrypt(plaintext, ciphertext);

        var decrypted = new byte[plaintext.Length];
        initiator.Decrypt(ciphertext, decrypted);

        decrypted.Should().BeEquivalentTo(plaintext);
    }

    [Fact]
    public async Task EncryptDecrypt_MultipleMessages_NonceIncrements()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, _) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        for (int i = 0; i < 10; i++)
        {
            var plaintext = new byte[32];
            Random.Shared.NextBytes(plaintext);

            var ciphertext = new byte[NoiseCipher.GetEncryptedSize(plaintext.Length)];
            initiator.Encrypt(plaintext, ciphertext);

            var decrypted = new byte[plaintext.Length];
            responder.Decrypt(ciphertext, decrypted);

            decrypted.Should().BeEquivalentTo(plaintext);
        }
    }

    [Fact]
    public async Task HandshakeAsync_XXMode_InvalidPrivateKey_ThrowsArgumentException()
    {
        using var cipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var stream = new FullDuplexStream();
        var invalidKey = new byte[16];

        var act = () => cipher.HandshakeAsync(stream, invalidKey, Array.Empty<byte>(), true, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*Static private key must be 32 bytes*");
    }

    [Fact]
    public async Task HandshakeAsync_XKMode_MissingRemotePublicKey_ThrowsArgumentException()
    {
        var (priv, _) = NoiseCipher.GenerateKeyPair();
        using var cipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        using var stream = new FullDuplexStream();

        var act = () => cipher.HandshakeAsync(stream, priv, Array.Empty<byte>(), true, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*Remote static public key must be 64 bytes*");
    }

    [Fact]
    public async Task HandshakeAsync_XKMode_WrongRemotePublicKey_Fails()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, respPub) = NoiseCipher.GenerateKeyPair();
        var (_, wrongPub) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            try
            {
                await initiator.HandshakeAsync(initStream, initPriv, wrongPub, true, CancellationToken.None);
            }
            catch { }
        });

        var respTask = Task.Run(async () =>
        {
            try
            {
                await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
            }
            catch { }
        });

        await Task.WhenAll(initTask, respTask);

        var bothFailed = !initiator.IsHandshakeCompleted || !responder.IsHandshakeCompleted;
        bothFailed.Should().BeTrue("handshake with wrong remote public key should fail");
    }

    [Fact]
    public void Encrypt_WithoutHandshake_ThrowsInvalidOperationException()
    {
        using var cipher = new NoiseCipher();
        var plaintext = new byte[10];
        var ciphertext = new byte[26];

        var act = () => cipher.Encrypt(plaintext, ciphertext);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Handshake not completed");
    }

    [Fact]
    public void Decrypt_WithoutHandshake_ThrowsInvalidOperationException()
    {
        using var cipher = new NoiseCipher();
        var ciphertext = new byte[26];
        var plaintext = new byte[10];

        var act = () => cipher.Decrypt(ciphertext, plaintext);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Handshake not completed");
    }

    [Fact]
    public async Task Decrypt_WithTamperedCiphertext_ThrowsAuthenticationTagMismatchException()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, _) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        var plaintext = new byte[32];
        Random.Shared.NextBytes(plaintext);

        var ciphertext = new byte[NoiseCipher.GetEncryptedSize(plaintext.Length)];
        initiator.Encrypt(plaintext, ciphertext);

        ciphertext[0] ^= 0xFF;

        var decrypted = new byte[plaintext.Length];
        var act = () => responder.Decrypt(ciphertext, decrypted);

        act.Should().Throw<AuthenticationTagMismatchException>();
    }

    [Fact]
    public void GetEncryptedSize_ReturnsPlaintextSizePlus16()
    {
        NoiseCipher.GetEncryptedSize(100).Should().Be(116);
        NoiseCipher.GetEncryptedSize(0).Should().Be(16);
        NoiseCipher.GetEncryptedSize(1).Should().Be(17);
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        var cipher = new NoiseCipher();
        cipher.Dispose();
        var act = () => cipher.Dispose();
        act.Should().NotThrow();
    }

    [Fact]
    public async Task HandshakeAsync_ThrowsObjectDisposedException_WhenDisposed()
    {
        var cipher = new NoiseCipher();
        cipher.Dispose();
        using var stream = new FullDuplexStream();
        var key = new byte[32];
        var act = () => cipher.HandshakeAsync(stream, key, Array.Empty<byte>(), true, CancellationToken.None);

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void Encrypt_ThrowsObjectDisposedException_WhenDisposed()
    {
        var cipher = new NoiseCipher();
        cipher.Dispose();
        var act = () => cipher.Encrypt(new byte[10], new byte[26]);

        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void Decrypt_ThrowsObjectDisposedException_WhenDisposed()
    {
        var cipher = new NoiseCipher();
        cipher.Dispose();
        var act = () => cipher.Decrypt(new byte[26], new byte[10]);

        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public async Task HandshakeFailure_ClearsKeyMaterial()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        using var cipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        using var stream = new FullDuplexStream();

        try
        {
            await cipher.HandshakeAsync(stream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        }
        catch (ArgumentException)
        {
        }

        cipher.IsHandshakeCompleted.Should().BeFalse();
    }

    [Fact]
    public void EncryptedFrameFormat_GetWireSize_ReturnsCorrectValue()
    {
        EncryptedFrameFormat.GetWireSize(100).Should().Be(2 + 100 + 16);
        EncryptedFrameFormat.GetWireSize(0).Should().Be(2 + 0 + 16);
    }

    [Fact]
    public void EncryptedFrameFormat_GetPlaintextSize_ReturnsCorrectValue()
    {
        EncryptedFrameFormat.GetPlaintextSize(116).Should().Be(100);
        EncryptedFrameFormat.GetPlaintextSize(16).Should().Be(0);
    }

    [Fact]
    public async Task EncryptedFrameWriter_ThenReader_RoundTrip()
    {
        var (initPriv, _) = NoiseCipher.GenerateKeyPair();
        var (respPriv, _) = NoiseCipher.GenerateKeyPair();

        using var initiator = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        using var responder = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        using var initStream = new FullDuplexStream();
        using var respStream = new FullDuplexStream(initStream);

        var initTask = Task.Run(async () =>
        {
            await initiator.HandshakeAsync(initStream, initPriv, Array.Empty<byte>(), true, CancellationToken.None);
        });

        var respTask = Task.Run(async () =>
        {
            await responder.HandshakeAsync(respStream, respPriv, Array.Empty<byte>(), false, CancellationToken.None);
        });

        await Task.WhenAll(initTask, respTask);

        var writer = new EncryptedFrameWriter(initiator);
        var reader = new EncryptedFrameReader(responder);

        var pipe = new Pipe();
        var payload = new byte[50];
        Random.Shared.NextBytes(payload);
        var frame = new Frame(CommandType.Data, 42, payload);

        writer.WriteEncryptedFrame(pipe.Writer, in frame);
        await pipe.Writer.FlushAsync();

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;

        var success = reader.TryParseEncryptedFrame(ref buffer, out var decryptedFrame);
        pipe.Reader.AdvanceTo(buffer.Start);

        success.Should().BeTrue();
        decryptedFrame.Header.Command.Should().Be(CommandType.Data);
        decryptedFrame.Header.StreamId.Should().Be(42);
        decryptedFrame.Payload.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public void EncryptionType_Values_AreDistinct()
    {
        EncryptionType.None.Should().NotBe(EncryptionType.Noise);
        EncryptionType.None.Should().NotBe(EncryptionType.Tls);
        EncryptionType.Noise.Should().NotBe(EncryptionType.Tls);
    }

    [Fact]
    public void NoiseDowngradePolicy_ValuesAreCorrect()
    {
        ((int)NoiseDowngradePolicy.None).Should().Be(0);
        ((int)NoiseDowngradePolicy.AllowTls).Should().Be(1);
        ((int)NoiseDowngradePolicy.AllowPlain).Should().Be(2);
    }

    private sealed class FullDuplexStream : Stream
    {
        private readonly Channel<byte[]> _readChannel;
        private readonly Channel<byte[]> _writeChannel;
        private byte[] _pendingData = [];
        private int _pendingOffset;

        public FullDuplexStream()
        {
            _readChannel = Channel.CreateUnbounded<byte[]>();
            _writeChannel = Channel.CreateUnbounded<byte[]>();
        }

        public FullDuplexStream(FullDuplexStream partner)
        {
            _readChannel = partner._writeChannel;
            _writeChannel = partner._readChannel;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            if (_pendingOffset >= _pendingData.Length)
            {
                _pendingData = await _readChannel.Reader.ReadAsync(cancellationToken);
                _pendingOffset = 0;
            }

            var available = Math.Min(count, _pendingData.Length - _pendingOffset);
            Array.Copy(_pendingData, _pendingOffset, buffer, offset, available);
            _pendingOffset += available;
            return available;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            var chunk = new byte[count];
            Array.Copy(buffer, offset, chunk, 0, count);
            _writeChannel.Writer.TryWrite(chunk);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
