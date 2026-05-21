# 统一日志系统改造计划

## 目标
将项目中所有 `Console.WriteLine` 替换为统一的 `Microsoft.Extensions.Logging` 日志系统，实现结构化日志输出。

## 现状分析

### 当前问题
1. **TunnelSharp.Cli/Program.cs**: 使用了 9 处 `Console.WriteLine` 进行日志输出
   - 第 83、88、94 行：服务端启动/停止日志
   - 第 169、175、181 行：客户端事件日志
   - 第 185、190、196 行：客户端连接/停止日志

2. **TomlynTest/Program.cs**: 测试文件中有 1 处 `Console.WriteLine`

3. **缺少日志注入**: `TunnelServer` 和 `TunnelClient` 构造函数不接受 `ILogger` 参数

### 现有基础设施
- ✅ 已有 `Microsoft.Extensions.Logging.Abstractions` 引用
- ✅ 已有 `StructuredLogger` 扩展方法类
- ✅ 多个服务类已使用 `ILogger`

## 实施步骤

### 步骤 1: 添加日志实现包
**文件**: `src/TunnelSharp.Cli/TunnelSharp.Cli.csproj`

添加以下 NuGet 包：
- `Microsoft.Extensions.Logging.Console` - 控制台日志输出
- `Microsoft.Extensions.Logging.Configuration` - 日志配置支持

### 步骤 2: 扩展 StructuredLogger
**文件**: `src/TunnelSharp.Shared/Observability/StructuredLogger.cs`

添加 CLI 相关的日志扩展方法：
- `LogServerStarting` - 服务端启动中
- `LogServerStarted` - 服务端已启动
- `LogServerStopping` - 服务端停止中
- `LogClientConnecting` - 客户端连接中
- `LogClientConnected` - 客户端已连接
- `LogClientAuthenticated` - 客户端认证成功
- `LogClientDisconnected` - 客户端断开连接
- `LogClientStopping` - 客户端停止中

### 步骤 3: 修改 TunnelServer 支持日志
**文件**: `src/TunnelSharp.Shared/Server/TunnelServer.cs`

1. 添加 `ILogger<TunnelServer>` 构造函数参数（可选，默认为 NullLogger）
2. 在关键操作点添加日志记录：
   - 启动时记录监听地址
   - 控制连接建立/断开
   - 错误处理

### 步骤 4: 修改 TunnelClient 支持日志
**文件**: `src/TunnelSharp.Shared/Client/TunnelClient.cs`

1. 添加 `ILogger<TunnelClient>` 构造函数参数（可选，默认为 NullLogger）
2. 在关键操作点添加日志记录：
   - 连接建立
   - 认证成功/失败
   - 断开连接
   - 错误处理

### 步骤 5: 改造 Program.cs
**文件**: `src/TunnelSharp.Cli/Program.cs`

1. **配置日志系统**（在 `Main` 方法开始处）：
   ```csharp
   using var loggerFactory = LoggerFactory.Create(builder =>
   {
       builder.AddConsole();
       builder.SetMinimumLevel(LogLevel.Information);
   });
   var logger = loggerFactory.CreateLogger("TunnelSharp");
   ```

2. **替换服务端日志**：
   - 第 83 行: `Console.WriteLine($"[Server] 启动中...")` → `logger.LogInformation("Server starting on {BindAddr}:{BindPort}", ...)`
   - 第 88 行: `Console.WriteLine("[Server] 已启动")` → `logger.LogInformation("Server started successfully")`
   - 第 94 行: `Console.WriteLine("[Server] 正在停止...")` → `logger.LogInformation("Server stopping")`

3. **替换客户端日志**：
   - 第 169 行: `Console.WriteLine("[Client] 已连接")` → `logger.LogInformation("Client connected to server")`
   - 第 175 行: `Console.WriteLine("[Client] 认证成功")` → `logger.LogInformation("Client authenticated successfully")`
   - 第 181 行: `Console.WriteLine("[Client] 已断开")` → `logger.LogInformation("Client disconnected from server")`
   - 第 185 行: `Console.WriteLine($"[Client] 连接中...")` → `logger.LogInformation("Client connecting to {ServerAddr}:{ServerPort}", ...)`
   - 第 190 行: `Console.WriteLine("[Client] 已连接")` → `logger.LogInformation("Client connection established")`
   - 第 196 行: `Console.WriteLine("[Client] 正在停止...")` → `logger.LogInformation("Client stopping")`

4. **传递 logger 到服务类**：
   - 修改 `TunnelServer` 和 `TunnelClient` 实例化代码，传入 logger

### 步骤 6: 清理测试文件
**文件**: `TomlynTest/Program.cs`

移除或替换 `Console.WriteLine("Hello, World!");`（如果该测试项目不再需要，可以考虑删除整个项目）

## 预期效果

### 改造前
```
[Server] 启动中... 0.0.0.0:7000
[Server] 已启动，按 Ctrl+C 停止
```

### 改造后
```
info: TunnelSharp[0]
      Server starting on 0.0.0.0:7000
info: TunnelSharp[0]
      Server started successfully, press Ctrl+C to stop
```

## 优势

1. **结构化日志**: 支持日志模板和参数，便于日志分析
2. **日志级别**: 支持 Debug、Information、Warning、Error 等级别
3. **可扩展性**: 未来可轻松添加文件日志、ELK 等日志目标
4. **性能**: 异步日志写入，减少 I/O 阻塞
5. **一致性**: 整个项目使用统一的日志系统

## 注意事项

1. **AOT 兼容性**: `TunnelSharp.Cli` 是 AOT 项目，需确保日志库支持 AOT
   - `Microsoft.Extensions.Logging.Console` 2.0+ 支持 AOT
   - 避免使用反射式日志配置

2. **NullLogger 模式**: 保持向后兼容，logger 参数设为可选
   - 未提供 logger 时使用 `NullLogger.Instance`

3. **性能考虑**: 
   - 使用 `ILogger.IsEnabled()` 检查避免不必要的字符串格式化
   - 结构化日志模板使用占位符 `{Param}` 而非字符串插值

## 文件清单

### 需要修改的文件
1. `src/TunnelSharp.Cli/TunnelSharp.Cli.csproj` - 添加日志包引用
2. `src/TunnelSharp.Shared/Observability/StructuredLogger.cs` - 扩展日志方法
3. `src/TunnelSharp.Shared/Server/TunnelServer.cs` - 添加日志支持
4. `src/TunnelSharp.Shared/Client/TunnelClient.cs` - 添加日志支持
5. `src/TunnelSharp.Cli/Program.cs` - 配置日志系统，替换所有 WriteLine
6. `TomlynTest/Program.cs` - 清理测试代码

### 不需要修改的文件
- 其他已使用 `ILogger` 的服务类（如 HttpProxyService、CertificateManager 等）
