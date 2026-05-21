using System.Buffers;
using System.IO.Pipelines;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// 加密帧格式常量定义
/// 线路格式: [2-byte length (big-endian)][N-byte ciphertext][16-byte MAC]
/// </summary>
public static class EncryptedFrameFormat
{
    /// <summary>长度前缀字节数（2 字节，大端序）</summary>
    public const int LengthPrefixSize = 2;

    /// <summary>认证标签字节数（AES-256-GCM 16 字节）</summary>
    public const int MacSize = 16;

    /// <summary>最大密文长度（64KB - 1）</summary>
    public const int MaxCiphertextLength = 65535;

    /// <summary>
    /// 计算加密帧的总线路大小
    /// </summary>
    /// <param name="plaintextSize">明文大小</param>
    /// <returns>线路字节总数</returns>
    public static int GetWireSize(int plaintextSize) => LengthPrefixSize + plaintextSize + MacSize;

    /// <summary>
    /// 计算给定密文长度对应的明文长度
    /// </summary>
    /// <param name="ciphertextLength">密文长度</param>
    /// <returns>明文长度</returns>
    public static int GetPlaintextSize(int ciphertextLength) => ciphertextLength - MacSize;
}

/// <summary>
/// 加密帧读取器，从 PipeReader 中读取并解密帧
/// 线路格式: [2-byte length][N-byte ciphertext][16-byte MAC]
/// </summary>
public sealed class EncryptedFrameReader
{
    private readonly NoiseCipher _cipher;

    /// <summary>
    /// 创建加密帧读取器
    /// </summary>
    /// <param name="cipher">已完成握手的 Noise 加密器</param>
    /// <exception cref="ArgumentNullException">cipher 为 null</exception>
    /// <exception cref="InvalidOperationException">握手未完成</exception>
    public EncryptedFrameReader(NoiseCipher cipher)
    {
        ArgumentNullException.ThrowIfNull(cipher);
        if (!cipher.IsHandshakeCompleted)
            throw new InvalidOperationException("NoiseCipher handshake must be completed before reading encrypted frames");
        _cipher = cipher;
    }

    /// <summary>
    /// 尝试从缓冲区解析并解密一个完整的加密帧
    /// </summary>
    /// <param name="buffer">输入缓冲区，解析成功后会向前推进</param>
    /// <param name="frame">解密后的帧</param>
    /// <returns>是否成功解析</returns>
    public bool TryParseEncryptedFrame(ref ReadOnlySequence<byte> buffer, out Frame frame)
    {
        frame = default;

        if (buffer.Length < EncryptedFrameFormat.LengthPrefixSize)
            return false;

        ushort ciphertextLength;
        byte[]? rentedLength = null;

        var firstSpan = buffer.FirstSpan;
        if (firstSpan.Length >= EncryptedFrameFormat.LengthPrefixSize)
        {
            ciphertextLength = (ushort)((firstSpan[0] << 8) | firstSpan[1]);
        }
        else
        {
            rentedLength = ArrayPool<byte>.Shared.Rent(EncryptedFrameFormat.LengthPrefixSize);
            buffer.Slice(0, EncryptedFrameFormat.LengthPrefixSize).CopyTo(rentedLength.AsSpan(0, EncryptedFrameFormat.LengthPrefixSize));
            ciphertextLength = (ushort)((rentedLength[0] << 8) | rentedLength[1]);
        }

        var totalWireSize = EncryptedFrameFormat.LengthPrefixSize + ciphertextLength + EncryptedFrameFormat.MacSize;
        if (buffer.Length < totalWireSize)
        {
            if (rentedLength is not null)
                ArrayPool<byte>.Shared.Return(rentedLength);
            return false;
        }

        var encryptedPayload = buffer.Slice(EncryptedFrameFormat.LengthPrefixSize, ciphertextLength + EncryptedFrameFormat.MacSize);
        byte[] encryptedBytes;
        if (encryptedPayload.IsSingleSegment)
        {
            encryptedBytes = encryptedPayload.First.ToArray();
        }
        else
        {
            encryptedBytes = ArrayPool<byte>.Shared.Rent(ciphertextLength + EncryptedFrameFormat.MacSize);
            encryptedPayload.CopyTo(encryptedBytes.AsSpan(0, ciphertextLength + EncryptedFrameFormat.MacSize));
        }

        var plaintextLen = ciphertextLength;
        var plaintext = new byte[plaintextLen];
        _cipher.Decrypt(encryptedBytes.AsSpan(0, ciphertextLength + EncryptedFrameFormat.MacSize), plaintext);

        if (encryptedBytes.Length != ciphertextLength + EncryptedFrameFormat.MacSize)
            ArrayPool<byte>.Shared.Return(encryptedBytes);
        if (rentedLength is not null)
            ArrayPool<byte>.Shared.Return(rentedLength);

        var plaintextSequence = new ReadOnlySequence<byte>(plaintext);
        if (!FrameReader.TryParseFrame(ref plaintextSequence, out frame))
            return false;

        buffer = buffer.Slice(totalWireSize);
        return true;
    }

