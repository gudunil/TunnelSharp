# TunnelSharp 开发任务拆解

> 基于技术方案 (TECHNICAL_SPEC.md) 的详细开发任务清单
> 每个任务标注：优先级 (P0/P1/P2)、预估工时、依赖关系、验收标准

---

## Phase 1: 核心基础

### Sprint 1.1: 项目脚手架与共享库基础 (Week 1)

#### T1.1.1 创建解决方案结构 [P0] [2h]
- 创建 `TunnelSharp.sln` 和 `Directory.Build.props`
- 创建 6 个项目：Shared、Server、Client、Management.UI、Client.UI、Cli
- 创建 4 个测试项目：Shared.Tests、Server.Tests、Client.Tests、Benchmarks
- 配置 NuGet 包引用（Tomlyn、Noise.NET、CommunityToolkit 等）
- 配置 `.editorconfig` 和代码风格规则
- **验收**: `dotnet build` 通过，`dotnet test` 空测试通过

#### T1.1.2 协议帧结构定义 [P0] [4h]
- 依赖: T1.1.1
- 实现 `FrameHeader` 结构体（`[StructLayout(LayoutKind.Sequential, Pack=1)]`）
- 实现 `CommandType` 枚举（AUTH/AUTH_ACK/CONNECT/DATA/WINDOW/PING/PONG/CONFIG/METRICS）
- 实现 `ErrorCode` 枚举
- 实现 `FrameHeader.Parse()` 零拷贝解析（`MemoryMarshal.AsRef<T>`）
- 实现 `FrameHeader.WriteTo()` 零拷贝写入
- **验收**: BenchmarkDotNet 验证 0 字节堆分配

#### T1.1.3 帧读取器与写入器 [P0] [6h]
- 依赖: T1.1.2
- 实现 `FrameReader`（基于 `PipeReader`，从 `ReadOnlySequence<byte>` 解析帧）
- 实现 `FrameWriter`（基于 `PipeWriter`，零拷贝写入帧）
- 处理跨段帧（帧头/帧体跨越多个 `ReadOnlyMemory` 段）
- 实现帧分片（大 Payload 超过单帧限制时的分片逻辑）
- **验收**: 单元测试覆盖：完整帧、跨段帧、分片帧、空帧、畸形帧

#### T1.1.4 TOML 配置模型与解析 [P0] [4h]
- 依赖: T1.1.1
- 定义 `ServerConfig` 强类型模型（含 `TomlProperty` 特性）
- 定义 `ClientConfig` 强类型模型（含多服务端 `[[client.servers]]`）
- 定义 `ConnectionPolicy` 模型
- 实现 `TomlConfigProvider`（加载/保存/校验）
- 实现 `ConfigValidator`（端口范围/必填字段/跨字段校验）
- **验收**: 能正确解析和序列化完整的 TOML 配置文件

#### T1.1.5 内存管理模块 [P0] [4h]
- 依赖: T1.1.1
- 实现 `BufferPool`（分级 ArrayPool：小/中/大）
- 实现 `RentedBuffer` 结构体（自动归还 + IDisposable）
- 实现 `ObjectPoolPolicy`（SocketAsyncEventArgs 池化策略）
- 实现 `ConnectionObjectPool`
- **验收**: 单元测试验证租借归还、边界条件、并发安全

---

### Sprint 1.2: 共享库完成 + 传输层 (Week 2-3)

#### T1.2.1 加密模块 [P0] [6h]
- 依赖: T1.1.1
- 实现 `NoiseCipher`（封装 Noise.NET，支持 XX/XK 模式）
- 实现 `TlsHelper`（SslStream 辅助工具）
- 实现 `TokenAuth`（Token 认证，`CryptographicOperations.FixedTimeEquals`）
- 实现 `PasswordAuth`（密码认证，bcrypt 验证）
- **验收**: 单元测试覆盖：握手成功/失败、加密解密一致性、认证通过/拒绝

