# Phase 2: 协议支持 Spec

## Why
在 Phase 1 实现了核心基础架构（TCP传输、多路复用、帧协议）之后，Phase 2 需要扩展支持多种代理协议，包括 UDP、HTTP/HTTPS、WebSocket 和 SOCKS5，以满足不同应用场景的需求。同时引入 QUIC 传输层以提供更低延迟的现代传输选择。

## What Changes
- 实现 UDP 代理核心功能（服务端 UdpProxy + 客户端 LocalUdpForwarder）
- 实现 UDP 会话管理与超时清理
- 实现 UDP 游戏优化与 IoT 场景优化
- 集成 YARP 实现 HTTP 代理（基于 Host 头路由）
- 实现 HTTPS 代理（基于 SNI 路由）
- 实现证书管理（ACME 自动证书申请/续期）
- 实现 WebSocket 代理（全双工通信）
- 实现 SOCKS5 代理（协议协商/CONNECT/UDP ASSOCIATE）
- 实现协议集成测试（TCP/UDP/HTTP/HTTPS/WebSocket/SOCKS5）
- 实现 QUIC 传输层（基于 System.Net.Quic）
- 实现 QUIC → 帧层适配

## Impact
- Affected specs: 传输层接口、代理服务、配置系统
- Affected code: 
  - 新增 `TunnelSharp.Shared/Transport/QuicTransport.cs`
  - 新增 `TunnelSharp.Server/Proxy/UdpProxy.cs`
  - 新增 `TunnelSharp.Server/Proxy/HttpProxyService.cs`
  - 新增 `TunnelSharp.Server/Proxy/HttpsProxy.cs`
  - 新增 `TunnelSharp.Server/Proxy/WebSocketProxy.cs`
  - 新增 `TunnelSharp.Server/Proxy/Socks5Proxy.cs`
  - 新增 `TunnelSharp.Server/Certificates/CertificateManager.cs`
  - 新增 `TunnelSharp.Client/Forwarders/LocalUdpForwarder.cs`
  - 扩展配置模型支持新协议

## ADDED Requirements

### Requirement: UDP 代理核心
系统 SHALL 实现 UDP 代理功能：
- `UdpProxy`: 服务端 UDP 包收发与转发
- `LocalUdpForwarder`: 客户端 UDP 包转发到本地服务
- UDP 会话管理：基于 (IP:Port) 对的会话映射
- UDP 超时清理：空闲会话自动回收

#### Scenario: DNS 查询转发
- **WHEN** 外部用户通过 UDP 代理发送 DNS 查询
- **THEN** 查询成功转发到客户端本地的 DNS 服务并返回响应

#### Scenario: UDP 会话超时
- **WHEN** UDP 会话空闲超过配置的超时时间
- **THEN** 会话自动清理，资源释放

### Requirement: UDP 游戏优化
系统 SHALL 提供 UDP 场景优化配置：
- `GameSocketOptions`: NoDelay/DontFragment/Priority/Buffer 配置
- `IoTSocketOptions`: 小缓冲/KeepAlive 配置
- `UdpOptimizationMode`: 枚举和自动选择逻辑

#### Scenario: 游戏场景优化
- **WHEN** 配置为游戏优化模式
- **THEN** 延迟 < 1ms，禁用 Nagle 算法，启用 DontFragment

#### Scenario: IoT 场景优化
- **WHEN** 配置为 IoT 优化模式
- **THEN** 内存占用 < 10KB/连接，使用小缓冲区

### Requirement: HTTP 代理
系统 SHALL 实现 HTTP 代理功能：
- 集成 YARP 反向代理
- `HttpProxyService`: 基于 Host 头路由
- 动态路由配置：运行时添加/删除路由

#### Scenario: 多域名路由
- **WHEN** 多个域名指向同一服务端
- **THEN** 根据Host头路由到不同客户端的HTTP服务

#### Scenario: 大文件传输
- **WHEN** 通过 HTTP 代理传输大文件
- **THEN** 使用 Chunked 传输编码，无内存溢出

### Requirement: HTTPS 代理 + 证书管理
系统 SHALL 实现 HTTPS 代理功能：
- `HttpsProxy`: 基于 SNI 路由
- `CertificateManager`: ACME 自动证书申请/续期
- 证书缓存和热更新

