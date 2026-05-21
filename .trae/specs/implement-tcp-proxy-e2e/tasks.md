# TCP 代理端到端打通功能 — 任务清单

## 阶段 1: 基础数据结构与协议 (P0)

### Task 1.1: 扩展 ErrorCode 枚举
- [ ] 在 `ErrorCode.cs` 中添加 TCP 代理相关错误码
  - `PortConflict = 100`
  - `ServiceNameConflict = 101`
  - `ServiceNotFound = 102`
  - `PermissionDenied = 103`
  - `InvalidPort = 104`
  - `InvalidServiceName = 105`
  - `ListenerCreateFailed = 106`
  - `NotAuthenticated = 107`
- [ ] 为每个新增枚举值添加 XML 文档注释
- [ ] 更新 `ErrorCode` 相关单元测试

**文件**: `src/TunnelSharp.Shared/Protocol/ErrorCode.cs`
**依赖**: 无
**验证**: 编译通过，枚举值正确

### Task 1.2: 实现 OpenTunnelPayload 帧载荷协议
- [ ] 创建 `OpenTunnelPayload.cs` 文件
- [ ] 实现 `OpenTunnelRequest` 类
  - 属性：`ServiceName`, `BindPort`, `BindAddr`, `ServiceType`
  - `Parse(ReadOnlySpan<byte>)` 静态方法：解析 `"serviceName\nport\nbindAddr\ntype"` 格式
  - `Serialize()` 方法：序列化为 UTF-8 字节数组
  - 参数验证：服务名非空、端口范围 0-65535、类型为 tcp/udp/http/https
- [ ] 实现 `OpenTunnelResponse` 类
  - 属性：`Success`, `ActualPort`, `ErrorCode`, `ErrorMessage`
  - `Parse(ReadOnlySpan<byte>)` 静态方法：解析 `"OK\n{port}"` 或 `"ERROR\n{code}\n{msg}"` 格式
  - `Serialize()` 方法：序列化为 UTF-8 字节数组
  - 成功工厂方法 `Ok(int actualPort)`
  - 失败工厂方法 `Fail(ErrorCode code, string message)`
- [ ] 为所有公共 API 添加 XML 文档注释
- [ ] 编写单元测试 `OpenTunnelPayloadTests.cs`
  - 序列化/反序列化往返测试
  - 边界值测试（空服务名、端口 0、端口 65535）
  - 格式错误测试（缺少字段、无效端口）
  - 成功/失败响应解析测试

**文件**: `src/TunnelSharp.Shared/Protocol/OpenTunnelPayload.cs`, `tests/TunnelSharp.Server.Tests/Server/OpenTunnelPayloadTests.cs`
**依赖**: Task 1.1
**验证**: 所有单元测试通过

### Task 1.3: 实现 ServiceMapping 数据结构
- [ ] 创建 `ServiceMapping.cs` 文件
- [ ] 实现 `ServiceMapping` 类
  - 属性：`ServiceName`, `ClientId`, `BindPort`, `BindAddr`, `ServiceType`, `ControlConnection`, `CreatedAt`
  - 构造函数验证必填参数
- [ ] 实现 `ServiceMappingTable` 类
  - `_byServiceName: ConcurrentDictionary<string, ServiceMapping>` — 按服务名索引
  - `_byPort: ConcurrentDictionary<int, ServiceMapping>` — 按端口索引
  - `TryAdd(ServiceMapping)` — 双索引原子添加
  - `TryRemoveByServiceName(string, out ServiceMapping?)` — 双索引原子移除
  - `TryRemoveByPort(int, out ServiceMapping?)` — 双索引原子移除
  - `RemoveAllForClient(string clientId)` — 批量清理客户端所有映射，返回清理数量
  - `GetByServiceName(string)` — 按服务名查询
  - `GetByPort(int)` — 按端口查询
  - `GetAll()` — 获取所有映射
  - `Count` 属性 — 当前映射数量
- [ ] 为所有公共 API 添加 XML 文档注释
- [ ] 编写单元测试 `ServiceMappingTests.cs`
  - 添加/移除/查询基本操作
  - 双索引一致性验证
  - 并发安全测试（多线程同时操作）
  - 客户端批量清理测试

**文件**: `src/TunnelSharp.Shared/Server/ServiceMapping.cs`, `tests/TunnelSharp.Server.Tests/Server/ServiceMappingTests.cs`
**依赖**: 无
**验证**: 所有单元测试通过

