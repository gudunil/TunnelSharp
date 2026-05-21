using System.Security.Cryptography;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// Noise Protocol 加密器，基于 ECDH (P-256) + HKDF-SHA256 + AES-256-GCM
/// 支持 XX 模式（3 次握手，双向认证）和 XK 模式（2 次握手，客户端已知服务端公钥）
/// </summary>
public sealed class NoiseCipher : IDisposable
{
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int PublicKeySize = 64;
    private const int LengthPrefixSize = 2;
    private const ulong MaxNonce = ulong.MaxValue - 1;

    private bool _handshakeCompleted;
    private bool _disposed;
    private bool _isInitiator;

    private byte[]? _encKey;
    private byte[]? _decKey;
    private ulong _encNonce;
    private ulong _decNonce;
    private AesGcm? _encAesGcm;
    private AesGcm? _decAesGcm;

    /// <summary>
    /// 支持的 Noise 模式
    /// </summary>
    public static readonly string[] SupportedPatterns =
    [
        "Noise_XX_25519_ChaChaPoly_SHA256",
        "Noise_XK_25519_ChaChaPoly_SHA256"
    ];

    /// <summary>
    /// 当前使用的 Noise 模式
    /// </summary>
    public string Pattern { get; }

    /// <summary>
    /// 握手是否已完成
    /// </summary>
    public bool IsHandshakeCompleted => Volatile.Read(ref _handshakeCompleted);

    /// <summary>
    /// 创建 Noise 加密器
    /// </summary>
    /// <param name="pattern">Noise 模式，默认 Noise_XX_25519_ChaChaPoly_SHA256</param>
    /// <exception cref="ArgumentException">不支持的模式</exception>
    public NoiseCipher(string pattern = "Noise_XX_25519_ChaChaPoly_SHA256")
    {
        if (!SupportedPatterns.Contains(pattern))
            throw new ArgumentException($"Unsupported Noise pattern: {pattern}", nameof(pattern));
        Pattern = pattern;
    }

