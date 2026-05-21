# Phase 1: 核心基础 Spec

## Why
TunnelSharp 需要一个坚实的技术基础，包括协议定义、帧解析、传输层、多路复用、加密、配置和内存管理等核心模块。Phase 1 完成后，将实现客户端与服务端之间的基础 TCP 代理通信，为后续协议支持和安全穿透功能奠定基础。

## What Changes
- 创建完整的 .NET 9 解决方案结构（6 个项目 + 4 个测试项目）
- 实现自定义多路复用协议帧结构（12 字节帧头，零拷贝解析）
- 实现帧读取器与写入器（基于 System.IO.Pipelines）
- 实现 TOML 配置模型与解析（服务端/客户端配置）
- 实现分级内存管理模块（BufferPool/RentedBuffer/ObjectPool）
- 实现加密模块（NoiseCipher/TlsHelper/TokenAuth/PasswordAuth）
- 实现可观测性基础（MetricsCollector/StructuredLogger/ActivityTracer）
- 实现扩展方法库（Span/Pipe/Socket 扩展）
- 实现 TCP 传输层（基于 Pipelines + SocketAsyncEventArgs）
- 实现帧级多路复用器（Multiplexer/Demultiplexer/MultiplexedStream）
- 实现服务端核心（ServerApp/SessionManager/ProxyListener/HeartbeatService）
- 实现服务端控制连接（ControlConnection/AuthService/ConfigDispatcher）
- 实现客户端核心（ClientApp/ControlConnection/ConfigSync/ServiceRegistry）
- 实现 TCP 代理端到端打通（TcpProxy/LocalTcpForwarder/ZeroCopyRelay）
- 实现命令行入口（server/client 子命令）

## Impact
- Affected specs: 协议帧格式、配置系统、传输层、多路复用、加密模块
- Affected code: 新建全部项目结构，无已有代码受影响

## ADDED Requirements

### Requirement: 解决方案结构
系统 SHALL 创建包含以下项目的 .NET 9 解决方案：
- `src/TunnelSharp.Shared` - 共享库
- `src/TunnelSharp.Server` - 服务端
- `src/TunnelSharp.Client` - 客户端
- `src/TunnelSharp.Management.UI` - 服务端管理 UI（占位）
- `src/TunnelSharp.Client.UI` - 客户端 UI（占位）
- `src/TunnelSharp.Cli` - 命令行入口
- `tests/TunnelSharp.Shared.Tests` - 共享库测试
- `tests/TunnelSharp.Server.Tests` - 服务端测试
- `tests/TunnelSharp.Client.Tests` - 客户端测试
- `tests/TunnelSharp.Benchmarks` - 基准测试

#### Scenario: 构建通过
- **WHEN** 执行 `dotnet build`
- **THEN** 所有项目编译成功，无错误无警告

#### Scenario: 空测试通过
- **WHEN** 执行 `dotnet test`
- **THEN** 所有测试项目运行成功（即使无测试用例）

### Requirement: 协议帧结构
系统 SHALL 定义 12 字节固定帧头的二进制帧格式：
- Ver (4 bits): 协议版本 = 1
- Flags (4 bits): SYN=0x01, FIN=0x02, RST=0x04, ACK=0x08
- Cmd (8 bits): AUTH=0x01, AUTH_ACK=0x02, CONNECT=0x03, DATA=0x04, WINDOW=0x05, PING=0x06, PONG=0x07, CONFIG=0x08, METRICS=0x09
- Stream ID (32 bits): 客户端奇数，服务端偶数
- Length (32 bits): Payload 长度

#### Scenario: 零拷贝解析
- **WHEN** 使用 `FrameHeader.Parse()` 解析帧头
- **THEN** 使用 `MemoryMarshal.AsRef<T>` 实现，0 字节堆分配

#### Scenario: 零拷贝写入
- **WHEN** 使用 `FrameHeader.WriteTo()` 写入帧头
- **THEN** 直接写入目标 Span，无中间分配

### Requirement: 帧读取器与写入器
系统 SHALL 实现基于 `PipeReader`/`PipeWriter` 的帧读写器：
- `FrameReader`: 从 `ReadOnlySequence<byte>` 解析帧，处理跨段帧
- `FrameWriter`: 零拷贝写入帧到 `PipeWriter`
- 支持帧分片（大 Payload 超过单帧限制时）
- 处理畸形帧（长度不足、校验失败等）