## 阶段 2: 核心服务端组件 (P0)

### Task 2.1: 实现 ProxyListenerManager
- [ ] 创建 `ProxyListenerManager.cs` 文件
- [ ] 实现 `ProxyListenerEntry` 类
  - 属性：`Port`, `BindAddr`, `ServiceName`, `ClientId`, `Listener`, `Cts`, `ActiveConnections`, `CreatedAt`
  - `IncrementConnections()` / `DecrementConnections()` — 线程安全计数
- [ ] 实现 `ProxyListenerResult` 结构体
  - 属性：`Success`, `Port`, `ErrorMessage`, `ErrorCode`
  - 成功工厂方法 `Ok(int port)`
  - 失败工厂方法 `Fail(ErrorCode, string)`
- [ ] 实现 `ProxyListenerManager` 类
  - `_listeners: ConcurrentDictionary<int, ProxyListenerEntry>` — 按端口索引
  - `CreateListenerAsync(int port, string bindAddr, string serviceName, string clientId, Func<Socket, ValueTask> onConnection, CancellationToken ct)`
    - 端口冲突检测（`IsPortInUse` 先检查 + `TcpTransportListener.Bind` 双重保障）
    - 端口 0 动态分配支持
    - 创建 `TcpTransportListener` 并启动 `AcceptLoopAsync`
    - 外部连接回调：`onConnection` 委托
    - 注册到 `_listeners` 字典
  - `RemoveListenerAsync(int port, CancellationToken ct)`
    - 取消 AcceptLoop
    - 释放 TcpTransportListener
    - 从 `_listeners` 移除
  - `RemoveAllListenersForClientAsync(string clientId, CancellationToken ct)`
    - 遍历所有属于指定客户端的监听器并逐一释放
  - `IsPortInUse(int port)` — 检查端口是否已被占用
  - `GetAllListeners()` — 获取所有监听器信息
  - `GetListener(int port)` — 获取指定端口的监听器
  - `ListenerCount` 属性
- [ ] 为所有公共 API 添加 XML 文档注释
- [ ] 编写单元测试 `ProxyListenerManagerTests.cs`
  - 创建/删除监听器基本操作
  - 端口冲突检测
  - 动态端口分配（端口 0）
  - 客户端关联与批量删除
  - 并发创建/删除测试

**文件**: `src/TunnelSharp.Shared/Server/ProxyListenerManager.cs`, `tests/TunnelSharp.Server.Tests/Server/ProxyListenerManagerTests.cs`
**依赖**: Task 1.3
**验证**: 所有单元测试通过

### Task 2.2: 实现 DataRelayer
- [ ] 创建 `DataRelayer.cs` 文件
- [ ] 实现 `DataRelayer` 类
  - 构造函数：`DataRelayer(Socket socket, MultiplexedStream stream, BufferPool bufferPool, ProxyMonitor? monitor, ILogger logger)`
  - `RunAsync(CancellationToken ct)` — 双向数据转发主循环
    - 使用 `ArrayPool<byte>.Shared.Rent(8192)` 获取缓冲区
    - `SocketToStreamAsync(ct)` — `_socket.ReceiveAsync` → `_stream.WriteAsync`
    - `StreamToSocketAsync(ct)` — `_stream.ReadAsync` → `_socket.SendAsync`
    - `Task.WhenAny` 检测任一方向断开
    - 任一方向断开后，尝试关闭另一方向
    - `finally` 块中归还 `ArrayPool` 缓冲区
    - 调用 `ProxyMonitor` 记录字节数和连接关闭
  - `DisposeAsync()` — 释放 Socket 和 Stream
  - `BytesSent` / `BytesReceived` / `Duration` 属性
  - 使用 `Interlocked` 进行字节计数
  - 使用 `Stopwatch` 计时
- [ ] 为所有公共 API 添加 XML 文档注释
- [ ] 编写单元测试 `DataRelayerTests.cs`
  - 双向数据转发正确性
  - 缓冲区回收验证
  - 一端断开后另一端正确关闭
  - 异常处理（Socket 异常、流异常）
  - 字节计数准确性

**文件**: `src/TunnelSharp.Shared/Server/DataRelayer.cs`, `tests/TunnelSharp.Server.Tests/Server/DataRelayerTests.cs`
**依赖**: 无
**验证**: 所有单元测试通过

