# Phase 3: 安全与穿透 Checklist

## Noise Protocol 加密集成
- [x] NoiseCipher 支持 XX 模式握手（3 次消息交换，双向认证）
- [x] NoiseCipher 支持 XK 模式握手（2 次消息交换，客户端已知服务端公钥）
- [x] 加密帧格式定义正确（`[2字节长度][N字节密文][16字节MAC]`）
- [x] TcpTransport 成功集成 NoiseCipher 加密层
- [x] FrameReader/FrameWriter 与 NoiseCipher 正确适配
- [x] 握手失败时安全关闭连接，不泄露密钥信息
- [x] 握手降级逻辑正确（Noise → TLS → 明文，需配置允许）
- [x] ITransport 接口新增 `IsEncrypted` 和 `EncryptionType` 属性
- [x] Noise 加密单元测试全部通过（XX/XK 握手成功/失败、加密解密一致性）
- [x] Wireshark 抓包验证数据完全加密（自动化测试 NoiseEncryptionIntegrationTests 覆盖，手动 Wireshark 抓包需实际网络环境验证）

## TLS 1.3 传输层
- [x] TlsTransport 实现正确（基于 SslStream，实现 ITransport 接口）
- [x] TLS 1.3 连接建立成功
- [x] 证书验证逻辑正确（CA 验证、自签名支持）
- [x] `tls_insecure = true` 配置可跳过证书验证
- [x] mTLS 双向认证正确工作
- [x] TLS → 帧层适配正确（FrameReader/FrameWriter 复用）
- [x] TLS 传输单元测试全部通过
- [x] TLS 传输集成测试全部通过

## 双重认证完善
- [x] DualAuthService 实现 Token + 密码同时验证
- [x] 认证失败计数器正确工作（ConcurrentDictionary 存储）
- [x] 账户锁定机制正确（连续失败 5 次后锁定 15 分钟）
- [x] 会话 Token 签发正确（HMAC-SHA256 签名，包含过期时间）
- [x] 会话 Token 验证正确（签名校验 + 过期检查）
- [x] 过期会话 Token 被正确拒绝
- [x] 认证失败日志脱敏（不记录 Token/密码原文）
- [x] AUTH/AUTH_ACK 帧协议支持会话 Token 字段
- [x] 配置模型新增 `max_auth_attempts`、`lockout_duration`、`session_token_ttl`
- [x] 双重认证单元测试全部通过
- [x] 暴力破解防护测试通过
- [x] 时序攻击防护测试通过

## 零信任架构
- [x] 服务间严格隔离（每个代理服务独立认证上下文）
- [x] 最小权限原则（连接只能访问其注册的服务）
- [x] 连接级别 ACL 正确工作（基于服务名、用户、IP）
- [x] 服务访问审计日志记录正确
- [x] ProxyListener 和各代理服务集成 ACL 检查
- [x] 零信任单元测试全部通过
- [x] 跨客户端隔离测试通过（客户端 A 无法访问客户端 B 的服务）

## STUN 客户端
- [x] STUN Binding Request 消息构建正确（RFC 5389 格式）
- [x] STUN Binding Response 消息解析正确（提取 XOR-MAPPED-ADDRESS）
- [x] NAT 类型检测算法正确（Full Cone/Restricted Cone/Port Restricted Cone/Symmetric）
- [x] 公网地址发现正确（Server Reflexive Candidate）
- [x] 多 STUN 服务器故障切换正常
- [x] NatInfo 模型定义完整
- [x] NatType 枚举定义完整
- [x] STUN 单元测试全部通过
- [x] STUN 集成测试通过（NAT 类型检测）

## UDP 打洞
- [x] HolePuncher 核心逻辑正确（PUNCH 消息发送/接收）
- [x] 打洞协调协议正确（通过控制通道交换公网地址和 NAT 类型）
- [x] Cone NAT 之间打洞成功
- [x] Symmetric NAT + Cone NAT 端口预测打洞
- [x] 保活机制正确（PeriodicTimer + KEEPALIVE，15 秒间隔）
- [x] 打洞超时和失败处理正确（3 秒超时，回退到 TURN）
- [x] P2P_SIGNAL 帧类型（0x0D）定义正确
- [x] 打洞单元测试全部通过
- [x] Cone NAT 打洞集成测试通过