#### Scenario: 完整帧解析
- **WHEN** 接收到包含完整帧头和帧体的数据
- **THEN** 成功解析出 Frame 对象

#### Scenario: 跨段帧解析
- **WHEN** 帧头或帧体跨越多个 `ReadOnlyMemory` 段
- **THEN** 仍能正确解析帧

#### Scenario: 不完整帧处理
- **WHEN** 接收数据不足以构成完整帧
- **THEN** 等待更多数据，不丢弃已有数据

### Requirement: TOML 配置模型与解析
系统 SHALL 定义强类型配置模型并支持 TOML 解析：
- `ServerConfig`: 服务端配置（bind_addr/bind_port/transport/auth/limits/services）
- `ClientConfig`: 客户端配置（多服务端 `[[client.servers]]`/services/connection_policy/p2p）
- `ConnectionPolicy`: 连接策略配置
- `TomlConfigProvider`: 加载/保存/校验配置
- `ConfigValidator`: 端口范围/必填字段/跨字段校验

#### Scenario: 解析服务端配置
- **WHEN** 提供有效的 `tunnel-server.toml`
- **THEN** 正确解析为 `ServerConfig` 对象

#### Scenario: 解析客户端配置
- **WHEN** 提供有效的 `tunnel-client.toml`（含多服务端）
- **THEN** 正确解析为 `ClientConfig` 对象，包含所有服务端端点

#### Scenario: 校验非法配置
- **WHEN** 配置中端口超出 1-65535 范围
- **THEN** 校验器返回错误信息

### Requirement: 内存管理模块
系统 SHALL 实现分级内存池和对象池：
- `BufferPool`: 三级 ArrayPool（小≤4096/中≤65536/大≤1MB）
- `RentedBuffer`: 自动归还的租用缓冲区（IDisposable）
- `ObjectPoolPolicy`: SocketAsyncEventArgs 池化策略
- `ConnectionObjectPool`: 连接对象池

#### Scenario: 缓冲区租借归还
- **WHEN** 租用缓冲区并使用完毕
- **THEN** Dispose 后缓冲区归还到对应 ArrayPool

#### Scenario: 并发安全
- **WHEN** 多线程同时租借归还缓冲区
- **THEN** 无竞态条件，无内存泄漏

### Requirement: 加密模块
系统 SHALL 实现加密与认证模块：
- `NoiseCipher`: 封装 Noise.NET，支持 XX/XK 模式握手
- `TlsHelper`: SslStream 辅助工具
- `TokenAuth`: Token 认证（`CryptographicOperations.FixedTimeEquals`）
- `PasswordAuth`: 密码认证（bcrypt 验证）

#### Scenario: Noise 握手成功
- **WHEN** 通信双方使用相同 Noise 模式和密钥进行握手
- **THEN** 握手成功，后续可加密通信

#### Scenario: Noise 握手失败
- **WHEN** 密钥不匹配或数据篡改
- **THEN** 握手失败，抛出异常

#### Scenario: Token 认证
- **WHEN** 提供正确的 Token
- **THEN** 认证通过

#### Scenario: Token 认证拒绝
- **WHEN** 提供错误的 Token
- **THEN** 认证拒绝，耗时恒定（防时序攻击）

### Requirement: 可观测性基础
系统 SHALL 实现指标收集、结构化日志和分布式追踪：
- `MetricsCollector`: 基于 `System.Diagnostics.Metrics`
- `StructuredLogger`: 结构化日志扩展
- `ActivityTracer`: 分布式追踪（`System.Diagnostics.Activity`）
- 核心指标：connections_active、bytes_sent/received、frame_parse_duration

#### Scenario: 指标导出
- **WHEN** 指标被收集
- **THEN** 可通过 Prometheus 格式导出

### Requirement: 扩展方法库
系统 SHALL 实现高性能扩展方法：
- `SpanExtensions`: 零拷贝切片/比较/查找
- `PipeExtensions`: PipeReader/PipeWriter 便捷方法
- `SocketExtensions`: 高性能 Socket 配置扩展

#### Scenario: Span 零拷贝操作
- **WHEN** 使用 SpanExtensions 进行切片/比较
- **THEN** 无堆分配

### Requirement: TCP 传输层
系统 SHALL 实现基于 `System.IO.Pipelines` 的 TCP 传输：
- `ITransport` 接口
- `TcpTransport`: 基于 SocketAsyncEventArgs 池化
- `ReadLoopAsync`: PipeReader → 帧解析 → 事件分发
- `WriteLoopAsync`: Channel<Frame> → 帧写入 → PipeWriter
- 连接建立/关闭/异常处理

