# TCP 代理端到端打通功能 — 检查清单

## 阶段 1: 基础数据结构与协议

### ErrorCode 扩展
- [ ] `ErrorCode.cs` 已添加 8 个 TCP 代理相关错误码（PortConflict ~ NotAuthenticated）
- [ ] 每个新增枚举值有 XML 文档注释
- [ ] 编译通过，无警告

### OpenTunnelPayload 帧载荷协议
- [ ] `OpenTunnelRequest` 类已实现，支持 Parse/Serialize
- [ ] `OpenTunnelResponse` 类已实现，支持 Parse/Serialize + Ok/Fail 工厂方法
- [ ] 载荷格式：请求 `"serviceName\nport\nbindAddr\ntype"`，响应 `"OK\n{port}"` 或 `"ERROR\n{code}\n{msg}"`
- [ ] 参数验证：服务名非空、端口 0-65535、类型 tcp/udp/http/https
- [ ] 所有公共 API 有 XML 文档注释
- [ ] `OpenTunnelPayloadTests.cs` 单元测试通过
  - [ ] 序列化/反序列化往返测试
  - [ ] 边界值测试（空服务名、端口 0、端口 65535）
  - [ ] 格式错误测试（缺少字段、无效端口）
  - [ ] 成功/失败响应解析测试

### ServiceMapping 数据结构
- [ ] `ServiceMapping` 类已实现，包含所有必需属性
- [ ] `ServiceMappingTable` 类已实现，双索引（byServiceName + byPort）
- [ ] `TryAdd` 双索引原子添加
- [ ] `TryRemoveByServiceName` / `TryRemoveByPort` 双索引原子移除
- [ ] `RemoveAllForClient` 批量清理
- [ ] 所有公共 API 有 XML 文档注释
- [ ] `ServiceMappingTests.cs` 单元测试通过
  - [ ] 添加/移除/查询基本操作
  - [ ] 双索引一致性验证
  - [ ] 并发安全测试
  - [ ] 客户端批量清理测试

## 阶段 2: 核心服务端组件

### ProxyListenerManager
- [ ] `ProxyListenerEntry` 类已实现
- [ ] `ProxyListenerResult` 结构体已实现，含 Ok/Fail 工厂方法
- [ ] `ProxyListenerManager` 类已实现
  - [ ] `CreateListenerAsync` — 创建监听器，支持端口冲突检测和动态端口分配
  - [ ] `RemoveListenerAsync` — 释放指定端口监听器
  - [ ] `RemoveAllListenersForClientAsync` — 批量释放客户端所有监听器
  - [ ] `IsPortInUse` — 端口占用检查
  - [ ] `GetAllListeners` / `GetListener` — 查询接口
  - [ ] `ListenerCount` 属性
- [ ] 外部连接回调 `onConnection` 委托正确传递
- [ ] 所有公共 API 有 XML 文档注释
- [ ] `ProxyListenerManagerTests.cs` 单元测试通过
  - [ ] 创建/删除监听器基本操作
  - [ ] 端口冲突检测
  - [ ] 动态端口分配（端口 0）
  - [ ] 客户端关联与批量删除
  - [ ] 并发创建/删除测试

### DataRelayer
- [ ] `DataRelayer` 类已实现
  - [ ] `RunAsync` — 双向数据转发主循环
  - [ ] `SocketToStreamAsync` — Socket → MultiplexedStream
  - [ ] `StreamToSocketAsync` — MultiplexedStream → Socket
  - [ ] 使用 `ArrayPool<byte>.Shared.Rent(8192)` 获取缓冲区
  - [ ] `finally` 块中归还 `ArrayPool` 缓冲区
  - [ ] `Task.WhenAny` 检测断开
  - [ ] `Interlocked` 字节计数
  - [ ] `Stopwatch` 计时
- [ ] `BytesSent` / `BytesReceived` / `Duration` 属性
- [ ] `DisposeAsync` 正确释放 Socket 和 Stream
- [ ] 所有公共 API 有 XML 文档注释
- [ ] `DataRelayerTests.cs` 单元测试通过
  - [ ] 双向数据转发正确性
  - [ ] 缓冲区回收验证
  - [ ] 一端断开后另一端正确关闭
  - [ ] 异常处理
  - [ ] 字节计数准确性

### ProxyMonitor
- [ ] `ProxySnapshot` 结构体已实现
- [ ] `ProxyMonitor` 类已实现
  - [ ] `OnConnectionEstablished` / `OnConnectionClosed` / `OnConnectionFailed`
  - [ ] `OnBytesSent` / `OnBytesReceived`
  - [ ] `GetSnapshot` — 返回当前快照
  - [ ] 使用 `Interlocked` 线程安全计数
  - [ ] 峰值记录
