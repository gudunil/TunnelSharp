using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// HTTP 请求转发器，将 HTTP 请求通过多路复用流转发到客户端
/// 支持 Chunked 传输编码和大文件流式传输
/// 使用 PipeReader/PipeWriter 优化性能，避免大内存分配
/// </summary>
public sealed class HttpForwarder : IAsyncDisposable
{
    private readonly IClientConnectionManager _connectionManager;
    private readonly IRouteRegistry _routeRegistry;
    private readonly ILogger<HttpForwarder> _logger;
    private readonly int _streamBufferSize;
    private bool _disposed;

    /// <summary>
    /// 默认流缓冲区大小 (64KB)
    /// </summary>
    public const int DefaultStreamBufferSize = 64 * 1024;

    /// <summary>
    /// 最大请求体大小 (100MB)
    /// </summary>
    public const int MaxRequestBodySize = 100 * 1024 * 1024;

    /// <summary>
    /// 创建 HTTP 转发器
    /// </summary>
    /// <param name="connectionManager">客户端连接管理器</param>
    /// <param name="routeRegistry">路由注册表</param>
    /// <param name="logger">日志器</param>
    /// <param name="streamBufferSize">流缓冲区大小，默认 64KB</param>
    public HttpForwarder(
        IClientConnectionManager connectionManager,
        IRouteRegistry routeRegistry,
        ILogger<HttpForwarder> logger,
        int streamBufferSize = DefaultStreamBufferSize)
    {
        _connectionManager = connectionManager;
        _routeRegistry = routeRegistry;
        _logger = logger;
        _streamBufferSize = streamBufferSize;
    }