#### Scenario: SNI 路由
- **WHEN** HTTPS 客户端发起 TLS 握手
- **THEN** 根据 SNI 扩展字段路由到对应客户端

#### Scenario: 自动证书申请
- **WHEN** 配置了域名但无证书
- **THEN** 自动向 Let's Encrypt 申请证书

#### Scenario: 证书自动续期
- **WHEN** 证书即将过期（< 30天）
- **THEN** 自动续期并热更新

### Requirement: WebSocket 代理
系统 SHALL 实现 WebSocket 代理功能：
- `WebSocketProxy`: 全双工 WebSocket 代理
- WebSocket 帧解析与转发
- 路径匹配（`/ws` 路径路由）

#### Scenario: WebSocket 连接
- **WHEN** WebSocket 客户端连接到代理
- **THEN** 成功建立到本地 WS 服务的全双工连接

#### Scenario: 大消息传输
- **WHEN** WebSocket 传输大消息
- **THEN** 正确处理分片和重组

### Requirement: SOCKS5 代理
系统 SHALL 实现 SOCKS5 代理功能：
- `Socks5Proxy`: 协议协商/CONNECT/UDP ASSOCIATE
- 认证方法协商：无认证/用户名密码
- CONNECT 命令处理
- UDP ASSOCIATE 命令处理

#### Scenario: SOCKS5 CONNECT
- **WHEN** 客户端使用 `curl --socks5 server:1080 http://target`
- **THEN** 成功通过代理访问目标

#### Scenario: SOCKS5 认证
- **WHEN** SOCKS5 服务配置了用户名密码认证
- **THEN** 未认证客户端被拒绝

#### Scenario: SOCKS5 UDP ASSOCIATE
- **WHEN** SOCKS5 客户端请求 UDP 关联
- **THEN** 成功建立 UDP 代理通道

### Requirement: 协议集成测试
系统 SHALL 实现全面的协议集成测试：
- TCP 代理端到端测试（大数据量/并发/断连重连）
- UDP 代理端到端测试（DNS/游戏模拟/IoT 模拟）
- HTTP 代理测试（多域名路由/大文件/Chunked 传输）
- HTTPS 代理测试（证书验证/SNI 路由）
- WebSocket 代理测试（长连接/大消息/并发）
- SOCKS5 代理测试（CONNECT/UDP/认证）

#### Scenario: TCP 大数据量测试
- **WHEN** 通过 TCP 代理传输 1GB 数据
- **THEN** 数据完整无误，无内存泄漏

#### Scenario: 并发连接测试
- **WHEN** 1000 个并发连接通过代理
- **THEN** 所有连接正常工作，无资源耗尽

### Requirement: QUIC 传输层
系统 SHALL 实现 QUIC 传输层：
- `QuicTransport`: 基于 `System.Net.Quic`
- QUIC 连接建立/流管理
- QUIC → 帧层适配（每个 QUIC Stream 对应一个虚拟流）
- `TransportSelector`: 自动选择 QUIC/TCP

#### Scenario: QUIC 连接建立
- **WHEN** 客户端和服务端都支持 QUIC
- **THEN** 成功建立 QUIC 连接

#### Scenario: QUIC 流映射
- **WHEN** 通过 QUIC 传输帧
- **THEN** 每个虚拟流映射到一个 QUIC Stream

#### Scenario: 传输层自动选择
- **WHEN** 客户端连接服务端
- **THEN** 优先尝试 QUIC，失败后回退到 TCP

## MODIFIED Requirements

### Requirement: 传输层接口扩展
系统 SHALL 扩展 `ITransport` 接口以支持 QUIC：
- 新增 `TransportType` 属性（TCP/QUIC）
- 新增 `GetStreamAsync()` 方法（QUIC 专用）
- 保持向后兼容，现有 TCP 实现不受影响

### Requirement: 配置模型扩展
系统 SHALL 扩展配置模型以支持新协议：
- `ServerConfig` 新增 `udp_proxy`、`http_proxy`、`https_proxy`、`websocket_proxy`、`socks5_proxy` 配置节
- `ClientConfig` 新增 UDP/HTTP/WebSocket/SOCKS5 服务配置
- 新增 `CertificateConfig` 模型

## REMOVED Requirements
无移除的需求。