- [ ] 所有公共 API 有 XML 文档注释
- [ ] `ProxyMonitorTests.cs` 单元测试通过
  - [ ] 计数准确性
  - [ ] 并发安全
  - [ ] 快照一致性
  - [ ] 峰值记录

## 阶段 3: 服务端核心重构

### ServerControlConnection
- [ ] 构造函数已接收 `AuthConfig` 参数
- [ ] `HandleAuthAsync` 完整实现
  - [ ] 使用 `TokenAuth.Validate` 验证 Token
  - [ ] 认证失败发送 `AuthAck` + `ErrorCode.AuthFailed`
  - [ ] 认证成功发送 `AuthAck` + "OK"
  - [ ] 处理格式错误（parts.Length < 2）
- [ ] `HandleOpenTunnelAsync` 完整实现（不再是空实现）
  - [ ] 解析 `OpenTunnelRequest`
  - [ ] 验证客户端已认证
  - [ ] 验证请求参数
  - [ ] 检查服务名是否已存在
  - [ ] 调用 `ProxyListenerManager.CreateListenerAsync`
  - [ ] 外部连接回调：创建 MultiplexedStream + DataRelayer
  - [ ] 注册 `ServiceMapping`
  - [ ] 发送成功/失败响应
  - [ ] 异常捕获与错误响应
- [ ] `HandleCloseTunnelAsync` 完整实现（不再是空实现）
  - [ ] 解析服务名
  - [ ] 查找 ServiceMapping
  - [ ] 调用 `ProxyListenerManager.RemoveListenerAsync`
  - [ ] 移除 ServiceMapping
  - [ ] 发送成功/失败响应
- [ ] 新增 `OnTunnelOpened` / `OnTunnelClosed` 事件
- [ ] 集成 `ProxyMonitor` 统计
- [ ] 所有修改有 XML 文档注释
- [ ] `ServerControlConnectionTests.cs` 更新通过
  - [ ] OpenTunnel 处理成功测试
  - [ ] OpenTunnel 参数验证失败测试
  - [ ] OpenTunnel 端口冲突测试
  - [ ] CloseTunnel 处理测试
  - [ ] Token 认证验证测试
  - [ ] 未认证请求拒绝测试

### TunnelServer
- [ ] 新增 `ProxyListenerManager` 实例
- [ ] 新增 `ServiceMappingTable` 实例
- [ ] 新增 `ProxyMonitor` 实例
- [ ] `OnControlConnectionAccepted` 传递 `AuthConfig` 和新增组件引用
- [ ] `OnControlConnectionDisconnected` 清理客户端所有监听器和映射
- [ ] 新增公共属性：`ProxyListenerManager`、`ServiceMappingTable`、`ProxyMonitor`
- [ ] `DisposeAsync` 释放新增组件
- [ ] 移除对 `proxy.listen_port` 配置的依赖
- [ ] `TunnelServerTests.cs` 更新通过

### ProxyConnection
- [ ] 集成 `DataRelayer`
- [ ] 新增 `RunAsync(CancellationToken ct)` 方法
- [ ] 新增 `BytesSent` / `BytesReceived` / `Duration` 属性
- [ ] `DisposeAsync` 释放 DataRelayer

## 阶段 4: 客户端适配

### ClientControlConnection
- [ ] 新增 `TaskCompletionSource<OpenTunnelResponse>` 等待机制
- [ ] 处理 `CommandType.OpenTunnel` 响应帧
- [ ] 处理 `CommandType.AuthAck`（兼容 `CommandType.Auth`）
- [ ] 新增 `OpenTunnelWithResponseAsync` 方法（超时 10 秒）

### TunnelClient
- [ ] `OpenTunnelAsync` 使用新的 `OpenTunnelRequest` 格式
- [ ] `OpenTunnelAsync` 等待服务端响应
- [ ] 成功时使用 `ActualPort` 创建 `LocalProxyListener`
- [ ] 失败时抛出包含 ErrorCode 的异常
- [ ] `CloseTunnelAsync` 使用新的帧格式

### LocalProxyConnection
- [ ] `new byte[8192]` 已替换为 `ArrayPool<byte>.Shared.Rent(8192)`
- [ ] `finally` 块中调用 `ArrayPool<byte>.Shared.Return(buffer)`
- [ ] `LocalToRemoteAsync` 和 `RemoteToLocalAsync` 均已优化

## 阶段 5: 可观测性增强

