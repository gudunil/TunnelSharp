# TunnelSharp 开发任务完成情况审查报告

> 审查日期：2026-05-22
> 审查范围：DEVELOPMENT_TASKS.md 中全部 49 个任务
> 审查标准：真实业务逻辑实现（非 NotImplementedException、TODO 占位、空方法体）

---

## 总览

| 状态 | 数量 | 占比 |
|------|------|------|
| ✅ 真实完成 | **39** | 79.6% |
| ⚠️ 部分完成 | **5** | 10.2% |
| ❌ 未完成/桩实现 | **5** | 10.2% |

---

## Phase 1: 核心基础 — 14/15 ✅

### Sprint 1.1: 项目脚手架与共享库基础

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T1.1.1 解决方案结构 | ✅ | `TunnelSharp.slnx`, `Directory.Build.props`, `Directory.Build.targets` | 6 个 src 项目 + 4 个测试项目，完整 |
| T1.1.2 协议帧结构 | ✅ | `Protocol/FrameHeader.cs`, `Protocol/CommandType.cs`, `Protocol/ErrorCode.cs`, `Protocol/FrameFlags.cs`, `Protocol/Frame.cs` | 12 字节帧头，`StructLayout Sequential Pack=1`，`MemoryMarshal.AsRef<T>` 零拷贝解析/写入，15 个命令类型，16 个错误码 |
| T1.1.3 帧读取器与写入器 | ✅ | `Protocol/FrameReader.cs`, `Protocol/FrameWriter.cs` | 基于 `PipeReader`/`PipeWriter`，跨段帧处理使用 `ArrayPool<byte>.Shared.Rent`，零拷贝写入 `PipeWriter.GetSpan` |
| T1.1.4 TOML 配置模型与解析 | ✅ | `Config/ServerConfig.cs`, `Config/ClientConfig.cs`, `Config/TomlConfigProvider.cs`, `Config/TunnelSharpTomlContext.cs` | Tomlyn 解析，`[TomlPropertyName]` 特性，源生成 `TomlSerializerContext` 支持 NativeAOT |
| T1.1.5 内存管理模块 | ✅ | `Memory/BufferPool.cs`, `Memory/RentedBuffer.cs`, `Memory/ConnectionObjectPool.cs`, `Memory/SocketAsyncEventArgsPoolPolicy.cs` | 三级缓冲池（小 4KB/中 64KB/大 1MB），`RentedBuffer` readonly struct + IDisposable 自动归还 |

### Sprint 1.2: 共享库完成 + 传输层

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T1.2.1 加密模块 | ⚠️ | `Crypto/NoiseCipher.cs` (505行), `Crypto/TlsHelper.cs`, `Crypto/TokenAuth.cs`, `Crypto/PasswordAuth.cs` | NoiseCipher/TlsHelper/TokenAuth 真实完成。**PasswordAuth.HashPassword 使用 SHA256 占位，代码注释标注"待集成 BCrypt.Net-Next 后替换"** |
| T1.2.2 可观测性基础 | ✅ | `Observability/MetricsCollector.cs`, `Observability/StructuredLogger.cs`, `Observability/ActivityTracer.cs` | `System.Diagnostics.Metrics` Counter/UpDownCounter/Histogram，ILogger 扩展，ActivitySource 追踪 |
| T1.2.3 扩展方法库 | ✅ | `Extensions/SpanExtensions.cs`, `Extensions/PipeExtensions.cs`, `Extensions/SocketExtensions.cs` | AggressiveInlining 切片、ConstantTimeEquals、PipeReader/PipeWriter 便捷方法、平台特定 Socket 配置 |
| T1.2.4 TCP 传输层 | ✅ | `Transport/ITransport.cs`, `Transport/TcpTransport.cs` (352行), `Transport/TcpTransportListener.cs`, `Transport/EncryptedFrameAdapter.cs` | PipeReader/PipeWriter + Channel\<Frame\>，ReadLoopAsync/WriteLoopAsync 分离，Noise 握手集成，降级策略 |
| T1.2.5 帧级多路复用器 | ✅ | `Protocol/Multiplexer.cs`, `Protocol/Demultiplexer.cs`, `Protocol/MultiplexedStream.cs`, `Protocol/IMultiplexedStream.cs`, `Protocol/FrameFragmenter.cs` | 客户端奇数/服务端偶数 StreamId，ConcurrentDictionary 管理，Channel\<Frame\> + Pipe 缓冲，65536 字节接收窗口 |

