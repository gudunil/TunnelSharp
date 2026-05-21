using System.Diagnostics;

namespace TunnelSharp.Shared.Observability;

/// <summary>
/// 分布式追踪器，基于 System.Diagnostics.Activity
/// </summary>
public static class ActivityTracer
{
    private static readonly ActivitySource ActivitySource = new("TunnelSharp", "1.0.0");

    /// <summary>
    /// 启动新的追踪活动
    /// </summary>
    /// <param name="name">活动名称</param>
    /// <param name="kind">活动类型</param>
    /// <returns>Activity 对象（可能为 null 如果没有监听器）</returns>
    public static Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal)
    {
        return ActivitySource.StartActivity(name, kind);
    }

    /// <summary>
    /// 启动新的追踪活动并附加标签
    /// </summary>
    /// <param name="name">活动名称</param>
    /// <param name="kind">活动类型</param>
    /// <param name="tags">标签集合</param>
    /// <returns>Activity 对象（可能为 null 如果没有监听器）</returns>
    public static Activity? StartActivity(string name, ActivityKind kind, IEnumerable<KeyValuePair<string, object?>> tags)
    {
        return ActivitySource.StartActivity(name, kind, parentId: null, tags);
    }

    /// <summary>
    /// 追踪连接建立
    /// </summary>
    /// <param name="remoteEndPoint">远程端点地址</param>
    /// <returns>Activity 对象（可能为 null 如果没有监听器）</returns>
    public static Activity? TraceConnectionEstablished(string remoteEndPoint)
    {
        var activity = ActivitySource.StartActivity("connection.established", ActivityKind.Server);
        activity?.SetTag("remote.endpoint", remoteEndPoint);
        return activity;
    }

    /// <summary>
    /// 追踪帧处理
    /// </summary>
    /// <param name="commandType">命令类型</param>
    /// <param name="streamId">流 ID</param>
    /// <returns>Activity 对象（可能为 null 如果没有监听器）</returns>
    public static Activity? TraceFrameProcessing(string commandType, uint streamId)
    {
        var activity = ActivitySource.StartActivity("frame.process", ActivityKind.Internal);
        activity?.SetTag("frame.command", commandType);
        activity?.SetTag("frame.stream_id", streamId);
        return activity;
    }

    /// <summary>
    /// 追踪数据转发
    /// </summary>
    /// <param name="serviceName">服务名称</param>
    /// <param name="bytes">转发字节数</param>
    /// <returns>Activity 对象（可能为 null 如果没有监听器）</returns>
    public static Activity? TraceRelay(string serviceName, int bytes)
    {
        var activity = ActivitySource.StartActivity("relay", ActivityKind.Internal);
        activity?.SetTag("relay.service", serviceName);
        activity?.SetTag("relay.bytes", bytes);
        return activity;
    }
}