### StructuredLogger
- [ ] 新增 9 个代理相关日志方法
  - [ ] `LogProxyListenerCreated`
  - [ ] `LogProxyListenerRemoved`
  - [ ] `LogProxyConnectionAccepted`
  - [ ] `LogProxyConnectionClosed`
  - [ ] `LogOpenTunnelRequest`
  - [ ] `LogOpenTunnelSuccess`
  - [ ] `LogOpenTunnelFailed`
  - [ ] `LogCloseTunnelRequest`
  - [ ] `LogDataRelayError`
- [ ] 所有新增方法有 XML 文档注释

### 日志集成
- [ ] `ProxyListenerManager` 中集成日志
- [ ] `ServerControlConnection` 中集成日志
- [ ] `DataRelayer` 中集成日志
- [ ] 日志中不包含敏感数据（Token、密码）

## 阶段 6: CLI 集成

### Program.cs
- [ ] 服务端启动逻辑已移除 `proxy.listen_port` 依赖
- [ ] `AuthConfig` 正确传递到 `TunnelServer`
- [ ] 客户端启动逻辑适配新的 `OpenTunnelAsync` 签名
- [ ] 隧道打开失败异常正确处理
- [ ] 配置文件示例已更新

## 阶段 7: 端到端测试

### 功能测试 (TcpProxyE2ETests)
- [ ] `E2E_ServerStarts_ControlPortListening` — 服务端启动后控制端口可连接
- [ ] `E2E_ClientConnects_AuthenticatesSuccessfully` — 客户端连接并认证成功
- [ ] `E2E_OpenTunnel_CreatesProxyListener` — OpenTunnel 后代理端口可连接
- [ ] `E2E_ExternalConnection_DataRelayedCorrectly` — 外部连接数据正确转发
- [ ] `E2E_DataIntegrity_LargeTransfer` — 大数据传输完整性（10MB）
- [ ] `E2E_MultipleTunnels_DifferentPorts` — 多隧道不同端口并发工作
- [ ] `E2E_CloseTunnel_StopsProxyListener` — CloseTunnel 后端口不再监听
- [ ] `E2E_ClientDisconnect_ReleasesAllResources` — 客户端断开后资源释放

### 异常场景测试 (TcpProxyErrorTests)
- [ ] `Error_PortConflict_ReturnsErrorResponse` — 端口冲突返回错误
- [ ] `Error_NotAuthenticated_RejectsOpenTunnel` — 未认证拒绝 OpenTunnel
- [ ] `Error_InvalidServiceName_ReturnsErrorResponse` — 无效服务名返回错误
- [ ] `Error_InvalidPort_ReturnsErrorResponse` — 无效端口返回错误
- [ ] `Error_ConnectionInterrupted_ResourcesReleased` — 连接中断后资源释放
- [ ] `Error_ServiceNameConflict_ReturnsErrorResponse` — 服务名冲突返回错误
- [ ] `Error_ConcurrentConnections_Stable` — 100 并发连接稳定性

### 性能测试
- [ ] `Perf_Latency_100Concurrent_P50Under1ms_P99Under10ms` — 延迟测试
- [ ] `Perf_Throughput_SingleConnection_Exceeds500MBps` — 吞吐量测试
- [ ] `Perf_ConcurrentConnections_1000Clients_Stable` — 并发连接测试

## 阶段 8: 测试覆盖率

### 覆盖率验证
- [ ] 所有单元测试通过
- [ ] 所有集成测试通过
- [ ] 测试覆盖率 >= 80%
- [ ] 关键模块覆盖率
  - [ ] `ProxyListenerManager` >= 80%
  - [ ] `ServerControlConnection` >= 80%
  - [ ] `DataRelayer` >= 80%
  - [ ] `OpenTunnelPayload` >= 90%
  - [ ] `ServiceMappingTable` >= 80%

## 代码规范检查

- [ ] 所有新增类使用 `sealed` 修饰符（除非需要继承）
- [ ] 文件作用域命名空间
- [ ] 异步方法以 `Async` 结尾
- [ ] 使用 `CancellationToken` 传播取消信号
- [ ] 使用 `ArrayPool<byte>` 替代 `new byte[]`
- [ ] 使用 `ValueTask` 替代 `Task`（热路径）
- [ ] 所有公共 API 有 XML 文档注释
- [ ] 日志中不包含敏感数据
- [ ] 使用 `CryptographicOperations.FixedTimeEquals` 验证 Token
- [ ] 网络输入有边界检查
- [ ] 编译无警告（`TreatWarningsAsErrors`）
