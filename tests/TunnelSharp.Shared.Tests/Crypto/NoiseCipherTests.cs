using FluentAssertions;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class NoiseCipherTests
{
    [Fact]
    public void Constructor_WithValidPattern_SetsPattern()
    {
        using var cipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        cipher.Pattern.Should().Be("Noise_XX_25519_ChaChaPoly_SHA256");
    }

    [Fact]
    public void Constructor_WithDefaultPattern_SetsXXPattern()
    {
        using var cipher = new NoiseCipher();
        cipher.Pattern.Should().Be("Noise_XX_25519_ChaChaPoly_SHA256");
    }

    [Fact]
    public void Constructor_WithXKPattern_SetsPattern()
    {
        using var cipher = new NoiseCipher("Noise_XK_25519_ChaChaPoly_SHA256");
        cipher.Pattern.Should().Be("Noise_XK_25519_ChaChaPoly_SHA256");
    }

    [Fact]
    public void Constructor_WithInvalidPattern_ThrowsArgumentException()
    {
        var act = () => new NoiseCipher("Noise_Invalid_Pattern");
        act.Should().Throw<ArgumentException>()
            .WithMessage("Unsupported Noise pattern*");
    }

    [Fact]
    public void SupportedPatterns_ContainsExpectedValues()
    {
        NoiseCipher.SupportedPatterns.Should().Contain(
        [
            "Noise_XX_25519_ChaChaPoly_SHA256",
            "Noise_XK_25519_ChaChaPoly_SHA256"
        ]);
    }

    [Fact]
    public void IsHandshakeCompleted_InitiallyFalse()
    {
        using var cipher = new NoiseCipher();
        cipher.IsHandshakeCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task HandshakeAsync_WithInvalidPrivateKey_ThrowsArgumentException()
    {
        using var cipher = new NoiseCipher();
        using var stream = new MemoryStream();
        var invalidKey = new byte[16];
        var act = () => cipher.HandshakeAsync(stream, invalidKey, Array.Empty<byte>(), true, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*Static private key must be 32 bytes*");
    }

    [Fact]
    public void Encrypt_ThrowsInvalidOperationException_WhenNotReady()
    {
        using var cipher = new NoiseCipher();
        var plaintext = new byte[10];
        var ciphertext = new byte[26];
        var act = () => cipher.Encrypt(plaintext, ciphertext);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Handshake not completed");
    }

    [Fact]
    public void Decrypt_ThrowsInvalidOperationException_WhenNotReady()
    {
        using var cipher = new NoiseCipher();
        var ciphertext = new byte[26];
        var plaintext = new byte[10];
        var act = () => cipher.Decrypt(ciphertext, plaintext);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Handshake not completed");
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
        using var stream = new MemoryStream();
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
}