#### Scenario: TCP 连接建立
- **WHEN** 客户端连接到服务端
- **THEN** 双方建立 TCP 连接，可双向传输帧

#### Scenario: 优雅关闭
- **WHEN** 任一方关闭连接
- **THEN** 完成当前数据传输后关闭，无数据丢失

### Requirement: 帧级多路复用器
系统 SHALL 实现帧级多路复用：
- `Multiplexer`: 客户端侧，管理 StreamId 分配（奇数 ID）
- `Demultiplexer`: 服务端侧，帧路由到对应虚拟流
- `MultiplexedStream`: 虚拟流，基于 Channel<Frame> 支持读写
- 流量控制（WINDOW 帧，滑动窗口）
- 流生命周期管理（SYN/FIN/RST）

#### Scenario: 多流并发传输
- **WHEN** 单连接上同时传输多个虚拟流
- **THEN** 各流数据互不干扰，按序到达

#### Scenario: 流量控制
- **WHEN** 接收方缓冲区满
- **THEN** 发送方收到 WINDOW 帧后暂停发送

#### Scenario: 流关闭
- **WHEN** 虚拟流发送 FIN
- **THEN** 对端确认后释放流资源

### Requirement: 服务端核心
系统 SHALL 实现服务端核心功能：
- `ServerApp`: 服务端入口，生命周期管理
- `SessionManager`: 客户端会话注册/注销/心跳超时
- `ProxyListener`: 监听端口，按协议分发连接
- `HeartbeatService`: PING/PONG 心跳检测

#### Scenario: 客户端连接
- **WHEN** 客户端连接到服务端
- **THEN** 会话注册成功，开始心跳

#### Scenario: 心跳超时
- **WHEN** 客户端超过心跳超时时间未响应
- **THEN** 会话注销，资源释放

### Requirement: 服务端控制连接
系统 SHALL 实现服务端控制连接处理：
- `ControlConnection`: 处理 AUTH/CONFIG/PING 命令
- `AuthService`: Token + 密码双重认证
- `ConfigDispatcher`: 配置下发通知

#### Scenario: 认证成功
- **WHEN** 客户端提供正确的认证信息
- **THEN** 认证通过，返回 AUTH_ACK

#### Scenario: 认证失败
- **WHEN** 客户端提供错误的认证信息
- **THEN** 认证拒绝，连接关闭

### Requirement: 客户端核心
系统 SHALL 实现客户端核心功能：
- `ClientApp`: 客户端入口，生命周期管理
- `ControlConnection`: 客户端侧控制连接（登录/注册代理/心跳）
- `ConfigSync`: 配置同步与热重载
- `ServiceRegistry`: 本地服务注册

#### Scenario: 客户端登录
- **WHEN** 客户端连接服务端并完成认证
- **THEN** 登录成功，可注册代理服务

#### Scenario: 代理服务注册
- **WHEN** 客户端注册本地代理服务
- **THEN** 服务端开始监听对应端口

### Requirement: TCP 代理端到端打通
系统 SHALL 实现 TCP 代理端到端数据流：
- `TcpProxy`: 服务端监听端口 → 多路复用转发到客户端
- `LocalTcpForwarder`: 客户端接收多路复用数据 → 转发到本地服务
- `ZeroCopyRelay`: PipeReader → PipeWriter 零拷贝转发
- 数据流：外部用户 → 服务端 → 多路复用 → 客户端 → 本地服务

#### Scenario: HTTP 代理访问
- **WHEN** 外部用户通过 `curl http://server:port` 访问
- **THEN** 请求成功到达客户端本地的 HTTP 服务并返回响应

#### Scenario: 零拷贝转发
- **WHEN** 数据通过 ZeroCopyRelay 转发
- **THEN** 使用 Pipeline 零拷贝，无中间缓冲区分配

### Requirement: 命令行入口
系统 SHALL 实现命令行入口：
- 支持 `server`/`client` 子命令
- 支持 `--config` 参数指定配置文件
- 支持 `--version` 和 `--help`

#### Scenario: 启动服务端
- **WHEN** 执行 `TunnelSharp server --config server.toml`
- **THEN** 服务端正常启动并监听

#### Scenario: 启动客户端
- **WHEN** 执行 `TunnelSharp client --config client.toml`
- **THEN** 客户端正常启动并连接服务端