### Sprint 1.3: 基础 TCP 代理打通

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T1.3.1 服务端核心 | ✅ | `Server/TunnelServer.cs`, `Server/ProxyListenerManager.cs`, `Server/ProxyMonitor.cs`, `Server/ServiceMapping.cs` | TcpTransportListener 接受控制连接，ConcurrentDictionary 管理，动态代理端口监听，Interlocked 无锁计数 |
| T1.3.2 服务端控制连接 | ✅ | `Server/ServerControlConnection.cs` (386行) | 认证（TokenAuth）、心跳（HandlePingAsync）、隧道管理（OpenTunnel/CloseTunnel）、代理连接（Demultiplexer + DataRelayer） |
| T1.3.3 客户端核心 | ✅ | `Client/Core/ClientApp.cs` (311行), `Client/TunnelClient.cs`, `Client/ClientControlConnection.cs`, `Client/Core/TunnelServerConnectionManager.cs` | 协调 ServerConnectionManager/HealthMonitor/ReconnectWorker/AlertService/P2P/EventBus，TaskCompletionSource 超时机制 |
| T1.3.4 TCP 代理端到端 | ✅ | `Server/DataRelayer.cs` (175行), `Client/LocalProxyConnection.cs`, `Client/LocalProxyListener.cs`, `Client/ProxyStream.cs` | SocketToStreamAsync + StreamToSocketAsync 双向转发，ArrayPool 8KB 缓冲区，Interlocked 统计 |
| T1.3.5 CLI 入口 | ✅ | `TunnelSharp.Cli/Program.cs` (233行) | System.CommandLine，server/client 子命令，--config TOML，Ctrl+C 优雅退出 |

---

## Phase 2: 协议支持 — 7/8 ✅

### Sprint 2.1: UDP 代理

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T2.1.1 UDP 代理核心 | ✅ | `Server/Proxy/UdpProxy.cs`, `Client/Forwarders/LocalUdpForwarder.cs`, `Server/Proxy/UdpSessionManager.cs`, `Models/UdpSession.cs` | UDP 数据报接收循环、会话映射、自定义二进制帧格式，PeriodicTimer 定期清理超时会话 |
| T2.1.2 UDP 游戏优化 | ✅ | `Configuration/GameSocketOptions.cs`, `Configuration/IoTSocketOptions.cs`, `Configuration/UdpOptimizationSelector.cs` | NoDelay/DontFragment/QuickAck，平台特定 Socket 选项（Windows/Linux），根据流量特征自动选择优化模式 |

### Sprint 2.2: HTTP/HTTPS 代理

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T2.2.1 HTTP 代理 | ✅ | `Server/Proxy/HttpProxyService.cs`, `Server/Proxy/HttpForwarder.cs` | ASP.NET Core Host.CreateDefaultBuilder，动态路由（AddRoute/RemoveRoute），Chunked 传输，大文件流式传输（ArrayPool + PipeReader/PipeWriter，100MB） |
| T2.2.2 HTTPS 代理+证书 | ⚠️ | `Server/Proxy/HttpsProxy.cs`, `Server/Certificates/SniParser.cs`, `Server/Certificates/CertificateManager.cs`, `Server/Certificates/CertificateRenewalService.cs`, `Server/Certificates/AcmeClient.cs` | HttpsProxy/SniParser/CertificateManager 真实完成。**AcmeClient 全部 6 个方法 throw NotImplementedException("ACME client implementation required")。CertificateManager.CreateSelfSignedCertificateAsync 也抛 NotImplementedException** |