### Task 2.3: 实现 ProxyMonitor
- [ ] 创建 `ProxyMonitor.cs` 文件
- [ ] 实现 `ProxySnapshot` 结构体
  - 属性：`TotalConnections`, `ActiveConnections`, `FailedConnections`, `BytesSent`, `BytesReceived`, `PeakConnections`, `ErrorRate`
- [ ] 实现 `ProxyMonitor` 类
  - 使用 `Interlocked` 进行线程安全计数
  - `OnConnectionEstablished()` — `_totalConnections++`, `_activeConnections++`, 更新峰值
  - `OnConnectionClosed()` — `_activeConnections--`
  - `OnConnectionFailed()` — `_failedConnections++`
  - `OnBytesSent(long count)` — `_bytesSent += count`
  - `OnBytesReceived(long count)` — `_bytesReceived += count`
  - `GetSnapshot()` — 返回当前快照，计算 ErrorRate
- [ ] 为所有公共 API 添加 XML 文档注释
- [ ] 编写单元测试 `ProxyMonitorTests.cs`
  - 计数准确性测试
  - 并发安全测试
  - 快照一致性测试
  - 峰值记录测试

**文件**: `src/TunnelSharp.Shared/Server/ProxyMonitor.cs`, `tests/TunnelSharp.Server.Tests/Server/ProxyMonitorTests.cs`
**依赖**: 无
**验证**: 所有单元测试通过

## 阶段 3: 服务端核心重构 (P0)

### Task 3.1: 重构 ServerControlConnection
- [ ] 修改构造函数，接收 `AuthConfig` 参数
- [ ] 实现 `HandleAuthAsync` 完整逻辑
  - 使用 `TokenAuth.Validate` 验证 Token
  - 认证失败时发送 `AuthAck` 帧 + `ErrorCode.AuthFailed`
  - 认证成功时发送 `AuthAck` 帧 + "OK"
  - 处理 `parts.Length < 2` 的格式错误
- [ ] 实现 `HandleOpenTunnelAsync` 完整逻辑
  - 解析 `OpenTunnelRequest.Parse(frame.Payload.Span)`
  - 验证客户端已认证（`_authenticated`）
  - 验证请求参数（服务名非空、端口范围、类型支持）
  - 检查服务名是否已存在（`ServiceMappingTable.GetByServiceName`）
  - 调用 `ProxyListenerManager.CreateListenerAsync` 创建监听器
  - 外部连接回调：创建 MultiplexedStream + DataRelayer
  - 注册 `ServiceMapping`
  - 发送成功响应 `OpenTunnelResponse.Ok(actualPort)`
  - 异常捕获：发送错误响应 `OpenTunnelResponse.Fail(errorCode, message)`
- [ ] 实现 `HandleCloseTunnelAsync` 完整逻辑
  - 解析服务名
  - 查找 `ServiceMapping`
  - 调用 `ProxyListenerManager.RemoveListenerAsync`
  - 移除 `ServiceMapping`
  - 发送成功/失败响应
- [ ] 新增 `OnTunnelOpened` / `OnTunnelClosed` 事件
- [ ] 集成 `ProxyMonitor` 统计
- [ ] 为所有修改和新增方法添加 XML 文档注释
- [ ] 更新 `ServerControlConnectionTests.cs`
  - OpenTunnel 处理成功测试
  - OpenTunnel 参数验证失败测试
  - OpenTunnel 端口冲突测试
  - CloseTunnel 处理测试
  - Token 认证验证测试
  - 未认证请求拒绝测试

**文件**: `src/TunnelSharp.Shared/Server/ServerControlConnection.cs`, `tests/TunnelSharp.Server.Tests/ServerControlConnectionTests.cs`
**依赖**: Task 1.2, Task 2.1, Task 2.2, Task 2.3
**验证**: 所有单元测试通过

### Task 3.2: 重构 TunnelServer
- [ ] 新增 `ProxyListenerManager` 实例字段
- [ ] 新增 `ServiceMappingTable` 实例字段
- [ ] 新增 `ProxyMonitor` 实例字段
- [ ] 修改构造函数，初始化新增组件
- [ ] 修改 `OnControlConnectionAccepted`
  - 传递 `AuthConfig` 到 `ServerControlConnection`
  - 传递 `ProxyListenerManager`、`ServiceMappingTable`、`ProxyMonitor` 引用
