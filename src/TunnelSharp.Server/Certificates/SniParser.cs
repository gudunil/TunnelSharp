using System.Buffers.Binary;

namespace TunnelSharp.Server.Certificates;

/// <summary>
/// SNI（Server Name Indication）解析器
/// 从 TLS ClientHello 消息中提取 SNI 扩展字段
/// </summary>
public static class SniParser
{
    private const byte HandshakeContentType = 0x16;
    private const byte ClientHelloHandshakeType = 0x01;
    private const ushort ServerNameExtensionType = 0x0000;
    private const byte HostNameType = 0x00;

    /// <summary>
    /// 从 TLS ClientHello 消息中提取 SNI
    /// </summary>
    /// <param name="clientHello">ClientHello 消息字节数组</param>
    /// <returns>SNI 主机名，如果不存在则返回 null</returns>
    /// <exception cref="ArgumentException">消息格式无效</exception>
    public static string? ParseSni(ReadOnlySpan<byte> clientHello)
    {
        if (clientHello.Length < 5)
            throw new ArgumentException("ClientHello message too short", nameof(clientHello));

        if (clientHello[0] != HandshakeContentType)
            throw new ArgumentException($"Expected handshake content type (0x16), got 0x{clientHello[0]:X2}");

        var recordLength = BinaryPrimitives.ReadUInt16BigEndian(clientHello.Slice(3, 2));
        if (clientHello.Length < 5 + recordLength)
            throw new ArgumentException("ClientHello message incomplete");

        var handshake = clientHello.Slice(5);
        if (handshake.Length < 4)
            throw new ArgumentException("Handshake message too short");

        if (handshake[0] != ClientHelloHandshakeType)
            throw new ArgumentException($"Expected ClientHello handshake type (0x01), got 0x{handshake[0]:X2}");

        var handshakeLength = ReadUInt24BigEndian(handshake.Slice(1, 3));
        if (handshake.Length < 4 + handshakeLength)
            throw new ArgumentException("Handshake message incomplete");

        var clientHelloBody = handshake.Slice(4);

        return ParseClientHelloBody(clientHelloBody);
    }

    /// <summary>
    /// 尝试从 TLS ClientHello 消息中提取 SNI
    /// </summary>
    /// <param name="clientHello">ClientHello 消息字节数组</param>
    /// <param name="sni">SNI 主机名</param>
    /// <returns>是否成功提取</returns>
    public static bool TryParseSni(ReadOnlySpan<byte> clientHello, out string? sni)
    {
        try
        {
            sni = ParseSni(clientHello);
            return true;
        }
        catch
        {
            sni = null;
            return false;
        }
    }

    /// <summary>
    /// 从网络流中读取 ClientHello 消息并提取 SNI
    /// </summary>
    /// <param name="stream">网络流</param>
    /// <param name="buffer">临时缓冲区</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>元组：(SNI 主机名, 读取的完整 ClientHello 消息)</returns>
    /// <exception cref="InvalidOperationException">读取失败</exception>
    public static async Task<(string? Sni, byte[] ClientHello)> ReadClientHelloAndParseSniAsync(
        Stream stream,
        byte[] buffer,
        CancellationToken ct = default)
    {
        var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, 5), ct);
        if (bytesRead < 5)
            throw new InvalidOperationException("Failed to read TLS record header");

        if (buffer[0] != HandshakeContentType)
            throw new InvalidOperationException($"Expected handshake content type (0x16), got 0x{buffer[0]:X2}");

        var recordLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(3, 2));
        if (recordLength > buffer.Length - 5)
            throw new InvalidOperationException($"TLS record too large: {recordLength} bytes");

        bytesRead = await stream.ReadAsync(buffer.AsMemory(5, recordLength), ct);
        if (bytesRead < recordLength)
            throw new InvalidOperationException("Failed to read complete TLS record");

        var totalLength = 5 + recordLength;
        var clientHello = buffer.AsSpan(0, totalLength).ToArray();
        var sni = ParseSni(clientHello);

        return (sni, clientHello);
    }

    private static string? ParseClientHelloBody(ReadOnlySpan<byte> body)
    {
        var offset = 0;

        if (body.Length < 34)
            return null;

        offset += 2;

        offset += 32;

        var sessionIdLength = body[offset];
        offset += 1 + sessionIdLength;

        if (offset + 2 > body.Length)
            return null;

        var cipherSuitesLength = BinaryPrimitives.ReadUInt16BigEndian(body.Slice(offset, 2));
        offset += 2 + cipherSuitesLength;

        if (offset + 1 > body.Length)
            return null;

        var compressionMethodsLength = body[offset];
        offset += 1 + compressionMethodsLength;

        if (offset + 2 > body.Length)
            return null;

        var extensionsLength = BinaryPrimitives.ReadUInt16BigEndian(body.Slice(offset, 2));
        offset += 2;

        if (offset + extensionsLength > body.Length)
            return null;

        var extensions = body.Slice(offset, extensionsLength);
        return ParseExtensions(extensions);
    }

    private static string? ParseExtensions(ReadOnlySpan<byte> extensions)
    {
        var offset = 0;

        while (offset + 4 <= extensions.Length)
        {
            var extensionType = BinaryPrimitives.ReadUInt16BigEndian(extensions.Slice(offset, 2));
            var extensionLength = BinaryPrimitives.ReadUInt16BigEndian(extensions.Slice(offset + 2, 2));
            offset += 4;

            if (extensionType == ServerNameExtensionType)
            {
                if (offset + extensionLength > extensions.Length)
                    return null;

                var serverNameExtension = extensions.Slice(offset, extensionLength);
                var sni = ParseServerNameExtension(serverNameExtension);
                if (sni != null)
                    return sni;
            }

            offset += extensionLength;
        }

        return null;
    }

    private static string? ParseServerNameExtension(ReadOnlySpan<byte> extension)
    {
        if (extension.Length < 2)
            return null;

        var serverNameListLength = BinaryPrimitives.ReadUInt16BigEndian(extension.Slice(0, 2));
        var offset = 2;

        while (offset + 3 <= extension.Length)
        {
            var nameType = extension[offset];
            var nameLength = BinaryPrimitives.ReadUInt16BigEndian(extension.Slice(offset + 1, 2));
            offset += 3;

            if (nameType == HostNameType)
            {
                if (offset + nameLength > extension.Length)
                    return null;

                return System.Text.Encoding.ASCII.GetString(extension.Slice(offset, nameLength));
            }

            offset += nameLength;
        }

        return null;
    }

    private static int ReadUInt24BigEndian(ReadOnlySpan<byte> buffer)
    {
        return (buffer[0] << 16) | (buffer[1] << 8) | buffer[2];
    }
}
