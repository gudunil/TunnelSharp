# Tasks

- [ ] Task 1: 创建解决方案结构 (T1.1.1)
  - [ ] SubTask 1.1: 创建 TunnelSharp.sln 和 Directory.Build.props（.NET 9, Nullable, ImplicitUsings, 单文件发布配置）
  - [ ] SubTask 1.2: 创建 6 个源代码项目：Shared、Server、Client、Management.UI、Client.UI、Cli
  - [ ] SubTask 1.3: 创建 4 个测试项目：Shared.Tests、Server.Tests、Client.Tests、Benchmarks
  - [ ] SubTask 1.4: 配置 NuGet 包引用（Tomlyn、Noise.NET、CommunityToolkit、xUnit、FluentAssertions、NSubstitute、BenchmarkDotNet 等）
  - [ ] SubTask 1.5: 配置 .editorconfig 和代码风格规则
  - [ ] SubTask 1.6: 验证 `dotnet build` 通过，`dotnet test` 空测试通过

- [ ] Task 2: 协议帧结构定义 (T1.1.2)
  - [ ] SubTask 2.1: 实现 `FrameHeader` 结构体（`[StructLayout(LayoutKind.Sequential, Pack=1)]`，12 字节）
  - [ ] SubTask 2.2: 实现 `CommandType` 枚举（AUTH/AUTH_ACK/CONNECT/DATA/WINDOW/PING/PONG/CONFIG/METRICS）
  - [ ] SubTask 2.3: 实现 `ErrorCode` 枚举
  - [ ] SubTask 2.4: 实现 `FrameHeader.Parse()` 零拷贝解析（`MemoryMarshal.AsRef<T>`）
  - [ ] SubTask 2.5: 实现 `FrameHeader.WriteTo()` 零拷贝写入
  - [ ] SubTask 2.6: 实现 `FrameFlags` 常量定义（SYN/FIN/RST/ACK）
  - [ ] SubTask 2.7: 编写单元测试验证零拷贝解析和写入正确性

- [ ] Task 3: 帧读取器与写入器 (T1.1.3)
  - [ ] SubTask 3.1: 实现 `FrameReader`（基于 PipeReader，从 ReadOnlySequence<byte> 解析帧）
  - [ ] SubTask 3.2: 实现 `FrameWriter`（基于 PipeWriter，零拷贝写入帧）
  - [ ] SubTask 3.3: 处理跨段帧（帧头/帧体跨越多个 ReadOnlyMemory 段）
  - [ ] SubTask 3.4: 实现帧分片（大 Payload 超过单帧限制时的分片逻辑）
  - [ ] SubTask 3.5: 编写单元测试覆盖：完整帧、跨段帧、分片帧、空帧、畸形帧

- [x] Task 4: TOML 配置模型与解析 (T1.1.4)
  - [x] SubTask 4.1: 定义 `ServerConfig` 强类型模型（含 TomlPropertyName 特性）
  - [x] SubTask 4.2: 定义 `ClientConfig` 强类型模型（含多服务端 `[[client.servers]]`）
  - [x] SubTask 4.3: 定义 `ConnectionPolicy` 模型
  - [x] SubTask 4.4: 实现 `TomlConfigProvider`（加载/保存/校验）
  - [x] SubTask 4.5: 实现 `ConfigValidator`（端口范围/必填字段/跨字段校验）
  - [x] SubTask 4.6: 编写单元测试验证配置解析和序列化

- [ ] Task 5: 内存管理模块 (T1.1.5)
  - [ ] SubTask 5.1: 实现 `BufferPool`（分级 ArrayPool：小/中/大）
  - [ ] SubTask 5.2: 实现 `RentedBuffer` 结构体（自动归还 + IDisposable）
  - [ ] SubTask 5.3: 实现 `ObjectPoolPolicy`（SocketAsyncEventArgs 池化策略）
  - [ ] SubTask 5.4: 实现 `ConnectionObjectPool`
  - [ ] SubTask 5.5: 编写单元测试验证租借归还、边界条件、并发安全

- [ ] Task 6: 加密模块 (T1.2.1)
  - [ ] SubTask 6.1: 实现 `NoiseCipher`（封装 Noise.NET，支持 XX/XK 模式）
  - [ ] SubTask 6.2: 实现 `TlsHelper`（SslStream 辅助工具）
  - [ ] SubTask 6.3: 实现 `TokenAuth`（Token 认证，CryptographicOperations.FixedTimeEquals）
  - [ ] SubTask 6.4: 实现 `PasswordAuth`（密码认证，bcrypt 验证）
  - [ ] SubTask 6.5: 编写单元测试覆盖：握手成功/失败、加密解密一致性、认证通过/拒绝

- [ ] Task 7: 可观测性基础 (T1.2.2)
  - [ ] SubTask 7.1: 实现 `MetricsCollector`（基于 System.Diagnostics.Metrics）
  - [ ] SubTask 7.2: 实现 `StructuredLogger`（结构化日志扩展）
  - [ ] SubTask 7.3: 实现 `ActivityTracer`（分布式追踪，System.Diagnostics.Activity）
  - [ ] SubTask 7.4: 定义核心指标：connections_active、bytes_sent/received、frame_parse_duration
  - [ ] SubTask 7.5: 编写单元测试验证指标导出

