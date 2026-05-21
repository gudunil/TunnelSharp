# TCP 代理端到端打通功能 — 详细规格说明

## 1. 背景与动机

### 1.1 当前状态分析

TunnelSharp 项目已实现以下基础设施：
- **帧协议层**：12 字节固定帧头 + 可变 Payload，零拷贝解析（`MemoryMarshal.AsRef`）
- **多路复用**：客户端奇数 StreamId / 服务端偶数 StreamId，基于 `ConcurrentDictionary` + `Channel<Frame>` + `Pipe`
- **传输层**：`TcpTransport`（基于 `System.IO.Pipelines`）、`TcpTransportListener`
- **客户端侧**：`TunnelClient` → `ClientControlConnection` → `Multiplexer` → `LocalProxyListener` → `LocalProxyConnection` → `ProxyStream`
- **服务端侧**：`TunnelServer` → `ServerControlConnection` → `Demultiplexer` → `ProxyConnection`（空壳）
- **配置系统**：TOML 格式，`ServerSection` / `ServiceConfig` / `AuthConfig` 等
- **可观测性**：`StructuredLogger`、`MetricsCollector`、`ActivityTracer`

### 1.2 核心缺陷

| 缺陷 | 位置 | 影响 |
|------|------|------|
| `HandleOpenTunnelAsync` 空实现 | [ServerControlConnection.cs:118-121](file:///e:/project/TunnelSharp/src/TunnelSharp.Shared/Server/ServerControlConnection.cs#L118-L121) | 隧道代理核心功能不可用 |
| `ProxyConnection` 无数据转发 | [ProxyConnection.cs](file:///e:/project/TunnelSharp/src/TunnelSharp.Shared/Server/ProxyConnection.cs) | 服务端无法将外部连接数据转发到客户端 |
| 认证无 Token 验证 | [ServerControlConnection.cs:94-109](file:///e:/project/TunnelSharp/src/TunnelSharp.Shared/Server/ServerControlConnection.cs#L94-L109) | 任何客户端都能通过认证 |
| 无动态代理端口监听 | [TunnelServer.cs](file:///e:/project/TunnelSharp/src/TunnelSharp.Shared/Server/TunnelServer.cs) | 服务端只能监听控制端口，无法创建代理端口 |
| 服务名映射未实现 | — | 无法将外部连接路由到正确的客户端 |
| `ErrorCode` 枚举未使用 | [ErrorCode.cs](file:///e:/project/TunnelSharp/src/TunnelSharp.Shared/Protocol/ErrorCode.cs) | 错误响应缺少结构化错误码 |

### 1.3 数据流目标

```
外部 TCP 客户端
    │
    ▼ (1) TCP 连接
服务端代理监听器 (动态端口, 如 8080)
    │
    ▼ (2) 创建 MultiplexedStream (通过 Demultiplexer)
ServerControlConnection (7070 控制连接)
    │
    ▼ (3) DATA 帧通过控制连接传输
客户端 ClientControlConnection
    │
    ▼ (4) MultiplexedStream → ProxyStream
LocalProxyConnection
    │
    ▼ (5) TCP 连接到本地服务
本地服务 (如 127.0.0.1:3000)
```

## 2. 变更范围

### 2.1 修改文件

| 文件 | 变更类型 | 说明 |
|------|----------|------|
| `TunnelSharp.Shared/Server/TunnelServer.cs` | 重构 | 集成 ProxyListenerManager，移除配置文件端口依赖 |
| `TunnelSharp.Shared/Server/ServerControlConnection.cs` | 重构 | 实现 HandleOpenTunnelAsync/HandleCloseTunnelAsync，集成 Token 验证 |
| `TunnelSharp.Shared/Server/ProxyConnection.cs` | 重构 | 实现双向数据转发逻辑 |
| `TunnelSharp.Shared/Client/TunnelClient.cs` | 修改 | 适配新的 OpenTunnel 帧格式，添加响应等待 |
| `TunnelSharp.Shared/Client/ClientControlConnection.cs` | 修改 | 处理 OpenTunnel 响应帧 |
| `TunnelSharp.Shared/Client/LocalProxyConnection.cs` | 修改 | 使用 ArrayPool 替代 new byte[] |
| `TunnelSharp.Shared/Protocol/ErrorCode.cs` | 扩展 | 添加 TCP 代理相关错误码 |
| `TunnelSharp.Shared/Observability/StructuredLogger.cs` | 扩展 | 添加代理相关日志方法 |
| `TunnelSharp.Cli/Program.cs` | 修改 | 集成新的服务端启动流程 |

### 2.2 新增文件

| 文件 | 所属项目 | 说明 |
|------|----------|------|
| `TunnelSharp.Shared/Server/ProxyListenerManager.cs` | Shared | 代理监听器管理器，动态端口绑定/释放 |
| `TunnelSharp.Shared/Server/ServiceMapping.cs` | Shared | 服务名映射数据结构 |
| `TunnelSharp.Shared/Server/DataRelayer.cs` | Shared | 高性能双向数据转发器 |
| `TunnelSharp.Shared/Server/ProxyMonitor.cs` | Shared | 代理监控统计组件 |
| `TunnelSharp.Shared/Protocol/OpenTunnelPayload.cs` | Shared | OpenTunnel 帧载荷序列化/反序列化 |
| `tests/TunnelSharp.Server.Tests/Server/ProxyListenerManagerTests.cs` | Tests | 监听器管理器单元测试 |
| `tests/TunnelSharp.Server.Tests/Server/DataRelayerTests.cs` | Tests | 数据转发器单元测试 |
| `tests/TunnelSharp.Server.Tests/Server/ServiceMappingTests.cs` | Tests | 服务映射单元测试 |
| `tests/TunnelSharp.Server.Tests/Server/ProxyMonitorTests.cs` | Tests | 监控统计单元测试 |
| `tests/TunnelSharp.Server.Tests/Server/OpenTunnelPayloadTests.cs` | Tests | 帧载荷序列化测试 |
| `tests/TunnelSharp.Server.Tests/Integration/TcpProxyE2ETests.cs` | Tests | 端到端集成测试 |
| `tests/TunnelSharp.Server.Tests/Integration/TcpProxyErrorTests.cs` | Tests | 异常场景集成测试 |

## 3. 详细设计

### 3.1 ProxyListenerManager — 代理监听器管理器

**职责**：管理服务端所有代理端口的 TCP 监听器生命周期。

```csharp
namespace TunnelSharp.Shared.Server;

public sealed class ProxyListenerManager : IAsyncDisposable
{
    private readonly ConcurrentDictionary<int, ProxyListenerEntry> _listeners = new();
    private readonly BufferPool _bufferPool;
    private readonly ILogger _logger;

    public async ValueTask<ProxyListenerResult> CreateListenerAsync(
        int port, string bindAddr, string serviceName, string clientId,
        Func<Socket, ValueTask> onConnection, CancellationToken ct);

    public async ValueTask RemoveListenerAsync(int port, CancellationToken ct);
    public async ValueTask RemoveAllListenersForClientAsync(string clientId, CancellationToken ct);
    public bool IsPortInUse(int port);
    public IReadOnlyList<ProxyListenerEntry> GetAllListeners();
    public ProxyListenerEntry? GetListener(int port);
}

public sealed class ProxyListenerEntry
{
    public int Port { get; init; }
    public string BindAddr { get; init; }
    public string ServiceName { get; init; }
    public string ClientId { get; init; }
    public TcpTransportListener Listener { get; init; }
    public CancellationTokenSource Cts { get; init; }
    public int ActiveConnections { get; }
    public DateTime CreatedAt { get; init; }
}

public readonly struct ProxyListenerResult
{
    public bool Success { get; init; }
    public int Port { get; init; }
    public string? ErrorMessage { get; init; }
    public ErrorCode ErrorCode { get; init; }
}
```

**关键设计决策**：
- 端口冲突检测：`IsPortInUse()` 在创建前检查，`TcpTransportListener` 构造函数中 `Bind` 会抛出 `SocketException`，双重保障
- 动态端口分配：当请求端口为 0 时，使用 `IPEndPoint(IPAddress.Any, 0)` 让 OS 分配可用端口，通过 `LocalEndPoint` 获取实际端口
- 客户端断开时批量释放：`RemoveAllListenersForClientAsync` 确保客户端断开时所有关联监听器被释放
- 连接回调：`onConnection` 委托由 `ServerControlConnection` 提供，将外部连接路由到正确的多路复用流

### 3.2 OpenTunnelPayload — 帧载荷协议

**职责**：定义 OpenTunnel/CloseTunnel 帧的载荷格式，提供序列化/反序列化。

**载荷格式（OpenTunnel）**：
```
+-------------------+-------------------+
| Field             | Type              |
+-------------------+-------------------+
| ServiceName       | string (UTF-8)    |
| Separator         | \n (1 byte)       |
| BindPort          | string (decimal)  |
| Separator         | \n (1 byte)       |
| BindAddr          | string (UTF-8)    |
| Separator         | \n (1 byte)       |
| ServiceType       | string (UTF-8)    |
+-------------------+-------------------+
```

示例：`"web-service\n8080\n0.0.0.0\ntcp"`

**载荷格式（OpenTunnel 响应）**：
- 成功：`"OK\n{actualPort}"` （actualPort 为实际绑定端口，支持端口 0 动态分配）
- 失败：`"ERROR\n{errorCode}\n{errorMessage}"`

```csharp
namespace TunnelSharp.Shared.Protocol;

public sealed class OpenTunnelRequest
{
    public string ServiceName { get; init; } = "";
    public int BindPort { get; init; }
    public string BindAddr { get; init; } = "0.0.0.0";
    public string ServiceType { get; init; } = "tcp";

    public static OpenTunnelRequest Parse(ReadOnlySpan<byte> payload);
    public byte[] Serialize();
}

public sealed class OpenTunnelResponse
{
    public bool Success { get; init; }
    public int ActualPort { get; init; }
    public ErrorCode ErrorCode { get; init; }
    public string ErrorMessage { get; init; } = "";

    public static OpenTunnelResponse Parse(ReadOnlySpan<byte> payload);
    public byte[] Serialize();
}
```

### 3.3 ServiceMapping — 服务名映射

**职责**：维护服务名到客户端连接的映射关系，支持外部连接路由。

```csharp
namespace TunnelSharp.Shared.Server;

public sealed class ServiceMapping
{
    public string ServiceName { get; init; }
    public string ClientId { get; init; }
    public int BindPort { get; init; }
    public string BindAddr { get; init; }
    public string ServiceType { get; init; }
    public ServerControlConnection ControlConnection { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class ServiceMappingTable
{
    private readonly ConcurrentDictionary<string, ServiceMapping> _byServiceName = new();
    private readonly ConcurrentDictionary<int, ServiceMapping> _byPort = new();

    public bool TryAdd(ServiceMapping mapping);
    public bool TryRemoveByServiceName(string serviceName, out ServiceMapping? mapping);
    public bool TryRemoveByPort(int port, out ServiceMapping? mapping);
    public int RemoveAllForClient(string clientId);
    public ServiceMapping? GetByServiceName(string serviceName);
    public ServiceMapping? GetByPort(int port);
    public IReadOnlyList<ServiceMapping> GetAll();
}
```

### 3.4 ServerControlConnection 重构

**HandleOpenTunnelAsync 完整流程**：

```
1. 解析 OpenTunnelRequest
2. 验证客户端已认证
3. 验证请求参数（服务名非空、端口范围合法、类型支持）
4. 检查服务名是否已存在
5. 调用 ProxyListenerManager.CreateListenerAsync 创建监听器
6. 注册 ServiceMapping
7. 发送成功响应（含实际绑定端口）
8. 异常时发送错误响应
```

**HandleCloseTunnelAsync 完整流程**：

```
1. 解析 CloseTunnel 载荷（服务名）
2. 查找 ServiceMapping
3. 调用 ProxyListenerManager.RemoveListenerAsync
4. 移除 ServiceMapping
5. 发送成功响应
6. 异常时发送错误响应
```

**外部连接处理流程**：

```
1. ProxyListenerManager 接受外部 TCP 连接
2. 通过 ServiceMapping 查找对应的 ServerControlConnection
3. 通过 Demultiplexer.OpenStreamAsync 创建新的 MultiplexedStream
4. 创建 DataRelayer 进行双向数据转发
5. 连接关闭时释放资源
```

**Token 认证集成**：

```
1. ServerControlConnection 构造函数接收 AuthConfig
2. HandleAuthAsync 中使用 TokenAuth.Validate 验证 Token
3. 认证失败发送错误响应（使用 AuthAck 命令 + ErrorCode.AuthFailed）
4. 认证成功发送 AuthAck 响应
```

### 3.5 DataRelayer — 高性能数据转发器

**职责**：在 Socket 和 MultiplexedStream 之间进行双向零拷贝数据转发。

```csharp
namespace TunnelSharp.Shared.Server;

public sealed class DataRelayer : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly MultiplexedStream _stream;
    private readonly BufferPool _bufferPool;
    private readonly ProxyMonitor? _monitor;
    private readonly ILogger _logger;

    public async Task RunAsync(CancellationToken ct);
    public async ValueTask DisposeAsync();

    public long BytesSent { get; }
    public long BytesReceived { get; }
    public TimeSpan Duration { get; }
}
```

**转发逻辑**：
- 使用 `ArrayPool<byte>.Shared.Rent(8192)` 获取缓冲区
- `Socket → MultiplexedStream`：`_socket.ReceiveAsync` → `_stream.WriteAsync`
- `MultiplexedStream → Socket`：`_stream.ReadAsync` → `_socket.SendAsync`
- `Task.WhenAny` 检测任一方向断开
- 双方完成后发送 FIN/RST，释放缓冲区

### 3.6 ProxyMonitor — 代理监控统计

**职责**：收集和导出代理连接的监控指标。

```csharp
namespace TunnelSharp.Shared.Server;

public sealed class ProxyMonitor
{
    private long _totalConnections;
    private long _activeConnections;
    private long _failedConnections;
    private long _bytesSent;
    private long _bytesReceived;
    private long _peakConnections;

    public void OnConnectionEstablished();
    public void OnConnectionClosed();
    public void OnConnectionFailed();
    public void OnBytesSent(long count);
    public void OnBytesReceived(long count);

    public ProxySnapshot GetSnapshot();
}

public readonly struct ProxySnapshot
{
    public long TotalConnections { get; init; }
    public long ActiveConnections { get; init; }
    public long FailedConnections { get; init; }
    public long BytesSent { get; init; }
    public long BytesReceived { get; init; }
    public long PeakConnections { get; init; }
    public double ErrorRate { get; init; }
}
```

### 3.7 ErrorCode 扩展

在现有 `ErrorCode` 枚举中添加 TCP 代理相关错误码：

```csharp
public enum ErrorCode : uint
{
    None = 0,
    AuthFailed = 1,
    StreamNotFound = 2,
    StreamClosed = 3,
    StreamReset = 4,
    FlowControlError = 5,
    FrameFormatError = 6,
    ProtocolVersionMismatch = 7,
    InternalError = 0xFFFF,

    // TCP 代理新增错误码
    PortConflict = 100,        // 端口被占用
    ServiceNameConflict = 101, // 服务名已存在
    ServiceNotFound = 102,     // 服务不存在
    PermissionDenied = 103,    // 权限不足
    InvalidPort = 104,         // 端口号无效
    InvalidServiceName = 105,  // 服务名无效
    ListenerCreateFailed = 106,// 监听器创建失败
    NotAuthenticated = 107,    // 未认证
}
```

### 3.8 TunnelServer 重构

**变更要点**：
1. 新增 `ProxyListenerManager` 实例
2. 新增 `ServiceMappingTable` 实例
3. 新增 `ProxyMonitor` 实例
4. `OnControlConnectionAccepted` 中传递 `AuthConfig` 到 `ServerControlConnection`
5. `OnControlConnectionDisconnected` 中调用 `ProxyListenerManager.RemoveAllListenersForClientAsync`
6. 移除对配置文件 `proxy.listen_port` 的依赖
7. 暴露 `ProxyListenerManager` 和 `ServiceMappingTable` 供 `ServerControlConnection` 使用

### 3.9 客户端侧适配

**TunnelClient.OpenTunnelAsync 修改**：
1. 发送 OpenTunnel 帧后，等待服务端响应（超时 10 秒）
2. 解析 `OpenTunnelResponse`，成功时使用 `ActualPort` 创建 `LocalProxyListener`
3. 失败时抛出异常，包含错误码和错误消息

**ClientControlConnection 修改**：
1. 新增 `OnOpenTunnelResponse` 事件或 `TaskCompletionSource<OpenTunnelResponse>` 等待机制
2. 处理 `CommandType.AuthAck` 响应（当前使用 `Auth` 命令响应，需修正）

**LocalProxyConnection 修改**：
1. 将 `new byte[8192]` 替换为 `ArrayPool<byte>.Shared.Rent(8192)` + `finally` 归还

## 4. 交互序列

### 4.1 正常隧道建立流程

```
Client                          Server
  │                               │
  │──── TCP Connect (7070) ──────►│
  │                               │
  │──── AUTH Frame ──────────────►│
  │     (clientId\ntoken)         │
  │                               │ TokenAuth.Validate()
  │◄──── AUTH_ACK Frame ─────────│
  │     (OK)                      │
  │                               │
  │──── OPEN_TUNNEL Frame ───────►│
  │     (serviceName\nport\ntype) │
  │                               │ Parse OpenTunnelRequest
  │                               │ Validate parameters
  │                               │ ProxyListenerManager.CreateListenerAsync()
  │                               │ ServiceMappingTable.TryAdd()
  │◄──── OPEN_TUNNEL Response ───│
  │     (OK\n8080)                │
  │                               │
  │     [LocalProxyListener       │
  │      starts on localPort]     │
  │                               │
```

### 4.2 外部连接数据转发流程

```
External                        Server                          Client
  │                               │                               │
  │──── TCP Connect (8080) ──────►│                               │
  │                               │                               │
  │                               │ Lookup ServiceMapping(8080)   │
  │                               │ Demultiplexer.OpenStreamAsync()│
  │                               │                               │
  │                               │──── DATA(SYN, StreamId=2) ───►│
  │                               │                               │ Multiplexer
  │                               │                               │ routes to stream
  │                               │                               │ LocalProxyConnection
  │                               │                               │ connects to local:3000
  │                               │                               │
  │──── Data ────────────────────►│──── DATA(StreamId=2) ────────►│──── Data ──► Local Service
  │                               │                               │
  │◄──── Data ───────────────────│◄─── DATA(StreamId=2) ─────────│◄─── Data ─── Local Service
  │                               │                               │
```

## 5. 约束与风险

### 5.1 技术约束

1. **帧载荷大小限制**：`Frame.MaxPayloadSize = 1MB - 12`，OpenTunnel 载荷远小于此限制
2. **StreamId 分配**：服务端使用偶数 ID（2, 4, 6, ...），客户端使用奇数 ID（1, 3, 5, ...）
3. **认证命令类型**：当前服务端使用 `CommandType.Auth` 响应认证，应改为 `CommandType.AuthAck`
4. **背压策略**：`TcpTransport` 出站 Channel 使用 `DropOldest`，高负载下可能丢帧，本次不修改但需注意
5. **MultiplexedStream Channel**：使用 `DropOldest`，对数据传输有风险，本次不修改但需注意

### 5.2 兼容性约束

1. **帧协议兼容**：新增的 OpenTunnel 载荷格式必须向后兼容
2. **配置兼容**：移除 `proxy.listen_port` 后，旧配置文件不应导致启动失败
3. **认证协议**：修正 `Auth` → `AuthAck` 需要客户端同步修改

### 5.3 风险缓解

| 风险 | 缓解措施 |
|------|----------|
| 端口耗尽 | 限制单个客户端最大监听端口数（默认 10） |
| 连接泄漏 | DataRelayer 使用 `CancellationToken` + `finally` 确保资源释放 |
| 映射表膨胀 | 客户端断开时批量清理所有关联映射 |
| 监听器泄漏 | ProxyListenerManager 实现 `IAsyncDisposable`，服务端关闭时统一释放 |

## 6. 测试策略

### 6.1 单元测试

| 组件 | 测试文件 | 覆盖要点 |
|------|----------|----------|
| ProxyListenerManager | ProxyListenerManagerTests.cs | 创建/删除监听器、端口冲突、动态端口、客户端关联 |
| OpenTunnelPayload | OpenTunnelPayloadTests.cs | 序列化/反序列化、边界值、格式错误 |
| ServiceMappingTable | ServiceMappingTests.cs | 增删查、并发安全、客户端批量清理 |
| DataRelayer | DataRelayerTests.cs | 双向转发、缓冲区回收、异常处理 |
| ProxyMonitor | ProxyMonitorTests.cs | 计数准确性、并发安全、快照一致性 |
| ServerControlConnection | ServerControlConnectionTests.cs | OpenTunnel/CloseTunnel 处理、认证验证 |

### 6.2 集成测试

| 场景 | 测试文件 | 验证内容 |
|------|----------|----------|
| 端到端数据传输 | TcpProxyE2ETests.cs | 完整链路：外部→服务端→客户端→本地 |
| 异常场景 | TcpProxyErrorTests.cs | 端口冲突、连接中断、超时、未认证请求 |

### 6.3 性能测试

| 指标 | 目标 | 测试方法 |
|------|------|----------|
| 数据转发延迟 | P50 < 1ms, P99 < 10ms | 100 并发连接往返延迟 |
| 吞吐量 | > 500 MB/s | 单连接大块数据传输 |
| 并发连接 | > 1000 | 逐步加压测试 |
| 内存分配 | 单连接 < 50KB | dotnet-counters 监控 |

## 7. 实现优先级

1. **P0（核心链路）**：ProxyListenerManager → OpenTunnelPayload → HandleOpenTunnelAsync → DataRelayer → 端到端验证
2. **P1（健壮性）**：Token 认证 → 错误处理 → 异常场景测试
3. **P2（可观测性）**：ProxyMonitor → 日志增强 → 性能测试
4. **P3（优化）**：客户端响应等待 → ArrayPool 优化 → 配置兼容
