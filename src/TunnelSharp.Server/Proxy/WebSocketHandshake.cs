using System.Buffers;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text;

namespace TunnelSharp.Server.Proxy;

public static class WebSocketHandshake
{
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    public static async ValueTask<bool> TryHandleHandshakeAsync(PipeReader reader, PipeWriter writer, CancellationToken ct)
    {
        var request = await ReadHttpRequestAsync(reader, ct);
        if (request == null)
            return false;

        if (!IsWebSocketUpgrade(request))
            return false;

        var acceptKey = ComputeAcceptKey(request.SecWebSocketKey!);
        var response = BuildUpgradeResponse(acceptKey);
        
        await writer.WriteAsync(Encoding.UTF8.GetBytes(response), ct);
        await writer.FlushAsync(ct);
        
        return true;
    }

    private static bool IsWebSocketUpgrade(HttpRequestHeaders headers)
    {
        return headers.Upgrade?.Equals("websocket", StringComparison.OrdinalIgnoreCase) == true
            && headers.Connection?.Contains("Upgrade", StringComparison.OrdinalIgnoreCase) == true
            && !string.IsNullOrEmpty(headers.SecWebSocketKey);
    }

    private static string ComputeAcceptKey(string clientKey)
    {
        var combined = clientKey + WebSocketGuid;
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(combined));
        return Convert.ToBase64String(hash);
    }

    private static string BuildUpgradeResponse(string acceptKey)
    {
        return "HTTP/1.1 101 Switching Protocols\r\n" +
               "Connection: Upgrade\r\n" +
               "Upgrade: websocket\r\n" +
               $"Sec-WebSocket-Accept: {acceptKey}\r\n" +
               "\r\n";
    }

    private static async ValueTask<HttpRequestHeaders?> ReadHttpRequestAsync(PipeReader reader, CancellationToken ct)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            var buffer = result.Buffer;

            var endOfHeaders = FindEndOfHeaders(buffer);
            if (endOfHeaders != null)
            {
                var headerBytes = buffer.Slice(0, endOfHeaders.Value).ToArray();
                reader.AdvanceTo(buffer.GetPosition(endOfHeaders.Value));
                return ParseHttpHeaders(headerBytes);
            }

            if (result.IsCompleted)
            {
                reader.AdvanceTo(buffer.End);
                return null;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    private static int? FindEndOfHeaders(ReadOnlySequence<byte> buffer)
    {
        var span = buffer.FirstSpan;
        var index = span.IndexOf("\r\n\r\n"u8);
        if (index >= 0)
            return index + 4;

        if (buffer.IsSingleSegment)
            return null;

        var reader = new SequenceReader<byte>(buffer);
        if (reader.TryReadTo(out ReadOnlySpan<byte> _, "\r\n\r\n"u8))
            return (int)reader.Consumed;
        
        return null;
    }

    private static HttpRequestHeaders ParseHttpHeaders(byte[] headerBytes)
    {
        var headers = new HttpRequestHeaders();
        var lines = Encoding.UTF8.GetString(headerBytes).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines.Skip(1))
        {
            var colonIndex = line.IndexOf(':');
            if (colonIndex < 0) continue;

            var name = line[..colonIndex].Trim();
            var value = line[(colonIndex + 1)..].Trim();

            switch (name.ToLowerInvariant())
            {
                case "upgrade":
                    headers.Upgrade = value;
                    break;
                case "connection":
                    headers.Connection = value;
                    break;
                case "sec-websocket-key":
                    headers.SecWebSocketKey = value;
                    break;
                case "sec-websocket-version":
                    headers.SecWebSocketVersion = value;
                    break;
                case "sec-websocket-protocol":
                    headers.SecWebSocketProtocol = value;
                    break;
            }
        }

        var requestLine = lines[0].Split(' ');
        if (requestLine.Length >= 2)
        {
            headers.Path = requestLine[1];
        }

        return headers;
    }

    private sealed class HttpRequestHeaders
    {
        public string? Upgrade { get; set; }
        public string? Connection { get; set; }
        public string? SecWebSocketKey { get; set; }
        public string? SecWebSocketVersion { get; set; }
        public string? SecWebSocketProtocol { get; set; }
        public string? Path { get; set; }
    }
}
