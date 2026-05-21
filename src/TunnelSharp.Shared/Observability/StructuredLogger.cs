using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.Observability;

/// <summary>
/// 结构化日志扩展方法
/// </summary>
public static class StructuredLogger
{
    /// <summary>
    /// 记录连接建立日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="remoteEndPoint">远程端点地址</param>
    /// <param name="serverName">服务名称（可选）</param>
    public static void LogConnectionEstablished(this ILogger logger, string remoteEndPoint, string? serverName = null)
    {
        logger.LogInformation("Connection established from {RemoteEndPoint} to {ServerName}",
            remoteEndPoint, serverName ?? "default");
    }

    /// <summary>
    /// 记录连接关闭日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="remoteEndPoint">远程端点地址</param>
    /// <param name="reason">关闭原因</param>
    public static void LogConnectionClosed(this ILogger logger, string remoteEndPoint, string reason = "normal")
    {
        logger.LogInformation("Connection closed from {RemoteEndPoint}, reason: {Reason}",
            remoteEndPoint, reason);
    }

    /// <summary>
    /// 记录帧发送日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="commandType">命令类型</param>
    /// <param name="streamId">流 ID</param>
    /// <param name="payloadSize">负载大小</param>
    public static void LogFrameSent(this ILogger logger, string commandType, uint streamId, int payloadSize)
    {
        logger.LogDebug("Frame sent: Cmd={CommandType}, StreamId={StreamId}, PayloadSize={PayloadSize}",
            commandType, streamId, payloadSize);
    }

    /// <summary>
    /// 记录帧接收日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="commandType">命令类型</param>
    /// <param name="streamId">流 ID</param>
    /// <param name="payloadSize">负载大小</param>
    public static void LogFrameReceived(this ILogger logger, string commandType, uint streamId, int payloadSize)
    {
        logger.LogDebug("Frame received: Cmd={CommandType}, StreamId={StreamId}, PayloadSize={PayloadSize}",
            commandType, streamId, payloadSize);
    }

    /// <summary>
    /// 记录认证成功日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="remoteEndPoint">远程端点地址</param>
    /// <param name="method">认证方式</param>
    public static void LogAuthSucceeded(this ILogger logger, string remoteEndPoint, string method)
    {
        logger.LogInformation("Authentication succeeded from {RemoteEndPoint} via {Method}",
            remoteEndPoint, method);
    }

    /// <summary>
    /// 记录认证失败日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="remoteEndPoint">远程端点地址</param>
    /// <param name="method">认证方式</param>
    public static void LogAuthFailed(this ILogger logger, string remoteEndPoint, string method)
    {
        logger.LogWarning("Authentication failed from {RemoteEndPoint} via {Method}",
            remoteEndPoint, method);
    }

    /// <summary>
    /// 记录心跳超时日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="sessionId">会话 ID</param>
    public static void LogHeartbeatTimeout(this ILogger logger, string sessionId)
    {
        logger.LogWarning("Heartbeat timeout for session {SessionId}", sessionId);
    }

    /// <summary>
    /// 记录代理服务注册日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="serviceName">服务名称</param>
    /// <param name="serviceType">服务类型</param>
    /// <param name="localAddr">本地地址</param>
    /// <param name="localPort">本地端口</param>
    public static void LogServiceRegistered(this ILogger logger, string serviceName, string serviceType, string localAddr, int localPort)
    {
        logger.LogInformation("Service registered: {ServiceName} ({ServiceType}) -> {LocalAddr}:{LocalPort}",
            serviceName, serviceType, localAddr, localPort);
    }

    /// <summary>
    /// 记录错误日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="ex">异常对象</param>
    /// <param name="message">错误消息模板</param>
    /// <param name="args">消息参数</param>
    public static void LogStructuredError(this ILogger logger, Exception ex, string message, params object[] args)
    {
        logger.Log(LogLevel.Error, ex, message, args);
    }

    /// <summary>
    /// 记录服务端启动中日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="bindAddr">绑定地址</param>
    /// <param name="bindPort">绑定端口</param>
    public static void LogServerStarting(this ILogger logger, string bindAddr, int bindPort)
    {
        logger.LogInformation("Server starting on {BindAddr}:{BindPort}", bindAddr, bindPort);
    }

    /// <summary>
    /// 记录服务端已启动日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public static void LogServerStarted(this ILogger logger)
    {
        logger.LogInformation("Server started successfully, press Ctrl+C to stop");
    }

    /// <summary>
    /// 记录服务端停止中日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public static void LogServerStopping(this ILogger logger)
    {
        logger.LogInformation("Server stopping...");
    }

    /// <summary>
    /// 记录客户端连接中日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="serverAddr">服务端地址</param>
    /// <param name="serverPort">服务端端口</param>
    public static void LogClientConnecting(this ILogger logger, string serverAddr, int serverPort)
    {
        logger.LogInformation("Client connecting to {ServerAddr}:{ServerPort}", serverAddr, serverPort);
    }

    /// <summary>
    /// 记录客户端已连接日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public static void LogClientConnected(this ILogger logger)
    {
        logger.LogInformation("Client connected to server");
    }

    /// <summary>
    /// 记录客户端认证成功日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public static void LogClientAuthenticated(this ILogger logger)
    {
        logger.LogInformation("Client authenticated successfully");
    }

    /// <summary>
    /// 记录客户端断开连接日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public static void LogClientDisconnected(this ILogger logger)
    {
        logger.LogInformation("Client disconnected from server");
    }

    /// <summary>
    /// 记录客户端停止中日志
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public static void LogClientStopping(this ILogger logger)
    {
        logger.LogInformation("Client stopping...");
    }
}