#### T1.2.2 可观测性基础 [P1] [4h]
- 依赖: T1.1.1
- 实现 `MetricsCollector`（基于 `System.Diagnostics.Metrics`）
- 实现 `StructuredLogger`（结构化日志扩展）
- 实现 `ActivityTracer`（分布式追踪，`System.Diagnostics.Activity`）
- 定义核心指标：connections_active、bytes_sent/received、frame_parse_duration
- **验收**: 指标可通过 `/metrics` 端点导出

#### T1.2.3 扩展方法库 [P1] [2h]
- 依赖: T1.1.1
- 实现 `SpanExtensions`（零拷贝切片/比较/查找）
- 实现 `PipeExtensions`（PipeReader/PipeWriter 便捷方法）
- 实现 `SocketExtensions`（高性能 Socket 配置扩展）
- **验收**: 单元测试覆盖核心场景

#### T1.2.4 TCP 传输层 [P0] [8h]
- 依赖: T1.1.3, T1.1.5
- 实现 `ITransport` 接口
- 实现 `TcpTransport`（基于 `System.IO.Pipelines` + `SocketAsyncEventArgs`）
- 实现读循环（`ReadLoopAsync`：PipeReader → 帧解析 → 事件分发）
- 实现写循环（`WriteLoopAsync`：Channel<Frame> → 帧写入 → PipeWriter）
- 实现连接建立/关闭/异常处理
- **验收**: 能建立 TCP 连接、双向传输帧、优雅关闭

#### T1.2.5 帧级多路复用器 [P0] [8h]
- 依赖: T1.2.4
- 实现 `Multiplexer`（客户端侧：管理 StreamId 分配，奇数 ID）
- 实现 `Demultiplexer`（服务端侧：帧路由到对应虚拟流）
- 实现 `MultiplexedStream`（虚拟流，支持读写，基于 Channel<Frame>）
- 实现流量控制（WINDOW 帧，滑动窗口）
- 实现流生命周期管理（SYN/FIN/RST）
- **验收**: 单连接上可同时传输多个虚拟流，互不干扰

---

### Sprint 1.3: 基础 TCP 代理打通 (Week 4)

#### T1.3.1 服务端核心 [P0] [6h]
- 依赖: T1.2.5
- 实现 `ServerApp`（服务端入口，生命周期管理）
- 实现 `SessionManager`（客户端会话注册/注销/心跳超时）
- 实现 `ProxyListener`（监听端口，按协议分发连接）
- 实现 `HeartbeatService`（PING/PONG 心跳检测）
- **验收**: 客户端可连接服务端，完成认证和心跳

#### T1.3.2 服务端控制连接 [P0] [6h]
- 依赖: T1.3.1
- 实现 `ControlConnection`（处理 AUTH/CONFIG/PING 命令）
- 实现 `AuthService`（Token + 密码双重认证）
- 实现 `ConfigDispatcher`（配置下发通知）
- **验收**: 客户端可通过控制连接完成认证、接收配置

#### T1.3.3 客户端核心 [P0] [6h]
- 依赖: T1.2.5
- 实现 `ClientApp`（客户端入口，生命周期管理）
- 实现 `ControlConnection`（客户端侧：登录/注册代理/心跳）
- 实现 `ConfigSync`（配置同步与热重载）
- 实现 `ServiceRegistry`（本地服务注册）
- **验收**: 客户端可连接服务端，完成认证，注册代理服务

#### T1.3.4 TCP 代理端到端打通 [P0] [8h]
- 依赖: T1.3.2, T1.3.3
- 实现 `TcpProxy`（服务端：监听端口 → 通过多路复用转发到客户端）
- 实现 `LocalTcpForwarder`（客户端：接收多路复用数据 → 转发到本地服务）
- 实现 `ZeroCopyRelay`（PipeReader → PipeWriter 零拷贝转发）
- 实现端到端数据流：外部用户 → 服务端 → 多路复用 → 客户端 → 本地服务
- **验收**: `curl http://server:port` 可访问客户端本地的 HTTP 服务

#### T1.3.5 命令行入口 [P0] [3h]
- 依赖: T1.3.1, T1.3.3
- 实现 `TunnelSharp.Cli`（支持 `server`/`client` 子命令）
- 支持 `--config` 参数指定配置文件
- 支持 `--version` 和 `--help`
- **验收**: `TunnelSharp server --config server.toml` 和 `TunnelSharp client --config client.toml` 可正常启动