### Sprint 2.3: WebSocket + SOCKS5

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T2.3.1 WebSocket 代理 | ✅ | `Server/Proxy/WebSocketProxy.cs`, `Server/Proxy/WebSocketHandshake.cs`, `Server/Proxy/WebSocketFrameReader.cs`, `Server/Proxy/WebSocketFrameWriter.cs`, `Server/Proxy/WebSocketProxyManager.cs`, `Server/Proxy/WebSocketRouteMatcher.cs` | 完整帧级实现：握手、Text/Binary/Continuation/Ping/Pong/Close、分片重组、路由匹配（精确+通配符） |
| T2.3.2 SOCKS5 代理 | ✅ | `Server/Proxy/Socks5Proxy.cs`, `Server/Proxy/Socks5UdpRelay.cs`, `Server/Proxy/ISocks5Authentication.cs`, `Server/Proxy/Socks5NoAuth.cs`, `Server/Proxy/Socks5UsernamePasswordAuth.cs` | RFC 1928 完整实现：版本协商、CONNECT + UDP ASSOCIATE、IPv4/IPv6/域名、可扩展认证框架 |

### Sprint 2.4: 集成测试 + QUIC

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T2.4.1 协议集成测试 | ✅ | `tests/TunnelSharp.Server.Tests/Integration/` 下 5 个测试文件 | UDP（DNS/游戏/IoT 模拟）、HTTP（大文件/Chunked/多域名）、HTTPS（SNI/TLS）、WebSocket（10MB/100 并发）、SOCKS5 |
| T2.4.2 QUIC 传输层 | ✅ | `Transport/QuicTransport.cs`, `Transport/QuicTransportListener.cs`, `Transport/TransportSelector.cs` | QuicConnection.ConnectAsync/ListenAsync，PipeReader 帧解析，Channel 出站队列，QUIC 优先/TCP 回退 |

---

## Phase 3: 安全与穿透 — 9/9 ✅

### Sprint 3.1: 加密集成

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T3.1.1 Noise Protocol 集成 | ✅ | `Crypto/NoiseCipher.cs`, `Transport/EncryptedFrameAdapter.cs`, `Transport/NoiseDowngradePolicy.cs`, `Transport/TcpTransport.cs` | XX 模式（3次握手）+ XK 模式（2次握手），ECDH P-256 + HKDF-SHA256 + AES-256-GCM，线路格式 [2-byte length][ciphertext][16-byte MAC]，密钥材料安全清除 |
| T3.1.2 TLS 传输支持 | ✅ | `Crypto/TlsHelper.cs` | TLS 1.2/1.3 + mTLS（客户端证书验证），SslServerAuthenticationOptions/SslClientAuthenticationOptions |

### Sprint 3.2: 认证与零信任

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T3.2.1 双重认证完善 | ✅ | `Crypto/DualAuthService.cs`, `Crypto/TokenAuth.cs`, `Crypto/PasswordAuth.cs`, `Crypto/AuthFailureTracker.cs`, `Crypto/SessionTokenProvider.cs` | token/password/dual 三种模式，FixedTimeEquals 防时序攻击，5 次失败锁定 15 分钟，HMAC-SHA256 会话令牌 |
| T3.2.2 零信任架构 | ✅ | `Security/ZeroTrustMiddleware.cs`, `Security/AccessControlService.cs`, `Security/SecurityAuditLogger.cs` | ACL 检查集成代理数据流，服务注册/注销、基于用户和 IP 的授权检查，审计日志（脱敏用户标识） |

### Sprint 3.3: NAT 穿透

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T3.3.1 STUN 客户端 | ✅ | `P2P/StunClient.cs`, `P2P/StunMessage.cs`, `P2P/NatDetector.cs`, `P2P/NatInfo.cs` | RFC 5389 消息格式，XOR-MAPPED-ADDRESS/MAPPED-ADDRESS，多 STUN 服务器故障转移，RFC 3489 NAT 检测（5 种类型） |
| T3.3.2 UDP 打洞 | ✅ | `P2P/HolePuncher.cs`, `P2P/HolePunchResult.cs` | 锥形 NAT 直接打洞（50 个 PUNCH 包，20ms 间隔），端口预测打洞（对称 NAT 场景，±20 端口扩展） |
| T3.3.3 TURN 中继 | ✅ | `P2P/TurnClient.cs` (633行), `P2P/TurnAuth.cs`, `P2P/TurnAllocation.cs`, `P2P/TurnFallback.cs`, `Server/Relay/RelayService.cs` (631行), `Server/Relay/RelayAllocator.cs` | RFC 5766 完整实现：Allocate/Refresh/CreatePermission/ChannelBind，MD5 + HMAC-SHA256 认证，自动刷新定时器（75% 生命周期） |