- [ ] 修改 `OnControlConnectionDisconnected`
  - 调用 `ProxyListenerManager.RemoveAllListenersForClientAsync`
  - 调用 `ServiceMappingTable.RemoveAllForClient`
- [ ] 新增公共属性和方法
  - `ProxyListenerManager` 属性
  - `ServiceMappingTable` 属性
  - `ProxyMonitor` 属性
  - `ActiveProxyListenerCount` 属性
- [ ] 修改 `DisposeAsync`，释放新增组件
- [ ] 移除对配置文件 `proxy.listen_port` 的依赖
- [ ] 更新 `TunnelServerTests.cs`
  - 新增组件初始化测试
  - 客户端断开后资源清理测试
  - ProxyListenerManager 集成测试

**文件**: `src/TunnelSharp.Shared/Server/TunnelServer.cs`, `tests/TunnelSharp.Server.Tests/TunnelServerTests.cs`
**依赖**: Task 3.1
**验证**: 所有单元测试通过

### Task 3.3: 重构 ProxyConnection
- [ ] 修改 `ProxyConnection` 类，集成 `DataRelayer`
  - 新增 `DataRelayer` 字段
  - 新增 `RunAsync(CancellationToken ct)` 方法，启动 DataRelayer
  - 新增 `BytesSent` / `BytesReceived` / `Duration` 属性
  - 修改 `DisposeAsync`，释放 DataRelayer
- [ ] 为所有修改添加 XML 文档注释

**文件**: `src/TunnelSharp.Shared/Server/ProxyConnection.cs`
**依赖**: Task 2.2
**验证**: 编译通过

## 阶段 4: 客户端适配 (P0)

### Task 4.1: 修改 ClientControlConnection
- [ ] 新增 `TaskCompletionSource<OpenTunnelResponse>` 字段用于等待响应
- [ ] 修改 `OnControlFrameReceived` 处理 `CommandType.OpenTunnel` 响应
- [ ] 修改 `HandleAuthResponseAsync`，处理 `CommandType.AuthAck`（兼容 `CommandType.Auth`）
- [ ] 新增 `OpenTunnelWithResponseAsync` 方法
  - 发送 OpenTunnel 帧
  - 等待服务端响应（超时 10 秒）
  - 返回 `OpenTunnelResponse`
- [ ] 为所有修改添加 XML 文档注释

**文件**: `src/TunnelSharp.Shared/Client/ClientControlConnection.cs`
**依赖**: Task 1.2
**验证**: 编译通过

### Task 4.2: 修改 TunnelClient
- [ ] 修改 `OpenTunnelAsync` 方法
  - 使用新的 `OpenTunnelRequest` 格式构建载荷（`serviceName\nbindPort\n0.0.0.0\ntcp`）
  - 调用 `ClientControlConnection.OpenTunnelWithResponseAsync` 等待响应
  - 成功时使用 `ActualPort` 创建 `LocalProxyListener`
  - 失败时抛出 `TunnelException`（包含 ErrorCode 和 ErrorMessage）
- [ ] 修改 `CloseTunnelAsync` 方法
  - 使用新的帧格式发送关闭请求
  - 等待服务端响应
- [ ] 为所有修改添加 XML 文档注释

**文件**: `src/TunnelSharp.Shared/Client/TunnelClient.cs`
**依赖**: Task 4.1
**验证**: 编译通过

### Task 4.3: 优化 LocalProxyConnection
- [ ] 将 `new byte[8192]` 替换为 `ArrayPool<byte>.Shared.Rent(8192)`
- [ ] 在 `finally` 块中调用 `ArrayPool<byte>.Shared.Return(buffer)`
- [ ] 在 `LocalToRemoteAsync` 和 `RemoteToLocalAsync` 中应用

**文件**: `src/TunnelSharp.Shared/Client/LocalProxyConnection.cs`
**依赖**: 无
**验证**: 编译通过

## 阶段 5: 可观测性增强 (P1)

### Task 5.1: 扩展 StructuredLogger
- [ ] 添加代理相关日志方法
  - `LogProxyListenerCreated(logger, port, serviceName, clientId)`
  - `LogProxyListenerRemoved(logger, port, serviceName)`
  - `LogProxyConnectionAccepted(logger, port, remoteEndPoint)`
  - `LogProxyConnectionClosed(logger, port, remoteEndPoint, bytesSent, bytesReceived)`
  - `LogOpenTunnelRequest(logger, serviceName, port, clientId)`
  - `LogOpenTunnelSuccess(logger, serviceName, actualPort)`
  - `LogOpenTunnelFailed(logger, serviceName, errorCode, errorMessage)`
  - `LogCloseTunnelRequest(logger, serviceName)`
  - `LogDataRelayError(logger, streamId, error)`