---

## Phase 2: 协议支持

### Sprint 2.1: UDP 代理 (Week 5)

#### T2.1.1 UDP 代理核心 [P0] [6h]
- 依赖: T1.3.4
- 实现 `UdpProxy`（服务端：UDP 包收发与转发）
- 实现 `LocalUdpForwarder`（客户端：UDP 包转发到本地）
- 实现 UDP 会话管理（基于 (IP:Port) 对的会话映射）
- 实现 UDP 超时清理（空闲会话自动回收）
- **验收**: DNS 查询可通过 UDP 代理转发

#### T2.1.2 UDP 游戏优化 [P1] [4h]
- 依赖: T2.1.1
- 实现 `GameSocketOptions`（NoDelay/DontFragment/Priority/Buffer 配置）
- 实现 `IoTSocketOptions`（小缓冲/KeepAlive 配置）
- 实现 `UdpOptimizationMode` 枚举和自动选择逻辑
- **验收**: 游戏场景延迟 < 1ms，IoT 场景内存占用 < 10KB/连接

### Sprint 2.2: HTTP/HTTPS 代理 (Week 6)

#### T2.2.1 HTTP 代理 [P0] [6h]
- 依赖: T1.3.4
- 集成 YARP 反向代理
- 实现 `HttpProxyService`（基于 Host 头路由）
- 实现动态路由配置（运行时添加/删除路由）
- **验收**: 多个域名可路由到不同客户端的 HTTP 服务

#### T2.2.2 HTTPS 代理 + 证书管理 [P0] [8h]
- 依赖: T2.2.1
- 实现 `HttpsProxy`（基于 SNI 路由）
- 实现 `CertificateManager`（ACME 自动证书申请/续期）
- 实现证书缓存和热更新
- **验收**: HTTPS 代理可自动申请 Let's Encrypt 证书

### Sprint 2.3: WebSocket + SOCKS5 (Week 7)

#### T2.3.1 WebSocket 代理 [P1] [4h]
- 依赖: T1.3.4
- 实现 `WebSocketProxy`（全双工 WebSocket 代理）
- 实现 WebSocket 帧解析与转发
- 支持路径匹配（`/ws` 路径路由）
- **验收**: WebSocket 客户端可通过代理连接到本地 WS 服务

#### T2.3.2 SOCKS5 代理 [P1] [6h]
- 依赖: T1.3.4
- 实现 `Socks5Proxy`（协议协商/CONNECT/UDP ASSOCIATE）
- 实现认证方法协商（无认证/用户名密码）
- 实现 CONNECT 命令处理
- 实现 UDP ASSOCIATE 命令处理
- **验收**: `curl --socks5 server:1080 http://target` 可正常工作

### Sprint 2.4: 集成测试 (Week 8)

#### T2.4.1 协议集成测试 [P0] [6h]
- 依赖: T2.1-T2.3
- TCP 代理端到端测试（大数据量/并发/断连重连）
- UDP 代理端到端测试（DNS/游戏模拟/IoT 模拟）
- HTTP 代理测试（多域名路由/大文件/Chunked 传输）
- HTTPS 代理测试（证书验证/SNI 路由）
- WebSocket 代理测试（长连接/大消息/并发）
- SOCKS5 代理测试（CONNECT/UDP/认证）
- **验收**: 所有协议测试通过，无内存泄漏

#### T2.4.2 QUIC 传输层 [P1] [6h]
- 依赖: T1.2.5
- 实现 `QuicTransport`（基于 `System.Net.Quic`）
- 实现 QUIC 连接建立/流管理
- 实现 QUIC → 帧层适配（每个 QUIC Stream 对应一个虚拟流）
- 实现 `TransportSelector`（自动选择 QUIC/TCP）
- **验收**: QUIC 传输可替代 TCP，延迟更低

---

## Phase 3: 安全与穿透

### Sprint 3.1: 加密集成 (Week 9)