### Sprint 3.4: P2P + CGNAT

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T3.4.1 ICE 代理 | ✅ | `P2P/IceAgent.cs` (544行), `P2P/IceCandidate.cs`, `P2P/IceResult.cs`, `P2P/P2pManager.cs` | RFC 5245 ICE：候选收集（Host/Srflx/Relay）、优先级计算、连接性检查，状态机 New→Gathering→Checking→Connected/Failed |
| T3.4.2 CGNAT 兼容 | ✅ | `P2P/CgnatDetector.cs`, `P2P/CgnatFallbackStrategy.cs`, `P2P/CgnatDetectionResult.cs`, `P2P/PortPredictor.cs`, `P2P/UpnpClient.cs` | RFC 6598 IP 范围检查、多 STUN 一致性检测、端口分配规律分析（线性/随机）、SSDP 网关发现 + SOAP 端口映射 |

---

## Phase 4: 多服务端管理与 UI — 13/15 ✅

### Sprint 4.1: 多服务端连接管理

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T4.1.1 连接状态机 | ✅ | `ServerManagement/ServerConnectionState.cs`, `ServerManagement/ServerEndpoint.cs` | 5 状态（Disconnected/Connecting/Connected/Reconnecting/Failed），10 条合法转换，lock 线程安全，OnStateChanged 事件 |
| T4.1.2 多服务端连接管理器 | ✅ | `ServerManagement/ServerConnectionManager.cs`, `Client/Core/TunnelServerConnectionManager.cs` | ConcurrentDictionary 管理 ManagedServer，CRUD + 状态转换 + EventBus 事件，子类 TunnelServerConnectionManager 执行真实 TCP 连接 |
| T4.1.3 自动重连策略 | ✅ | `ServerManagement/ReconnectPolicy.cs`, `ServerManagement/ReconnectWorker.cs` | 指数退避（initialDelay * 2^(attempt-1)）、随机抖动（0.5x-1.0x）、最大延迟封顶、后台 Worker 循环重连 |

### Sprint 4.2: 健康监控与告警

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T4.2.1 服务端健康监控 | ✅ | `ServerManagement/ServerHealthMonitor.cs`, `Collections/CircularBuffer.cs` | PeriodicTimer 周期检查，CircularBuffer\<double\>(100) 延迟 + CircularBuffer\<bool\>(50) 丢包，4 级健康状态（Healthy/Warning/Degraded/Critical） |
| T4.2.2 异常告警服务 | ✅ | `ServerManagement/AlertService.cs`, `ServerManagement/AlertObservable.cs` | EventBus 订阅 4 种事件，结构化 Alert record，lock 保护 List（上限 1000），IObservable\<Alert\> 多订阅者通知 |
| T4.2.3 故障转移 | ✅ | `ServerManagement/ServerConnectionManager.cs` (TryFailoverAsync), `ServerManagement/ServerPriorityStrategy.cs` | 失败次数达阈值触发，按优先级遍历候选服务端，3 种策略：ManualStrategy/LatencyStrategy/LoadBalancedStrategy |

### Sprint 4.3: 客户端可视化配置 UI

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T4.3.1 客户端本地 API | ✅ | `Client/Api/ClientApiService.cs` | Minimal API，17 个端点：服务端管理/代理服务/配置管理/配置历史/告警查询，完整 try-catch 错误处理 |
| T4.3.2 客户端 UI 框架 | ✅ | `Client.UI/Program.cs`, `Client.UI/Components/Layout/MainLayout.razor`, `Client.UI/Components/Layout/NavMenu.razor`, `Client.UI/Services/` 下 6 个服务 | Blazor Server SSR，Cookie 认证（登录/登出端点），ClientHostService 桥接 EventBus 到 DI 容器 |
| T4.3.3 客户端 UI 配置页面 | ✅ | `Client.UI/Components/Pages/ConfigEditor.razor`, `Client.UI/Components/Pages/ServicePage.razor`, `Client.UI/Components/Pages/Home.razor` | ConfigEditor 5 Tab（Connection/Security/P2P/System/TOML Preview），ServicePage 增删改查，Dashboard 4 统计卡片 + 5 秒刷新 |

