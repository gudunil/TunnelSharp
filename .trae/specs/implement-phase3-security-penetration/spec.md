# Phase 3: 安全与穿透 Spec

## Why
在 Phase 1 实现了核心基础架构和 Phase 2 实现了多协议支持之后，TunnelSharp 的数据传输仍然以明文或基础加密方式进行，缺乏端到端的强加密保障和完善的认证体系。同时，客户端与服务端之间的所有通信都依赖中心化转发，无法实现 P2P 直连，增加了延迟和服务端负载。Phase 3 需要在传输层集成 Noise Protocol 加密、完善双重认证与零信任架构、实现 NAT 穿透（STUN/打洞/TURN）和 ICE 协商，使 TunnelSharp 成为一个安全、高效、支持 P2P 直连的内网穿透解决方案。

## What Changes
- 在 TCP 传输层集成 NoiseCipher，实现 XX 模式（3 次握手，双向认证）和 XK 模式（2 次握手，客户端已知服务端公钥）
- 实现 TLS 1.3 传输层支持（SslStream 封装，证书验证/自签名支持）
- 完善 DualAuthService（Token + 密码同时验证、认证失败计数与锁定、会话 Token 签发与验证）
- 实现零信任架构（服务间严格隔离、最小权限原则、连接级别访问控制列表）
- 实现 STUN 客户端（Binding Request/Response、NAT 类型检测、公网地址发现）
- 实现 UDP 打洞（HolePuncher、打洞协调、保活机制）
- 实现 TURN 中继客户端（RFC 5766 Allocate/Send/Data、ChannelBind、RelayService）
- 实现 ICE 代理（候选收集/排序/连接检查、Host/Srflx/Relay 候选收集、候选交换）
- 实现 CGNAT 兼容（CgnatDetector、PortPredictor、UPnP/NAT-PMP 端口映射）

## Impact
- Affected specs: 传输层加密、认证系统、P2P 平面、配置系统
- Affected code:
  - 修改 `TunnelSharp.Shared/Transport/TcpTransport.cs` — 集成 NoiseCipher 加密层
  - 修改 `TunnelSharp.Shared/Transport/QuicTransport.cs` — QUIC 已内置 TLS，需适配认证
  - 修改 `TunnelSharp.Shared/Crypto/NoiseCipher.cs` — 增加 XX/XK 模式握手流程
  - 修改 `TunnelSharp.Shared/Crypto/TokenAuth.cs` — 增加会话 Token 签发
  - 修改 `TunnelSharp.Shared/Crypto/PasswordAuth.cs` — 增加失败计数与锁定
  - 新增 `TunnelSharp.Shared/Transport/TlsTransport.cs` — TLS 1.3 传输层
  - 新增 `TunnelSharp.Client/P2P/StunClient.cs` — STUN 客户端
  - 新增 `TunnelSharp.Client/P2P/HolePuncher.cs` — UDP 打洞
  - 新增 `TunnelSharp.Client/P2P/TurnClient.cs` — TURN 中继客户端
  - 新增 `TunnelSharp.Client/P2P/IceAgent.cs` — ICE 代理
  - 新增 `TunnelSharp.Client/P2P/CgnatDetector.cs` — CGNAT 检测
  - 新增 `TunnelSharp.Client/P2P/PortPredictor.cs` — 端口预测
  - 新增 `TunnelSharp.Client/P2P/UpnpClient.cs` — UPnP/NAT-PMP
  - 新增 `TunnelSharp.Client/P2P/P2PManager.cs` — P2P 连接管理器
  - 新增 `TunnelSharp.Server/Relay/RelayService.cs` — TURN 中继服务
  - 新增 `TunnelSharp.Server/Relay/RelayAllocator.cs` — 中继资源分配
  - 修改 `TunnelSharp.Shared/Config/ClientConfig.cs` — 新增 P2P 配置节
  - 修改 `TunnelSharp.Shared/Config/ServerConfig.cs` — 新增 P2P/Relay 配置节

## ADDED Requirements

### Requirement: Noise Protocol 传输层集成
系统 SHALL 在 TCP 传输层集成 NoiseCipher，实现端到端加密通信：
- 支持 `Noise_XX_25519_ChaChaPoly_SHA256` 模式（3 次握手，双向认证）
- 支持 `Noise_XK_25519_ChaChaPoly_SHA256` 模式（2 次握手，客户端已知服务端公钥）
- 握手失败时安全关闭连接，不泄露密钥信息
- 加密数据帧格式：`[2字节长度][N字节密文][16字节MAC]`
- 支持握手降级（Noise 不可用时回退到 TLS 或明文，需配置允许）

