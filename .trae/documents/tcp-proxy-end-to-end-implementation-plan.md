# TCP代理端到端打通实施计划

## 问题诊断

### 当前状态
- ✅ 客户端控制连接、认证、心跳已实现
- ✅ 帧协议、多路复用器、传输层已实现
- ✅ 客户端本地监听器（LocalProxyListener）已实现
- ❌ 服务端TCP代理监听器未实现
- ❌ 服务端OpenTunnel处理逻辑为空
- ❌ 端到端数据流未打通

### 核心问题
1. 服务端没有根据服务配置启动TCP代理监听器（如8080端口）
2. `ServerControlConnection.HandleOpenTunnelAsync()` 是空实现
3. 缺少服务名到客户端连接的映射管理
4. 缺少端口到服务的路由管理

## 实施步骤

### 阶段1: 服务端核心组件实现

#### 步骤1.1: 创建服务注册表
**文件**: `src/TunnelSharp.Shared/Server/ServiceRegistry.cs` (新建)

**功能**:
- 管理服务名到客户端ID的映射
- 管理端口到服务名的映射
- 支持动态注册/注销服务
- 线程安全的并发访问

**关键接口**:
```csharp
public interface IServiceRegistry
{
    bool RegisterService(string serviceName, string clientId, int bindPort);
    bool UnregisterService(string serviceName);
    ServiceInfo? GetServiceByPort(int port);
    ServiceInfo? GetServiceByName(string serviceName);
    IReadOnlyList<ServiceInfo> GetServicesByClient(string clientId);
}
```

#### 步骤1.2: 实现TCP代理监听器
**文件**: `src/TunnelSharp.Shared/Server/TcpProxyListener.cs` (新建)

**功能**:
- 监听指定端口（如8080）
- 接受外部连接
- 根据端口号查找对应的客户端连接
- 通过多路复用打开到客户端的流
- 双向转发数据

**关键逻辑**:
```csharp
public class TcpProxyListener : IAsyncDisposable
{
    private readonly Socket _listenSocket;
    private readonly IServiceRegistry _serviceRegistry;
    private readonly Func<string, ValueTask<ServerControlConnection>> _getClientConnection;
    
    public async Task StartAsync(CancellationToken ct);
    private async Task AcceptLoopAsync(CancellationToken ct);
    private async Task HandleClientAsync(Socket clientSocket, CancellationToken ct);
}
```

#### 步骤1.3: 实现服务端代理连接
**文件**: `src/TunnelSharp.Shared/Server/ServerProxyConnection.cs` (新建)

**功能**:
- 管理外部连接与多路复用流之间的数据转发
- 零拷贝数据转发（使用PipeReader/PipeWriter）
- 连接生命周期管理

**关键逻辑**:
```csharp
public class ServerProxyConnection : IAsyncDisposable
{
    private readonly Socket _clientSocket;
    private readonly MultiplexedStream _stream;
    
    public async Task RunAsync(CancellationToken ct);
    private async Task RelayClientToStreamAsync(CancellationToken ct);
    private async Task RelayStreamToClientAsync(CancellationToken ct);
}
```

### 阶段2: 服务端控制连接增强

#### 步骤2.1: 实现OpenTunnel处理
**文件**: `src/TunnelSharp.Shared/Server/ServerControlConnection.cs` (修改)

**修改内容**:
- 实现 `HandleOpenTunnelAsync()` 方法
- 解析服务名和绑定端口
- 调用服务注册表注册服务
- 启动TCP代理监听器（如果尚未启动）
- 发送确认响应给客户端

**实现逻辑**:
```csharp
private async ValueTask HandleOpenTunnelAsync(Frame frame)
{
    // 1. 解析载荷: serviceName\nbindPort
    var payload = Encoding.UTF8.GetString(frame.Payload.Span);
    var parts = payload.Split('\n');
    var serviceName = parts[0];
    var bindPort = int.Parse(parts[1]);
    
    // 2. 注册服务
    _serviceRegistry.RegisterService(serviceName, _clientId!, bindPort);
    
    // 3. 启动TCP代理监听器（需要从外部注入）
    await _tcpProxyManager.EnsureListenerAsync(bindPort);
    
    // 4. 发送确认
    var response = new Frame(CommandType.OpenTunnel, 0, Encoding.UTF8.GetBytes("OK"), FrameFlags.Syn | FrameFlags.Fin);
    await _transport.SendFrameAsync(response, CancellationToken.None);
}
```