#### T3.1.1 Noise Protocol 集成 [P0] [6h]
- 依赖: T1.2.1, T1.2.4
- 在 TCP 传输层集成 NoiseCipher
- 实现 XX 模式握手（3 次握手，双向认证）
- 实现 XK 模式握手（2 次握手，客户端已知服务端公钥）
- 实现握手失败处理和降级
- **验收**: Wireshark 抓包确认数据完全加密

#### T3.1.2 TLS 传输支持 [P1] [4h]
- 依赖: T1.2.4
- 实现 TLS 1.3 传输层（SslStream 封装）
- 实现证书验证/自签名支持
- 实现 TLS → 帧层适配
- **验收**: TLS 传输可正常工作

### Sprint 3.2: 认证与零信任 (Week 10)

#### T3.2.1 双重认证完善 [P0] [4h]
- 依赖: T1.3.2
- 完善 `DualAuthService`（Token + 密码同时验证）
- 实现认证失败计数与锁定
- 实现会话 Token 签发与验证（JWT/HMAC）
- **验收**: 暴力破解防护测试通过

#### T3.2.2 零信任架构 [P1] [6h]
- 依赖: T3.2.1
- 实现服务间严格隔离（每个代理服务独立认证上下文）
- 实现最小权限原则（每个连接只能访问其注册的服务）
- 实现连接级别的访问控制列表
- **验收**: 客户端 A 无法访问客户端 B 的代理服务

### Sprint 3.3: NAT 穿透 (Week 11)

#### T3.3.1 STUN 客户端 [P0] [6h]
- 依赖: T1.1.1
- 实现 `StunClient`（Binding Request/Response）
- 实现 NAT 类型检测（Full Cone/Restricted/Symmetric）
- 实现公网地址发现
- **验收**: 正确检测 4 种 NAT 类型

#### T3.3.2 UDP 打洞 [P0] [6h]
- 依赖: T3.3.1
- 实现 `HolePuncher`（UDP 打洞核心逻辑）
- 实现打洞协调（通过服务端交换公网地址）
- 实现保活机制（PeriodicTimer + KEEPALIVE）
- **验收**: 两个 Cone NAT 后的客户端可建立直连

#### T3.3.3 TURN 中继 [P1] [6h]
- 依赖: T3.3.1
- 实现 `TurnClient`（RFC 5766 Allocate/Send/Data）
- 实现 ChannelBind（减少头部开销）
- 实现 `RelayService`（服务端 TURN 中继）
- **验收**: 打洞失败时自动回退到 TURN 中继

### Sprint 3.4: P2P + CGNAT (Week 12)

#### T3.4.1 ICE 代理 [P0] [6h]
- 依赖: T3.3.1, T3.3.2, T3.3.3
- 实现 `IceAgent`（候选收集/排序/连接检查）
- 实现 Host/ServerReflexive/Relay 候选收集
- 实现候选交换（通过控制通道）
- 实现连接检查（STUN Binding Request）
- **验收**: ICE 完整流程可自动选择最佳路径

#### T3.4.2 CGNAT 兼容 [P1] [4h]
- 依赖: T3.4.1
- 实现 `CgnatDetector`（检测 CGNAT 环境）
- 实现 `PortPredictor`（对称 NAT 端口预测）
- 实现 UPnP/NAT-PMP 端口映射（`UpnpClient`）
- **验收**: CGNAT 环境下可自动回退到 TURN 中继

---

## Phase 4: 多服务端管理与客户端 UI

### Sprint 4.1: 多服务端连接管理 (Week 13)

#### T4.1.1 连接状态机 [P0] [4h]
- 依赖: T1.3.3
- 实现 `ServerConnectionState`（5 状态 + 合法转换校验）
- 实现 `ServerEndpoint`（服务端端点定义）
- 实现状态变更事件通知
- **验收**: 状态转换测试覆盖所有合法/非法路径

#### T4.1.2 多服务端连接管理器 [P0] [8h]
- 依赖: T4.1.1
- 实现 `ServerConnectionManager`（添加/删除/连接/断开服务端）
- 实现 `GetActiveServer`（按优先级 + 延迟选择最优服务端）
- 实现 `GetAllStatuses`（获取所有服务端状态）
- 实现代理服务与特定服务端的绑定（`server` 字段路由）
- **验收**: 可同时连接 3 个服务端，按优先级选择活跃服务端