    /// <summary>
    /// 从 PipeReader 异步读取并解密帧
    /// </summary>
    /// <param name="reader">PipeReader 实例</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解密后的帧，或 null 表示流结束</returns>
    public async ValueTask<Frame?> ReadEncryptedFrameAsync(PipeReader reader, CancellationToken ct)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            var buffer = result.Buffer;

            if (TryParseEncryptedFrame(ref buffer, out var frame))
            {
                reader.AdvanceTo(buffer.Start);
                return frame;
            }

            if (result.IsCompleted)
            {
                reader.AdvanceTo(buffer.Start, buffer.End);
                return null;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }
}

/// <summary>
/// 加密帧写入器，将帧加密后写入 PipeWriter
/// 线路格式: [2-byte length][N-byte ciphertext][16-byte MAC]
/// </summary>
public sealed class EncryptedFrameWriter
{
    private readonly NoiseCipher _cipher;

    /// <summary>
    /// 创建加密帧写入器
    /// </summary>
    /// <param name="cipher">已完成握手的 Noise 加密器</param>
    /// <exception cref="ArgumentNullException">cipher 为 null</exception>
    /// <exception cref="InvalidOperationException">握手未完成</exception>
    public EncryptedFrameWriter(NoiseCipher cipher)
    {
        ArgumentNullException.ThrowIfNull(cipher);
        if (!cipher.IsHandshakeCompleted)
            throw new InvalidOperationException("NoiseCipher handshake must be completed before writing encrypted frames");
        _cipher = cipher;
    }

    /// <summary>
    /// 将帧加密后写入 PipeWriter（不刷新）
    /// </summary>
    /// <param name="writer">PipeWriter 实例</param>
    /// <param name="frame">要写入的帧</param>
    public void WriteEncryptedFrame(PipeWriter writer, in Frame frame)
    {
        var plaintextSize = frame.TotalSize;
        var ciphertextSize = NoiseCipher.GetEncryptedSize(plaintextSize);
        var wireSize = EncryptedFrameFormat.LengthPrefixSize + ciphertextSize;

        var wireSpan = writer.GetSpan(wireSize);

        wireSpan[0] = (byte)((plaintextSize >> 8) & 0xFF);
        wireSpan[1] = (byte)(plaintextSize & 0xFF);

        var plaintextSpan = wireSpan.Slice(EncryptedFrameFormat.LengthPrefixSize, plaintextSize);
        frame.Header.WriteTo(plaintextSpan);
        frame.Payload.Span.CopyTo(plaintextSpan.Slice(FrameHeader.Size));

        var ciphertextSpan = wireSpan.Slice(EncryptedFrameFormat.LengthPrefixSize, ciphertextSize);
        _cipher.Encrypt(plaintextSpan, ciphertextSpan);

        writer.Advance(wireSize);
    }

    /// <summary>
    /// 将帧加密后写入 PipeWriter 并立即刷新
    /// </summary>
    /// <param name="writer">PipeWriter 实例</param>
    /// <param name="frame">要写入的帧</param>
    /// <param name="ct">取消令牌</param>
    public async ValueTask WriteAndFlushAsync(PipeWriter writer, Frame frame, CancellationToken ct)
    {
        WriteEncryptedFrame(writer, in frame);
        await writer.FlushAsync(ct);
    }
}