- [ ] Task 8: 扩展方法库 (T1.2.3)
  - [ ] SubTask 8.1: 实现 `SpanExtensions`（零拷贝切片/比较/查找）
  - [ ] SubTask 8.2: 实现 `PipeExtensions`（PipeReader/PipeWriter 便捷方法）
  - [ ] SubTask 8.3: 实现 `SocketExtensions`（高性能 Socket 配置扩展）
  - [ ] SubTask 8.4: 编写单元测试覆盖核心场景

- [ ] Task 9: TCP 传输层 (T1.2.4)
  - [ ] SubTask 9.1: 实现 `ITransport` 接口
  - [ ] SubTask 9.2: 实现 `TcpTransport`（基于 System.IO.Pipelines + SocketAsyncEventArgs）
  - [ ] SubTask 9.3: 实现读循环（ReadLoopAsync：PipeReader → 帧解析 → 事件分发）
  - [ ] SubTask 9.4: 实现写循环（WriteLoopAsync：Channel<Frame> → 帧写入 → PipeWriter）
  - [ ] SubTask 9.5: 实现连接建立/关闭/异常处理
  - [ ] SubTask 9.6: 编写单元测试验证 TCP 连接、双向帧传输、优雅关闭

- [ ] Task 10: 帧级多路复用器 (T1.2.5)
  - [ ] SubTask 10.1: 实现 `Multiplexer`（客户端侧：管理 StreamId 分配，奇数 ID）
  - [ ] SubTask 10.2: 实现 `Demultiplexer`（服务端侧：帧路由到对应虚拟流）
  - [ ] SubTask 10.3: 实现 `MultiplexedStream`（虚拟流，支持读写，基于 Channel<Frame>）
  - [ ] SubTask 10.4: 实现流量控制（WINDOW 帧，滑动窗口）
  - [ ] SubTask 10.5: 实现流生命周期管理（SYN/FIN/RST）
  - [ ] SubTask 10.6: 编写单元测试验证多流并发传输、流量控制、流关闭

- [ ] Task 11: 服务端核心 (T1.3.1)
  - [ ] SubTask 11.1: 实现 `ServerApp`（服务端入口，生命周期管理）
  - [ ] SubTask 11.2: 实现 `SessionManager`（客户端会话注册/注销/心跳超时）
  - [ ] SubTask 11.3: 实现 `ProxyListener`（监听端口，按协议分发连接）
  - [ ] SubTask 11.4: 实现 `HeartbeatService`（PING/PONG 心跳检测）
  - [ ] SubTask 11.5: 编写单元测试验证客户端连接、认证、心跳

- [ ] Task 12: 服务端控制连接 (T1.3.2)
  - [ ] SubTask 12.1: 实现 `ControlConnection`（处理 AUTH/CONFIG/PING 命令）
  - [ ] SubTask 12.2: 实现 `AuthService`（Token + 密码双重认证）
  - [ ] SubTask 12.3: 实现 `ConfigDispatcher`（配置下发通知）
  - [ ] SubTask 12.4: 编写单元测试验证认证通过/拒绝、配置下发

- [ ] Task 13: 客户端核心 (T1.3.3)
  - [ ] SubTask 13.1: 实现 `ClientApp`（客户端入口，生命周期管理）
  - [ ] SubTask 13.2: 实现 `ControlConnection`（客户端侧：登录/注册代理/心跳）
  - [ ] SubTask 13.3: 实现 `ConfigSync`（配置同步与热重载）
  - [ ] SubTask 13.4: 实现 `ServiceRegistry`（本地服务注册）
  - [ ] SubTask 13.5: 编写单元测试验证客户端连接、认证、服务注册

- [ ] Task 14: TCP 代理端到端打通 (T1.3.4)
  - [ ] SubTask 14.1: 实现 `TcpProxy`（服务端：监听端口 → 通过多路复用转发到客户端）
  - [ ] SubTask 14.2: 实现 `LocalTcpForwarder`（客户端：接收多路复用数据 → 转发到本地服务）
  - [ ] SubTask 14.3: 实现 `ZeroCopyRelay`（PipeReader → PipeWriter 零拷贝转发）
  - [ ] SubTask 14.4: 实现端到端数据流：外部用户 → 服务端 → 多路复用 → 客户端 → 本地服务
  - [ ] SubTask 14.5: 编写集成测试验证 `curl http://server:port` 可访问客户端本地 HTTP 服务

- [ ] Task 15: 命令行入口 (T1.3.5)
  - [ ] SubTask 15.1: 实现 `TunnelSharp.Cli`（支持 server/client 子命令）
  - [ ] SubTask 15.2: 支持 `--config` 参数指定配置文件
  - [ ] SubTask 15.3: 支持 `--version` 和 `--help`
  - [ ] SubTask 15.4: 编写测试验证命令行参数解析

# Task Dependencies
- [Task 2] depends on [Task 1]
- [Task 3] depends on [Task 2]
- [Task 4] depends on [Task 1]
- [Task 5] depends on [Task 1]
- [Task 6] depends on [Task 1]
- [Task 7] depends on [Task 1]
- [Task 8] depends on [Task 1]
- [Task 9] depends on [Task 3, Task 5]
- [Task 10] depends on [Task 9]
- [Task 11] depends on [Task 10]
- [Task 12] depends on [Task 11]
- [Task 13] depends on [Task 10]
- [Task 14] depends on [Task 12, Task 13]
- [Task 15] depends on [Task 11, Task 13]

# Parallelizable Work
- Task 2, Task 4, Task 5 可并行（均仅依赖 Task 1）
- Task 6, Task 7, Task 8 可并行（均仅依赖 Task 1）
- Task 11 和 Task 13 可并行（分别依赖 Task 10 的服务端和客户端侧功能）
