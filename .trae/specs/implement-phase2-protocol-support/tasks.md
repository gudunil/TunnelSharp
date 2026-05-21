# Tasks

- [ ] Task 1: UDP 代理核心 (T2.1.1) [P0]
  - [ ] SubTask 1.1: 实现 `UdpSession` 模型（基于 (IP:Port) 对的会话标识）
  - [ ] SubTask 1.2: 实现 `UdpSessionManager`（会话创建/查找/超时清理）
  - [ ] SubTask 1.3: 实现服务端 `UdpProxy`（UDP 包收发、会话映射、转发到多路复用）
  - [ ] SubTask 1.4: 实现客户端 `LocalUdpForwarder`（接收多路复用数据、转发到本地 UDP 服务）
  - [ ] SubTask 1.5: 实现 UDP 超时清理机制（PeriodicTimer 定期扫描空闲会话）
  - [ ] SubTask 1.6: 编写单元测试验证 DNS 查询转发、会话超时清理
  - [ ] SubTask 1.7: 编写集成测试验证端到端 UDP 代理功能

- [ ] Task 2: UDP 游戏优化 (T2.1.2) [P1]
  - [ ] SubTask 2.1: 实现 `GameSocketOptions` 配置模型（NoDelay/DontFragment/Priority/Buffer）
  - [ ] SubTask 2.2: 实现 `IoTSocketOptions` 配置模型（小缓冲/KeepAlive）
  - [ ] SubTask 2.3: 实现 `UdpOptimizationMode` 枚举（Game/IoT/Default）
  - [ ] SubTask 2.4: 实现优化模式自动选择逻辑（根据配置或流量特征）
  - [ ] SubTask 2.5: 应用 Socket 优化选项到 UdpProxy 和 LocalUdpForwarder
  - [ ] SubTask 2.6: 编写基准测试验证游戏场景延迟 < 1ms
  - [ ] SubTask 2.7: 编写基准测试验证 IoT 场景内存占用 < 10KB/连接

- [ ] Task 3: HTTP 代理 (T2.2.1) [P0]
  - [ ] SubTask 3.1: 添加 NuGet 包引用 `Yarp.ReverseProxy`
  - [ ] SubTask 3.2: 实现 `HttpProxyService`（基于 YARP，Host 头路由）
  - [ ] SubTask 3.3: 实现动态路由配置（运行时添加/删除路由映射）
  - [ ] SubTask 3.4: 实现路由到客户端的映射逻辑（Host → ClientId → MultiplexedStream）
  - [ ] SubTask 3.5: 实现 HTTP 请求转发（YARP → 多路复用 → 客户端 → 本地 HTTP 服务）
  - [ ] SubTask 3.6: 处理 Chunked 传输编码和大文件传输
  - [ ] SubTask 3.7: 编写单元测试验证多域名路由
  - [ ] SubTask 3.8: 编写集成测试验证大文件传输、Chunked 编码

- [ ] Task 4: HTTPS 代理 + 证书管理 (T2.2.2) [P0]
  - [ ] SubTask 4.1: 实现 `HttpsProxy`（基于 SNI 路由，TLS 终结）
  - [ ] SubTask 4.2: 实现 `CertificateManager` 接口和基础实现
  - [ ] SubTask 4.3: 集成 ACME 客户端（使用 `LettuceEncrypt` 或自定义实现）
  - [ ] SubTask 4.4: 实现自动证书申请流程（域名验证 → 证书签发 → 保存）
  - [ ] SubTask 4.5: 实现证书自动续期（定时检查 → 续期申请 → 热更新）
  - [ ] SubTask 4.6: 实现证书缓存（内存缓存 + 文件持久化）
  - [ ] SubTask 4.7: 实现 SNI 路由逻辑（提取 SNI → 查找证书 → TLS 握手 → 路由到客户端）
  - [ ] SubTask 4.8: 编写单元测试验证证书申请、续期、缓存
  - [ ] SubTask 4.9: 编写集成测试验证 HTTPS 代理端到端功能