    /// <summary>
    /// 生成静态密钥对，返回 (私钥, 公钥)
    /// 私钥: 32 字节原始 D 值；公钥: 64 字节原始 EC 点 (X + Y)
    /// </summary>
    /// <returns>元组 (私钥, 公钥)</returns>
    public static (byte[] PrivateKey, byte[] PublicKey) GenerateKeyPair()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var parameters = ecdh.ExportParameters(true);
        var publicKey = new byte[PublicKeySize];
        parameters.Q.X!.CopyTo(publicKey.AsSpan(0, KeySize));
        parameters.Q.Y!.CopyTo(publicKey.AsSpan(KeySize, KeySize));
        var privateKey = parameters.D!;
        return (privateKey, publicKey);
    }

    /// <summary>
    /// 执行 Noise 握手
    /// </summary>
    /// <param name="stream">通信流</param>
    /// <param name="staticPrivateKey">本地静态私钥（32 字节）</param>
    /// <param name="remoteStaticPublicKey">远端静态公钥（64 字节），XK 模式下必须提供</param>
    /// <param name="isInitiator">是否为发起方</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ArgumentException">密钥格式无效</exception>
    /// <exception cref="InvalidOperationException">握手失败</exception>
    public async Task HandshakeAsync(
        Stream stream,
        byte[] staticPrivateKey,
        byte[] remoteStaticPublicKey,
        bool isInitiator,
        CancellationToken ct)
    {
        ThrowIfDisposed();

        if (staticPrivateKey.Length != KeySize)
            throw new ArgumentException($"Static private key must be {KeySize} bytes", nameof(staticPrivateKey));

        _isInitiator = isInitiator;

        try
        {
            if (Pattern == "Noise_XX_25519_ChaChaPoly_SHA256")
                await HandshakeXxAsync(stream, staticPrivateKey, isInitiator, ct);
            else
                await HandshakeXkAsync(stream, staticPrivateKey, remoteStaticPublicKey, isInitiator, ct);
        }
        catch (Exception)
        {
            ClearKeyMaterial();
            throw;
        }
    }

    private async Task HandshakeXxAsync(Stream stream, byte[] staticPrivateKey, bool isInitiator, CancellationToken ct)
    {
        using var localStatic = ImportPrivateKey(staticPrivateKey);
        using var localEphemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var localEphemeralPub = ExportPublicKey(localEphemeral);

        if (isInitiator)
        {
            await WriteMessageAsync(stream, localEphemeralPub, ct);

            var msg2 = await ReadMessageAsync(stream, ct);
            if (msg2.Length < PublicKeySize)
                throw new InvalidOperationException("XX handshake message 2 too short");

            var remoteEphemeralPub = msg2.AsSpan(0, PublicKeySize);
            using var remoteEphemeral = ImportPublicKey(remoteEphemeralPub);

            var dhEe = Dh(localEphemeral, remoteEphemeral);
            var ck1 = HkdfExpand(HkdfExtract(dhEe), 32, "tunnelsharp-xx-ee"u8);

            var encryptedStaticPart = msg2.AsSpan(PublicKeySize);
            var remoteStaticPub = DecryptRaw(encryptedStaticPart, ck1, 0);
            if (remoteStaticPub.Length != PublicKeySize)
                throw new InvalidOperationException("Invalid remote static key size");

            using var remoteStatic = ImportPublicKey(remoteStaticPub);
            var dhEs = Dh(localEphemeral, remoteStatic);
            var ck2 = HkdfExpand(HkdfExtract(dhEs, ck1), 32, "tunnelsharp-xx-es"u8);

            var localStaticPub = ExportPublicKey(localStatic);
            var encryptedLocalStatic = EncryptRaw(localStaticPub, ck2, 0);
            await WriteMessageAsync(stream, encryptedLocalStatic, ct);

            var dhSe = Dh(localStatic, remoteEphemeral);
            var ck3 = HkdfExpand(HkdfExtract(dhSe, ck2), 64, "tunnelsharp-xx-se"u8);

            DeriveSessionKeys(ck3);
        }
        else
        {
            var msg1 = await ReadMessageAsync(stream, ct);
            if (msg1.Length != PublicKeySize)
                throw new InvalidOperationException("XX handshake message 1 must be exactly 64 bytes");

            var remoteEphemeralPub = msg1.AsSpan(0, PublicKeySize);
            using var remoteEphemeral = ImportPublicKey(remoteEphemeralPub);

            var dhEe = Dh(localEphemeral, remoteEphemeral);
            var ck1 = HkdfExpand(HkdfExtract(dhEe), 32, "tunnelsharp-xx-ee"u8);

            var localStaticPub = ExportPublicKey(localStatic);
            var encryptedLocalStatic = EncryptRaw(localStaticPub, ck1, 0);
            var msg2 = new byte[PublicKeySize + encryptedLocalStatic.Length];
            localEphemeralPub.CopyTo(msg2.AsSpan(0, PublicKeySize));
            encryptedLocalStatic.CopyTo(msg2.AsSpan(PublicKeySize));
            await WriteMessageAsync(stream, msg2, ct);

            var dhEs = Dh(localStatic, remoteEphemeral);
            var ck2 = HkdfExpand(HkdfExtract(dhEs, ck1), 32, "tunnelsharp-xx-es"u8);

            var msg3 = await ReadMessageAsync(stream, ct);
            var remoteStaticPub = DecryptRaw(msg3, ck2, 0);
            if (remoteStaticPub.Length != PublicKeySize)
                throw new InvalidOperationException("Invalid remote static key size");

            using var remoteStatic = ImportPublicKey(remoteStaticPub);
            var dhSe = Dh(localEphemeral, remoteStatic);
            var ck3 = HkdfExpand(HkdfExtract(dhSe, ck2), 64, "tunnelsharp-xx-se"u8);

            DeriveSessionKeys(ck3);
        }

        Volatile.Write(ref _handshakeCompleted, true);
    }

    private async Task HandshakeXkAsync(Stream stream, byte[] staticPrivateKey, byte[] remoteStaticPublicKey, bool isInitiator, CancellationToken ct)
    {
        using var localStatic = ImportPrivateKey(staticPrivateKey);
        using var localEphemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var localEphemeralPub = ExportPublicKey(localEphemeral);

        if (isInitiator)
        {
            if (remoteStaticPublicKey.Length != PublicKeySize)
                throw new ArgumentException($"Remote static public key must be {PublicKeySize} bytes for XK mode", nameof(remoteStaticPublicKey));

            using var remoteStatic = ImportPublicKey(remoteStaticPublicKey);
            var dhEs = Dh(localEphemeral, remoteStatic);
            var ck1 = HkdfExpand(HkdfExtract(dhEs), 32, "tunnelsharp-xk-es"u8);

            await WriteMessageAsync(stream, localEphemeralPub, ct);

            var msg2 = await ReadMessageAsync(stream, ct);
            if (msg2.Length < PublicKeySize)
                throw new InvalidOperationException("XK handshake message 2 too short");

            var remoteEphemeralPub = msg2.AsSpan(0, PublicKeySize);
            using var remoteEphemeral = ImportPublicKey(remoteEphemeralPub);

            var dhEe = Dh(localEphemeral, remoteEphemeral);
            var ck2 = HkdfExpand(HkdfExtract(dhEe, ck1), 32, "tunnelsharp-xk-ee"u8);

            var encryptedStaticPart = msg2.AsSpan(PublicKeySize);
            var remoteStaticPubReceived = DecryptRaw(encryptedStaticPart, ck2, 0);

            if (!CryptographicOperations.FixedTimeEquals(remoteStaticPublicKey, remoteStaticPubReceived))
                throw new InvalidOperationException("XK handshake: remote static key mismatch");

            var sessionKey = HkdfExpand(ck2, 64, "tunnelsharp-xk-session"u8);
            DeriveSessionKeys(sessionKey);
        }
        else
        {
            var msg1 = await ReadMessageAsync(stream, ct);
            if (msg1.Length != PublicKeySize)
                throw new InvalidOperationException("XK handshake message 1 must be exactly 64 bytes");

            var remoteEphemeralPub = msg1.AsSpan(0, PublicKeySize);
            using var remoteEphemeral = ImportPublicKey(remoteEphemeralPub);

            var dhEs = Dh(localStatic, remoteEphemeral);
            var ck1 = HkdfExpand(HkdfExtract(dhEs), 32, "tunnelsharp-xk-es"u8);

            var dhEe = Dh(localEphemeral, remoteEphemeral);
            var ck2 = HkdfExpand(HkdfExtract(dhEe, ck1), 32, "tunnelsharp-xk-ee"u8);

            var localStaticPub = ExportPublicKey(localStatic);
            var encryptedLocalStatic = EncryptRaw(localStaticPub, ck2, 0);
            var msg2 = new byte[PublicKeySize + encryptedLocalStatic.Length];
            localEphemeralPub.CopyTo(msg2.AsSpan(0, PublicKeySize));
            encryptedLocalStatic.CopyTo(msg2.AsSpan(PublicKeySize));
            await WriteMessageAsync(stream, msg2, ct);

            var sessionKey = HkdfExpand(ck2, 64, "tunnelsharp-xk-session"u8);
            DeriveSessionKeys(sessionKey);
        }

        Volatile.Write(ref _handshakeCompleted, true);
    }

    /// <summary>
    /// 加密数据
    /// </summary>
    /// <param name="plaintext">明文</param>
    /// <param name="ciphertext">密文输出缓冲区，长度至少为 plaintext.Length + 16</param>
    /// <returns>写入的密文长度（含 16 字节认证标签）</returns>
    /// <exception cref="InvalidOperationException">握手未完成</exception>
    /// <exception cref="ObjectDisposedException">对象已释放</exception>
    public int Encrypt(ReadOnlySpan<byte> plaintext, Span<byte> ciphertext)
    {
        ThrowIfDisposed();
        ThrowIfNotReady();

        if (ciphertext.Length < plaintext.Length + TagSize)
            throw new ArgumentException($"Ciphertext buffer must be at least {plaintext.Length + TagSize} bytes", nameof(ciphertext));

        var nonce = new byte[NonceSize];
        var nonceCounter = Interlocked.Increment(ref _encNonce) - 1;
        if (nonceCounter > MaxNonce)
            throw new InvalidOperationException("Encryption nonce overflow");
        BitConverter.TryWriteBytes(nonce.AsSpan(4, 8), nonceCounter);
        if (!BitConverter.IsLittleEndian)
            nonce.AsSpan(4, 8).Reverse();

        _encAesGcm!.Encrypt(nonce, plaintext, ciphertext.Slice(0, plaintext.Length), ciphertext.Slice(plaintext.Length, TagSize));
        CryptographicOperations.ZeroMemory(nonce);

        return plaintext.Length + TagSize;
    }

    /// <summary>
    /// 解密数据
    /// </summary>
    /// <param name="ciphertext">密文（含 16 字节认证标签）</param>
    /// <param name="plaintext">明文输出缓冲区，长度至少为 ciphertext.Length - 16</param>
    /// <returns>写入的明文长度</returns>
    /// <exception cref="InvalidOperationException">握手未完成</exception>
    /// <exception cref="AuthenticationTagMismatchException">认证标签验证失败</exception>
    /// <exception cref="ObjectDisposedException">对象已释放</exception>
    public int Decrypt(ReadOnlySpan<byte> ciphertext, Span<byte> plaintext)
    {
        ThrowIfDisposed();
        ThrowIfNotReady();

        if (ciphertext.Length < TagSize)
            throw new ArgumentException($"Ciphertext must be at least {TagSize} bytes", nameof(ciphertext));

        var plaintextLen = ciphertext.Length - TagSize;
        if (plaintext.Length < plaintextLen)
            throw new ArgumentException($"Plaintext buffer must be at least {plaintextLen} bytes", nameof(plaintext));

        var nonce = new byte[NonceSize];
        var nonceCounter = Interlocked.Increment(ref _decNonce) - 1;
        if (nonceCounter > MaxNonce)
            throw new InvalidOperationException("Decryption nonce overflow");
        BitConverter.TryWriteBytes(nonce.AsSpan(4, 8), nonceCounter);
        if (!BitConverter.IsLittleEndian)
            nonce.AsSpan(4, 8).Reverse();

        _decAesGcm!.Decrypt(nonce, ciphertext.Slice(0, plaintextLen), ciphertext.Slice(plaintextLen, TagSize), plaintext.Slice(0, plaintextLen));
        CryptographicOperations.ZeroMemory(nonce);

        return plaintextLen;
    }

    /// <summary>
    /// 获取加密后的数据大小（含 16 字节认证标签）
    /// </summary>
    /// <param name="plaintextSize">明文大小</param>
    /// <returns>密文大小</returns>
    public static int GetEncryptedSize(int plaintextSize) => plaintextSize + TagSize;

    private void DeriveSessionKeys(byte[] keyMaterial)
    {
        _encKey = new byte[KeySize];
        _decKey = new byte[KeySize];

        if (_isInitiator)
        {
            keyMaterial.AsSpan(0, KeySize).CopyTo(_encKey);
            keyMaterial.AsSpan(KeySize, KeySize).CopyTo(_decKey);
        }
        else
        {
            keyMaterial.AsSpan(KeySize, KeySize).CopyTo(_encKey);
            keyMaterial.AsSpan(0, KeySize).CopyTo(_decKey);
        }

        _encAesGcm = new AesGcm(_encKey, TagSize);
        _decAesGcm = new AesGcm(_decKey, TagSize);
    }

    private static byte[] ExportPublicKey(ECDiffieHellman ecdh)
    {
        var parameters = ecdh.ExportParameters(false);
        var pubKey = new byte[PublicKeySize];
        parameters.Q.X!.CopyTo(pubKey.AsSpan(0, KeySize));
        parameters.Q.Y!.CopyTo(pubKey.AsSpan(KeySize, KeySize));
        return pubKey;
    }

    private static ECDiffieHellman ImportPrivateKey(ReadOnlySpan<byte> privateKey)
    {
        var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var parameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = privateKey.ToArray(),
            Q = new ECPoint()
        };
        ecdh.ImportParameters(parameters);
        return ecdh;
    }

    private static ECDiffieHellman ImportPublicKey(ReadOnlySpan<byte> publicKey)
    {
        if (publicKey.Length != PublicKeySize)
            throw new ArgumentException($"Public key must be {PublicKeySize} bytes", nameof(publicKey));

        var ecdh = ECDiffieHellman.Create();
        var x = new byte[KeySize];
        var y = new byte[KeySize];
        publicKey.Slice(0, KeySize).CopyTo(x);
        publicKey.Slice(KeySize, KeySize).CopyTo(y);
        var parameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = x, Y = y }
        };
        ecdh.ImportParameters(parameters);
        return ecdh;
    }

    private static byte[] Dh(ECDiffieHellman localKey, ECDiffieHellman remoteKey)
    {
        return localKey.DeriveKeyFromHash(remoteKey.PublicKey, HashAlgorithmName.SHA256);
    }

    private static byte[] HkdfExtract(ReadOnlySpan<byte> ikm, ReadOnlySpan<byte> salt = default)
    {
        byte[] saltBytes = salt.IsEmpty ? new byte[KeySize] : salt.ToArray();
        return HKDF.Extract(HashAlgorithmName.SHA256, ikm.ToArray(), saltBytes);
    }

    private static byte[] HkdfExpand(ReadOnlySpan<byte> prk, int outputLength, ReadOnlySpan<byte> info = default)
    {
        return HKDF.Expand(HashAlgorithmName.SHA256, prk.ToArray(), outputLength, info.IsEmpty ? null : info.ToArray());
    }

    private static byte[] EncryptRaw(ReadOnlySpan<byte> plaintext, byte[] key, ulong nonceCounter)
    {
        var nonce = new byte[NonceSize];
        BitConverter.TryWriteBytes(nonce.AsSpan(4, 8), nonceCounter);
        if (!BitConverter.IsLittleEndian)
            nonce.AsSpan(4, 8).Reverse();

        var ciphertext = new byte[plaintext.Length + TagSize];
        using var aesGcm = new AesGcm(key, TagSize);
        aesGcm.Encrypt(nonce, plaintext, ciphertext.AsSpan(0, plaintext.Length), ciphertext.AsSpan(plaintext.Length, TagSize));
        CryptographicOperations.ZeroMemory(nonce);
        return ciphertext;
    }

    private static byte[] DecryptRaw(ReadOnlySpan<byte> ciphertext, byte[] key, ulong nonceCounter)
    {
        if (ciphertext.Length < TagSize)
            throw new InvalidOperationException("Ciphertext too short to decrypt");

        var plaintextLen = ciphertext.Length - TagSize;
        var nonce = new byte[NonceSize];
        BitConverter.TryWriteBytes(nonce.AsSpan(4, 8), nonceCounter);
        if (!BitConverter.IsLittleEndian)
            nonce.AsSpan(4, 8).Reverse();

        var plaintext = new byte[plaintextLen];
        using var aesGcm = new AesGcm(key, TagSize);
        aesGcm.Decrypt(nonce, ciphertext.Slice(0, plaintextLen), ciphertext.Slice(plaintextLen, TagSize), plaintext);
        CryptographicOperations.ZeroMemory(nonce);
        return plaintext;
    }

    private static async Task WriteMessageAsync(Stream stream, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var lengthBuffer = new byte[LengthPrefixSize];
        var len = (ushort)data.Length;
        lengthBuffer[0] = (byte)(len >> 8);
        lengthBuffer[1] = (byte)(len & 0xFF);
        await stream.WriteAsync(lengthBuffer, ct);
        await stream.WriteAsync(data, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<byte[]> ReadMessageAsync(Stream stream, CancellationToken ct)
    {
        var lengthBuffer = new byte[LengthPrefixSize];
        await ReadExactAsync(stream, lengthBuffer, ct);
        var len = (ushort)((lengthBuffer[0] << 8) | lengthBuffer[1]);
        if (len == 0)
            throw new InvalidOperationException("Received empty handshake message");

        var buffer = new byte[len];
        await ReadExactAsync(stream, buffer, ct);
        return buffer;
    }

    private static async Task ReadExactAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.Slice(totalRead), ct);
            if (read == 0)
                throw new InvalidOperationException("Connection closed during handshake");
            totalRead += read;
        }
    }

    private void ClearKeyMaterial()
    {
        if (_encKey != null)
            CryptographicOperations.ZeroMemory(_encKey);
        if (_decKey != null)
            CryptographicOperations.ZeroMemory(_decKey);
        _encKey = null;
        _decKey = null;
        _encAesGcm?.Dispose();
        _decAesGcm?.Dispose();
        _encAesGcm = null;
        _decAesGcm = null;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private void ThrowIfNotReady()
    {
        if (!_handshakeCompleted)
            throw new InvalidOperationException("Handshake not completed");
    }

    /// <summary>
    /// 释放资源，安全清除所有密钥材料
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearKeyMaterial();
    }
}