### Sprint 4.4: 配置校验/历史 + 服务端管理 UI

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T4.4.1 实时配置校验 | ⚠️ | `Config/Validation/` 目录 7 个文件, `Config/ConfigValidator.cs` | 后端完整：IConfigRule + 5 种规则（Range/Required/Regex/CrossField/Custom）+ 12 条默认规则。**UI ConfigValidationBadge.razor 缺失** |
| T4.4.2 配置变更历史 | ⚠️ | `Config/History/ConfigHistoryService.cs`, `Config/History/ConfigSnapshot.cs` | 后端完整：JSON 序列化 + SHA256 哈希 + 递归 diff + 文件持久化 + BoundedChannel 缓存。**UI HistoryPage.razor + ConfigDiffViewer.razor 缺失** |
| T4.4.3 多服务端管理 UI | ✅ | `Client.UI/Components/Pages/ServerListPage.razor`, `Client.UI/Components/Pages/ServerDetailPage.razor`, `Client.UI/Components/ServerStatusIndicator.razor`, `Client.UI/Components/HealthGauge.razor`, `Client.UI/Components/LatencyChart.razor` | 列表表格 + 详情页 + 5 色状态指示灯 + 健康仪表盘 + 延迟柱状图 |
| T4.4.4 服务端管理 UI | ✅ | `Management.UI/Program.cs`, `Management.UI/Components/Pages/` 4 个页面, `Management.UI/Services/` 6 个服务 | Dashboard（4 统计卡片 + 2 秒刷新）+ ServiceManager + ConfigEditor + UserController |

---

## Phase 5: 可观测与性能 — 2/10 ✅

### Sprint 5.1: 可观测性

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T5.1.1 Prometheus 指标导出 | ⚠️ | `Observability/MetricsCollector.cs`, `Config/ServerConfig.cs` (MetricsConfig) | MetricsCollector 使用 System.Diagnostics.Metrics 真实实现。**无 Prometheus HTTP 端点（端口 9090），无 prometheus-net NuGet 包，指标无法被外部抓取** |
| T5.1.2 HTTP 请求检查器 | ❌ | `Config/ServerConfig.cs` (InspectorConfig) | 仅有配置模型（enabled/max_records/capture_body），**无 RequestInspector 类或任何业务逻辑** |
| T5.1.3 请求回放 | ❌ | — | **完全不存在** |

### Sprint 5.2: 性能优化

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T5.2.1 零拷贝优化验证 | ✅ | `tests/TunnelSharp.Benchmarks/FrameHeaderBenchmark.cs`, `FrameReaderBenchmark.cs`, `FrameWriterBenchmark.cs`, `Transport/TransportBenchmarks.cs` | BenchmarkDotNet 完整套件，[MemoryDiagnoser] + [ThreadingDiagnoser]，覆盖帧解析/帧读写/传输层 |
| T5.2.2 内存优化 | ⚠️ | `Memory/BufferPool.cs`, `Memory/RentedBuffer.cs`, `Memory/ConnectionObjectPool.cs`, `tests/TunnelSharp.Benchmarks/BufferPoolBenchmark.cs`, `tests/TunnelSharp.Benchmarks/Proxy/UdpIoTBenchmark.cs` | 内存池化基础设施完整。**缺 GC 配置优化（无 ServerGC/ConserveMemory），缺 10000 连接级别内存压测** |
| T5.2.3 并发压测 | ❌ | `tests/TunnelSharp.Server.Tests/Integration/TcpProxyIntegrationTests.cs` (StressTest 100次) | 仅有 100 次快速连接/断开测试，**远未达到 50000 并发和 10 Gbps 目标，无自定义压测工具** |

### Sprint 5.3: 部署与文档

