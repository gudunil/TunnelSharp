using System.CommandLine;
using System.CommandLine.Invocation;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Client;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Observability;
using TunnelSharp.Shared.Server;

namespace TunnelSharp.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Information);
        });
        var logger = loggerFactory.CreateLogger("TunnelSharp");

        var rootCommand = new RootCommand("TunnelSharp - 高性能 TCP 隧道代理工具");

        var serverCommand = CreateServerCommand(logger, loggerFactory);
        var clientCommand = CreateClientCommand(logger, loggerFactory);

        rootCommand.AddCommand(serverCommand);
        rootCommand.AddCommand(clientCommand);

        return await rootCommand.InvokeAsync(args);
    }

    private static Command CreateServerCommand(ILogger logger, ILoggerFactory loggerFactory)
    {
        var command = new Command("server", "启动服务端");

        var bindAddrOption = new Option<string>(
            "--bind-addr",
            () => "0.0.0.0",
            "绑定地址");
        var bindPortOption = new Option<int>(
            "--bind-port",
            () => 7000,
            "绑定端口");
        var tokenOption = new Option<string>(
            "--token",
            () => "",
            "认证 Token");
        var configOption = new Option<string?>(
            "--config",
            "配置文件路径");

        command.AddOption(bindAddrOption);
        command.AddOption(bindPortOption);
        command.AddOption(tokenOption);
        command.AddOption(configOption);

        command.SetHandler(async (InvocationContext ctx) =>
        {
            var bindAddr = ctx.ParseResult.GetValueForOption(bindAddrOption) ?? "0.0.0.0";
            var bindPort = ctx.ParseResult.GetValueForOption(bindPortOption);
            var token = ctx.ParseResult.GetValueForOption(tokenOption) ?? "";
            var configPath = ctx.ParseResult.GetValueForOption(configOption);

            ServerSection config;
            if (configPath != null && File.Exists(configPath))
            {
                var toml = await File.ReadAllTextAsync(configPath);
                var provider = new TomlConfigProvider();
                config = provider.ParseServerConfig(toml).Server;
            }
            else
            {
                config = new ServerSection
                {
                    BindAddr = bindAddr,
                    BindPort = bindPort,
                    Auth = new AuthConfig { Token = token }
                };
            }

            var serverLogger = loggerFactory.CreateLogger<TunnelServer>();
            await using var server = new TunnelServer(config, null, serverLogger);
            using var cts = new CancellationTokenSource();

            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            logger.LogServerStarting(config.BindAddr, config.BindPort);

            try
            {
                await server.StartAsync(cts.Token);
                logger.LogServerStarted();

                await Task.Delay(Timeout.Infinite, cts.Token);
            }
            catch (OperationCanceledException)
            {
                logger.LogServerStopping();
            }
        });

        return command;
    }

    private static Command CreateClientCommand(ILogger logger, ILoggerFactory loggerFactory)
    {
        var command = new Command("client", "启动客户端");

        var serverAddrOption = new Option<string>(
            "--server-addr",
            () => "127.0.0.1",
            "服务端地址");
        var serverPortOption = new Option<int>(
            "--server-port",
            () => 7000,
            "服务端端口");
        var tokenOption = new Option<string>(
            "--token",
            () => "",
            "认证 Token");
        var nameOption = new Option<string>(
            "--name",
            () => "default",
            "客户端名称");
        var configOption = new Option<string?>(
            "--config",
            "配置文件路径");

        command.AddOption(serverAddrOption);
        command.AddOption(serverPortOption);
        command.AddOption(tokenOption);
        command.AddOption(nameOption);
        command.AddOption(configOption);

        command.SetHandler(async (InvocationContext ctx) =>
        {
            var serverAddr = ctx.ParseResult.GetValueForOption(serverAddrOption) ?? "127.0.0.1";
            var serverPort = ctx.ParseResult.GetValueForOption(serverPortOption);
            var token = ctx.ParseResult.GetValueForOption(tokenOption) ?? "";
            var name = ctx.ParseResult.GetValueForOption(nameOption) ?? "default";
            var configPath = ctx.ParseResult.GetValueForOption(configOption);

            ServerEndpointConfig serverConfig;
            List<ServiceConfig> services = [];
            if (configPath != null && File.Exists(configPath))
            {
                var toml = await File.ReadAllTextAsync(configPath);
                var provider = new TomlConfigProvider();
                var clientConfig = provider.ParseClientConfig(toml);
                serverConfig = clientConfig.Client.Servers.FirstOrDefault() ?? new ServerEndpointConfig();
                services = clientConfig.Client.Services;
            }
            else
            {
                serverConfig = new ServerEndpointConfig
                {
                    Name = name,
                    Addr = serverAddr,
                    Port = serverPort,
                    Token = token
                };
            }

            var clientLogger = loggerFactory.CreateLogger<TunnelClient>();
            await using var client = new TunnelClient(serverConfig, null, clientLogger);
            using var cts = new CancellationTokenSource();

            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            client.OnConnected += () =>
            {
                logger.LogClientConnected();
                return ValueTask.CompletedTask;
            };

            client.OnAuthenticated += () =>
            {
                logger.LogClientAuthenticated();

                _ = Task.Run(async () =>
                {
                    foreach (var service in services)
                    {
                        try
                        {
                            logger.LogInformation("Opening tunnel for service {ServiceName} on local port {LocalPort}", service.Name, service.LocalPort);
                            await client.OpenTunnelAsync(service.Name, service.LocalPort, service.BindPort, service.LocalAddr ?? "127.0.0.1", service.BindAddr, service.Type, cts.Token);
                            logger.LogInformation("Tunnel opened: {LocalPort} -> server:{BindPort}", service.LocalPort, service.BindPort);
                        }
                        catch (Exception ex)
                        {
                            logger.LogError(ex, "Failed to open tunnel for service {ServiceName}", service.Name);
                        }
                    }
                });

                return ValueTask.CompletedTask;
            };

            client.OnDisconnected += () =>
            {
                logger.LogClientDisconnected();
                return ValueTask.CompletedTask;
            };

            logger.LogClientConnecting(serverConfig.Addr, serverConfig.Port);

            try
            {
                await client.ConnectAsync(cts.Token);
                logger.LogInformation("Client connection established, press Ctrl+C to stop");

                await Task.Delay(Timeout.Infinite, cts.Token);
            }
            catch (OperationCanceledException)
            {
                logger.LogClientStopping();
            }
        });

        return command;
    }
}