#### 步骤2.2: 实现CloseTunnel处理
**文件**: `src/TunnelSharp.Shared/Server/ServerControlConnection.cs` (修改)

**修改内容**:
- 实现 `HandleCloseTunnelAsync()` 方法
- 从服务注册表注销服务
- 如果该端口没有其他服务，停止监听器

### 阶段3: 服务端主入口集成

#### 步骤3.1: 增强TunnelServer
**文件**: `src/TunnelSharp.Shared/Server/TunnelServer.cs` (修改)

**修改内容**:
- 添加 `IServiceRegistry` 字段
- 添加 `TcpProxyManager` 字段（管理多个监听器）
- 在客户端认证成功后，将控制连接注入到服务注册表
- 在客户端断开时，清理该客户端的所有服务

**新增字段**:
```csharp
private readonly ServiceRegistry _serviceRegistry;
private readonly TcpProxyManager _tcpProxyManager;
```

#### 步骤3.2: 创建TCP代理管理器
**文件**: `src/TunnelSharp.Shared/Server/TcpProxyManager.cs` (新建)

**功能**:
- 管理多个TCP代理监听器（每个端口一个）
- 根据需要动态启动/停止监听器
- 维护端口到监听器的映射

**关键接口**:
```csharp
public class TcpProxyManager : IAsyncDisposable
{
    public Task EnsureListenerAsync(int port);
    public Task RemoveListenerAsync(int port);
    public TcpProxyListener? GetListener(int port);
}
```

### 阶段4: 客户端侧验证

#### 步骤4.1: 验证客户端实现
**文件**: 已有实现，无需修改

**验证内容**:
- `TunnelClient.OpenTunnelAsync()` - 发送OpenTunnel帧 ✅
- `LocalProxyListener` - 监听本地端口 ✅
- `LocalProxyConnection` - 本地数据转发 ✅

**需要确认**:
- 客户端发送的OpenTunnel载荷格式是否正确
- 本地监听器是否正确启动

### 阶段5: 端到端测试

#### 步骤5.1: 创建集成测试
**文件**: `tests/TunnelSharp.Shared.Tests/Integration/TcpProxyEndToEndTests.cs` (新建)

**测试场景**:
1. 客户端连接服务端并认证
2. 客户端打开隧道（服务端监听8080，客户端转发到5000）
3. 外部用户连接服务端8080端口
4. 发送HTTP请求，验证响应
5. 测试并发连接
6. 测试大数据量传输
7. 测试客户端断开后的清理

#### 步骤5.2: 手动测试验证
**测试步骤**:
1. 启动服务端：`dotnet run --project src/TunnelSharp.Cli -- server --config config/tunnel-server.toml`
2. 启动本地HTTP服务：`python -m http.server 5000` 或 `npm run dev`（端口5173）
3. 启动客户端：`dotnet run --project src/TunnelSharp.Cli -- client --config config/tunnel-client.toml`
4. 测试访问：`curl http://localhost:8080`
5. 验证数据流：外部用户 → 服务端8080 → 多路复用 → 客户端 → 本地服务

## 数据流设计

### 完整数据流
```
外部用户
  ↓ (HTTP请求)
服务端 TcpProxyListener (监听8080)
  ↓ (查找服务映射)
服务端 ServerControlConnection (通过clientId查找)
  ↓ (打开多路复用流)
MultiplexedStream (StreamId = 奇数)
  ↓ (帧协议传输)
客户端 Multiplexer
  ↓ (接收流)
客户端 LocalProxyListener (已监听本地端口)
  ↓ (LocalProxyConnection转发)
本地服务 (127.0.0.1:5000 或 5173)
```