| 任务 | 状态 | 实现文件 | 说明 |
|------|------|----------|------|
| T5.3.1 Docker 部署 | ❌ | — | **完全不存在**，无 Dockerfile.server、Dockerfile.client、docker-compose.yml |
| T5.3.2 Kubernetes 部署 | ❌ | — | **完全不存在**，无 deployment/service YAML |
| T5.3.3 systemd 服务配置 | ❌ | — | **完全不存在**，无 .service 文件 |
| T5.3.4 单二进制发布 | ✅ | `Directory.Build.targets`, `TunnelSharp.Cli/TunnelSharp.Cli.csproj`, `publish/tunnel.exe` | PublishSingleFile + PublishTrimmed + PublishAot，已有可运行的 6MB 单文件 |

---

## 问题清单

### 桩实现（throw NotImplementedException）

| # | 文件 | 方法 | 影响 |
|---|------|------|------|
| 1 | `Server/Certificates/AcmeClient.cs` | CreateOrGetAccountAsync, CreateOrderAsync, CompleteChallengeAsync, CheckValidationStatusAsync, FinalizeOrderAsync, RevokeCertificateAsync | Let's Encrypt 自动证书签发不可用 |
| 2 | `Server/Certificates/CertificateManager.cs` | CreateSelfSignedCertificateAsync | 自签名证书创建不可用 |

### 占位实现

| # | 文件 | 问题 | 建议 |
|---|------|------|------|
| 3 | `Crypto/PasswordAuth.cs` | HashPassword 使用 SHA256 占位，注释标注"待集成 BCrypt.Net-Next" | 集成 BCrypt.Net-Next 替换 |

### 缺失的 UI 组件（后端已就绪）

| # | 缺失组件 | 后端依赖 | 说明 |
|---|----------|----------|------|
| 4 | `ConfigValidationBadge.razor` | ConfigValidationService（5 种规则 + 12 条默认规则） | 实时校验反馈 ✅/❌ 组件 |
| 5 | `HistoryPage.razor` | ConfigHistoryService（快照/差异/回滚） | 配置历史时间线页面 |
| 6 | `ConfigDiffViewer.razor` | ConfigHistoryService（递归 JSON diff） | 高亮差异对比组件 |

### 缺失的可观测性端点

| # | 缺失内容 | 已有基础 | 说明 |
|---|----------|----------|------|
| 7 | Prometheus `/metrics` HTTP 端点 | MetricsCollector（System.Diagnostics.Metrics） | 需添加 HTTP 监听 + Prometheus 文本格式序列化，或引用 OpenTelemetry.Exporter.Prometheus |

### 完全未实现的功能

| # | 任务 | 优先级 | 预估工时 |
|---|------|--------|----------|
| 8 | T5.1.2 HTTP 请求检查器 | P1 | 4h |
| 9 | T5.1.3 请求回放 | P2 | 4h |
| 10 | T5.2.3 并发压测（50000 连接 + 10 Gbps） | P0 | 4h |
| 11 | T5.3.1 Docker 部署 | P0 | 4h |
| 12 | T5.3.2 Kubernetes 部署 | P1 | 4h |
| 13 | T5.3.3 systemd 服务配置 | P1 | 2h |

---

## 结论

**Phase 1-3 核心功能链路真实完成**，包括帧协议、传输层（TCP/QUIC）、多路复用、TCP/UDP/HTTP/HTTPS/WebSocket/SOCKS5 代理、Noise 加密、NAT 穿透（STUN/打洞/TURN/ICE/CGNAT）。

**Phase 4 仅缺 2 个 UI 组件**，后端服务和 API 端点均已就绪。

**Phase 5 大部分未实现**，可观测性和部署相关工作还未开始。

### 修复优先级建议

1. **P0 — 必须修复**：PasswordAuth BCrypt 集成、AcmeClient 实现、并发压测、Docker 部署
2. **P1 — 应该修复**：Prometheus 端点、ConfigValidationBadge UI、HistoryPage/ConfigDiffViewer UI、K8s 部署、systemd 配置
3. **P2 — 可以延后**：HTTP 请求检查器、请求回放