#### Scenario: XX 模式握手成功
- **WHEN** 客户端和服务端使用 XX 模式进行 Noise 握手
- **THEN** 经过 3 次消息交换后握手成功，双方获得共享密钥，后续通信加密

#### Scenario: XK 模式握手成功
- **WHEN** 客户端已知服务端公钥，使用 XK 模式进行 Noise 握手
- **THEN** 经过 2 次消息交换后握手成功，减少一次 RTT

#### Scenario: 握手失败处理
- **WHEN** Noise 握手过程中密钥不匹配或数据篡改
- **THEN** 握手失败，安全关闭连接，不泄露任何密钥信息

#### Scenario: Wireshark 抓包验证
- **WHEN** 使用 Wireshark 抓取 Noise 加密后的通信数据
- **THEN** 所有数据完全加密，无法识别帧内容

### Requirement: TLS 1.3 传输层
系统 SHALL 实现 TLS 1.3 传输层支持：
- `TlsTransport`: 基于 `SslStream` 封装，实现 `ITransport` 接口
- 支持证书验证和自签名证书
- TLS → 帧层适配（SslStream 包装底层 TCP 流）
- 支持客户端证书认证（mTLS）

#### Scenario: TLS 连接建立
- **WHEN** 客户端使用 TLS 传输连接到服务端
- **THEN** TLS 1.3 握手成功，后续帧数据通过加密通道传输

#### Scenario: 自签名证书支持
- **WHEN** 服务端使用自签名证书
- **THEN** 客户端可通过配置 `tls_insecure = true` 跳过证书验证

#### Scenario: mTLS 双向认证
- **WHEN** 配置了客户端证书认证
- **THEN** 服务端验证客户端证书，未提供有效证书的连接被拒绝

### Requirement: 双重认证完善
系统 SHALL 完善双重认证机制：
- `DualAuthService`: Token + 密码同时验证
- 认证失败计数与账户锁定（连续失败 N 次后锁定 M 分钟）
- 会话 Token 签发与验证（JWT/HMAC，带过期时间）
- 认证失败日志脱敏（不记录 Token/密码原文）

#### Scenario: 双重认证同时验证
- **WHEN** 配置了 `method = "dual"` 且客户端同时提供 Token 和密码
- **THEN** 两者都验证通过才认证成功

#### Scenario: 认证失败计数
- **WHEN** 同一客户端连续认证失败达到阈值（默认 5 次）
- **THEN** 该客户端被锁定 15 分钟，期间拒绝所有认证请求

#### Scenario: 会话 Token 签发
- **WHEN** 客户端认证成功
- **THEN** 服务端签发带过期时间的会话 Token（默认 24 小时），后续请求可使用会话 Token 免认证

#### Scenario: 会话 Token 验证
- **WHEN** 客户端使用有效的会话 Token 发起请求
- **THEN** 跳过完整认证流程，直接通过

#### Scenario: 会话 Token 过期
- **WHEN** 客户端使用已过期的会话 Token
- **THEN** 认证失败，客户端需重新进行完整认证

#### Scenario: 暴力破解防护
- **WHEN** 攻击者尝试暴力破解密码
- **THEN** 失败计数和锁定机制有效阻止，日志中不泄露密码信息

### Requirement: 零信任架构
系统 SHALL 实现零信任安全架构：
- 服务间严格隔离：每个代理服务拥有独立认证上下文
- 最小权限原则：每个连接只能访问其注册的服务
- 连接级别访问控制列表（ACL）：基于服务名、用户、IP 的访问控制
- 服务访问审计日志

#### Scenario: 服务隔离
- **WHEN** 客户端 A 注册了 SSH 代理服务
- **THEN** 客户端 A 的连接只能访问 SSH 服务，无法访问其他客户端注册的服务

#### Scenario: 跨客户端隔离
- **WHEN** 客户端 A 和客户端 B 分别注册了不同的代理服务
- **THEN** 客户端 A 无法访问客户端 B 的代理服务，反之亦然

#### Scenario: ACL 访问控制
- **WHEN** 服务配置了 `allowed_users = ["admin"]`
- **THEN** 只有 admin 用户认证后的连接可以访问该服务

