using System.Net;

namespace TunnelSharp.Shared.Models;

/// <summary>
/// UDP 会话标识，基于 (IP:Port) 对的会话标识
/// 使用 readonly struct 优化性能，避免堆分配
/// </summary>
public readonly struct UdpSession : IEquatable<UdpSession>
{
    /// <summary>会话唯一标识符</summary>
    public readonly uint SessionId;

    /// <summary>客户端远程端点（源地址）</summary>
    public readonly IPEndPoint ClientEndpoint;

    /// <summary>本地监听端点</summary>
    public readonly IPEndPoint LocalEndpoint;

    /// <summary>会话创建时间（UTC）</summary>
    public readonly DateTime CreatedTime;

    /// <summary>最后活动时间（UTC）</summary>
    public readonly DateTime LastActiveTime;

    /// <summary>
    /// 创建 UDP 会话
    /// </summary>
    /// <param name="sessionId">会话唯一标识符</param>
    /// <param name="clientEndpoint">客户端远程端点</param>
    /// <param name="localEndpoint">本地监听端点</param>
    /// <param name="createdTime">会话创建时间</param>
    /// <param name="lastActiveTime">最后活动时间</param>
    public UdpSession(
        uint sessionId,
        IPEndPoint clientEndpoint,
        IPEndPoint localEndpoint,
        DateTime createdTime,
        DateTime lastActiveTime)
    {
        SessionId = sessionId;
        ClientEndpoint = clientEndpoint;
        LocalEndpoint = localEndpoint;
        CreatedTime = createdTime;
        LastActiveTime = lastActiveTime;
    }

    /// <summary>
    /// 创建新的 UDP 会话（使用当前时间作为创建时间和最后活动时间）
    /// </summary>
    /// <param name="sessionId">会话唯一标识符</param>
    /// <param name="clientEndpoint">客户端远程端点</param>
    /// <param name="localEndpoint">本地监听端点</param>
    public UdpSession(uint sessionId, IPEndPoint clientEndpoint, IPEndPoint localEndpoint)
        : this(sessionId, clientEndpoint, localEndpoint, DateTime.UtcNow, DateTime.UtcNow)
    {
    }

    /// <summary>
    /// 更新最后活动时间，返回新的会话实例
    /// </summary>
    /// <param name="newTime">新的活动时间</param>
    /// <returns>更新后的会话实例</returns>
    public readonly UdpSession WithLastActiveTime(DateTime newTime)
    {
        return new UdpSession(SessionId, ClientEndpoint, LocalEndpoint, CreatedTime, newTime);
    }

    /// <summary>
    /// 更新最后活动时间为当前时间，返回新的会话实例
    /// </summary>
    /// <returns>更新后的会话实例</returns>
    public readonly UdpSession Touch()
    {
        return WithLastActiveTime(DateTime.UtcNow);
    }

    /// <summary>
    /// 检查会话是否已超时
    /// </summary>
    /// <param name="timeout">超时时长</param>
    /// <returns>如果会话已超时返回 true</returns>
    public readonly bool IsExpired(TimeSpan timeout)
    {
        return DateTime.UtcNow - LastActiveTime > timeout;
    }

    /// <summary>
    /// 获取会话空闲时长
    /// </summary>
    public readonly TimeSpan IdleTime => DateTime.UtcNow - LastActiveTime;

    /// <summary>
    /// 获取会话存活时长
    /// </summary>
    public readonly TimeSpan Lifetime => DateTime.UtcNow - CreatedTime;

    /// <summary>
    /// 生成会话键，用于字典查找
    /// 格式: "ClientIP:ClientPort"
    /// </summary>
    /// <returns>会话键字符串</returns>
    public readonly string GetKey()
    {
        return $"{ClientEndpoint.Address}:{ClientEndpoint.Port}";
    }

    /// <summary>
    /// 判断是否等于另一个会话
    /// </summary>
    public readonly bool Equals(UdpSession other)
    {
        return SessionId == other.SessionId &&
               ClientEndpoint.Equals(other.ClientEndpoint) &&
               LocalEndpoint.Equals(other.LocalEndpoint);
    }

    /// <summary>
    /// 判断是否等于另一个对象
    /// </summary>
    public override readonly bool Equals(object? obj)
    {
        return obj is UdpSession other && Equals(other);
    }

    /// <summary>
    /// 获取哈希码
    /// </summary>
    public override readonly int GetHashCode()
    {
        return HashCode.Combine(SessionId, ClientEndpoint, LocalEndpoint);
    }

    /// <summary>
    /// 相等运算符
    /// </summary>
    public static bool operator ==(UdpSession left, UdpSession right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// 不等运算符
    /// </summary>
    public static bool operator !=(UdpSession left, UdpSession right)
    {
        return !left.Equals(right);
    }

    /// <summary>
    /// 返回会话的字符串表示
    /// </summary>
    public override readonly string ToString()
    {
        return $"UdpSession(Id={SessionId}, Client={ClientEndpoint}, Local={LocalEndpoint}, Idle={IdleTime.TotalSeconds:F1}s)";
    }
}
