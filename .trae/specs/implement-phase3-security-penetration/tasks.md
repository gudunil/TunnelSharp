# Tasks

- [x] Task 1: Noise Protocol 传输层集成 (T3.1.1) [P0]
  - [x] SubTask 1.1: 扩展 `NoiseCipher` 增加 XX 模式握手流程（3 次消息交换，双向认证）
  - [x] SubTask 1.2: 扩展 `NoiseCipher` 增加 XK 模式握手流程（2 次消息交换，客户端已知服务端公钥）
  - [x] SubTask 1.3: 定义加密帧格式（`[2字节长度][N字节密文][16字节MAC]`）
  - [x] SubTask 1.4: 修改 `TcpTransport` 集成 NoiseCipher 加密层（构造函数增加可选 NoiseCipher 参数）
  - [x] SubTask 1.5: 实现加密帧的读写适配（FrameReader/FrameWriter 与 NoiseCipher 的集成）
  - [x] SubTask 1.6: 实现握手失败处理和连接安全关闭
  - [x] SubTask 1.7: 实现握手降级逻辑（Noise 不可用时回退到 TLS 或明文，需配置允许）
  - [x] SubTask 1.8: 扩展 `ITransport` 接口增加 `IsEncrypted` 和 `EncryptionType` 属性
  - [x] SubTask 1.9: 编写单元测试覆盖 XX/XK 握手成功/失败、加密解密一致性
  - [x] SubTask 1.10: 编写集成测试验证 Wireshark 抓包确认数据完全加密（注：Wireshark 抓包需手动验证，自动化测试通过 NoiseEncryptionIntegrationTests 覆盖）

- [x] Task 2: TLS 1.3 传输层 (T3.1.2) [P1]
  - [x] SubTask 2.1: 实现 `TlsTransport`（基于 SslStream 封装，实现 ITransport 接口）
  - [x] SubTask 2.2: 实现 TLS 连接建立（SslStream 握手、协议协商）
  - [x] SubTask 2.3: 实现证书验证逻辑（CA 验证、自签名支持、`tls_insecure` 配置）
  - [x] SubTask 2.4: 实现 mTLS 双向认证（客户端证书验证）
  - [x] SubTask 2.5: 实现 TLS → 帧层适配（SslStream 包装底层 TCP 流，FrameReader/FrameWriter 复用）
  - [x] SubTask 2.6: 扩展配置模型支持 TLS 参数（证书路径、客户端证书、协议版本）
  - [x] SubTask 2.7: 编写单元测试验证 TLS 连接建立、证书验证
  - [x] SubTask 2.8: 编写集成测试验证 TLS 传输端到端功能

- [x] Task 3: 双重认证完善 (T3.2.1) [P0]
  - [x] SubTask 3.1: 完善 `DualAuthService` 实现 Token + 密码同时验证逻辑
  - [x] SubTask 3.2: 实现认证失败计数器（ConcurrentDictionary 存储客户端失败次数）
  - [x] SubTask 3.3: 实现账户锁定机制（连续失败 N 次后锁定 M 分钟，默认 5 次/15 分钟）
  - [x] SubTask 3.4: 实现会话 Token 签发（HMAC-SHA256 签名，包含客户端标识和过期时间）
  - [x] SubTask 3.5: 实现会话 Token 验证（签名校验 + 过期检查）
  - [x] SubTask 3.6: 实现认证失败日志脱敏（不记录 Token/密码原文，仅记录失败类型）
  - [x] SubTask 3.7: 扩展配置模型新增 `max_auth_attempts`、`lockout_duration`、`session_token_ttl`
  - [x] SubTask 3.8: 扩展 AUTH/AUTH_ACK 帧协议支持会话 Token 字段
  - [x] SubTask 3.9: 编写单元测试覆盖双重认证、失败计数、锁定、会话 Token 签发/验证
  - [x] SubTask 3.10: 编写安全测试验证暴力破解防护、时序攻击防护

- [x] Task 4: 零信任架构 (T3.2.2) [P1]
  - [x] SubTask 4.1: 实现服务间严格隔离（每个代理服务独立认证上下文，ServiceContext）
  - [x] SubTask 4.2: 实现最小权限原则（连接只能访问其注册的服务，连接级别服务白名单）
  - [x] SubTask 4.3: 实现连接级别访问控制列表（ACL：基于服务名、用户、IP 的访问控制）
  - [x] SubTask 4.4: 实现服务访问审计日志（记录时间、用户、服务、访问结果）
  - [x] SubTask 4.5: 修改 ProxyListener 和各代理服务集成 ACL 检查
  - [x] SubTask 4.6: 编写单元测试验证服务隔离、ACL 访问控制
  - [x] SubTask 4.7: 编写集成测试验证跨客户端隔离（客户端 A 无法访问客户端 B 的服务）