### 帧协议流
```
服务端 → 客户端:
[CONNECT帧] → 建立虚拟连接
[DATA帧] → 传输数据
[DATA帧] → 传输数据
[FIN帧] → 关闭连接
```

## 配置文件调整

### 服务端配置
**文件**: `config/tunnel-server.toml`

当前配置已正确，无需修改：
```toml
[server]
bind_addr = "0.0.0.0"
bind_port = 7070
token = "demo-token-2024"

[proxy]
listen_port = 8080  # 这个配置暂时不使用，由客户端动态指定
```

### 客户端配置
**文件**: `config/tunnel-client.toml`

需要修改 `local_port` 为实际的服务端口：
```toml
[[client.services]]
name = "web-service"
type = "tcp"
local_addr = "127.0.0.1"
local_port = 5173  # 修改为实际的本地服务端口
bind_addr = "0.0.0.0"
bind_port = 8080
```

## 性能优化考虑

### 零拷贝转发
- 使用 `PipeReader` 和 `PipeWriter` 进行流式转发
- 避免不必要的缓冲区拷贝
- 使用 `ArrayPool<byte>.Shared` 减少GC压力

### 连接管理
- 使用对象池管理连接对象
- 实现连接超时和心跳检测
- 支持优雅关闭

### 并发处理
- 使用 `Channel<T>` 进行异步数据传输
- 使用 `ValueTask` 减少异步开销
- 合理设置监听器backlog

## 风险和注意事项

### 潜在问题
1. **端口冲突**: 多个客户端可能请求相同的bind_port
   - 解决方案: 服务端需要验证端口可用性，冲突时返回错误
   
2. **资源泄漏**: 客户端断开时未清理监听器
   - 解决方案: 在OnDisconnected事件中清理所有相关资源
   
3. **并发安全**: 服务注册表的并发访问
   - 解决方案: 使用 `ConcurrentDictionary` 和适当的锁机制

4. **性能瓶颈**: 大量连接时的性能问题
   - 解决方案: 使用零拷贝转发、对象池、合理的缓冲区大小

### 安全考虑
1. **认证验证**: 确保只有认证的客户端可以打开隧道
2. **端口范围限制**: 限制可绑定的端口范围，避免占用系统端口
3. **资源限制**: 限制单个客户端可打开的隧道数量

## 验收标准

### 功能验收
- [ ] 服务端能够根据客户端请求动态启动TCP监听器
- [ ] 外部用户可以通过服务端端口访问客户端本地服务
- [ ] 支持多个客户端、多个服务同时运行
- [ ] 客户端断开后，服务端正确清理资源

### 性能验收
- [ ] 单连接吞吐量 > 100 MB/s
- [ ] P50延迟 < 1ms
- [ ] 支持 > 1000 并发连接
- [ ] 无内存泄漏

### 测试验收
- [ ] 单元测试覆盖率 > 80%
- [ ] 集成测试全部通过
- [ ] 手动测试验证成功

## 实施时间估算

| 步骤 | 预计时间 | 优先级 |
|------|---------|--------|
| 1.1 服务注册表 | 1小时 | P0 |
| 1.2 TCP代理监听器 | 3小时 | P0 |
| 1.3 服务端代理连接 | 2小时 | P0 |
| 2.1 OpenTunnel处理 | 2小时 | P0 |
| 2.2 CloseTunnel处理 | 1小时 | P0 |
| 3.1 TunnelServer增强 | 2小时 | P0 |
| 3.2 TCP代理管理器 | 2小时 | P0 |
| 4.1 客户端验证 | 1小时 | P0 |
| 5.1 集成测试 | 3小时 | P0 |
| 5.2 手动测试 | 1小时 | P0 |
| **总计** | **18小时** | - |

## 后续优化

### Phase 2: 高级功能
- 支持UDP代理
- 支持HTTP/HTTPS代理
- 支持SOCKS5代理
- 支持WebSocket代理

### Phase 3: 性能优化
- QUIC传输层支持
- 连接池优化
- 内存池优化
- 零拷贝优化

### Phase 4: 可观测性
- Prometheus指标导出
- 分布式追踪
- 日志聚合
- 性能监控面板