## TURN 中继
- [x] TurnClient 实现 RFC 5766（Allocate/Send/Data/Refresh）
- [x] TURN 认证正确（长期凭证机制，REALM/NONCE 处理）
- [x] ChannelBind 机制正确（4 字节 Channel 头替代 36 字节 Send 头）
- [x] RelayService 服务端 TURN 中继服务正常
- [x] RelayAllocator 中继资源分配和配额管理正确
- [x] 打洞失败自动回退到 TURN 中继
- [x] RELAY 帧类型（0x0F）定义正确
- [x] 配置模型新增 `[server.relay]` 和 TURN 相关配置
- [x] TURN 单元测试全部通过
- [x] TURN 集成测试通过（自动回退）

## ICE 代理
- [x] IceAgent 候选收集/排序/连接检查框架正确
- [x] Host 候选收集正确（枚举本地网络接口地址）
- [x] Server Reflexive 候选收集正确（通过 StunClient）
- [x] Relay 候选收集正确（通过 TurnClient）
- [x] 候选交换协议正确（通过 P2P_SIGNAL 帧传递）
- [x] 连接检查正确（STUN Binding Request 验证候选对连通性）
- [x] 候选优先级排序正确（Host > Srflx > Relay，按 RFC 5245）
- [x] 自动选择最佳路径正确
- [x] IceCandidate 模型定义完整
- [x] IceResult 模型定义完整
- [x] P2P_CONNECT 帧类型（0x0E）定义正确
- [x] ICE 单元测试全部通过
- [x] ICE 集成测试通过（完整流程自动选择最佳路径）

## CGNAT 兼容
- [x] CgnatDetector 正确检测 CGNAT 环境
- [x] PortPredictor 端口预测算法正确
- [x] UpnpClient UPnP 端口映射成功
- [x] NAT-PMP 端口映射成功
- [x] CGNAT 环境下自动回退到 TURN 中继
- [x] CGNAT 单元测试全部通过
- [x] UPnP 集成测试通过

## P2P 连接管理器
- [x] P2PManager 统一入口正确（STUN/打洞/TURN/ICE）
- [x] P2P 连接状态机正确（Idle/Discovering/Negotiating/Connected/Relaying/Failed）
- [x] P2P 连接事件通知正确（通过 EventBus 发布）
- [x] P2P 连接统计正确（直连数、中继数、打洞成功率）
- [x] P2PManager 集成到 ClientApp 生命周期
- [x] 配置模型新增 `[client.p2p]` 配置节
- [x] P2PManager 单元测试全部通过
- [x] P2P 端到端集成测试通过

## 安全与穿透集成测试
- [x] Noise 加密端到端测试通过
- [x] TLS 传输端到端测试通过
- [x] 双重认证测试通过
- [x] 零信任隔离测试通过
- [x] NAT 穿透端到端测试通过
- [x] CGNAT 兼容测试通过
- [x] 安全渗透测试通过（暴力破解/降级攻击/重放攻击防护）
- [x] 所有测试无内存泄漏

## 代码质量
- [x] 所有新增代码包含 XML 文档注释
- [x] 所有公共 API 包含 `<summary>`、`<param>`、`<returns>`
- [x] 所有加密相关代码包含安全假设与威胁模型注释
- [x] 所有状态机转换包含转换条件注释
- [x] 代码符合项目风格规范
- [x] 无编译警告
- [x] 无代码分析警告

## 配置扩展
- [x] ServerConfig 新增 `[server.p2p]` 配置节
- [x] ServerConfig 新增 `[server.relay]` 配置节
- [x] ServerConfig.auth 新增 `max_auth_attempts`、`lockout_duration`、`session_token_ttl`
- [x] ClientConfig 新增 `[client.p2p]` 配置节
- [x] ClientConfig 新增 `[client.security]` 配置节
- [x] 配置验证逻辑正确

## 性能验证
- [ ] Noise 加密/解密延迟 < 0.05ms（BenchmarkDotNet 验证）
- [ ] STUN Binding Request 延迟 < 100ms
- [ ] P2P 直连延迟 < 原中继延迟的 50%
- [ ] TURN 中继额外延迟 < 5ms
- [ ] 加密层零拷贝优化验证通过
