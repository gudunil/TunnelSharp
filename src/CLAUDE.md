# CLAUDE.md — src/ 目录

> 上层规则参见根目录 `CLAUDE.md`，所有交流和文档使用中文。

## 项目关系

```
TunnelSharp.Shared     ← 核心库，所有项目依赖它
TunnelSharp.Server     ← 服务端逻辑，依赖 Shared
TunnelSharp.Client     ← 客户端逻辑，依赖 Shared
TunnelSharp.Cli        ← CLI 入口，依赖 Server + Client，PublishAot=true
TunnelSharp.Client.UI  ← Blazor Server 客户端管理界面，依赖 Shared
TunnelSharp.Management.UI ← Blazor Server 服务端管理界面，内嵌 TunnelServer，依赖 Shared
```

## 各项目注意事项

### TunnelSharp.Shared

最核心的库，包含协议、加密、传输、配置、内存管理、P2P、安全等全部基础设施。

- 帧协议解析（`Protocol/`）必须零分配，使用 `MemoryMarshal.AsRef<T>`
- 传输层（`Transport/`）基于 `ITransport` 接口，支持 TCP/TLS/QUIC
- 配置系统（`Config/`）使用 TOML 格式，新增配置项必须同步更新 `ConfigValidator`
- 内存管理（`Memory/`）使用 `ArrayPool`/`ObjectPool`，禁止 `new byte[]`

### TunnelSharp.Server

服务端代理实现，包含 HTTP/HTTPS/SOCKS5/UDP/WebSocket 代理和证书管理。

- 代理服务在 `Proxy/` 目录下，每种协议一个实现类
- `DataRelayer` 负责将外部 socket 桥接到 `MultiplexedStream`
- 证书管理支持 ACME 自动签发（`Certificates/`）

### TunnelSharp.Client

客户端核心，编排多服务端连接、健康监控、自动重连。

- `ClientApp` 是主编排器，启动后自动连接 `AutoConnect=true` 的服务端
- REST API 在 `Api/ClientApiService.cs`，端点前缀 `/api/v1/`

### TunnelSharp.Cli

命令行入口，使用 `System.CommandLine`。

- `tunnel server` 子命令启动服务端
- `tunnel client` 子命令启动客户端
- 已启用 `PublishAot`，注意 AOT 兼容性（避免反射、动态代码生成）

### Blazor UI 项目

`Client.UI` 和 `Management.UI` 均为 Blazor Server SSR 应用。

- 使用 `CommunityToolkit.Mvvm` 的 `ObservableObject`
- 页面组件在 `Pages/` 目录下

### TunnelSharp.Management.UI

CLI 扩展 — 内嵌 TunnelServer 的服务端管理界面。

- 启动方式：`dotnet run --project src/TunnelSharp.Management.UI -- --config config/tunnel-server.toml`
- 通过 `ServerHostService`（`IHostedService`）管理 TunnelServer 生命周期
- 服务层在 `Services/` 目录：`DashboardService`、`ConfigService`、`ClientSessionService`、`AuthService`、`ActivityLogService`
- Cookie 认证，凭据来自 TOML 配置的 `DashboardUser`/`DashboardPassword`
- Kestrel 监听 `DashboardPort`（HTTP UI），TunnelServer 监听 `BindPort`（TCP 隧道）