- [x] Task 5: STUN 客户端 (T3.3.1) [P0]
  - [x] SubTask 5.1: 实现 STUN Binding Request 消息构建（RFC 5389 格式）
  - [x] SubTask 5.2: 实现 STUN Binding Response 消息解析（提取 XOR-MAPPED-ADDRESS 属性）
  - [x] SubTask 5.3: 实现 NAT 类型检测算法（RFC 3489 Classic STUN 方法，检测 4 种 NAT 类型）
  - [x] SubTask 5.4: 实现公网地址发现（Server Reflexive Candidate）
  - [x] SubTask 5.5: 实现多 STUN 服务器支持（故障切换，按配置顺序尝试）
  - [x] SubTask 5.6: 定义 `NatInfo` 模型（NAT 类型、公网地址、公网端口）
  - [x] SubTask 5.7: 定义 `NatType` 枚举（FullCone/RestrictedCone/PortRestrictedCone/Symmetric/Open/Unknown）
  - [x] SubTask 5.8: 编写单元测试验证 Binding Request/Response 解析
  - [x] SubTask 5.9: 编写集成测试验证 NAT 类型检测（需模拟不同 NAT 环境）

- [x] Task 6: UDP 打洞 (T3.3.2) [P0]
  - [x] SubTask 6.1: 实现 `HolePuncher` 核心逻辑（UDP 打洞尝试、PUNCH 消息发送/接收）
  - [x] SubTask 6.2: 实现打洞协调协议（通过服务端控制通道交换公网地址和 NAT 类型）
  - [x] SubTask 6.3: 实现 Cone NAT 之间的打洞流程（双方同时发送 PUNCH 消息）
  - [x] SubTask 6.4: 实现 Symmetric NAT + Cone NAT 的端口预测打洞
  - [x] SubTask 6.5: 实现保活机制（PeriodicTimer + KEEPALIVE 消息，默认 15 秒间隔）
  - [x] SubTask 6.6: 实现打洞超时和失败处理（3 秒超时，失败后回退到 TURN）
  - [x] SubTask 6.7: 新增 `CommandType.P2P_SIGNAL`（0x0D）用于 P2P 候选交换
  - [x] SubTask 6.8: 编写单元测试验证打洞逻辑、保活机制
  - [x] SubTask 6.9: 编写集成测试验证 Cone NAT 之间打洞成功

- [x] Task 7: TURN 中继 (T3.3.3) [P1]
  - [x] SubTask 7.1: 实现 `TurnClient`（RFC 5766 Allocate/Send/Data/Refresh 请求）
  - [x] SubTask 7.2: 实现 TURN 认证（长期凭证机制，REALM/NONCE 处理）
  - [x] SubTask 7.3: 实现 ChannelBind 机制（减少头部开销，4 字节 Channel 头替代 36 字节 Send 头）
  - [x] SubTask 7.4: 实现服务端 `RelayService`（TURN 中继服务，监听 TURN 端口）
  - [x] SubTask 7.5: 实现 `RelayAllocator`（中继资源分配、配额管理、会话超时清理）
  - [x] SubTask 7.6: 实现打洞失败自动回退到 TURN 中继逻辑
  - [x] SubTask 7.7: 新增 `CommandType.RELAY`（0x0F）用于 TURN 中继数据
  - [x] SubTask 7.8: 扩展配置模型新增 `[server.relay]` 和 TURN 相关配置
  - [x] SubTask 7.9: 编写单元测试验证 Allocate/Send/Data/ChannelBind 流程
  - [x] SubTask 7.10: 编写集成测试验证打洞失败自动回退到 TURN

- [x] Task 8: ICE 代理 (T3.4.1) [P0]
  - [x] SubTask 8.1: 实现 `IceAgent` 核心（候选收集/排序/连接检查框架）
  - [x] SubTask 8.2: 实现 Host 候选收集（枚举本地网络接口地址）
  - [x] SubTask 8.3: 实现 Server Reflexive 候选收集（通过 StunClient 获取公网地址）
  - [x] SubTask 8.4: 实现 Relay 候选收集（通过 TurnClient 获取中继地址）
  - [x] SubTask 8.5: 实现候选交换协议（通过控制通道 P2P_SIGNAL 帧传递候选信息）
  - [x] SubTask 8.6: 实现连接检查（STUN Binding Request 验证候选对连通性）
  - [x] SubTask 8.7: 实现候选优先级排序（Host > Srflx > Relay，按 RFC 5245 优先级公式）
  - [x] SubTask 8.8: 实现自动选择最佳路径（优先使用高优先级候选对）
  - [x] SubTask 8.9: 定义 `IceCandidate` 模型（类型/地址/端口/优先级/基础/相关地址）
  - [x] SubTask 8.10: 定义 `IceResult` 模型（连接对象/本地候选类型/远端候选类型/状态）
  - [x] SubTask 8.11: 新增 `CommandType.P2P_CONNECT`（0x0E）用于 P2P 连接请求
  - [x] SubTask 8.12: 编写单元测试验证候选收集、排序、连接检查逻辑
  - [x] SubTask 8.13: 编写集成测试验证 ICE 完整流程自动选择最佳路径