#### T4.1.3 自动重连策略 [P0] [4h]
- 依赖: T4.1.2
- 实现 `ReconnectPolicy`（指数退避 + 抖动 + 最大重试）
- 实现 `ReconnectWorker`（后台重连任务）
- 实现重连成功后自动恢复代理服务
- **验收**: 断连后自动重连，重连延迟符合指数退避

### Sprint 4.2: 健康监控与告警 (Week 14)

#### T4.2.1 服务端健康监控 [P0] [6h]
- 依赖: T4.1.2
- 实现 `ServerHealthMonitor`（延迟/丢包率/健康状态）
- 实现 `CircularBuffer<T>`（固定大小环形缓冲区）
- 实现 `HealthStatus` 分级（Healthy/Warning/Degraded/Critical）
- 实现健康检查定时任务（PeriodicTimer）
- **验收**: 健康状态准确反映服务端状况

#### T4.2.2 异常告警服务 [P1] [4h]
- 依赖: T4.2.1, T1.2.2
- 实现 `AlertService`（基于 EventBus 订阅连接/健康事件）
- 实现 `Alert` 模型（级别/类别/时间/消息）
- 实现 `IObservable<Alert>` 供 UI 订阅
- **验收**: 断连/健康恶化时触发正确级别的告警

#### T4.2.3 故障转移 [P0] [6h]
- 依赖: T4.2.1
- 实现 `TryFailoverAsync`（失败次数达到阈值时自动切换到备用服务端）
- 实现 `ServerPriorityStrategy`（策略模式基类）
- 实现 `ManualStrategy` / `LatencyStrategy` / `LoadBalancedStrategy`
- 实现故障转移时代理服务自动迁移
- **验收**: 主服务端故障时 5 秒内自动切换到备用服务端

### Sprint 4.3: 客户端可视化配置 UI (Week 15)

#### T4.3.1 客户端本地 API [P0] [6h]
- 依赖: T4.1.2
- 实现客户端本地 HTTP API（`/api/v1/servers`、`/api/v1/config` 等）
- 实现服务端管理 API（CRUD/连接/断开/健康）
- 实现配置管理 API（获取/更新/保存/导入/导出）
- 实现配置历史 API（查询/回滚）
- 实现告警 API（查询）
- **验收**: 所有 API 可通过 curl 正常调用

#### T4.3.2 客户端 UI 框架搭建 [P0] [6h]
- 依赖: T4.3.1
- 创建 `TunnelSharp.Client.UI` 项目（Blazor Hybrid/MAUI）
- 实现 `MainLayout.razor`（侧边栏导航 + 内容区）
- 实现 `NavMenu.razor`（分类导航：系统/连接/服务/安全/P2P/服务端/历史）
- 实现 `ConfigViewModel` 基类（MVVM 绑定 + 通知变更）
- 实现 `NavigationService`（页面切换）
- **验收**: UI 可启动，导航切换正常

#### T4.3.3 客户端 UI 配置页面 [P1] [8h]
- 依赖: T4.3.2
- 实现 `SystemPage.razor`（日志级别/路径/语言/主题）
- 实现 `ConnectionPage.razor`（传输协议/加密/超时）
- 实现 `ServicePage.razor`（代理服务增删改查/启用禁用）
- 实现 `SecurityPage.razor`（认证方式/密钥管理）
- 实现 `P2PPage.razor`（STUN/TURN/打洞策略）
- **验收**: 所有配置页面可正确显示和修改配置

### Sprint 4.4: 配置校验/历史 + 服务端管理 UI (Week 16)

#### T4.4.1 实时配置校验 [P0] [4h]
- 依赖: T4.3.3
- 实现 `ConfigValidationService`（字段级/跨字段级校验）
- 实现 `IConfigRule` 接口和规则实现（Range/Required/Regex/CrossField/Custom）
- 实现 `ConfigValidationBadge.razor` 组件（✅/❌ 实时反馈）
- **验收**: 输入非法值时实时显示错误提示

