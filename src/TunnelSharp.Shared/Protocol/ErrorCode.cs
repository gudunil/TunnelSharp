namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 错误码定义
/// </summary>
public enum ErrorCode : uint
{
    /// <summary>无错误</summary>
    None = 0,
    /// <summary>认证失败</summary>
    AuthFailed = 1,
    /// <summary>流不存在</summary>
    StreamNotFound = 2,
    /// <summary>流已关闭</summary>
    StreamClosed = 3,
    /// <summary>流被重置</summary>
    StreamReset = 4,
    /// <summary>流量控制违规</summary>
    FlowControlError = 5,
    /// <summary>帧格式错误</summary>
    FrameFormatError = 6,
    /// <summary>协议版本不匹配</summary>
    ProtocolVersionMismatch = 7,

    /// <summary>端口被占用</summary>
    PortConflict = 100,
    /// <summary>服务名已存在</summary>
    ServiceNameConflict = 101,
    /// <summary>服务不存在</summary>
    ServiceNotFound = 102,
    /// <summary>权限不足</summary>
    PermissionDenied = 103,
    /// <summary>端口号无效</summary>
    InvalidPort = 104,
    /// <summary>服务名无效</summary>
    InvalidServiceName = 105,
    /// <summary>监听器创建失败</summary>
    ListenerCreateFailed = 106,
    /// <summary>未认证</summary>
    NotAuthenticated = 107,

    /// <summary>内部错误</summary>
    InternalError = 0xFFFF
}