- [ ] Task 5: WebSocket 代理 (T2.3.1) [P1]
  - [ ] SubTask 5.1: 实现 `WebSocketProxy`（WebSocket 握手、帧解析）
  - [ ] SubTask 5.2: 实现路径匹配路由（`/ws/{path}` → 客户端映射）
  - [ ] SubTask 5.3: 实现 WebSocket 帧转发（WebSocket Frame → 多路复用 Frame）
  - [ ] SubTask 5.4: 实现全双工数据流（客户端 → 多路复用 → 服务端 → WebSocket 客户端）
  - [ ] SubTask 5.5: 处理 WebSocket 分片和重组
  - [ ] SubTask 5.6: 编写单元测试验证帧解析、路径匹配
  - [ ] SubTask 5.7: 编写集成测试验证长连接、大消息传输、并发连接

- [ ] Task 6: SOCKS5 代理 (T2.3.2) [P1]
  - [ ] SubTask 6.1: 实现 SOCKS5 协议握手（版本协商、方法选择）
  - [ ] SubTask 6.2: 实现认证方法（无认证、用户名密码认证）
  - [ ] SubTask 6.3: 实现 CONNECT 命令处理（解析请求 → 建立多路复用流 → 转发数据）
  - [ ] SubTask 6.4: 实现 UDP ASSOCIATE 命令处理（创建 UDP 中继）
  - [ ] SubTask 6.5: 实现 `Socks5Proxy` 主类（监听、协议处理、数据转发）
  - [ ] SubTask 6.6: 编写单元测试验证协议握手、认证、命令处理
  - [ ] SubTask 6.7: 编写集成测试验证 `curl --socks5` 访问、UDP ASSOCIATE

- [ ] Task 7: 协议集成测试 (T2.4.1) [P0]
  - [ ] SubTask 7.1: 实现 TCP 代理集成测试套件（大数据量/并发/断连重连）
  - [ ] SubTask 7.2: 实现 UDP 代理集成测试套件（DNS 查询/游戏模拟/IoT 模拟）
  - ] SubTask 7.3: 实现 HTTP 代理集成测试套件（多域名路由/大文件/Chunked 传输）
  - [ ] SubTask 7.4: 实现 HTTPS 代理集成测试套件（证书验证/SNI 路由）
  - [ ] SubTask 7.5: 实现 WebSocket 代理集成测试套件（长连接/大消息/并发）
  - [ ] SubTask 7.6: 实现 SOCKS5 代理集成测试套件（CONNECT/UDP/认证）
  - [ ] SubTask 7.7: 实现内存泄漏检测（所有协议测试后检查内存）
  - [ ] SubTask 7.8: 编写测试运行脚本（CI 集成）

- [ ] Task 8: QUIC 传输层 (T2.4.2) [P1]
  - [ ] SubTask 8.1: 添加 NuGet 包引用 `System.Net.Quic`（.NET 9 内置）
  - [ ] SubTask 8.2: 实现 `QuicTransport`（实现 `ITransport` 接口）
  - [ ] SubTask 8.3: 实现 QUIC 服务端监听和客户端连接
  - [ ] SubTask 8.4: 实现 QUIC Stream 管理（创建/关闭/错误处理）
  - [ ] SubTask 8.5: 实现 QUIC → 帧层适配（每个 QUIC Stream 映射到一个虚拟流）
  - [ ] SubTask 8.6: 实现 `TransportSelector`（优先尝试 QUIC，失败回退 TCP）
  - [ ] SubTask 8.7: 扩展配置模型支持 QUIC 参数（证书、ALPN、超时）
  - [ ] SubTask 8.8: 编写单元测试验证 QUIC 连接、流管理
  - [ ] SubTask 8.9: 编写基准测试对比 QUIC vs TCP 延迟

# Task Dependencies
- [Task 2] depends on [Task 1]
- [Task 3] depends on [Phase 1 完成]
- [Task 4] depends on [Task 3]
- [Task 5] depends on [Phase 1 完成]
- [Task 6] depends on [Phase 1 完成]
- [Task 7] depends on [Task 1, Task 2, Task 3, Task 4, Task 5, Task 6]
- [Task 8] depends on [Phase 1 完成]

# Parallelizable Work
- Task 1 (UDP)、Task 3 (HTTP)、Task 5 (WebSocket)、Task 6 (SOCKS5) 可并行开发
- Task 2 和 Task 8 可并行（分别依赖 Task 1 和 Phase 1）
- Task 4 必须在 Task 3 完成后开始
- Task 7 必须等待所有协议实现完成