#### T4.4.2 配置变更历史 [P1] [4h]
- 依赖: T4.4.1
- 实现 `ConfigHistoryService`（快照/差异/回滚）
- 实现 `HistoryPage.razor`（时间线/差异对比/回滚按钮）
- 实现 `ConfigDiffViewer.razor` 组件（高亮差异）
- **验收**: 修改配置后可查看历史、对比差异、回滚

#### T4.4.3 多服务端管理 UI 页面 [P0] [6h]
- 依赖: T4.3.2, T4.2.1
- 实现 `ServerListPage.razor`（服务端列表/添加/删除/切换）
- 实现 `ServerDetailPage.razor`（状态/延迟/健康/流量）
- 实现 `ServerStatusIndicator.razor` 组件（连接状态指示灯）
- 实现 `HealthGauge.razor` 组件（健康仪表盘）
- 实现 `LatencyChart.razor` 组件（延迟趋势图）
- **验收**: 可在 UI 中管理多个服务端，实时查看状态

#### T4.4.4 服务端管理 UI [P1] [6h]
- 依赖: T1.3.1
- 实现 `TunnelSharp.Management.UI` 项目（Blazor Server）
- 实现 `ConfigEditor.razor`（服务端配置编辑）
- 实现 `Dashboard.razor`（实时仪表盘）
- 实现 `ServiceManager.razor`（代理服务管理）
- 实现 `UserController.razor`（用户管理）
- **验收**: 服务端管理 UI 可正常使用

---

## Phase 5: 可观测与性能

### Sprint 5.1: 可观测性 (Week 17)

#### T5.1.1 Prometheus 指标导出 [P0] [4h]
- 依赖: T1.2.2
- 实现 `PrometheusExporter`（标准 `/metrics` 端点）
- 实现所有核心指标：连接/流量/性能/P2P/多服务端
- 实现指标标签（server_name/service_name/protocol）
- **验收**: Prometheus 可抓取指标，Grafana 可展示

#### T5.1.2 HTTP 请求检查器 [P1] [4h]
- 依赖: T2.2.1
- 实现 `RequestInspector`（捕获 HTTP 请求/响应元数据）
- 实现请求过滤和搜索
- 实现请求详情查看
- **验收**: 可在管理界面查看实时 HTTP 请求

#### T5.1.3 请求回放 [P2] [4h]
- 依赖: T5.1.2
- 实现 `RequestReplay`（记录请求 → 重新发送）
- 实现请求编辑和重放
- **验收**: 可选择历史请求并回放

### Sprint 5.2: 性能优化 (Week 18)

#### T5.2.1 零拷贝优化验证 [P0] [4h]
- 依赖: T1.2.4
- 使用 BenchmarkDotNet 验证帧解析零分配
- 使用 BenchmarkDotNet 验证零拷贝转发性能
- 优化热点路径（减少 Span.CopyTo，增加直接引用）
- **验收**: 帧解析 0 字节堆分配，转发 P50 延迟 < 0.1ms

#### T5.2.2 内存优化 [P0] [4h]
- 依赖: T1.1.5
- 验证单连接内存 < 50KB
- 优化大对象分配（使用 ArrayPool 替代 new byte[]）
- 优化 GC 暂停时间（ServerGC + ConserveMemory 配置）
- **验收**: 10000 连接内存 < 500MB，GC 暂停 < 0.5ms

#### T5.2.3 并发压测 [P0] [4h]
- 依赖: T5.2.1, T5.2.2
- 实现自定义压测工具
- 测试 50000 并发连接
- 测试吞吐量 > 10 Gbps
- **验收**: 所有性能目标达标

### Sprint 5.3: 部署与文档 (Week 19)

#### T5.3.1 Docker 部署 [P0] [4h]
- 实现 `Dockerfile.server`（多阶段构建）
- 实现 `Dockerfile.client`（多阶段构建）
- 实现 `docker-compose.yml`
- **验收**: `docker compose up` 可正常启动

#### T5.3.2 Kubernetes 部署 [P1] [4h]
- 实现 `server-deployment.yaml` + `server-service.yaml`
- 实现 `client-daemonset.yaml`
- 实现健康检查和就绪探针
- **验收**: `kubectl apply` 可正常部署