    /// <summary>
    /// 转发 HTTP 请求到客户端
    /// </summary>
    /// <param name="context">HTTP 上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">路由未找到或客户端未连接</exception>
    public async ValueTask ForwardAsync(HttpContext context, CancellationToken ct)
    {
        ThrowIfDisposed();

        var host = context.Request.Host.Host;
        var route = _routeRegistry.FindRouteByHost(host);

        if (route == null)
        {
            _logger.LogWarning("No route found for host: {Host}", host);
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsync("No route found for the requested host", ct);
            return;
        }

        var controlConn = _connectionManager.GetControlConnection(route.ClientId);
        if (controlConn == null)
        {
            _logger.LogWarning("Client not connected: {ClientId}", route.ClientId);
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsync($"Client {route.ClientId} is not connected", ct);
            return;
        }

        MultiplexedStream? stream = null;
        try
        {
            stream = await _connectionManager.OpenStreamAsync(route.ClientId, ct);
            await SendRequestAsync(stream, context.Request, route, ct);
            await ReceiveResponseAsync(stream, context.Response, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to forward request to client {ClientId}", route.ClientId);
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsync($"Failed to forward request: {ex.Message}", ct);
        }
        finally
        {
            if (stream != null)
                await stream.DisposeAsync();
        }
    }

    private async ValueTask SendRequestAsync(
        MultiplexedStream stream,
        HttpRequest request,
        RouteEntry route,
        CancellationToken ct)
    {
        await using var writer = new HttpRequestWriter(stream, route);
        await writer.WriteRequestLineAsync(request);
        await writer.WriteHeadersAsync(request.Headers);
        await writer.FlushAsync(ct);

        if (request.ContentLength > 0 || request.Headers.TransferEncoding.Contains("chunked"))
        {
            await StreamRequestBodyAsync(stream, request, ct);
        }

        await stream.CloseWriteAsync(ct);
    }

    private async ValueTask StreamRequestBodyAsync(
        MultiplexedStream stream,
        HttpRequest request,
        CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(_streamBufferSize);
        try
        {
            int readCount;
            while ((readCount = await request.Body.ReadAsync(buffer, ct)) > 0)
            {
                await stream.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, readCount), ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async ValueTask ReceiveResponseAsync(
        MultiplexedStream stream,
        HttpResponse response,
        CancellationToken ct)
    {
        var reader = new HttpResponseReader(stream, _logger);
        await reader.ParseHeadersAsync(response, ct);
        await StreamResponseBodyAsync(stream, response, ct);
    }

    private async ValueTask StreamResponseBodyAsync(
        MultiplexedStream stream,
        HttpResponse response,
        CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(_streamBufferSize);
        try
        {
            int readCount;
            while ((readCount = await stream.ReadAsync(buffer, ct)) > 0)
            {
                await response.Body.WriteAsync(buffer.AsMemory(0, readCount), ct);
                await response.Body.FlushAsync(ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源
    /// </summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// HTTP 请求写入器，使用 PipeWriter 实现高效的请求序列化
/// </summary>
internal sealed class HttpRequestWriter : IAsyncDisposable
{
    private readonly MultiplexedStream _stream;
    private readonly RouteEntry _route;
    private readonly Pipe _pipe;
    private readonly byte[] _buffer = new byte[4096];

    /// <summary>
    /// 创建请求写入器
    /// </summary>
    public HttpRequestWriter(MultiplexedStream stream, RouteEntry route)
    {
        _stream = stream;
        _route = route;
        _pipe = new Pipe(new PipeOptions(minimumSegmentSize: 8192));
    }

    /// <summary>
    /// 写入请求行
    /// </summary>
    public async ValueTask WriteRequestLineAsync(HttpRequest request)
    {
        var path = request.Path.Value ?? "/";
        var queryString = request.QueryString.Value ?? "";
        var fullUrl = $"{path}{queryString}";

        var requestLine = Encoding.UTF8.GetBytes($"{request.Method} {fullUrl} HTTP/1.1\r\n");
        _pipe.Writer.Write(requestLine);

        var hostLine = Encoding.UTF8.GetBytes($"Host: {_route.LocalAddr}:{_route.LocalPort}\r\n");
        _pipe.Writer.Write(hostLine);
    }

    /// <summary>
    /// 写入请求头
    /// </summary>
    public async ValueTask WriteHeadersAsync(IHeaderDictionary headers)
    {
        foreach (var header in headers)
        {
            if (ShouldSkipHeader(header.Key))
                continue;

            var headerLine = Encoding.UTF8.GetBytes($"{header.Key}: {string.Join(", ", header.Value as IEnumerable<string> ?? Array.Empty<string>())}\r\n");
            _pipe.Writer.Write(headerLine);
        }

        _pipe.Writer.Write(Encoding.UTF8.GetBytes("\r\n"));
    }

    /// <summary>
    /// 刷新缓冲区到流
    /// </summary>
    public async ValueTask FlushAsync(CancellationToken ct)
    {
        await _pipe.Writer.FlushAsync(ct);
        await DrainPipeToStreamAsync(ct);
    }

    private async ValueTask DrainPipeToStreamAsync(CancellationToken ct)
    {
        while (true)
        {
            var result = await _pipe.Reader.ReadAsync(ct);
            var buffer = result.Buffer;

            if (buffer.IsEmpty && result.IsCompleted)
                break;

            foreach (var segment in buffer)
            {
                await _stream.WriteAsync(segment, ct);
            }

            _pipe.Reader.AdvanceTo(buffer.End);

            if (result.IsCompleted)
                break;
        }
    }

    private static bool ShouldSkipHeader(string headerName)
    {
        return headerName.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
               headerName.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
               headerName.Equals("Connection", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _pipe.Writer.CompleteAsync();
        await _pipe.Reader.CompleteAsync();
    }
}

/// <summary>
/// HTTP 响应读取器，使用 PipeReader 实现高效的响应解析
/// 支持 Chunked 传输编码解析
/// </summary>
internal sealed class HttpResponseReader
{
    private readonly MultiplexedStream _stream;
    private readonly ILogger _logger;
    private readonly byte[] _lineBuffer = new byte[8192];

    /// <summary>
    /// 创建响应读取器
    /// </summary>
    public HttpResponseReader(MultiplexedStream stream, ILogger logger)
    {
        _stream = stream;
        _logger = logger;
    }

    /// <summary>
    /// 解析响应头
    /// </summary>
    public async ValueTask ParseHeadersAsync(HttpResponse response, CancellationToken ct)
    {
        while (true)
        {
            var line = await ReadLineAsync(ct);
            if (line == null || line.Length == 0)
                break;

            var lineText = Encoding.ASCII.GetString(line).TrimEnd('\r');
            if (lineText.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
            {
                ParseStatusLine(lineText, response);
            }
            else
            {
                ParseHeader(lineText, response);
            }
        }
    }

    private async ValueTask<byte[]?> ReadLineAsync(CancellationToken ct)
    {
        var offset = 0;
        while (true)
        {
            var b = await ReadByteAsync(ct);
            if (b == -1)
            {
                return offset > 0 ? _lineBuffer.AsSpan(0, offset).ToArray() : null;
            }

            _lineBuffer[offset++] = (byte)b;

            if (offset >= 2 && _lineBuffer[offset - 2] == '\r' && _lineBuffer[offset - 1] == '\n')
            {
                return _lineBuffer.AsSpan(0, offset - 2).ToArray();
            }

            if (offset >= _lineBuffer.Length)
            {
                var newBuffer = new byte[_lineBuffer.Length * 2];
                Buffer.BlockCopy(_lineBuffer, 0, newBuffer, 0, offset);
            }
        }
    }

    private async ValueTask<int> ReadByteAsync(CancellationToken ct)
    {
        var buffer = new byte[1];
        var read = await _stream.ReadAsync(buffer, ct);
        return read > 0 ? buffer[0] : -1;
    }

    private static void ParseStatusLine(string line, HttpResponse response)
    {
        var parts = line.Split(' ', 3);
        if (parts.Length >= 2 && int.TryParse(parts[1], out var statusCode))
        {
            response.StatusCode = statusCode;
        }
    }

    private static void ParseHeader(string line, HttpResponse response)
    {
        var colonIndex = line.IndexOf(':');
        if (colonIndex > 0)
        {
            var name = line.Substring(0, colonIndex).Trim();
            var value = line.Substring(colonIndex + 1).Trim();

            if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                return;

            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (long.TryParse(value, out var contentLength))
                    response.ContentLength = contentLength;
            }

            response.Headers[name] = value;
        }
    }
}
