# TunnelSharp — 高性能内网穿透软件技术方案

> 目标框架：.NET 9 (LTS) | 目标平台：Linux / Windows / macOS | 许可证：MIT

---

## 目录

1. [整体架构设计](#1-整体架构设计)
2. [配置系统设计](#2-配置系统设计)
3. [关键技术选型与实现方案](#3-关键技术选型与实现方案)
4. [性能优化策略](#4-性能优化策略)
5. [模块化设计方案](#5-模块化设计方案)
6. [开发与测试计划](#6-开发与测试计划)
7. [部署方案与运维指南](#7-部署方案与运维指南)

---

## 1. 整体架构设计

### 1.1 架构总览

TunnelSharp 采用 **三平面架构**（控制平面 / 数据平面 / P2P 平面），实现关注点分离与独立扩展：

```
┌──────────────────────────────────────────────────────────────────┐
│                        TunnelSharp 架构                          │
│                                                                  │
│  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐          │
│  │  控制平面     │  │  数据平面     │  │  P2P 平面     │          │
│  │  Control Plane│  │  Data Plane  │  │  P2P Plane   │          │
│  │              │  │              │  │              │          │
│  │ · 认证授权   │  │ · TCP 代理   │  │ · NAT 检测   │          │
│  │ · 配置下发   │  │ · UDP 代理   │  │ · 打洞连接   │          │
│  │ · 心跳保活   │  │ · HTTP 代理  │  │ · ICE 协商   │          │
│  │ · 会话管理   │  │ · HTTPS 代理 │  │ · TURN 中继  │          │
│  │ · 流量计量   │  │ · WS 代理    │  │ · UPnP 映射  │          │
│  │ · 指标采集   │  │ · SOCKS5 代理│  │ · CGNAT 兼容 │          │
│  └──────┬───────┘  └──────┬───────┘  └──────┬───────┘          │
│         │                 │                 │                    │
│  ┌──────┴─────────────────┴─────────────────┴───────┐          │
│  │              传输层 (Transport Layer)              │          │
│  │                                                   │          │
│  │  ┌─────────┐  ┌──────────┐  ┌────────────────┐  │          │
│  │  │ TCP+Mux │  │   QUIC   │  │ Noise Protocol │  │          │
│  │  │ 帧级复用 │  │ 原生多路  │  │  XX/XK 加密    │  │          │
│  │  └─────────┘  └──────────┘  └────────────────┘  │          │
│  └───────────────────────────────────────────────────┘          │
│                                                                  │
│  ┌───────────────────────────────────────────────────┐          │
│  │              基础设施层 (Infrastructure)            │          │
│  │                                                   │          │
│  │  内存池 │ 对象池 │ 配置中心 │ 日志 │ 指标 │ 插件   │          │
│  └───────────────────────────────────────────────────┘          │
└──────────────────────────────────────────────────────────────────┘
```

### 1.2 服务端核心模块

```
TunnelSharp.Server
├── Core/
│   ├── ServerApp.cs                  -- 服务端入口，生命周期管理
│   ├── SessionManager.cs             -- 客户端会话管理（注册/注销/心跳）
│   ├── ProxyListener.cs              -- 代理端口监听器（按协议分发）
│   └── TrafficMeter.cs               -- 流量计量与限速
│
├── Control/
│   ├── ControlConnection.cs          -- 控制连接处理（认证/配置/心跳）
│   ├── AuthService.cs                -- Token + 密码双重认证
│   ├── ConfigDispatcher.cs           -- 配置下发与热重载通知
│   └── HeartbeatService.cs           -- 心跳检测与超时管理
│
├── Proxy/
│   ├── TcpProxy.cs                   -- TCP 端口映射代理
│   ├── UdpProxy.cs                   -- UDP 代理（含游戏/IoT 优化）
│   ├── HttpProxy.cs                  -- HTTP 反向代理（Host 路由）
│   ├── HttpsProxy.cs                 -- HTTPS 代理（SNI 路由 + 证书管理）
│   ├── WebSocketProxy.cs             -- WebSocket 全双工代理
│   ├── Socks5Proxy.cs                -- SOCKS5 代理协议实现
│   └── ProxyFactory.cs              -- 代理工厂（按配置创建代理实例）
│
├── Relay/
│   ├── RelayService.cs               -- 中继服务（TURN 回退）
│   └── RelayAllocator.cs             -- 中继资源分配
│
├── Management/
│   ├── WebManagementService.cs       -- Web 管理界面后端
│   ├── ApiController.cs              -- RESTful API
│   ├── DashboardHub.cs               -- 实时仪表盘 (WebSocket)
│   └── CertificateManager.cs         -- 自动 HTTPS 证书管理
│
├── Metrics/
│   ├── PrometheusExporter.cs         -- Prometheus 指标导出
│   ├── RequestInspector.cs           -- HTTP 请求检查器
│   └── RequestReplay.cs              -- 请求回放分析
│
└── MultiTenancy/
    ├── TenantManager.cs              -- 多租户管理
    ├── TenantIsolation.cs            -- 租户隔离策略
    └── ResourceQuota.cs              -- 资源配额控制
```

### 1.3 客户端核心模块

```
TunnelSharp.Client
├── Core/
│   ├── ClientApp.cs                  -- 客户端入口，生命周期管理
│   ├── ServiceRegistry.cs            -- 本地服务注册
│   └── ConfigManager.cs              -- 客户端配置管理（加载/保存/校验/历史）
│
├── Control/
│   ├── ControlConnection.cs          -- 控制连接（登录/注册代理/心跳）
│   └── ConfigSync.cs                 -- 配置同步与热重载
│
├── ServerManagement/
│   ├── ServerConnectionManager.cs    -- 多服务端连接管理器（连接/断开/切换/优先级）
│   ├── ServerEndpoint.cs             -- 服务端端点定义（地址/端口/认证信息）
│   ├── ServerHealthMonitor.cs        -- 服务端健康状态监控（延迟/丢包/负载）
│   ├── ServerConnectionState.cs      -- 连接状态机（Disconnected/Connecting/Connected/Reconnecting）
│   ├── ReconnectPolicy.cs            -- 自动重连策略（指数退避/抖动/最大重试）
│   ├── ServerPriority.cs             -- 服务端优先级策略（手动/延迟优先/负载均衡）
│   └── AlertService.cs              -- 异常告警服务（连接断开/健康恶化/重连失败）
│
├── Proxy/
│   ├── LocalTcpForwarder.cs          -- 本地 TCP 转发
│   ├── LocalUdpForwarder.cs          -- 本地 UDP 转发
│   └── LocalForwarderFactory.cs      -- 本地转发器工厂
│
├── P2P/
│   ├── P2PManager.cs                 -- P2P 连接管理器
│   ├── StunClient.cs                 -- STUN 客户端（NAT 检测）
│   ├── HolePuncher.cs                -- UDP/TCP 打洞
│   ├── IceAgent.cs                   -- ICE 代理（候选收集/连接检查）
│   ├── TurnClient.cs                 -- TURN 客户端（中继回退）
│   ├── UpnpClient.cs                 -- UPnP/NAT-PMP 端口映射
│   ├── CgnatDetector.cs              -- CGNAT 环境检测
│   └── PortPredictor.cs              -- 对称 NAT 端口预测
│
├── Transport/
│   ├── MultiplexedConnection.cs      -- 多路复用连接
│   ├── QuicTransport.cs              -- QUIC 传输
│   ├── TcpTransport.cs               -- TCP 传输
│   └── TransportSelector.cs          -- 传输方式自动选择
│
├── UI/                               -- 客户端可视化配置界面
│   ├── ConfigViewModel.cs            -- 配置视图模型（MVVM 绑定）
│   ├── NavigationService.cs          -- 分类导航服务
│   ├── ConfigValidator.cs            -- 实时配置校验器
│   ├── ConfigHistoryService.cs       -- 配置变更历史记录
│   └── Pages/
│       ├── SystemPage.razor          -- 系统参数配置页
│       ├── ConnectionPage.razor      -- 连接设置配置页
│       ├── ServicePage.razor         -- 代理服务配置页
│       ├── SecurityPage.razor        -- 安全设置配置页
│       ├── P2PPage.razor             -- P2P 穿透配置页
│       ├── ServerListPage.razor      -- 多服务端管理页
│       ├── ServerDetailPage.razor    -- 服务端详情/状态页
│       └── HistoryPage.razor         -- 配置变更历史页
│
└── Plugin/
    ├── PluginHost.cs                 -- 插件宿主
    └── PluginLoader.cs               -- 插件加载器
```

### 1.4 共享库模块

```
TunnelSharp.Shared
├── Protocol/
│   ├── Frame.cs                      -- 帧结构定义（零拷贝友好）
│   ├── FrameReader.cs                -- 帧读取器（基于 PipeReader）
│   ├── FrameWriter.cs                -- 帧写入器（基于 PipeWriter）
│   ├── CommandType.cs                -- 命令类型枚举
│   └── ErrorCode.cs                  -- 错误码定义
│
├── Crypto/
│   ├── NoiseCipher.cs                -- Noise 协议封装
│   ├── TlsHelper.cs                  -- TLS 辅助工具
│   ├── TokenAuth.cs                  -- Token 认证
│   └── PasswordAuth.cs               -- 密码认证
│
├── Config/
│   ├── TomlConfigProvider.cs         -- TOML 配置提供者
│   ├── ConfigBase.cs                 -- 配置基类
│   └── ConfigValidator.cs            -- 配置校验器
│
├── Memory/
│   ├── BufferPool.cs                 -- 缓冲区池化管理
│   ├── RentedBuffer.cs               -- 自动归还的租用缓冲区
│   └── ObjectPoolPolicy.cs           -- 对象池策略
│
├── Observability/
│   ├── MetricsCollector.cs           -- 指标收集器
│   ├── StructuredLogger.cs           -- 结构化日志
│   └── ActivityTracer.cs             -- 分布式追踪
│
└── Extensions/
    ├── SpanExtensions.cs             -- Span/Memory 扩展方法
    ├── PipeExtensions.cs             -- Pipeline 扩展方法
    └── SocketExtensions.cs           -- Socket 扩展方法
```

### 1.5 数据流架构

```
外部用户请求 → 服务端代理端口
                    │
                    ▼
            ┌──────────────┐
            │ ProxyListener │  协议识别与分发
            └──────┬───────┘
                   │
                   ▼
            ┌──────────────┐
            │  XxxProxy    │  协议特定处理（Host路由/SNI/CONNECT等）
            └──────┬───────┘
                   │
                   ▼
            ┌──────────────┐
            │ Multiplexer  │  封装为帧，多路复用到控制连接
            └──────┬───────┘
                   │
                   ▼ (加密传输)
            ┌──────────────┐
            │ NoiseCipher  │  Noise Protocol 加密
            └──────┬───────┘
                   │
                   ▼ (网络传输)
            ┌──────────────┐
            │  Transport   │  TCP/QUIC 传输
            └──────┬───────┘
                   │
                   ▼ (网络)
            ┌──────────────┐
            │  Transport   │  客户端接收
            └──────┬───────┘
                   │
                   ▼
            ┌──────────────┐
            │ NoiseCipher  │  解密
            └──────┬───────┘
                   │
                   ▼
            ┌──────────────┐
            │ Demultiplexer│  帧解复用，路由到对应流
            └──────┬───────┘
                   │
                   ▼
            ┌──────────────┐
            │LocalForwarder│  转发到本地服务
            └──────┬───────┘
                   │
                   ▼
              内网服务
```

### 1.6 自定义多路复用协议帧格式

```
 0                   1                   2                   3
 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
|  Ver  | Flags |    Cmd        |         Stream ID             |
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
|                         Length                                |
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
|                         Payload ...                           |
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+

字段说明：
- Ver (4 bits):  协议版本，当前 = 1
- Flags (4 bits): 控制标志
  - 0x01 SYN:  新建流
  - 0x02 FIN:  关闭流
  - 0x04 RST:  重置流
  - 0x08 ACK:  确认
- Cmd (8 bits): 命令类型
  - 0x01 AUTH:     认证请求
  - 0x02 AUTH_ACK: 认证响应
  - 0x03 CONNECT:  建立代理连接
  - 0x04 DATA:     数据传输
  - 0x05 WINDOW:   流量控制窗口更新
  - 0x06 PING:     心跳
  - 0x07 PONG:     心跳回复
  - 0x08 CONFIG:   配置下发
  - 0x09 METRICS:  指标上报
- Stream ID (32 bits): 流标识（客户端奇数，服务端偶数）
- Length (32 bits): Payload 长度
- Payload: 实际数据

帧头固定 12 字节，使用 MemoryMarshal.AsRef<T> 实现零拷贝读写。
```

---

## 2. 配置系统设计

### 2.1 设计原则

- **核心配置使用 TOML**：零依赖启动，单文件即可运行
- **可视化配置为可选扩展**：通过 NuGet 包或插件按需安装
- **配置热重载**：文件变更自动检测，无需重启
- **配置校验**：启动时严格校验，运行时宽松校验

### 2.2 TOML 核心配置结构

#### 服务端配置 (`tunnel-server.toml`)

```toml
[server]
bind_addr = "0.0.0.0"
bind_port = 7000
dashboard_addr = "0.0.0.0"
dashboard_port = 7500
dashboard_user = "admin"
dashboard_password = "admin123"
log_level = "info"
log_file = "/var/log/tunnelsharp/server.log"

[server.transport]
type = "quic"                          # "tcp" | "quic"
tls_cert = "/etc/tunnelsharp/cert.pem"
tls_key = "/etc/tunnelsharp/key.pem"

[server.transport.noise]
pattern = "Noise_XX_25519_ChaChaPoly_SHA256"
local_private_key = ""                  # 留空则自动生成

[server.auth]
method = "dual"                         # "token" | "password" | "dual"
token = "secure-token-here"
password_hash = ""                      # bcrypt hash

[server.limits]
max_connections = 10000
max_connections_per_client = 100
max_bandwidth_per_client = "100MB/s"
connection_timeout = "30s"
heartbeat_interval = "10s"
heartbeat_timeout = "90s"

[server.multi_tenancy]
enabled = false
isolation = "strict"                    # "strict" | "soft"

# 代理服务定义
[[server.services]]
name = "ssh"
type = "tcp"
bind_addr = "0.0.0.0"
bind_port = 6000
allowed_users = ["*"]

[[server.services]]
name = "web"
type = "http"
bind_addr = "0.0.0.0"
bind_port = 80
custom_domains = ["app.example.com", "api.example.com"]

[[server.services]]
name = "https-app"
type = "https"
bind_addr = "0.0.0.0"
bind_port = 443
custom_domains = ["secure.example.com"]
auto_cert = true

[[server.services]]
name = "game"
type = "udp"
bind_addr = "0.0.0.0"
bind_port = 7777
udp_optimization = "game"               # "game" | "iot" | "default"

[[server.services]]
name = "socks5"
type = "socks5"
bind_addr = "0.0.0.0"
bind_port = 1080
allowed_users = ["admin"]

[[server.services]]
name = "ws-proxy"
type = "websocket"
bind_addr = "0.0.0.0"
bind_port = 8080
path = "/ws"

# P2P 穿透配置
[server.p2p]
enabled = true
stun_servers = ["stun:stun.l.google.com:19302"]
turn_servers = [
    { url = "turn:turn.example.com:3478", username = "user", credential = "pass" }
]

# Prometheus 指标
[server.metrics]
enabled = true
bind_addr = "0.0.0.0"
bind_port = 9090
path = "/metrics"

# 请求检查器
[server.inspector]
enabled = false
max_records = 10000
capture_body = false
```

#### 客户端配置 (`tunnel-client.toml`)

```toml
[client]
log_level = "info"
log_file = "/var/log/tunnelsharp/client.log"

[client.ui]
enabled = true
bind_addr = "127.0.0.1"
bind_port = 7600

# 多服务端连接配置（支持同时连接多个服务端）
[[client.servers]]
name = "primary"                         -- 服务端别名
addr = "my-server.com"
port = 7000
priority = 1                             -- 优先级（数字越小优先级越高）
auto_connect = true                      -- 启动时自动连接
transport_type = "quic"                  -- "tcp" | "quic"
tls_insecure = false
noise_pattern = "Noise_XX_25519_ChaChaPoly_SHA256"
noise_remote_public_key = ""             -- 服务端公钥
token = "secure-token-here"
password = ""

[[client.servers]]
name = "backup"
addr = "backup-server.com"
port = 7000
priority = 2
auto_connect = true
transport_type = "tcp"
tls_insecure = false
noise_pattern = "Noise_XX_25519_ChaChaPoly_SHA256"
noise_remote_public_key = ""
token = "backup-token"
password = ""

[[client.servers]]
name = "local-relay"
addr = "192.168.1.100"
port = 7000
priority = 0                             -- 局域网优先级最高
auto_connect = false                     -- 手动连接
transport_type = "quic"
tls_insecure = true
token = "local-token"

# 连接管理策略
[client.connection_policy]
reconnect_enabled = true                 -- 启用自动重连
reconnect_initial_delay = "1s"           -- 初始重连延迟
reconnect_max_delay = "60s"              -- 最大重连延迟
reconnect_max_attempts = 0               -- 最大重连次数（0=无限）
reconnect_jitter = true                  -- 启用抖动避免雷群效应
failover_enabled = true                  -- 启用故障转移
failover_threshold = 3                   -- 连续失败次数触发转移
health_check_interval = "10s"            -- 健康检查间隔
health_check_timeout = "5s"              -- 健康检查超时
alert_on_disconnect = true               -- 断连时告警
alert_on_health_degrade = true           -- 健康恶化时告警

[client.p2p]
enabled = true
stun_servers = ["stun:stun.l.google.com:19302"]
prefer_direct = true                     -- 优先 P2P 直连

# 代理服务定义（绑定到指定服务端）
[[client.services]]
name = "ssh"
type = "tcp"
server = "primary"                       -- 绑定到指定服务端（留空则使用当前活跃服务端）
local_addr = "127.0.0.1"
local_port = 22

[[client.services]]
name = "web"
type = "http"
server = "primary"
local_addr = "127.0.0.1"
local_port = 8080

[[client.services]]
name = "https-app"
type = "https"
server = "primary"
local_addr = "127.0.0.1"
local_port = 8443

[[client.services]]
name = "game"
type = "udp"
server = "primary"
local_addr = "127.0.0.1"
local_port = 7777

[[client.services]]
name = "socks5"
type = "socks5"
server = "backup"                        -- SOCKS5 走备用服务端

[[client.services]]
name = "ws-proxy"
type = "websocket"
local_addr = "127.0.0.1"
local_port = 3000
```

### 2.3 配置加载架构

```
┌─────────────────────────────────────────────────┐
│                 配置加载流程                       │
│                                                  │
│  ┌──────────┐    ┌──────────┐    ┌──────────┐  │
│  │ TOML 文件 │───►│ Tomlyn   │───►│ 强类型   │  │
│  │          │    │ 解析器    │    │ Config   │  │
│  └──────────┘    └──────────┘    └────┬─────┘  │
│                                       │         │
│                                       ▼         │
│                                 ┌──────────┐    │
│                                 │ 校验器    │    │
│                                 │Validator │    │
│                                 └────┬─────┘    │
│                                      │          │
│                                      ▼          │
│                                 ┌──────────┐    │
│                                 │ 默认值    │    │
│                                 │ 填充     │    │
│                                 └────┬─────┘    │
│                                      │          │
│                                      ▼          │
│                                 ┌──────────┐    │
│                                 │ 配置实例   │    │
│                                 │ (不可变)  │    │
│                                 └──────────┘    │
│                                                  │
│  热重载: FileSystemWatcher → 重新解析 → Diff →   │
│         通知订阅者 (IObservable<ConfigChange>)    │
└─────────────────────────────────────────────────┘
```

### 2.4 可视化配置扩展模块

可视化配置模块分为 **服务端管理 UI** 和 **客户端配置 UI** 两部分，各自作为独立 NuGet 包按需安装。

#### 2.4.1 服务端管理 UI (`TunnelSharp.Management.UI`)

面向运维人员，提供服务端监控与管理功能：

```
TunnelSharp.Management.UI (可选包)
├── ConfigEditor.razor          -- 配置编辑器 (Blazor)
├── ServiceManager.razor        -- 服务管理界面
├── Dashboard.razor             -- 实时仪表盘
├── CertificateManager.razor    -- 证书管理界面
└── UserController.razor        -- 用户管理界面
```

安装方式：
```bash
dotnet add package TunnelSharp.Management.UI
```

或在 TOML 中启用：
```toml
[server.management]
enabled = true
ui_package = "TunnelSharp.Management.UI"
```

#### 2.4.2 客户端可视化配置 UI (`TunnelSharp.Client.UI`)

面向终端用户，提供直观的图形化配置与管理界面，支持系统参数、连接设置及功能选项的配置与管理：

```
TunnelSharp.Client.UI (可选包)
├── Layout/
│   ├── MainLayout.razor            -- 主布局（侧边栏导航 + 内容区）
│   └── NavMenu.razor               -- 分类导航菜单
│
├── Pages/
│   ├── SystemPage.razor            -- 系统参数（日志级别/日志路径/语言/主题）
│   ├── ConnectionPage.razor        -- 连接设置（传输协议/加密配置/超时参数）
│   ├── ServicePage.razor           -- 代理服务管理（增删改查/启用禁用）
│   ├── SecurityPage.razor          -- 安全设置（认证方式/密钥管理）
│   ├── P2PPage.razor               -- P2P 穿透配置（STUN/TURN/打洞策略）
│   ├── ServerListPage.razor        -- 多服务端管理（添加/删除/切换/优先级）
│   ├── ServerDetailPage.razor      -- 服务端详情（状态/延迟/健康/流量）
│   └── HistoryPage.razor           -- 配置变更历史（时间线/差异对比/回滚）
│
├── Components/
│   ├── ConfigValidationBadge.razor -- 实时校验状态徽章
│   ├── ServerStatusIndicator.razor -- 服务端连接状态指示器
│   ├── HealthGauge.razor           -- 健康状态仪表盘
│   ├── LatencyChart.razor          -- 延迟趋势图
│   └── ConfigDiffViewer.razor      -- 配置差异对比查看器
│
└── Services/
    ├── ConfigValidationService.cs  -- 实时配置校验（字段级/跨字段级）
    ├── ConfigHistoryService.cs     -- 变更历史记录（快照/差异/回滚）
    └── ConfigPersistenceService.cs -- 配置持久化（保存/加载/导入/导出）
```

**客户端 UI 核心功能设计：**

```
┌─────────────────────────────────────────────────────────────────┐
│                    客户端可视化配置界面                            │
│                                                                 │
│  ┌──────────────┐  ┌──────────────────────────────────────────┐│
│  │  分类导航     │  │  内容区域                                 ││
│  │              │  │                                          ││
│  │ 📊 系统参数   │  │  ┌────────────────────────────────────┐  ││
│  │ 🔗 连接设置   │  │  │  配置表单                           │  ││
│  │ 🌐 代理服务   │  │  │                                    │  ││
│  │ 🔒 安全设置   │  │  │  字段: [________] ✅/❌ 实时校验    │  ││
│  │ 📡 P2P 穿透   │  │  │  字段: [________] ✅/❌            │  ││
│  │ ─────────── │  │  │  字段: [▼ 选择 ] ✅                  │  ││
│  │ 🖥️ 服务端管理 │  │  │                                    │  ││
│  │  ├ 列表视图  │  │  └────────────────────────────────────┘  ││
│  │  └ 详情视图  │  │                                          ││
│  │ 📜 变更历史   │  │  ┌────────────────────────────────────┐  ││
│  │              │  │  │  [保存] [另存为] [导入] [导出] [重置] │  ││
│  └──────────────┘  │  └────────────────────────────────────┘  ││
│                    └──────────────────────────────────────────┘│
└─────────────────────────────────────────────────────────────────┘
```

**实时配置校验机制：**

```csharp
public sealed class ConfigValidationService
{
    private readonly List<IConfigRule> _rules;

    public ConfigValidationService()
    {
        _rules = new List<IConfigRule>
        {
            new RangeRule("bind_port", 1, 65535),
            new RequiredRule("server_addr"),
            new RegexRule("token", @"^[a-zA-Z0-9\-_]+$"),
            new CrossFieldRule("transport.type", "transport.noise.pattern",
                (t, p) => t != "quic" || !string.IsNullOrEmpty(p)),
            new CustomRule("services", ValidateServiceUniqueness)
        };
    }

    public ValidationResult ValidateField(string fieldPath, object? value)
    {
        var errors = new List<ValidationError>();
        foreach (var rule in _rules.Where(r => r.AppliesTo(fieldPath)))
        {
            if (!rule.Validate(fieldPath, value, _currentConfig))
                errors.Add(new ValidationError(fieldPath, rule.ErrorMessage));
        }
        return new ValidationResult(errors);
    }

    public ValidationResult ValidateAll(ClientConfig config)
    {
        var errors = new List<ValidationError>();
        foreach (var rule in _rules)
        {
            if (!rule.ValidateAll(config))
                errors.Add(new ValidationError(rule.FieldPath, rule.ErrorMessage));
        }
        return new ValidationResult(errors);
    }
}
```

**配置变更历史记录：**

```csharp
public sealed class ConfigHistoryService
{
    private readonly Channel<ConfigSnapshot> _snapshots;
    private readonly string _historyDir;

    public ConfigHistoryService(string historyDir)
    {
        _historyDir = historyDir;
        _snapshots = Channel.CreateBounded<ConfigSnapshot>(new BoundedChannelOptions(1000)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    public async Task RecordAsync(string action, ClientConfig before, ClientConfig after,
        string? description = null)
    {
        var snapshot = new ConfigSnapshot
        {
            Timestamp = DateTimeOffset.UtcNow,
            Action = action,
            Description = description,
            BeforeHash = ComputeHash(before),
            AfterHash = ComputeHash(after),
            Diff = ComputeDiff(before, after),
            Before = Serialize(before),
            After = Serialize(after)
        };

        var path = Path.Combine(_historyDir, $"{snapshot.Timestamp:yyyyMMdd_HHmmss}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(snapshot));

        await _snapshots.Writer.WriteAsync(snapshot);
    }

    public async Task<List<ConfigSnapshot>> GetHistoryAsync(int count = 50)
    {
        var files = Directory.GetFiles(_historyDir, "*.json")
            .OrderByDescending(f => f)
            .Take(count);

        var result = new List<ConfigSnapshot>();
        foreach (var file in files)
        {
            var json = await File.ReadAllTextAsync(file);
            result.Add(JsonSerializer.Deserialize<ConfigSnapshot>(json)!);
        }
        return result;
    }

    public async Task<ClientConfig> RollbackAsync(string snapshotId)
    {
        var path = Path.Combine(_historyDir, $"{snapshotId}.json");
        var json = await File.ReadAllTextAsync(path);
        var snapshot = JsonSerializer.Deserialize<ConfigSnapshot>(json)!;
        var config = Deserialize(snapshot.Before);
        await RecordAsync("rollback", Deserialize(snapshot.After), config,
            $"Rollback to {snapshotId}");
        return config;
    }
}
```

安装方式：
```bash
dotnet add package TunnelSharp.Client.UI
```

或在 TOML 中启用：
```toml
[client.ui]
enabled = true
ui_package = "TunnelSharp.Client.UI"
bind_addr = "127.0.0.1"
bind_port = 7600
```

### 2.5 配置热重载实现

```csharp
public sealed class ConfigReloader : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly Subject<ConfigChange> _changes = new();
    private readonly Debouncer _debouncer = new(TimeSpan.FromMilliseconds(500));

    public IObservable<ConfigChange> Changes => _changes.AsObservable();

    public ConfigReloader(string configPath)
    {
        var dir = Path.GetDirectoryName(configPath)!;
        var name = Path.GetFileName(configPath);

        _watcher = new FileSystemWatcher(dir, name)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size
        };
        _watcher.Changed += OnFileChanged;
        _watcher.EnableRaisingEvents = true;
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        _debouncer.Debounce(() =>
        {
            try
            {
                var text = File.ReadAllText(e.FullPath);
                var newConfig = Toml.ToModel<ServerConfig>(text);
                var diff = ComputeDiff(_current, newConfig);
                _changes.OnNext(diff);
                _current = newConfig;
            }
            catch (Exception ex)
            {
                _changes.OnError(ex);
            }
        });
    }
}
```

---

## 3. 关键技术选型与实现方案

### 3.1 技术选型总表

| 领域 | 选型 | 版本 | 理由 |
|------|------|------|------|
| **运行时** | .NET 9 | 9.0 | LTS，最优性能，原生 QUIC 支持 |
| **网络 I/O** | System.IO.Pipelines | 内置 | Kestrel/YARP 同源，零拷贝管道 |
| **TCP 传输** | System.Net.Sockets | 内置 | SocketAsyncEventArgs 池化模式 |
| **QUIC 传输** | System.Net.Quic | 内置 | 原生多路复用，0-RTT，无队头阻塞 |
| **加密** | Noise.NET | 1.0+ | 轻量高效，支持 XX/XK 模式 |
| **TLS** | System.Net.Security | 内置 | SslStream + TLS 1.3 |
| **HTTP 代理** | YARP | 2.2+ | 微软官方，基于 Kestrel，高性能 |
| **服务端 Web** | ASP.NET Core Minimal APIs | 内置 | 轻量，高性能 |
| **服务端前端 UI** | Blazor Server | 内置 | C# 全栈，服务端渲染，实时交互 |
| **客户端 UI** | Blazor Hybrid (MAUI) | 内置 | 跨平台原生窗口 + Web UI，单代码库 |
| **客户端 UI 备选** | Blazor WebAssembly | 内置 | 浏览器访问，零安装 |
| **MVVM 框架** | CommunityToolkit.Mvvm | 8.4+ | 消息通知、ObservableObject、RelayCommand |
| **配置** | Tomlyn | 1.0+ | 完整 TOML 1.0，强类型，高性能 |
| **内存池** | ArrayPool + ObjectPool | 内置 | 零分配缓冲区管理 |
| **高性能工具** | CommunityToolkit.HighPerformance | 8.4+ | MemoryOwner, Span2D 等 |
| **指标** | System.Diagnostics.Metrics | 内置 | .NET 官方指标 API |
| **日志** | Microsoft.Extensions.Logging | 内置 | 结构化日志，可扩展 |
| **JSON** | System.Text.Json | 内置 | Source Generator，零反射 |
| **定时任务** | PeriodicTimer | 内置 | 异步友好，取代 Timer |
| **依赖注入** | Microsoft.Extensions.DI | 内置 | 轻量 DI 容器 |

### 3.2 网络库实现方案

#### 3.2.1 TCP 传输层（基于 System.IO.Pipelines）

```csharp
public sealed class TcpTransport : ITransport
{
    private readonly Socket _socket;
    private readonly PipeReader _reader;
    private readonly PipeWriter _writer;
    private readonly Channel<Frame> _outboundFrames;

    public TcpTransport(Socket socket)
    {
        _socket = socket;
        var pipe = new Pipe(new PipeOptions(
            pool: ArrayPool<byte>.Shared,
            minimumBufferSize: 8192,
            pauseWriterThreshold: 1 << 20,
            resumeWriterThreshold: 1 << 19
        ));
        _reader = PipeReader.Create(socket);
        _writer = PipeWriter.Create(socket);
        _outboundFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
        {
            SingleWriter = true,
            SingleReader = true,
            AllowSynchronousContinuations = true
        });
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var readTask = ReadLoopAsync(ct);
        var writeTask = WriteLoopAsync(ct);
        await Task.WhenAny(readTask, writeTask);
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            ReadResult result = await _reader.ReadAsync(ct);
            ReadOnlySequence<byte> buffer = result.Buffer;

            while (TryParseFrame(ref buffer, out Frame frame))
            {
                OnFrameReceived?.Invoke(frame);
            }

            _reader.AdvanceTo(buffer.Start, buffer.End);
            if (result.IsCompleted) break;
        }
    }

    private async Task WriteLoopAsync(CancellationToken ct)
    {
        await foreach (var frame in _outboundFrames.Reader.ReadAllAsync(ct))
        {
            WriteFrame(_writer, frame);
            await _writer.FlushAsync(ct);
        }
    }

    private static bool TryParseFrame(ref ReadOnlySequence<byte> buffer, out Frame frame)
    {
        if (buffer.Length < FrameHeader.Size)
        {
            frame = default;
            return false;
        }

        var headerSpan = buffer.Slice(0, FrameHeader.Size).ToArray().AsSpan();
        ref readonly var header = ref MemoryMarshal.AsRef<FrameHeader>(headerSpan);

        if (buffer.Length < FrameHeader.Size + header.Length)
        {
            frame = default;
            return false;
        }

        var payload = buffer.Slice(FrameHeader.Size, (int)header.Length);
        frame = new Frame(header, payload);
        buffer = buffer.Slice(FrameHeader.Size + (int)header.Length);
        return true;
    }

    private static void WriteFrame(PipeWriter writer, in Frame frame)
    {
        Span<byte> span = writer.GetSpan(FrameHeader.Size + frame.Payload.Length);
        ref var header = ref MemoryMarshal.AsRef<FrameHeader>(span);
        header = frame.Header;
        frame.Payload.Span.CopyTo(span.Slice(FrameHeader.Size));
        writer.Advance(FrameHeader.Size + frame.Payload.Length);
    }
}
```

#### 3.2.2 QUIC 传输层

```csharp
public sealed class QuicTransport : ITransport
{
    private readonly QuicConnection _connection;
    private readonly ConcurrentDictionary<uint, QuicStream> _streams = new();

    public static async Task<QuicTransport> ConnectAsync(
        string host, int port, string alpn, CancellationToken ct)
    {
        var options = new QuicClientConnectionOptions
        {
            RemoteEndPoint = new DnsEndPoint(host, port),
            ApplicationProtocols = new List<SslApplicationProtocol>
            {
                new(alpn)
            },
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = ValidateServerCert
            }
        };

        var connection = await QuicConnection.ConnectAsync(options, ct);
        return new QuicTransport(connection);
    }

    public async Task<Stream> OpenStreamAsync(CancellationToken ct)
    {
        var stream = await _connection.OpenOutboundStreamAsync(
            QuicStreamType.Bidirectional, ct);
        return stream;
    }

    public async Task AcceptStreamsAsync(
        Func<Stream, Task> handler, CancellationToken ct)
    {
        await foreach (var stream in _connection.AcceptInboundStreamAsync(ct))
        {
            _ = handler(stream);
        }
    }
}
```

#### 3.2.3 UDP 代理优化（游戏/IoT 场景）

```csharp
public sealed class UdpProxy
{
    private readonly Socket _socket;
    private readonly UdpOptimizationMode _mode;

    public enum UdpOptimizationMode
    {
        Default,
        Game,
        IoT
    }

    public UdpProxy(UdpOptimizationMode mode)
    {
        _mode = mode;
        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        var socketOptions = mode switch
        {
            UdpOptimizationMode.Game => new GameSocketOptions(),
            UdpOptimizationMode.IoT => new IoTSocketOptions(),
            _ => new DefaultSocketOptions()
        };

        socketOptions.Apply(_socket);
    }

    public async Task RelayAsync(
        IPEndPoint remote, Channel<ReadOnlyMemory<byte>> inbound,
        CancellationToken ct)
    {
        var sendTask = SendLoopAsync(remote, inbound, ct);
        var recvTask = RecvLoopAsync(ct);
        await Task.WhenAny(sendTask, recvTask);
    }

    private async Task SendLoopAsync(
        IPEndPoint remote, Channel<ReadOnlyMemory<byte>> inbound,
        CancellationToken ct)
    {
        await foreach (var data in inbound.Reader.ReadAllAsync(ct))
        {
            await _socket.SendToAsync(data, SocketFlags.None, remote, ct);
        }
    }

    private async Task RecvLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(2048);
            try
            {
                var result = await _socket.ReceiveFromAsync(
                    buffer.AsMemory(), SocketFlags.None, ct);
                var data = buffer.AsMemory(0, result.ReceivedBytes);
                await OnUdpDataReceived(data, result.RemoteEndPoint, ct);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }
}

internal sealed class GameSocketOptions
{
    public void Apply(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.NoDelay, true);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.DontFragment, true);
        if (OperatingSystem.IsLinux())
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Priority, 6);
        }
        socket.ReceiveBufferSize = 64 * 1024;
        socket.SendBufferSize = 64 * 1024;
    }
}

internal sealed class IoTSocketOptions
{
    public void Apply(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.ReceiveBufferSize = 4 * 1024;
        socket.SendBufferSize = 4 * 1024;
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
    }
}
```

### 3.3 加密方案实现

#### 3.3.1 Noise Protocol 集成

```csharp
public sealed class NoiseCipher : IDisposable
{
    private readonly NoiseProtocol _protocol;
    private HandshakeState? _handshakeState;
    private Transport? _transport;

    public NoiseCipher(string pattern = "Noise_XX_25519_ChaChaPoly_SHA256")
    {
        _protocol = new NoiseProtocol(pattern);
    }

    public async Task HandshakeAsync(
        Stream stream, ReadOnlySpan<byte> staticPrivateKey,
        ReadOnlySpan<byte> remoteStaticPublicKey, bool isInitiator,
        CancellationToken ct)
    {
        _handshakeState = _protocol.CreateHandshakeState(
            isInitiator,
            staticPrivateKey,
            remoteStaticPublicKey);

        var buffer = ArrayPool<byte>.Shared.Rent(4096);
        try
        {
            if (isInitiator)
            {
                var (written, hash) = _handshakeState.WriteMessage(
                    ReadOnlySpan<byte>.Empty, buffer);
                await stream.WriteAsync(buffer.AsMemory(0, written), ct);
                await stream.FlushAsync(ct);

                var read = await stream.ReadAsync(buffer, ct);
                _handshakeState.ReadMessage(buffer.AsSpan(0, read), buffer);

                var (written2, _) = _handshakeState.WriteMessage(
                    ReadOnlySpan<byte>.Empty, buffer);
                await stream.WriteAsync(buffer.AsMemory(0, written2), ct);
            }
            else
            {
                var read = await stream.ReadAsync(buffer, ct);
                _handshakeState.ReadMessage(buffer.AsSpan(0, read), buffer);

                var (written, _) = _handshakeState.WriteMessage(
                    ReadOnlySpan<byte>.Empty, buffer);
                await stream.WriteAsync(buffer.AsMemory(0, written), ct);
                await stream.FlushAsync(ct);

                read = await stream.ReadAsync(buffer, ct);
                _handshakeState.ReadMessage(buffer.AsSpan(0, read), buffer);
            }

            _transport = _handshakeState.Split();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public int Encrypt(ReadOnlySpan<byte> plaintext, Span<byte> ciphertext)
    {
        ThrowIfNotReady();
        return _transport!.WriteMessage(plaintext, ciphertext);
    }

    public int Decrypt(ReadOnlySpan<byte> ciphertext, Span<byte> plaintext)
    {
        ThrowIfNotReady();
        return _transport!.ReadMessage(ciphertext, plaintext);
    }

    private void ThrowIfNotReady()
    {
        if (_transport == null)
            throw new InvalidOperationException("Handshake not completed");
    }
}
```

#### 3.3.2 双重认证机制

```csharp
public sealed class DualAuthService
{
    private readonly string _validToken;
    private readonly string _passwordHash;

    public DualAuthService(string token, string passwordHash)
    {
        _validToken = token;
        _passwordHash = passwordHash;
    }

    public AuthResult Authenticate(AuthRequest request)
    {
        var results = new List<(string Method, bool Success)>();

        if (!string.IsNullOrEmpty(_validToken))
        {
            bool tokenValid = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(request.Token),
                Encoding.UTF8.GetBytes(_validToken));
            results.Add(("token", tokenValid));
        }

        if (!string.IsNullOrEmpty(_passwordHash))
        {
            bool passwordValid = BCrypt.Verify(request.Password, _passwordHash);
            results.Add(("password", passwordValid));
        }

        if (results.Count == 0)
            return AuthResult.Denied("No authentication method configured");

        if (results.All(r => r.Success))
            return AuthResult.Granted(results.Select(r => r.Method).ToArray());

        return AuthResult.Denied($"Failed: {string.Join(", ", results.Where(r => !r.Success).Select(r => r.Method))}");
    }
}
```

### 3.4 NAT 穿透实现方案

#### 3.4.1 STUN 客户端

```csharp
public sealed class StunClient
{
    private readonly IPEndPoint _stunServer;

    public StunClient(IPEndPoint stunServer) => _stunServer = stunServer;

    public async Task<NatInfo> DetectNatTypeAsync(CancellationToken ct)
    {
        var localEp = new IPEndPoint(IPAddress.Any, 0);
        using var udp = new UdpClient(localEp);

        var mapping1 = await GetMappingAsync(udp, _stunServer, ct);
        var mapping2 = await GetMappingAsync(udp, _stunServer, ct);

        var natType = DetermineNatType(mapping1, mapping2);
        return new NatInfo(natType, mapping1.Address, mapping1.Port);
    }

    private async Task<IPEndPoint> GetMappingAsync(
        UdpClient udp, IPEndPoint server, CancellationToken ct)
    {
        var request = BuildBindingRequest();
        await udp.SendAsync(request, request.Length, server, ct);

        var result = await udp.ReceiveAsync(ct);
        return ParseBindingResponse(result.Buffer);
    }

    private static NatType DetermineNatType(IPEndPoint m1, IPEndPoint m2)
    {
        if (m1.Equals(m2))
            return NatType.Cone;
        return NatType.Symmetric;
    }
}
```

#### 3.4.2 ICE 代理

```csharp
public sealed class IceAgent
{
    private readonly StunClient _stunClient;
    private readonly TurnClient? _turnClient;
    private readonly List<IceCandidate> _localCandidates = new();

    public async Task<IceResult> NegotiateAsync(
        IceConfig config, CancellationToken ct)
    {
        _localCandidates.Clear();

        _localCandidates.AddRange(CollectHostCandidates());
        _localCandidates.AddRange(await CollectServerReflexiveCandidates(ct));
        if (_turnClient != null)
            _localCandidates.AddRange(await CollectRelayCandidates(ct));

        var remoteCandidates = await ExchangeCandidatesAsync(ct);

        return await PerformConnectivityCheck(
            _localCandidates, remoteCandidates, ct);
    }

    private async Task<IceResult> PerformConnectivityCheck(
        List<IceCandidate> local, List<IceCandidate> remote,
        CancellationToken ct)
    {
        var pairs = GenerateCandidatePairs(local, remote)
            .OrderByDescending(p => p.Priority)
            .ToList();

        foreach (var pair in pairs)
        {
            try
            {
                var conn = await TryConnectAsync(pair, ct);
                if (conn != null)
                    return new IceResult(conn, pair.Local.Type, pair.Remote.Type);
            }
            catch { continue; }
        }

        if (_turnClient != null)
        {
            var relayConn = await _turnClient.AllocateRelayAsync(ct);
            return new IceResult(relayConn, CandidateType.Relay, CandidateType.Relay);
        }

        return IceResult.Failed;
    }
}
```

#### 3.4.3 P2P 打洞

```csharp
public sealed class HolePuncher
{
    public async Task<UdpClient?> PunchAsync(
        IPEndPoint peerEndpoint, NatInfo localNat, NatInfo remoteNat,
        CancellationToken ct)
    {
        var udp = new UdpClient(0);

        var canPunch = localNat.Type switch
        {
            NatType.Cone => true,
            NatType.Symmetric when remoteNat.Type == NatType.Cone => TryPortPrediction(),
            NatType.Symmetric => false,
            _ => false
        };

        if (!canPunch) return null;

        var punchData = Encoding.UTF8.GetBytes("PUNCH");
        for (int i = 0; i < 50; i++)
        {
            await udp.SendAsync(punchData, punchData.Length, peerEndpoint, ct);
        }

        udp.Client.ReceiveTimeout = 3000;
        try
        {
            var result = await udp.ReceiveAsync(ct);
            if (result.RemoteEndPoint.Equals(peerEndpoint))
            {
                StartKeepAlive(udp, peerEndpoint);
                return udp;
            }
        }
        catch (SocketException) { }

        udp.Dispose();
        return null;
    }

    private void StartKeepAlive(UdpClient udp, IPEndPoint peer)
    {
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            var keepalive = Encoding.UTF8.GetBytes("KEEPALIVE");
            while (await timer.WaitForNextTickAsync())
            {
                try { await udp.SendAsync(keepalive, keepalive.Length, peer); }
                catch { break; }
            }
        });
    }
}
```

### 3.5 HTTP/HTTPS 代理实现（基于 YARP）

```csharp
public sealed class HttpProxyService
{
    private readonly WebApplication _app;
    private readonly ProxyConfigProvider _configProvider;

    public HttpProxyService(HttpProxyOptions options)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddReverseProxy();

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Any, options.BindPort, listen =>
            {
                listen.UseHttps(https =>
                {
                    https.ServerCertificate = options.Certificate;
                    https.Protocols = HttpProtocols.Http1AndHttp2AndHttp3;
                });
            });
        });

        _app = builder.Build();
        _app.MapReverseProxy(pipeline =>
        {
            pipeline.Use(async (context, next) =>
            {
                var host = context.Request.Host.Host;
                var route = options.ResolveRoute(host);
                if (route != null)
                {
                    context.Items["TunnelRoute"] = route;
                }
                await next();
            });
        });
    }

    public Task StartAsync(CancellationToken ct) => _app.RunAsync(ct);
    public Task StopAsync(CancellationToken ct) => _app.StopAsync(ct);
}
```

### 3.6 SOCKS5 代理实现

```csharp
public sealed class Socks5Proxy
{
    public async Task HandleAsync(Stream clientStream, CancellationToken ct)
    {
        var authMethod = await NegotiateAuthAsync(clientStream, ct);
        var request = await ReadRequestAsync(clientStream, ct);

        switch (request.Command)
        {
            case Socks5Command.Connect:
                await HandleConnectAsync(clientStream, request, ct);
                break;
            case Socks5Command.UdpAssociate:
                await HandleUdpAssociateAsync(clientStream, request, ct);
                break;
        }
    }

    private async Task HandleConnectAsync(
        Stream client, Socks5Request request, CancellationToken ct)
    {
        var remote = new TcpClient();
        await remote.ConnectAsync(request.Host, request.Port, ct);

        await SendReplyAsync(client, Socks5Reply.Success, ct);

        var remoteStream = remote.GetStream();
        var t1 = RelayAsync(client, remoteStream, ct);
        var t2 = RelayAsync(remoteStream, client, ct);
        await Task.WhenAny(t1, t2);
    }

    private static async Task RelayAsync(
        Stream from, Stream to, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                int read = await from.ReadAsync(buffer, ct);
                if (read == 0) break;
                await to.WriteAsync(buffer.AsMemory(0, read), ct);
                await to.FlushAsync(ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
```

### 3.7 自动 HTTPS 证书管理

```csharp
public sealed class CertificateManager
{
    private readonly Dictionary<string, X509Certificate2> _certs = new();
    private readonly AcmeClient? _acmeClient;

    public async Task<X509Certificate2> GetOrCreateCertAsync(
        string domain, CancellationToken ct)
    {
        if (_certs.TryGetValue(domain, out var cert) && cert.NotAfter > DateTime.UtcNow.AddDays(30))
            return cert;

        var newCert = await _acmeClient!.IssueCertificateAsync(domain, ct);
        _certs[domain] = newCert;
        return newCert;
    }

    public void StartAutoRenewal(CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
            while (await timer.WaitForNextTickAsync(ct))
            {
                foreach (var (domain, cert) in _certs)
                {
                    if (cert.NotAfter < DateTime.UtcNow.AddDays(14))
                    {
                        var newCert = await _acmeClient!.IssueCertificateAsync(domain, ct);
                        _certs[domain] = newCert;
                        OnCertificateRenewed?.Invoke(domain, newCert);
                    }
                }
            }
        }, ct);
    }

    public event Action<string, X509Certificate2>? OnCertificateRenewed;
}
```

### 3.8 多服务端连接管理

#### 3.8.1 连接状态机

每个服务端连接维护独立的状态机，确保连接生命周期可预测：

```
                    ┌─────────────┐
                    │ Disconnected│
                    └──────┬──────┘
                           │ Connect()
                           ▼
                    ┌─────────────┐
              ┌────►│ Connecting  │◄────┐
              │     └──────┬──────┘     │
              │            │ 成功        │ 重连
              │            ▼            │
              │     ┌─────────────┐     │
              │     │  Connected  │─────┤
              │     └──────┬──────┘     │
              │            │ 断开        │
              │            ▼            │
              │     ┌──────────────┐    │
              │     │ Reconnecting │────┘
              │     └──────┬───────┘
              │            │ 超过最大重试
              │            ▼
              │     ┌─────────────┐
              └─────│   Failed    │
                    └─────────────┘
```

```csharp
public sealed class ServerConnectionState
{
    public enum State
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting,
        Failed
    }

    private State _current = State.Disconnected;
    private readonly object _lock = new();

    public State Current
    {
        get => _current;
        set
        {
            lock (_lock)
            {
                if (!IsValidTransition(_current, value))
                    throw new InvalidOperationException(
                        $"Invalid transition: {_current} → {value}");
                var old = _current;
                _current = value;
                OnStateChanged?.Invoke(old, value);
            }
        }
    }

    public event Action<State, State>? OnStateChanged;

    private static bool IsValidTransition(State from, State to)
    {
        return from switch
        {
            State.Disconnected => to == State.Connecting,
            State.Connecting => to == State.Connected || to == State.Failed,
            State.Connected => to == State.Reconnecting || to == State.Disconnected,
            State.Reconnecting => to == State.Connected || to == State.Failed
                || to == State.Disconnected,
            State.Failed => to == State.Connecting || to == State.Disconnected,
            _ => false
        };
    }
}
```

#### 3.8.2 多服务端连接管理器

```csharp
public sealed class ServerConnectionManager
{
    private readonly ConcurrentDictionary<string, ManagedServer> _servers = new();
    private readonly ConnectionPolicy _policy;
    private readonly EventBus _eventBus;

    public async Task AddServerAsync(ServerEndpoint endpoint, CancellationToken ct)
    {
        var managed = new ManagedServer(endpoint);
        if (_servers.TryAdd(endpoint.Name, managed))
        {
            if (endpoint.AutoConnect)
            {
                await ConnectAsync(endpoint.Name, ct);
            }
        }
    }

    public async Task RemoveServerAsync(string name, CancellationToken ct)
    {
        if (_servers.TryRemove(name, out var managed))
        {
            await managed.DisconnectAsync(ct);
        }
    }

    public async Task ConnectAsync(string name, CancellationToken ct)
    {
        if (!_servers.TryGetValue(name, out var managed))
            throw new ArgumentException($"Server '{name}' not found");

        managed.State.Current = ServerConnectionState.State.Connecting;
        try
        {
            await managed.ConnectAsync(ct);
            managed.State.Current = ServerConnectionState.State.Connected;
            managed.ResetFailureCount();
            _eventBus.PublishAsync(new ServerConnectedEvent(name));
        }
        catch
        {
            managed.State.Current = ServerConnectionState.State.Failed;
            managed.IncrementFailureCount();
            _eventBus.PublishAsync(new ServerConnectionFailedEvent(name));

            if (_policy.FailoverEnabled && managed.FailureCount >= _policy.FailoverThreshold)
            {
                await TryFailoverAsync(name, ct);
            }
        }
    }

    public async Task DisconnectAsync(string name, CancellationToken ct)
    {
        if (_servers.TryGetValue(name, out var managed))
        {
            await managed.DisconnectAsync(ct);
            managed.State.Current = ServerConnectionState.State.Disconnected;
        }
    }

    public ManagedServer? GetActiveServer(string? preferredName = null)
    {
        if (preferredName != null && _servers.TryGetValue(preferredName, out var preferred)
            && preferred.State.Current == ServerConnectionState.State.Connected)
        {
            return preferred;
        }

        return _servers.Values
            .Where(s => s.State.Current == ServerConnectionState.State.Connected)
            .OrderBy(s => s.Endpoint.Priority)
            .ThenBy(s => s.Health.LatencyMs)
            .FirstOrDefault();
    }

    public IReadOnlyList<ServerStatus> GetAllStatuses()
    {
        return _servers.Values.Select(s => new ServerStatus
        {
            Name = s.Endpoint.Name,
            Address = s.Endpoint.Addr,
            Port = s.Endpoint.Port,
            State = s.State.Current,
            Priority = s.Endpoint.Priority,
            LatencyMs = s.Health.LatencyMs,
            PacketLoss = s.Health.PacketLoss,
            ActiveConnections = s.ActiveStreamCount,
            Uptime = s.ConnectedSince != null ? DateTime.UtcNow - s.ConnectedSince : null
        }).ToList().AsReadOnly();
    }

    private async Task TryFailoverAsync(string failedServer, CancellationToken ct)
    {
        var candidates = _servers.Values
            .Where(s => s.Endpoint.Name != failedServer)
            .Where(s => s.State.Current == ServerConnectionState.State.Disconnected
                || s.State.Current == ServerConnectionState.State.Failed)
            .OrderBy(s => s.Endpoint.Priority)
            .ToList();

        foreach (var candidate in candidates)
        {
            try
            {
                await ConnectAsync(candidate.Endpoint.Name, ct);
                _eventBus.PublishAsync(new ServerFailoverEvent(failedServer, candidate.Endpoint.Name));
                return;
            }
            catch { continue; }
        }
    }
}
```

#### 3.8.3 自动重连策略

```csharp
public sealed class ReconnectPolicy
{
    private readonly ConnectionPolicy _config;
    private readonly Random _jitter = new();

    public TimeSpan GetDelay(int attemptNumber)
    {
        if (!_config.ReconnectEnabled)
            return Timeout.InfiniteTimeSpan;

        if (_config.ReconnectMaxAttempts > 0 && attemptNumber > _config.ReconnectMaxAttempts)
            return Timeout.InfiniteTimeSpan;

        var baseDelay = _config.ReconnectInitialDelay.TotalMilliseconds
            * Math.Pow(2, attemptNumber - 1);

        var cappedDelay = Math.Min(baseDelay, _config.ReconnectMaxDelay.TotalMilliseconds);

        if (_config.ReconnectJitter)
        {
            cappedDelay *= 0.5 + _jitter.NextDouble() * 0.5;
        }

        return TimeSpan.FromMilliseconds(cappedDelay);
    }
}

public sealed class ReconnectWorker
{
    private readonly ServerConnectionManager _manager;
    private readonly ReconnectPolicy _policy;
    private readonly string _serverName;

    public async Task RunAsync(CancellationToken ct)
    {
        int attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            var delay = _policy.GetDelay(++attempt);
            if (delay == Timeout.InfiniteTimeSpan) break;

            await Task.Delay(delay, ct);

            try
            {
                await _manager.ConnectAsync(_serverName, ct);
                attempt = 0;
                return;
            }
            catch
            {
                continue;
            }
        }
    }
}
```

#### 3.8.4 服务端健康监控

```csharp
public sealed class ServerHealthMonitor
{
    private readonly string _serverName;
    private readonly ServerConnectionManager _manager;
    private readonly ConnectionPolicy _policy;

    private readonly CircularBuffer<double> _latencyHistory = new(100);
    private readonly CircularBuffer<bool> _pingResults = new(50);

    public ServerHealth Health { get; } = new();

    public async Task MonitorAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_policy.HealthCheckInterval);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var pingResult = await _manager.PingAsync(_serverName, _policy.HealthCheckTimeout, ct);
                sw.Stop();

                _latencyHistory.Add(sw.Elapsed.TotalMilliseconds);
                _pingResults.Add(pingResult.Success);

                UpdateHealth();
            }
            catch
            {
                _pingResults.Add(false);
                UpdateHealth();
            }
        }
    }

    private void UpdateHealth()
    {
        Health.LatencyMs = _latencyHistory.Count > 0
            ? _latencyHistory.Average() : double.PositiveInfinity;
        Health.PacketLoss = _pingResults.Count > 0
            ? 1.0 - _pingResults.Count(b => b) / (double)_pingResults.Count : 1.0;
        Health.Status = DetermineHealthStatus(Health.LatencyMs, Health.PacketLoss);
    }

    private HealthStatus DetermineHealthStatus(double latency, double packetLoss)
    {
        if (packetLoss > 0.5) return HealthStatus.Critical;
        if (packetLoss > 0.2 || latency > 500) return HealthStatus.Degraded;
        if (packetLoss > 0.05 || latency > 200) return HealthStatus.Warning;
        return HealthStatus.Healthy;
    }
}

public sealed class ServerHealth
{
    public double LatencyMs { get; set; } = double.PositiveInfinity;
    public double PacketLoss { get; set; } = 1.0;
    public HealthStatus Status { get; set; } = HealthStatus.Unknown;
}

public enum HealthStatus
{
    Unknown,
    Healthy,
    Warning,
    Degraded,
    Critical
}
```

#### 3.8.5 异常告警服务

```csharp
public sealed class AlertService
{
    private readonly EventBus _eventBus;
    private readonly Channel<Alert> _alertChannel;

    public IObservable<Alert> Alerts => _alertSubject.AsObservable();
    private readonly Subject<Alert> _alertSubject = new();

    public AlertService(EventBus eventBus, ConnectionPolicy policy)
    {
        _eventBus = eventBus;
        _alertChannel = Channel.CreateBounded<Alert>(new BoundedChannelOptions(1000)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        _eventBus.Subscribe<ServerConnectionFailedEvent>(OnConnectionFailed);
        _eventBus.Subscribe<ServerFailoverEvent>(OnFailover);

        if (policy.AlertOnDisconnect)
            _eventBus.Subscribe<ServerDisconnectedEvent>(OnDisconnected);
        if (policy.AlertOnHealthDegrade)
            _eventBus.Subscribe<ServerHealthChangedEvent>(OnHealthChanged);
    }

    private ValueTask OnConnectionFailed(ServerConnectionFailedEvent evt, CancellationToken ct)
    {
        var alert = new Alert
        {
            Timestamp = DateTimeOffset.UtcNow,
            Level = AlertLevel.Error,
            ServerName = evt.ServerName,
            Message = $"Server '{evt.ServerName}' connection failed",
            Category = AlertCategory.Connection
        };
        _alertSubject.OnNext(alert);
        return ValueTask.CompletedTask;
    }

    private ValueTask OnHealthChanged(ServerHealthChangedEvent evt, CancellationToken ct)
    {
        if (evt.NewStatus >= HealthStatus.Degraded)
        {
            var alert = new Alert
            {
                Timestamp = DateTimeOffset.UtcNow,
                Level = evt.NewStatus == HealthStatus.Critical ? AlertLevel.Critical : AlertLevel.Warning,
                ServerName = evt.ServerName,
                Message = $"Server '{evt.ServerName}' health degraded: {evt.NewStatus}",
                Category = AlertCategory.Health
            };
            _alertSubject.OnNext(alert);
        }
        return ValueTask.CompletedTask;
    }
}
```

#### 3.8.6 服务端优先级策略

```csharp
public abstract class ServerPriorityStrategy
{
    public abstract ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected);

    public sealed class ManualStrategy : ServerPriorityStrategy
    {
        public override ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected)
        {
            return connected.OrderBy(s => s.Endpoint.Priority).FirstOrDefault();
        }
    }

    public sealed class LatencyStrategy : ServerPriorityStrategy
    {
        public override ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected)
        {
            return connected
                .Where(s => s.Health.Status <= HealthStatus.Warning)
                .OrderBy(s => s.Health.LatencyMs)
                .FirstOrDefault();
        }
    }

    public sealed class LoadBalancedStrategy : ServerPriorityStrategy
    {
        private int _roundRobinIndex;

        public override ManagedServer? SelectBest(IReadOnlyList<ManagedServer> connected)
        {
            if (connected.Count == 0) return null;
            var healthy = connected.Where(s => s.Health.Status <= HealthStatus.Warning).ToList();
            if (healthy.Count == 0) return null;
            return healthy[Interlocked.Increment(ref _roundRobinIndex) % healthy.Count];
        }
    }
}
```

---

## 4. 性能优化策略

### 4.1 C# 零拷贝技术应用

#### 4.1.1 帧头零拷贝解析

```csharp
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct FrameHeader
{
    public byte Version;
    public byte Flags;
    public CommandType Command;
    public uint StreamId;
    public uint Length;

    public const int Size = 12;

    public static ref readonly FrameHeader Parse(ReadOnlySpan<byte> span)
    {
        return ref MemoryMarshal.AsRef<FrameHeader>(span);
    }

    public void WriteTo(Span<byte> span)
    {
        ref var dst = ref MemoryMarshal.AsRef<FrameHeader>(span);
        dst = this;
    }
}
```

#### 4.1.2 Pipeline 零拷贝数据转发

```csharp
public sealed class ZeroCopyRelay
{
    public static async Task RelayAsync(
        PipeReader source, PipeWriter sink, CancellationToken ct)
    {
        while (true)
        {
            ReadResult result = await source.ReadAsync(ct);
            ReadOnlySequence<byte> buffer = result.Buffer;

            if (buffer.IsEmpty && result.IsCompleted)
                break;

            foreach (var segment in buffer)
            {
                var span = sink.GetSpan(segment.Length);
                segment.Span.CopyTo(span);
                sink.Advance(segment.Length);
            }

            await sink.FlushAsync(ct);
            source.AdvanceTo(buffer.End);
        }

        await sink.CompleteAsync();
        await source.CompleteAsync();
    }
}
```

#### 4.1.3 加密层零拷贝

```csharp
public sealed class ZeroCopyEncryptor
{
    private readonly NoiseCipher _cipher;

    public void EncryptAndWrite(PipeWriter writer, ReadOnlySpan<byte> plaintext)
    {
        int overhead = 16;
        int needed = plaintext.Length + overhead;
        Span<byte> span = writer.GetSpan(needed);

        int written = _cipher.Encrypt(plaintext, span);
        writer.Advance(written);
    }

    public int DecryptInPlace(Span<byte> buffer)
    {
        return _cipher.Decrypt(buffer, buffer);
    }
}
```

### 4.2 内存管理策略

#### 4.2.1 统一缓冲区池

```csharp
public sealed class BufferPool
{
    private readonly ArrayPool<byte> _smallPool;
    private readonly ArrayPool<byte> _mediumPool;
    private readonly ArrayPool<byte> _largePool;

    public BufferPool()
    {
        _smallPool = ArrayPool<byte>.Create(4096, 5000);
        _mediumPool = ArrayPool<byte>.Create(65536, 1000);
        _largePool = ArrayPool<byte>.Create(1 << 20, 100);
    }

    public RentedBuffer Rent(int size) => size switch
    {
        <= 4096 => new RentedBuffer(_smallPool.Rent(size), _smallPool, size),
        <= 65536 => new RentedBuffer(_mediumPool.Rent(size), _mediumPool, size),
        _ => new RentedBuffer(_largePool.Rent(size), _largePool, size)
    };
}

public readonly struct RentedBuffer : IDisposable
{
    private readonly byte[] _array;
    private readonly ArrayPool<byte> _pool;
    private readonly int _length;

    public Memory<byte> Memory => _array.AsMemory(0, _length);
    public Span<byte> Span => _array.AsSpan(0, _length);

    public void Dispose()
    {
        _pool.Return(_array, true);
    }
}
```

#### 4.2.2 连接对象池

```csharp
public sealed class ConnectionObjectPool
{
    private readonly ConcurrentObjectPool<MultiplexedStream> _streamPool;
    private readonly ConcurrentObjectPool<SocketAsyncEventArgs> _socketArgsPool;

    public MultiplexedStream RentStream() => _streamPool.Get();
    public void ReturnStream(MultiplexedStream stream) => _streamPool.Return(stream);
}
```

### 4.3 GC 优化策略

```
GC 优化策略总览:
├── 减少分配
│   ├── ArrayPool<byte> 替代 new byte[]
│   ├── ObjectPool<T> 复用大对象
│   ├── stackalloc 替代小数组
│   ├── Span<T> 替代 string 操作
│   └── string.Create 替代字符串拼接
│
├── 减少拷贝
│   ├── MemoryMarshal.AsRef<T> 结构体零拷贝
│   ├── ReadOnlySequence<T> 跨段零拷贝
│   ├── IBufferWriter<T> 零拷贝写入
│   └── CollectionsMarshal.AsSpan 集合零拷贝
│
├── 减少装箱
│   ├── 泛型替代 object
│   ├── ValueTask 替代 Task（热路径）
│   └── 结构体替代类（小对象）
│
└── GC 模式
    ├── ServerGC: 服务端默认，低暂停
    ├── ConcurrentGC: 并发标记清除
    └── 可选 Regions: .NET 9 新特性
```

### 4.4 性能目标与验证方法

| 指标 | 目标 | 验证方法 |
|------|------|---------|
| P50 延迟 | < 0.1ms | BenchmarkDotNet 微基准测试 |
| P99 延迟 | < 1ms | 压测工具 (wrk/ab) |
| 单连接内存 | < 50KB | dotnet-counters 监控 |
| 并发连接数 | > 50,000 | 逐步加压测试 |
| 吞吐量 | > 10 Gbps | iperf3 测试 |
| GC 暂停 | < 0.5ms | dotnet-trace 分析 |
| 配置热重载 | < 100ms | 计时器测量 |
| 零拷贝帧解析 | 0 字节分配 | BenchmarkDotNet 验证 |

### 4.5 BenchmarkDotNet 基准测试框架

```csharp
[MemoryDiagnoser]
[RankColumn]
public class FrameParsingBenchmark
{
    private byte[] _frameData = null!;

    [GlobalSetup]
    public void Setup()
    {
        _frameData = new byte[FrameHeader.Size + 1024];
        var header = new FrameHeader
        {
            Version = 1,
            Flags = 0x01,
            Command = CommandType.Data,
            StreamId = 42,
            Length = 1024
        };
        header.WriteTo(_frameData);
        Random.Shared.NextBytes(_frameData.AsSpan(FrameHeader.Size));
    }

    [Benchmark(Baseline = true)]
    public FrameHeader ParseWithMemoryMarshal()
    {
        return FrameHeader.Parse(_frameData);
    }

    [Benchmark]
    public FrameHeader ParseWithBinaryReader()
    {
        using var ms = new MemoryStream(_frameData);
        using var reader = new BinaryReader(ms);
        return new FrameHeader
        {
            Version = reader.ReadByte(),
            Flags = reader.ReadByte(),
            Command = (CommandType)reader.ReadByte(),
            StreamId = reader.ReadUInt32(),
            Length = reader.ReadUInt32()
        };
    }
}
```

---

## 5. 模块化设计方案

### 5.1 解决方案结构

```
TunnelSharp.sln
│
├── src/
│   ├── TunnelSharp.Shared/                  -- 共享库
│   │   ├── TunnelSharp.Shared.csproj
│   │   ├── Protocol/                        -- 协议定义
│   │   ├── Crypto/                          -- 加密模块
│   │   ├── Config/                          -- 配置模块
│   │   ├── Memory/                          -- 内存管理
│   │   ├── Observability/                   -- 可观测性
│   │   └── Extensions/                      -- 扩展方法
│   │
│   ├── TunnelSharp.Server/                  -- 服务端
│   │   ├── TunnelSharp.Server.csproj
│   │   ├── Core/
│   │   ├── Control/
│   │   ├── Proxy/
│   │   ├── Relay/
│   │   ├── Management/
│   │   ├── Metrics/
│   │   └── MultiTenancy/
│   │
│   ├── TunnelSharp.Client/                  -- 客户端
│   │   ├── TunnelSharp.Client.csproj
│   │   ├── Core/
│   │   ├── Control/
│   │   ├── ServerManagement/                -- 多服务端连接管理
│   │   ├── Proxy/
│   │   ├── P2P/
│   │   ├── Transport/
│   │   ├── UI/                              -- 客户端可视化配置界面
│   │   └── Plugin/
│   │
│   ├── TunnelSharp.Management.UI/           -- 服务端 Web 管理 UI（可选）
│   │   ├── TunnelSharp.Management.UI.csproj
│   │   └── Components/
│   │
│   ├── TunnelSharp.Client.UI/               -- 客户端可视化配置 UI（可选）
│   │   ├── TunnelSharp.Client.UI.csproj
│   │   ├── Layout/
│   │   ├── Pages/
│   │   ├── Components/
│   │   └── Services/
│   │
│   └── TunnelSharp.Cli/                     -- 命令行入口
│       └── TunnelSharp.Cli.csproj
│
├── tests/
│   ├── TunnelSharp.Shared.Tests/
│   ├── TunnelSharp.Server.Tests/
│   ├── TunnelSharp.Client.Tests/
│   ├── TunnelSharp.Client.UI.Tests/
│   └── TunnelSharp.Benchmarks/
│
├── plugins/
│   └── TunnelSharp.Plugin.Sample/
│
├── docker/
│   ├── Dockerfile.server
│   ├── Dockerfile.client
│   └── docker-compose.yml
│
├── k8s/
│   ├── server-deployment.yaml
│   ├── server-service.yaml
│   └── client-daemonset.yaml
│
├── config/
│   ├── tunnel-server.toml
│   └── tunnel-client.toml
│
├── TunnelSharp.sln
└── Directory.Build.props
```

### 5.2 项目依赖关系

```
TunnelSharp.Cli
    ├── TunnelSharp.Server
    │       ├── TunnelSharp.Shared
    │       ├── Yarp.ReverseProxy
    │       └── ASP.NET Core
    │
    └── TunnelSharp.Client
            ├── TunnelSharp.Shared
            └── Noise.NET

TunnelSharp.Management.UI (可选)
    ├── TunnelSharp.Server
    └── Blazor Server

TunnelSharp.Client.UI (可选)
    ├── TunnelSharp.Client
    ├── CommunityToolkit.Mvvm
    └── Blazor Hybrid (MAUI) / Blazor WebAssembly
```

### 5.3 插件系统设计

```csharp
public interface ITunnelPlugin
{
    string Name { get; }
    string Version { get; }

    Task InitializeAsync(IPluginContext context, CancellationToken ct);
    Task ShutdownAsync(CancellationToken ct);
}

public interface IPluginContext
{
    IServiceProvider Services { get; }
    IConfiguration Configuration { get; }
    IFrameInterceptor FrameInterceptor { get; }
    IMetricsCollector Metrics { get; }
    ILogger Logger { get; }
}

public interface IFrameInterceptor
{
    void OnFrameReceived(Frame frame, FrameContext context);
    void OnFrameSending(Frame frame, FrameContext context);
}

public sealed class PluginHost
{
    private readonly List<ITunnelPlugin> _plugins = new();

    public async Task LoadPluginsAsync(string pluginDir, CancellationToken ct)
    {
        foreach (var dll in Directory.GetFiles(pluginDir, "*.dll"))
        {
            var assembly = Assembly.LoadFrom(dll);
            var pluginType = assembly.GetTypes()
                .FirstOrDefault(t => typeof(ITunnelPlugin).IsAssignableFrom(t) && !t.IsAbstract);

            if (pluginType != null)
            {
                var plugin = (ITunnelPlugin)Activator.CreateInstance(pluginType)!;
                _plugins.Add(plugin);
            }
        }
    }

    public async Task InitializeAllAsync(IPluginContext context, CancellationToken ct)
    {
        foreach (var plugin in _plugins)
        {
            await plugin.InitializeAsync(context, ct);
        }
    }
}
```

### 5.4 API 接口设计

#### 5.4.1 服务端 API

```csharp
var app = WebApplication.CreateBuilder().Build();

app.MapGet("/api/v1/status", () => new
{
    version = Assembly.GetEntryAssembly()!.GetName().Version!.ToString(),
    uptime = DateTime.UtcNow - _startTime,
    connections = _sessionManager.ActiveCount,
    bandwidth = _trafficMeter.GetCurrentBandwidth()
});

app.MapGet("/api/v1/services", () => _serviceRegistry.GetAll());

app.MapPost("/api/v1/services", (ServiceConfig config) =>
{
    _serviceRegistry.Add(config);
    return Results.Created($"/api/v1/services/{config.Name}", config);
});

app.MapDelete("/api/v1/services/{name}", (string name) =>
{
    _serviceRegistry.Remove(name);
    return Results.NoContent();
});

app.MapGet("/api/v1/connections", () => _sessionManager.GetActiveConnections());

app.MapGet("/api/v1/metrics", () => _metricsCollector.GetSnapshot());

app.MapGet("/api/v1/tenants", () => _tenantManager.GetAll());

app.MapPost("/api/v1/auth/token", (AuthRequest req) =>
{
    var result = _authService.Authenticate(req);
    return result.IsGranted ? Results.Ok(new { token = result.Token }) : Results.Unauthorized();
});
```

#### 5.4.2 客户端 API（本地管理接口）

客户端通过本地 HTTP API 提供管理能力，供可视化配置 UI 和外部工具调用：

```csharp
var app = WebApplication.CreateBuilder().Build();

app.MapGet("/api/v1/status", () => new
{
    version = Assembly.GetEntryAssembly()!.GetName().Version!.ToString(),
    uptime = DateTime.UtcNow - _startTime,
    activeServer = _serverManager.GetActiveServer()?.Endpoint.Name,
    connectedServers = _serverManager.GetConnectedServerNames()
});

app.MapGet("/api/v1/servers", () => _serverManager.GetAllStatuses());

app.MapPost("/api/v1/servers", (ServerEndpoint endpoint) =>
{
    _serverManager.AddServerAsync(endpoint, default);
    return Results.Created($"/api/v1/servers/{endpoint.Name}", endpoint);
});

app.MapDelete("/api/v1/servers/{name}", (string name) =>
{
    _serverManager.RemoveServerAsync(name, default);
    return Results.NoContent();
});

app.MapPost("/api/v1/servers/{name}/connect", (string name) =>
{
    _serverManager.ConnectAsync(name, default);
    return Results.Ok(new { message = $"Connecting to {name}" });
});

app.MapPost("/api/v1/servers/{name}/disconnect", (string name) =>
{
    _serverManager.DisconnectAsync(name, default);
    return Results.Ok(new { message = $"Disconnected from {name}" });
});

app.MapGet("/api/v1/servers/{name}/health", (string name) =>
{
    var health = _serverManager.GetServerHealth(name);
    return health != null ? Results.Ok(health) : Results.NotFound();
});

app.MapGet("/api/v1/services", () => _serviceRegistry.GetAll());

app.MapPost("/api/v1/services", (ServiceConfig config) =>
{
    _serviceRegistry.Add(config);
    return Results.Created($"/api/v1/services/{config.Name}", config);
});

app.MapPut("/api/v1/services/{name}", (string name, ServiceConfig config) =>
{
    _serviceRegistry.Update(name, config);
    return Results.Ok(config);
});

app.MapDelete("/api/v1/services/{name}", (string name) =>
{
    _serviceRegistry.Remove(name);
    return Results.NoContent();
});

app.MapGet("/api/v1/config", () => _configManager.GetCurrent());

app.MapPut("/api/v1/config", (ClientConfig config) =>
{
    _configManager.Update(config);
    return Results.Ok(config);
});

app.MapPost("/api/v1/config/save", () =>
{
    _configManager.Save();
    return Results.Ok(new { message = "Configuration saved" });
});

app.MapPost("/api/v1/config/export", () =>
{
    var toml = _configManager.ExportAsToml();
    return Results.File(Encoding.UTF8.GetBytes(toml), "application/toml", "tunnel-client.toml");
});

app.MapPost("/api/v1/config/import", (IFormFile file) =>
{
    using var stream = file.OpenReadStream();
    _configManager.ImportFromStream(stream);
    return Results.Ok(new { message = "Configuration imported" });
});

app.MapGet("/api/v1/config/history", (int count = 50) =>
    _configHistory.GetHistoryAsync(count));

app.MapPost("/api/v1/config/history/{snapshotId}/rollback", (string snapshotId) =>
{
    _configHistory.RollbackAsync(snapshotId);
    return Results.Ok(new { message = $"Rolled back to {snapshotId}" });
});

app.MapGet("/api/v1/alerts", (int count = 100) => _alertService.GetRecentAlerts(count));
```

### 5.5 模块间通信机制

```
模块间通信方式:
├── 事件总线 (EventBus)
│   ├── 内部进程通信
│   ├── 发布/订阅模式
│   └── Channel<T> 实现
│
├── 接口契约 (Interface Contract)
│   ├── 模块间通过接口交互
│   ├── 依赖注入解耦
│   └── 每个模块注册自己的服务
│
└── 共享状态 (Shared State)
    ├── 不可变配置对象
    ├── Interlocked 原子操作
    └── Volatile 读写
```

```csharp
public sealed class EventBus : IDisposable
{
    private readonly Channel<IEvent> _channel = Channel.CreateUnbounded<IEvent>(new()
    {
        SingleWriter = false,
        SingleReader = true,
        AllowSynchronousContinuations = true
    });

    private readonly Dictionary<Type, List<Func<IEvent, CancellationToken, ValueTask>>> _handlers = new();

    public void Subscribe<T>(Func<T, CancellationToken, ValueTask> handler) where T : IEvent
    {
        if (!_handlers.TryGetValue(typeof(T), out var list))
        {
            list = new List<Func<IEvent, CancellationToken, ValueTask>>();
            _handlers[typeof(T)] = list;
        }
        list.Add((e, ct) => handler((T)e, ct));
    }

    public ValueTask PublishAsync<T>(T evt, CancellationToken ct = default) where T : IEvent
    {
        return _channel.Writer.WriteAsync(evt, ct);
    }

    public async Task ProcessAsync(CancellationToken ct)
    {
        await foreach (var evt in _channel.Reader.ReadAllAsync(ct))
        {
            if (_handlers.TryGetValue(evt.GetType(), out var handlers))
            {
                foreach (var handler in handlers)
                {
                    await handler(evt, ct);
                }
            }
        }
    }
}
```

---

## 6. 开发与测试计划

### 6.1 开发阶段规划

```
Phase 1: 核心基础 (4 周)
├── Week 1-2: 共享库 (Protocol, Crypto, Config, Memory)
├── Week 3: TCP 传输 + 帧级多路复用
└── Week 4: 基础 TCP 代理 (Client ↔ Server 通信)

Phase 2: 协议支持 (4 周)
├── Week 5: UDP 代理 (含游戏/IoT 优化)
├── Week 6: HTTP/HTTPS 代理 (基于 YARP)
├── Week 7: WebSocket + SOCKS5 代理
└── Week 8: 集成测试 + 协议兼容性验证

Phase 3: 安全与穿透 (4 周)
├── Week 9: Noise Protocol 加密集成
├── Week 10: Token + 密码双重认证
├── Week 11: NAT 穿透 (STUN/打洞/TURN)
└── Week 12: P2P 直连 + CGNAT 兼容

Phase 4: 多服务端管理与客户端 UI (4 周)
├── Week 13: 多服务端连接管理器 + 状态机 + 重连策略
├── Week 14: 服务端健康监控 + 异常告警 + 故障转移
├── Week 15: 客户端可视化配置 UI (Blazor Hybrid)
└── Week 16: 配置校验/历史/导入导出 + 服务端管理 UI

Phase 5: 可观测与性能 (3 周)
├── Week 17: Prometheus 指标 + HTTP 请求检查器 + 请求回放
├── Week 18: 性能优化 + 基准测试
└── Week 19: Docker/K8s 部署 + systemd 配置 + 文档
```

### 6.2 单元测试策略

```csharp
// 使用 xUnit + FluentAssertions + NSubstitute
// 每个模块独立测试，Mock 外部依赖

public class FrameParserTests
{
    [Fact]
    public void Parse_ValidHeader_ReturnsCorrectFrame()
    {
        byte[] data = CreateTestFrame(CommandType.Data, 42, 100);
        ref readonly var header = ref FrameHeader.Parse(data);

        header.Version.Should().Be(1);
        header.Command.Should().Be(CommandType.Data);
        header.StreamId.Should().Be(42);
        header.Length.Should().Be(100);
    }

    [Fact]
    public void Parse_ZeroCopy_NoHeapAllocation()
    {
        byte[] data = CreateTestFrame(CommandType.Data, 1, 50);

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        FrameHeader.Parse(data);
        long diff = GC.GetAllocatedBytesForCurrentThread() - allocated;

        diff.Should().Be(0, "zero-copy parsing should not allocate");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void Parse_InsufficientData_Throws(int length)
    {
        var data = new byte[length];
        var action = () => FrameHeader.Parse(data);
        action.Should().Throw<ArgumentException>();
    }
}
```

### 6.3 性能测试策略

```csharp
// BenchmarkDotNet 微基准测试
[MemoryDiagnoser]
[SimpleJob(RuntimeMoniker.Net90)]
public class RelayBenchmark
{
    private Pipe _sourcePipe = null!;
    private Pipe _sinkPipe = null!;

    [GlobalSetup]
    public void Setup()
    {
        _sourcePipe = new Pipe();
        _sinkPipe = new Pipe();
    }

    [Benchmark]
    public async Task Relay_8KB_Chunks()
    {
        var data = new byte[8192];
        await _sourcePipe.Writer.WriteAsync(data);
        _sourcePipe.Writer.Complete();

        await ZeroCopyRelay.RelayAsync(
            _sourcePipe.Reader, _sinkPipe.Writer, default);
    }
}

// 集成性能测试 (使用自定义压测工具)
public class LoadTest
{
    [Fact]
    public async Task CanHandle_10000_ConcurrentConnections()
    {
        var server = new TestServer();
        await server.StartAsync();

        var tasks = Enumerable.Range(0, 10000)
            .Select(i => CreateAndUseConnectionAsync(server.Endpoint));

        await Task.WhenAll(tasks);

        server.ActiveConnections.Should().Be(10000);
        server.MemoryPerConnection.Should().BeLessThan(50 * 1024);
    }
}
```

### 6.4 安全测试策略

```
安全测试矩阵:
├── 认证测试
│   ├── 无效 Token 拒绝
│   ├── 错误密码拒绝
│   ├── Token 过期处理
│   ├── 并发认证竞态条件
│   └── 暴力破解防护
│
├── 加密测试
│   ├── Noise 握手完整性
│   ├── 加密数据不可篡改
│   ├── 重放攻击防护
│   ├── 前向安全性验证
│   └── 降级攻击防护
│
├── 隔离测试
│   ├── 租户间数据隔离
│   ├── 流量不可跨租户
│   ├── 配置不可跨租户
│   └── 资源配额强制执行
│
├── 协议测试
│   ├── SOCKS5 协议合规
│   ├── HTTP 请求走私防护
│   ├── WebSocket 注入防护
│   └── 帧解析边界条件
│
└── 渗透测试
    ├── 端口扫描防护
    ├── DDoS 缓解验证
    ├── 资源耗尽测试
    └── 敏感信息泄露检查
```

### 6.5 CI/CD 流水线

```yaml
# .github/workflows/ci.yml
name: CI

on:
  push:
    branches: [main, develop]
  pull_request:
    branches: [main]

jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '9.0.x'

      - name: Restore
        run: dotnet restore

      - name: Build
        run: dotnet build --no-restore -c Release

      - name: Unit Tests
        run: dotnet test --no-build -c Release --filter "Category!=Integration"

      - name: Integration Tests
        run: dotnet test --no-build -c Release --filter "Category=Integration"

      - name: Benchmarks
        run: dotnet run -c Release --project tests/TunnelSharp.Benchmarks

      - name: Security Scan
        run: dotnet list package --vulnerable

      - name: Publish
        run: |
          dotnet publish src/TunnelSharp.Server -c Release -r linux-x64 --self-contained -o publish/server
          dotnet publish src/TunnelSharp.Client -c Release -r linux-x64 --self-contained -o publish/client
```

---

## 7. 部署方案与运维指南

### 7.1 单二进制分发

```xml
<!-- Directory.Build.props -->
<Project>
  <PropertyGroup>
    <TargetFramework>net9.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PublishSingleFile>true</PublishSingleFile>
    <PublishTrimmed>true</PublishTrimmed>
    <SelfContained>true</SelfContained>
    <EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
    <InvariantGlobalization>true</InvariantGlobalization>
    <StackTraceSupport>false</StackTraceSupport>
  </PropertyGroup>
</Project>
```

```bash
# 发布服务端
dotnet publish src/TunnelSharp.Server -c Release -r linux-x64 -o ./dist/
# 产出: TunnelSharp.Server (单文件, ~15MB)

# 发布客户端
dotnet publish src/TunnelSharp.Client -c Release -r linux-x64 -o ./dist/
# 产出: TunnelSharp.Client (单文件, ~12MB)

# 跨平台发布
dotnet publish -r win-x64   # Windows
dotnet publish -r linux-arm64  # ARM Linux
dotnet publish -r osx-x64   # macOS
```

### 7.2 Docker 部署

#### 服务端 Dockerfile

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/TunnelSharp.Server -c Release -r linux-x64 \
    --self-contained -p:PublishSingleFile=true -p:PublishTrimmed=true \
    -o /app

FROM debian:bookworm-slim
RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/TunnelSharp.Server .
COPY config/tunnel-server.toml /etc/tunnelsharp/

EXPOSE 7000 7500 80 443 1080 9090

ENTRYPOINT ["./TunnelSharp.Server", "--config", "/etc/tunnelsharp/tunnel-server.toml"]
```

#### 客户端 Dockerfile

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/TunnelSharp.Client -c Release -r linux-x64 \
    --self-contained -p:PublishSingleFile=true -p:PublishTrimmed=true \
    -o /app

FROM debian:bookworm-slim
WORKDIR /app
COPY --from=build /app/TunnelSharp.Client .
COPY config/tunnel-client.toml /etc/tunnelsharp/

ENTRYPOINT ["./TunnelSharp.Client", "--config", "/etc/tunnelsharp/tunnel-client.toml"]
```

#### docker-compose.yml

```yaml
version: "3.8"

services:
  tunnelsharp-server:
    build:
      context: .
      dockerfile: docker/Dockerfile.server
    container_name: tunnelsharp-server
    restart: unless-stopped
    network_mode: host
    volumes:
      - ./config/tunnel-server.toml:/etc/tunnelsharp/tunnel-server.toml:ro
      - cert-data:/etc/tunnelsharp/certs
      - log-data:/var/log/tunnelsharp
    environment:
      - DOTNET_gcServer=1
      - DOTNET_GCConserveMemory=9

  tunnelsharp-client:
    build:
      context: .
      dockerfile: docker/Dockerfile.client
    container_name: tunnelsharp-client
    restart: unless-stopped
    network_mode: host
    volumes:
      - ./config/tunnel-client.toml:/etc/tunnelsharp/tunnel-client.toml:ro
      - log-data:/var/log/tunnelsharp
    depends_on:
      - tunnelsharp-server

volumes:
  cert-data:
  log-data:
```

### 7.3 Kubernetes 部署

#### 服务端 Deployment

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: tunnelsharp-server
  namespace: tunnelsharp
spec:
  replicas: 2
  selector:
    matchLabels:
      app: tunnelsharp-server
  template:
    metadata:
      labels:
        app: tunnelsharp-server
      annotations:
        prometheus.io/scrape: "true"
        prometheus.io/port: "9090"
        prometheus.io/path: "/metrics"
    spec:
      containers:
        - name: server
          image: tunnelsharp/server:latest
          ports:
            - containerPort: 7000
              name: control
            - containerPort: 80
              name: http
            - containerPort: 443
              name: https
            - containerPort: 7500
              name: dashboard
            - containerPort: 9090
              name: metrics
          resources:
            requests:
              memory: "128Mi"
              cpu: "500m"
            limits:
              memory: "512Mi"
              cpu: "2000m"
          env:
            - name: DOTNET_gcServer
              value: "1"
            - name: DOTNET_GCConserveMemory
              value: "9"
          volumeMounts:
            - name: config
              mountPath: /etc/tunnelsharp
            - name: certs
              mountPath: /etc/tunnelsharp/certs
          livenessProbe:
            httpGet:
              path: /api/v1/status
              port: 7500
            initialDelaySeconds: 10
            periodSeconds: 30
          readinessProbe:
            httpGet:
              path: /api/v1/status
              port: 7500
            initialDelaySeconds: 5
            periodSeconds: 10
      volumes:
        - name: config
          configMap:
            name: tunnelsharp-server-config
        - name: certs
          secret:
            secretName: tunnelsharp-certs
---
apiVersion: v1
kind: Service
metadata:
  name: tunnelsharp-server
  namespace: tunnelsharp
spec:
  type: LoadBalancer
  ports:
    - port: 7000
      name: control
    - port: 80
      name: http
    - port: 443
      name: https
    - port: 7500
      name: dashboard
    - port: 9090
      name: metrics
  selector:
    app: tunnelsharp-server
```

#### 客户端 DaemonSet

```yaml
apiVersion: apps/v1
kind: DaemonSet
metadata:
  name: tunnelsharp-client
  namespace: tunnelsharp
spec:
  selector:
    matchLabels:
      app: tunnelsharp-client
  template:
    metadata:
      labels:
        app: tunnelsharp-client
    spec:
      hostNetwork: true
      containers:
        - name: client
          image: tunnelsharp/client:latest
          resources:
            requests:
              memory: "64Mi"
              cpu: "100m"
            limits:
              memory: "256Mi"
              cpu: "500m"
          volumeMounts:
            - name: config
              mountPath: /etc/tunnelsharp
      volumes:
        - name: config
          configMap:
            name: tunnelsharp-client-config
```

### 7.4 systemd 服务配置

#### 服务端

```ini
# /etc/systemd/system/tunnelsharp-server.service
[Unit]
Description=TunnelSharp Server
After=network.target
Wants=network-online.target

[Service]
Type=simple
User=tunnelsharp
Group=tunnelsharp
ExecStart=/usr/local/bin/TunnelSharp.Server --config /etc/tunnelsharp/tunnel-server.toml
Restart=always
RestartSec=5
LimitNOFILE=65536

Environment=DOTNET_gcServer=1
Environment=DOTNET_GCConserveMemory=9
Environment=DOTNET_ReadyToRun=1

WorkingDirectory=/var/lib/tunnelsharp

[Install]
WantedBy=multi-user.target
```

#### 客户端

```ini
# /etc/systemd/system/tunnelsharp-client.service
[Unit]
Description=TunnelSharp Client
After=network.target
Wants=network-online.target

[Service]
Type=simple
User=tunnelsharp
Group=tunnelsharp
ExecStart=/usr/local/bin/TunnelSharp.Client --config /etc/tunnelsharp/tunnel-client.toml
Restart=always
RestartSec=5
RestartPreventExitStatus=1
LimitNOFILE=65536

Environment=DOTNET_gcServer=1

WorkingDirectory=/var/lib/tunnelsharp

[Install]
WantedBy=multi-user.target
```

### 7.5 运维监控方案

```
监控架构:
┌──────────────┐     ┌──────────────┐     ┌──────────────┐
│ TunnelSharp  │────►│  Prometheus   │────►│   Grafana    │
│  /metrics    │     │   Server     │     │  Dashboard   │
└──────────────┘     └──────────────┘     └──────────────┘

关键指标:
├── 连接指标
│   ├── tunnelsharp_connections_active (当前活跃连接)
│   ├── tunnelsharp_connections_total (总连接数)
│   ├── tunnelsharp_connections_errors (连接错误数)
│   └── tunnelsharp_connections_duration (连接持续时间)
│
├── 流量指标
│   ├── tunnelsharp_bytes_sent (发送字节数)
│   ├── tunnelsharp_bytes_received (接收字节数)
│   ├── tunnelsharp_frames_sent (发送帧数)
│   └── tunnelsharp_frames_received (接收帧数)
│
├── 性能指标
│   ├── tunnelsharp_relay_latency (中继延迟)
│   ├── tunnelsharp_frame_parse_duration (帧解析耗时)
│   ├── tunnelsharp_encrypt_duration (加密耗时)
│   └── tunnelsharp_gc_pause_duration (GC 暂停时间)
│
├── P2P 指标
│   ├── tunnelsharp_p2p_direct_connections (直连数)
│   ├── tunnelsharp_p2p_relay_connections (中继数)
│   └── tunnelsharp_p2p_hole_punch_success_rate (打洞成功率)
│
├── 多服务端指标（客户端）
│   ├── tunnelsharp_server_connection_state (各服务端连接状态)
│   ├── tunnelsharp_server_latency_ms (各服务端延迟)
│   ├── tunnelsharp_server_packet_loss (各服务端丢包率)
│   ├── tunnelsharp_server_health_status (各服务端健康状态)
│   ├── tunnelsharp_server_failover_total (故障转移次数)
│   ├── tunnelsharp_server_reconnect_total (重连次数)
│   └── tunnelsharp_server_reconnect_success_rate (重连成功率)
│
└── 资源指标
    ├── tunnelsharp_memory_usage (内存使用)
    ├── tunnelsharp_buffer_pool_usage (缓冲区池使用)
    └── tunnelsharp_cpu_usage (CPU 使用)
```

### 7.6 多租户隔离机制

```csharp
public sealed class TenantIsolation
{
    private readonly ConcurrentDictionary<string, TenantContext> _tenants = new();

    public TenantContext GetOrCreate(string tenantId, ResourceQuota quota)
    {
        return _tenants.GetOrAdd(tenantId, id => new TenantContext(id, quota));
    }
}

public sealed class TenantContext
{
    public string TenantId { get; }
    public ResourceQuota Quota { get; }
    public ConcurrentBag<Session> Sessions { get; } = new();

    public bool TryAcquireConnection()
    {
        return Sessions.Count < Quota.MaxConnections;
    }

    public bool TryAcquireBandwidth(long bytesPerSecond)
    {
        return _currentBandwidth + bytesPerSecond <= Quota.MaxBandwidth;
    }

    private long _currentBandwidth;
}
```

---

## 附录

### A. NuGet 包依赖清单

```xml
<ItemGroup>
  <!-- 共享库 -->
  <PackageReference Include="Tomlyn" Version="1.0.*" />
  <PackageReference Include="Noise.NET" Version="1.0.*" />
  <PackageReference Include="CommunityToolkit.HighPerformance" Version="8.4.*" />
  <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.*" />
  <PackageReference Include="Microsoft.Extensions.ObjectPool" Version="9.0.*" />
  <PackageReference Include="Microsoft.Extensions.Logging" Version="9.0.*" />
  <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="9.0.*" />
  <PackageReference Include="Microsoft.Extensions.Configuration" Version="9.0.*" />
  <PackageReference Include="System.Text.Json" Version="9.0.*" />

  <!-- 服务端 -->
  <PackageReference Include="Yarp.ReverseProxy" Version="2.2.*" />
  <PackageReference Include="Microsoft.AspNetCore.App" Version="9.0.*" />

  <!-- 客户端 UI -->
  <PackageReference Include="Microsoft.Maui.Controls" Version="9.0.*" />
  <PackageReference Include="Microsoft.AspNetCore.Components.WebView.Maui" Version="9.0.*" />

  <!-- 测试 -->
  <PackageReference Include="xunit" Version="2.9.*" />
  <PackageReference Include="FluentAssertions" Version="7.0.*" />
  <PackageReference Include="NSubstitute" Version="5.3.*" />
  <PackageReference Include="BenchmarkDotNet" Version="0.14.*" />
  <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.*" />
</ItemGroup>
```

### B. 技术路线图

```
2026 Q2 (Phase 1): 核心基础
├── 共享协议库 + 帧解析
├── TCP 传输 + 多路复用
├── Noise 加密
└── 基础 TCP 代理

2026 Q3 (Phase 2): 协议支持
├── UDP/HTTP/HTTPS/WebSocket/SOCKS5
├── YARP 集成
└── 自动证书管理

2026 Q3 (Phase 3): 安全与穿透
├── 双重认证 + 零信任
├── NAT 穿透 + P2P
└── CGNAT 兼容

2026 Q4 (Phase 4): 多服务端管理与客户端 UI
├── 多服务端连接管理 + 状态机 + 重连
├── 健康监控 + 异常告警 + 故障转移
├── 客户端可视化配置 UI (Blazor Hybrid)
└── 配置校验/历史/导入导出

2027 Q1 (Phase 5): 可观测与性能
├── Prometheus 指标 + 请求检查/回放
├── 性能优化 + 基准测试
├── Docker/K8s 部署
├── 插件系统
└── v1.0 发布
```

### C. 关键设计决策记录

| 决策 | 选择 | 替代方案 | 理由 |
|------|------|---------|------|
| 运行时 | .NET 9 | .NET 8 | QUIC 原生支持更完善 |
| 传输协议 | QUIC 优先 + TCP 回退 | 纯 TCP | 多路复用 + 0-RTT + 无队头阻塞 |
| 加密 | Noise Protocol | TLS 1.3 | 更轻量，适合点对点，无需证书 |
| HTTP 代理 | YARP | 手写 | 微软官方，性能优异，功能完整 |
| 配置格式 | TOML | YAML/JSON | 人类可读性最佳，rathole 验证 |
| 多路复用 | 自定义帧协议 | yamux | 更紧凑，零拷贝友好 |
| 服务端 UI | Blazor Server | React/Vue | C# 全栈，服务端渲染，实时交互 |
| 客户端 UI | Blazor Hybrid (MAUI) | Electron/WPF | C# 全栈，跨平台原生窗口，单代码库 |
| 客户端 UI 备选 | Blazor WebAssembly | React SPA | 浏览器访问，零安装 |
| 内存管理 | 分级 ArrayPool | 统一池 | 不同大小缓冲区独立管理 |
| 多服务端管理 | 客户端内置 | 外部编排器 | 减少部署复杂度，单二进制包含 |
| 连接优先级 | 策略模式 | 固定算法 | 支持手动/延迟/负载均衡灵活切换 |