#### T5.3.3 systemd 服务配置 [P1] [2h]
- 实现服务端 systemd 配置
- 实现客户端 systemd 配置
- **验收**: `systemctl start tunnelsharp-server` 可正常启动

#### T5.3.4 单二进制发布 [P0] [2h]
- 配置 PublishSingleFile + PublishTrimmed
- 验证跨平台发布（linux-x64/win-x64/osx-x64/linux-arm64）
- **验收**: 单文件可独立运行

---

## 任务统计

| Phase | Sprint | 任务数 | 总工时 | P0 任务 | P1 任务 | P2 任务 |
|-------|--------|--------|--------|---------|---------|---------|
| 1 | 1.1 | 5 | 20h | 4 | 1 | 0 |
| 1 | 1.2 | 5 | 28h | 3 | 2 | 0 |
| 1 | 1.3 | 5 | 29h | 5 | 0 | 0 |
| 2 | 2.1 | 2 | 10h | 1 | 1 | 0 |
| 2 | 2.2 | 2 | 14h | 2 | 0 | 0 |
| 2 | 2.3 | 2 | 10h | 0 | 2 | 0 |
| 2 | 2.4 | 2 | 12h | 1 | 1 | 0 |
| 3 | 3.1 | 2 | 10h | 1 | 1 | 0 |
| 3 | 3.2 | 2 | 10h | 1 | 1 | 0 |
| 3 | 3.3 | 3 | 18h | 2 | 1 | 0 |
| 3 | 3.4 | 2 | 10h | 1 | 1 | 0 |
| 4 | 4.1 | 3 | 16h | 3 | 0 | 0 |
| 4 | 4.2 | 3 | 16h | 2 | 1 | 0 |
| 4 | 4.3 | 3 | 20h | 2 | 1 | 0 |
| 4 | 4.4 | 4 | 20h | 2 | 2 | 0 |
| 5 | 5.1 | 3 | 12h | 1 | 1 | 1 |
| 5 | 5.2 | 3 | 12h | 3 | 0 | 0 |
| 5 | 5.3 | 4 | 12h | 2 | 2 | 0 |
| **合计** | | **49** | **279h** | **32** | **14** | **3** |

## 开发优先级原则

1. **P0 必须完成**：核心功能链路，缺少则软件无法运行
2. **P1 应该完成**：重要功能，影响用户体验或安全性
3. **P2 可以延后**：锦上添花的功能，可在后续版本迭代

## 最小可用产品 (MVP) 任务集

如果需要尽快出可演示版本，最小任务集为：

```
T1.1.1 → T1.1.2 → T1.1.3 → T1.1.4 → T1.1.5
→ T1.2.1 → T1.2.4 → T1.2.5
→ T1.3.1 → T1.3.2 → T1.3.3 → T1.3.4 → T1.3.5
→ T2.2.1 → T2.4.2
→ T3.1.1
```

共 15 个任务，约 95 工时，可实现：
- TCP + QUIC 传输
- 帧级多路复用
- Noise 加密
- HTTP 代理
- 基础认证

## 关键依赖链路

```
项目脚手架 → 帧协议 → 帧读写器 → TCP传输 → 多路复用器
                                              ↓
                                         服务端核心 → 控制连接 → TCP代理
                                              ↓
                                         客户端核心 → 控制连接 → 本地转发
                                              ↓
                                         端到端打通 ← ← ← ← ← ←
                                              ↓
                                    ┌─────────┼─────────┐
                                    ↓         ↓         ↓
                               UDP代理   HTTP/HTTPS   WS/SOCKS5
                                    ↓         ↓         ↓
                                    └─────────┼─────────┘
                                              ↓
                                    ┌─────────┼─────────┐
                                    ↓         ↓         ↓
                               加密集成   认证完善   NAT穿透
                                    ↓         ↓         ↓
                                    └─────────┼─────────┘
                                              ↓
                                    ┌─────────┼─────────┐
                                    ↓         ↓         ↓
                            多服务端管理  健康监控   客户端UI
                                    ↓         ↓         ↓
                                    └─────────┼─────────┘
                                              ↓
                                    可观测性 → 性能优化 → 部署
```