#### Scenario: 访问审计
- **WHEN** 任何连接尝试访问代理服务
- **THEN** 记录访问审计日志（时间、用户、服务、结果）

### Requirement: STUN 客户端
系统 SHALL 实现 STUN 客户端用于 NAT 类型检测和公网地址发现：
- `StunClient`: 实现 STUN Binding Request/Response（RFC 5389）
- NAT 类型检测：Full Cone / Restricted Cone / Port Restricted Cone / Symmetric
- 公网地址发现（Server Reflexive Candidate）
- 支持配置多个 STUN 服务器

#### Scenario: 公网地址发现
- **WHEN** 客户端位于 NAT 后面
- **THEN** 通过 STUN Binding Request 获取公网映射地址

#### Scenario: Full Cone NAT 检测
- **WHEN** 客户端位于 Full Cone NAT 后面
- **THEN** 正确检测为 Full Cone 类型

#### Scenario: Symmetric NAT 检测
- **WHEN** 客户端位于 Symmetric NAT 后面
- **THEN** 正确检测为 Symmetric 类型

#### Scenario: STUN 服务器故障切换
- **WHEN** 主 STUN 服务器不可用
- **THEN** 自动尝试备用 STUN 服务器

### Requirement: UDP 打洞
系统 SHALL 实现 UDP 打洞功能：
- `HolePuncher`: UDP 打洞核心逻辑
- 打洞协调：通过服务端交换公网地址
- 保活机制：`PeriodicTimer` + KEEPALIVE 消息
- 支持 Cone NAT 之间的打洞
- 支持 Symmetric NAT + Cone NAT 的端口预测打洞

#### Scenario: Cone NAT 之间打洞成功
- **WHEN** 两个位于 Cone NAT 后面的客户端尝试 P2P 连接
- **THEN** 通过 UDP 打洞成功建立直连

#### Scenario: 打洞协调
- **WHEN** 客户端请求 P2P 连接
- **THEN** 通过服务端控制通道交换双方的公网地址和 NAT 类型

#### Scenario: 打洞保活
- **WHEN** P2P 连接建立后
- **THEN** 每 15 秒发送 KEEPALIVE 消息维持 NAT 映射

#### Scenario: 打洞失败回退
- **WHEN** UDP 打洞失败（如双方都是 Symmetric NAT）
- **THEN** 自动回退到 TURN 中继

### Requirement: TURN 中继
系统 SHALL 实现 TURN 中继功能：
- `TurnClient`: 实现 RFC 5766（Allocate/Send/Data/Refresh）
- ChannelBind 机制减少头部开销
- `RelayService`: 服务端 TURN 中继服务
- `RelayAllocator`: 中继资源分配与配额管理
- 打洞失败时自动回退到 TURN 中继

#### Scenario: TURN 中继建立
- **WHEN** 客户端向 TURN 服务器请求 Allocate
- **THEN** 成功分配中继地址，可开始数据转发

#### Scenario: ChannelBind 优化
- **WHEN** 客户端与 TURN 服务器建立 ChannelBind
- **THEN** 后续数据使用 4 字节 Channel 头替代 36 字节 Send 头，减少开销

#### Scenario: 自动回退到 TURN
- **WHEN** UDP 打洞失败
- **THEN** 自动使用 TURN 中继作为回退路径

#### Scenario: TURN 资源配额
- **WHEN** 中继资源使用超过配额
- **THEN** 拒绝新的 Allocate 请求，记录告警

### Requirement: ICE 代理
系统 SHALL 实现 ICE（Interactive Connectivity Establishment）代理：
- `IceAgent`: 候选收集/排序/连接检查
- Host 候选收集（本地网络接口地址）
- Server Reflexive 候选收集（通过 STUN 获取公网地址）
- Relay 候选收集（通过 TURN 获取中继地址）
- 候选交换（通过控制通道传递候选信息）
- 连接检查（STUN Binding Request 验证连通性）
- 自动选择最佳路径（Host > Srflx > Relay）

#### Scenario: ICE 完整流程
- **WHEN** 两个客户端需要 P2P 连接
- **THEN** ICE 代理自动收集候选、交换候选、执行连接检查、选择最佳路径

#### Scenario: Host 候选直连
- **WHEN** 两个客户端位于同一局域网
- **THEN** 优先使用 Host 候选建立直连（延迟最低）