- [ ] 为所有新增方法添加 XML 文档注释

**文件**: `src/TunnelSharp.Shared/Observability/StructuredLogger.cs`
**依赖**: Task 1.1
**验证**: 编译通过

### Task 5.2: 集成日志到核心组件
- [ ] 在 `ProxyListenerManager` 中集成日志
  - 监听器创建/删除日志
  - 端口冲突警告日志
  - 外部连接接受日志
- [ ] 在 `ServerControlConnection` 中集成日志
  - OpenTunnel/CloseTunnel 请求日志
  - 认证成功/失败日志
  - 参数验证失败日志
- [ ] 在 `DataRelayer` 中集成日志
  - 转发开始/结束日志（DEBUG）
  - 错误日志（ERROR）
  - 字节统计日志（DEBUG）
- [ ] 确保日志中不包含敏感数据（Token、密码）

**文件**: `src/TunnelSharp.Shared/Server/ProxyListenerManager.cs`, `src/TunnelSharp.Shared/Server/ServerControlConnection.cs`, `src/TunnelSharp.Shared/Server/DataRelayer.cs`
**依赖**: Task 5.1
**验证**: 编译通过，日志输出正确

## 阶段 6: CLI 集成 (P1)

### Task 6.1: 更新 Program.cs
- [ ] 修改服务端启动逻辑
  - 移除对 `proxy.listen_port` 配置的依赖
  - 确保 `AuthConfig` 正确传递到 `TunnelServer`
  - 添加代理监听器状态日志
- [ ] 修改客户端启动逻辑
  - 适配新的 `OpenTunnelAsync` 签名
  - 处理隧道打开失败的异常
  - 显示实际绑定的端口信息
- [ ] 更新配置文件示例

**文件**: `src/TunnelSharp.Cli/Program.cs`, `config/tunnel-server.toml`, `config/tunnel-client.toml`
**依赖**: Task 3.2, Task 4.2
**验证**: 服务端和客户端可通过 CLI 正常启动

## 阶段 7: 端到端测试 (P0)

### Task 7.1: 端到端功能测试
- [ ] 创建 `TcpProxyE2ETests.cs`
- [ ] 实现 `IAsyncLifetime` 接口，启动完整的服务端+客户端+本地服务
- [ ] 测试用例
  - `E2E_ServerStarts_ControlPortListening` — 服务端启动后 7070 端口可连接
  - `E2E_ClientConnects_AuthenticatesSuccessfully` — 客户端连接并认证成功
  - `E2E_OpenTunnel_CreatesProxyListener` — OpenTunnel 后代理端口可连接
  - `E2E_ExternalConnection_DataRelayedCorrectly` — 外部连接数据正确转发
  - `E2E_DataIntegrity_LargeTransfer` — 大数据传输完整性验证（10MB）
  - `E2E_MultipleTunnels_DifferentPorts` — 多隧道不同端口并发工作
  - `E2E_CloseTunnel_StopsProxyListener` — CloseTunnel 后端口不再监听
  - `E2E_ClientDisconnect_ReleasesAllResources` — 客户端断开后所有资源释放

**文件**: `tests/TunnelSharp.Server.Tests/Integration/TcpProxyE2ETests.cs`
**依赖**: Task 3.2, Task 4.2
**验证**: 所有端到端测试通过

### Task 7.2: 异常场景测试
- [ ] 创建 `TcpProxyErrorTests.cs`
- [ ] 测试用例
  - `Error_PortConflict_ReturnsErrorResponse` — 端口冲突返回错误
  - `Error_NotAuthenticated_RejectsOpenTunnel` — 未认证拒绝 OpenTunnel
  - `Error_InvalidServiceName_ReturnsErrorResponse` — 无效服务名返回错误
  - `Error_InvalidPort_ReturnsErrorResponse` — 无效端口返回错误
  - `Error_ConnectionInterrupted_ResourcesReleased` — 连接中断后资源释放
  - `Error_ServiceNameConflict_ReturnsErrorResponse` — 服务名冲突返回错误
  - `Error_ConcurrentConnections_Stable` — 100 并发连接稳定性