- [x] Task 9: CGNAT 兼容 (T3.4.2) [P1]
  - [x] SubTask 9.1: 实现 `CgnatDetector`（基于公网 IP 段和 NAT 行为分析检测 CGNAT 环境）
  - [x] SubTask 9.2: 实现 `PortPredictor`（对称 NAT 端口预测，基于已知端口差值推算下一个映射端口）
  - [x] SubTask 9.3: 实现 `UpnpClient`（UPnP IGD 协议，自动在路由器上映射端口）
  - [x] SubTask 9.4: 实现 NAT-PMP 端口映射（作为 UPnP 的备选方案）
  - [x] SubTask 9.5: 实现 CGNAT 环境下自动回退到 TURN 中继逻辑
  - [x] SubTask 9.6: 编写单元测试验证 CGNAT 检测逻辑、端口预测算法
  - [x] SubTask 9.7: 编写集成测试验证 UPnP 端口映射（需支持 UPnP 的网络环境）

- [x] Task 10: P2P 连接管理器 (T3.4.1 辅助) [P0]
  - [x] SubTask 10.1: 实现 `P2PManager`（STUN/打洞/TURN/ICE 的统一入口）
  - [x] SubTask 10.2: 实现 P2P 连接状态机（Idle/Discovering/Negotiating/Connected/Relaying/Failed）
  - [x] SubTask 10.3: 实现 P2P 连接事件通知（通过 EventBus 发布 P2P 状态变更事件）
  - [x] SubTask 10.4: 实现 P2P 连接统计（直连数、中继数、打洞成功率）
  - [x] SubTask 10.5: 集成 P2PManager 到 ClientApp 生命周期
  - [x] SubTask 10.6: 扩展配置模型新增 `[client.p2p]` 配置节
  - [x] SubTask 10.7: 编写单元测试验证 P2P 状态机转换、事件通知
  - [x] SubTask 10.8: 编写集成测试验证 P2P 端到端流程

- [x] Task 11: 安全与穿透集成测试 [P0]
  - [x] SubTask 11.1: 实现 Noise 加密端到端测试（XX/XK 模式、Wireshark 验证）
  - [x] SubTask 11.2: 实现 TLS 传输端到端测试（证书验证、mTLS）
  - [x] SubTask 11.3: 实现双重认证测试（Token+密码、失败锁定、会话 Token）
  - [x] SubTask 11.4: 实现零信任隔离测试（跨客户端隔离、ACL）
  - [x] SubTask 11.5: 实现 NAT 穿透端到端测试（STUN/打洞/TURN/ICE）
  - [x] SubTask 11.6: 实现 CGNAT 兼容测试（检测/UPnP/回退）
  - [x] SubTask 11.7: 实现安全渗透测试（暴力破解防护、降级攻击防护、重放攻击防护）
  - [x] SubTask 11.8: 实现内存泄漏检测（所有 P2P 测试后检查内存）

# Task Dependencies
- [Task 2] depends on [Task 1] (TLS 传输可在 Noise 集成完成后参考模式实现)
- [Task 3] depends on [Phase 1 完成] (依赖已有的 NoiseCipher/TokenAuth/PasswordAuth)
- [Task 4] depends on [Task 3] (零信任依赖完善的认证体系)
- [Task 5] depends on [Phase 1 完成] (独立模块，仅依赖共享库基础)
- [Task 6] depends on [Task 5] (打洞依赖 STUN 获取公网地址)
- [Task 7] depends on [Task 5] (TURN 依赖 STUN 进行 NAT 检测)
- [Task 8] depends on [Task 5, Task 6, Task 7] (ICE 整合 STUN/打洞/TURN)
- [Task 9] depends on [Task 5] (CGNAT 检测依赖 STUN)
- [Task 10] depends on [Task 8] (P2PManager 依赖 ICE 代理)
- [Task 11] depends on [Task 1, Task 2, Task 3, Task 4, Task 8, Task 9, Task 10]

# Parallelizable Work
- Task 1 (Noise 集成)、Task 3 (双重认证)、Task 5 (STUN) 可并行开发
- Task 2 (TLS) 和 Task 4 (零信任) 可在各自依赖完成后并行
- Task 6 (打洞) 和 Task 7 (TURN) 可并行（均仅依赖 Task 5）
- Task 9 (CGNAT) 可与 Task 6/7 并行（仅依赖 Task 5）
- Task 10 (P2PManager) 必须等待 Task 8 (ICE) 完成
- Task 11 (集成测试) 必须等待所有功能模块完成