#### Scenario: Server Reflexive 候选
- **WHEN** 客户端位于 NAT 后面
- **THEN** 通过 STUN 获取公网地址作为 Srflx 候选

#### Scenario: Relay 候选回退
- **WHEN** 所有直连候选都失败
- **THEN** 使用 TURN Relay 候选建立中继连接

#### Scenario: 候选优先级排序
- **WHEN** 收集到多个候选
- **THEN** 按 Host > Srflx > Relay 优先级排序，优先尝试高优先级候选

### Requirement: CGNAT 兼容
系统 SHALL 实现 CGNAT（运营商级 NAT）环境兼容：
- `CgnatDetector`: 检测 CGNAT 环境（基于公网 IP 段和 NAT 行为分析）
- `PortPredictor`: 对称 NAT 端口预测（基于已知端口差值推算下一个映射端口）
- `UpnpClient`: UPnP/NAT-PMP 端口映射（自动在路由器上映射端口）
- CGNAT 环境下自动回退到 TURN 中继

#### Scenario: CGNAT 环境检测
- **WHEN** 客户端位于 CGNAT 环境
- **THEN** CgnatDetector 正确识别 CGNAT 并标记

#### Scenario: 端口预测
- **WHEN** 对称 NAT 的端口分配呈线性规律
- **THEN** PortPredictor 可预测下一个映射端口，辅助打洞

#### Scenario: UPnP 端口映射
- **WHEN** 路由器支持 UPnP 且已启用
- **THEN** UpnpClient 自动在路由器上映射端口，实现直连

#### Scenario: CGNAT 自动回退
- **WHEN** 检测到 CGNAT 且 UPnP 不可用
- **THEN** 自动跳过打洞尝试，直接使用 TURN 中继

### Requirement: P2P 连接管理器
系统 SHALL 实现 P2P 连接管理器统一管理 P2P 生命周期：
- `P2PManager`: P2P 连接管理器（STUN/打洞/TURN/ICE 的统一入口）
- P2P 连接状态管理（Idle/Discovering/Negotiating/Connected/Relaying/Failed）
- P2P 连接事件通知（通过 EventBus 发布 P2P 状态变更事件）
- P2P 连接统计（直连率、中继率、打洞成功率）

#### Scenario: P2P 连接建立
- **WHEN** 客户端请求与另一个客户端建立 P2P 连接
- **THEN** P2PManager 自动执行 NAT 检测 → ICE 协商 → 连接建立

#### Scenario: P2P 状态通知
- **WHEN** P2P 连接状态变更
- **THEN** 通过 EventBus 发布事件，UI 和其他模块可订阅

#### Scenario: P2P 统计
- **WHEN** 查询 P2P 连接统计
- **THEN** 返回直连数、中继数、打洞成功率等指标

## MODIFIED Requirements

### Requirement: 传输层接口扩展
系统 SHALL 扩展 `ITransport` 接口以支持加密传输：
- 新增 `IsEncrypted` 属性（指示当前传输是否加密）
- 新增 `EncryptionType` 属性（None/Noise/TLS）
- `TcpTransport` 构造函数增加可选的 `NoiseCipher` 参数
- 新增 `TlsTransport` 实现（包装 SslStream）

### Requirement: 配置模型扩展
系统 SHALL 扩展配置模型以支持安全和 P2P 配置：
- `ServerConfig` 新增 `[server.p2p]` 配置节（stun_servers/turn_servers/enabled）
- `ServerConfig` 新增 `[server.relay]` 配置节（bind_addr/bind_port/max_relay_bandwidth）
- `ClientConfig` 新增 `[client.p2p]` 配置节（stun_servers/prefer_direct/enabled）
- `ClientConfig` 新增 `[client.security]` 配置节（session_token_ttl/max_auth_attempts/lockout_duration）
- `ServerConfig.auth` 新增 `max_auth_attempts`、`lockout_duration`、`session_token_ttl` 字段

### Requirement: 帧协议扩展
系统 SHALL 扩展帧协议以支持 P2P 信令：
- 新增 `CommandType.P2P_SIGNAL`（0x0A）用于 P2P 候选交换
- 新增 `CommandType.P2P_CONNECT`（0x0B）用于 P2P 连接请求
- 新增 `CommandType.RELAY`（0x0C）用于 TURN 中继数据

## REMOVED Requirements
无移除的需求。