**文件**: `tests/TunnelSharp.Server.Tests/Integration/TcpProxyErrorTests.cs`
**依赖**: Task 7.1
**验证**: 所有异常场景测试通过

### Task 7.3: 性能测试
- [ ] 在 `TcpProxyE2ETests.cs` 中添加性能测试
  - `Perf_Latency_100Concurrent_P50Under1ms_P99Under10ms` — 延迟测试
  - `Perf_Throughput_SingleConnection_Exceeds500MBps` — 吞吐量测试
  - `Perf_ConcurrentConnections_1000Clients_Stable` — 并发连接测试
- [ ] 使用 `Stopwatch` 测量延迟
- [ ] 使用 `Interlocked` 统计吞吐量

**文件**: `tests/TunnelSharp.Server.Tests/Integration/TcpProxyE2ETests.cs`
**依赖**: Task 7.1
**验证**: 性能指标达标

## 阶段 8: 测试覆盖率验证 (P1)

### Task 8.1: 确保测试覆盖率 >= 80%
- [ ] 运行所有单元测试和集成测试
- [ ] 生成测试覆盖率报告
- [ ] 识别覆盖率不足的模块
- [ ] 补充缺失的测试用例
- [ ] 重点关注
  - `ProxyListenerManager` — 创建/删除/冲突/并发
  - `ServerControlConnection` — OpenTunnel/CloseTunnel/Auth
  - `DataRelayer` — 双向转发/异常处理
  - `OpenTunnelPayload` — 序列化/反序列化/边界值
  - `ServiceMappingTable` — 增删查/并发/批量清理

**依赖**: Task 7.2
**验证**: 覆盖率报告 >= 80%

## 任务依赖关系

```
Task 1.1 (ErrorCode) ─────────────────────────────────────┐
Task 1.2 (OpenTunnelPayload) ← Task 1.1 ──────────────────┤
Task 1.3 (ServiceMapping) ─────────────────────────────────┤
                                                           │
Task 2.1 (ProxyListenerManager) ← Task 1.3 ───────────────┤
Task 2.2 (DataRelayer) ────────────────────────────────────┤
Task 2.3 (ProxyMonitor) ───────────────────────────────────┤
                                                           │
Task 3.1 (ServerControlConnection) ← 1.2, 2.1, 2.2, 2.3 ─┤
Task 3.2 (TunnelServer) ← Task 3.1 ───────────────────────┤
Task 3.3 (ProxyConnection) ← Task 2.2 ────────────────────┤
                                                           │
Task 4.1 (ClientControlConnection) ← Task 1.2 ────────────┤
Task 4.2 (TunnelClient) ← Task 4.1 ───────────────────────┤
Task 4.3 (LocalProxyConnection) ───────────────────────────┤
                                                           │
Task 5.1 (StructuredLogger) ← Task 1.1 ───────────────────┤
Task 5.2 (日志集成) ← Task 5.1 ───────────────────────────┤
                                                           │
Task 6.1 (Program.cs) ← Task 3.2, Task 4.2 ──────────────┤
                                                           │
Task 7.1 (E2E 功能测试) ← Task 3.2, Task 4.2 ────────────┤
Task 7.2 (异常测试) ← Task 7.1 ───────────────────────────┤
Task 7.3 (性能测试) ← Task 7.1 ───────────────────────────┤
                                                           │
Task 8.1 (覆盖率) ← Task 7.2 ─────────────────────────────┘
```

## 关键路径

**P0 最短路径**：
1. Task 1.1 → Task 1.2 → Task 1.3（并行）
2. Task 2.1 + Task 2.2 + Task 2.3（并行）
3. Task 3.1 → Task 3.2 → Task 3.3
4. Task 4.1 → Task 4.2 + Task 4.3（并行）
5. Task 7.1 → Task 7.2 → Task 7.3

**预估工作量**：
- 阶段 1-2（基础组件）：6 个文件，约 800 行代码
- 阶段 3（核心重构）：3 个文件修改，约 400 行代码
- 阶段 4（客户端适配）：3 个文件修改，约 200 行代码
- 阶段 5-6（可观测性+CLI）：3 个文件修改，约 150 行代码
- 阶段 7-8（测试）：2 个测试文件，约 600 行代码
