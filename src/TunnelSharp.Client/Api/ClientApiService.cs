using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Config.History;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Client.Api;

/// <summary>
/// 客户端本地 HTTP API 服务，提供 /api/v1/ 前缀的 REST 端点，
/// 供 UI 层进行服务端管理、配置管理、告警查询等操作。
/// </summary>
public static class ClientApiService
{
    /// <summary>
    /// 注册所有客户端 API 端点到 WebApplication 实例。
    /// </summary>
    public static WebApplication BuildApi(
        WebApplication app,
        ServerConnectionManager serverManager,
        AlertService alertService,
        IConfigManager configManager,
        ConfigHistoryService configHistory)
    {
        RegisterServerEndpoints(app, serverManager);
        RegisterServiceEndpoints(app, configManager);
        RegisterConfigEndpoints(app, configManager);
        RegisterConfigHistoryEndpoints(app, configHistory);
        RegisterAlertEndpoints(app, alertService);

        return app;
    }

    private static void RegisterServerEndpoints(WebApplication app, ServerConnectionManager serverManager)
    {
        app.MapGet("/api/v1/servers", () =>
        {
            try
            {
                var statuses = serverManager.GetAllStatuses();
                return Results.Ok(statuses);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to get servers", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Server Management");

        app.MapPost("/api/v1/servers", async ([FromBody] ServerEndpoint endpoint, CancellationToken ct) =>
        {
            try
            {
                await serverManager.AddServerAsync(endpoint, ct);
                return Results.Created($"/api/v1/servers/{endpoint.Name}", endpoint);
            }
            catch (ArgumentException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to add server", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Server Management");

        app.MapDelete("/api/v1/servers/{name}", async (string name, CancellationToken ct) =>
        {
            try
            {
                var removed = await serverManager.RemoveServerAsync(name, ct);
                if (!removed)
                {
                    return Results.NotFound(new { error = $"Server '{name}' not found" });
                }
                return Results.NoContent();
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to remove server", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Server Management");

        app.MapPost("/api/v1/servers/{name}/connect", async (string name, CancellationToken ct) =>
        {
            try
            {
                await serverManager.ConnectAsync(name, ct);
                return Results.Ok(new { message = $"Server '{name}' connecting" });
            }
            catch (ArgumentException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to connect server", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Server Management");

        app.MapPost("/api/v1/servers/{name}/disconnect", async (string name, CancellationToken ct) =>
        {
            try
            {
                await serverManager.DisconnectAsync(name, ct);
                return Results.Ok(new { message = $"Server '{name}' disconnected" });
            }
            catch (ArgumentException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to disconnect server", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Server Management");

        app.MapGet("/api/v1/servers/{name}/health", (string name) =>
        {
            try
            {
                var health = serverManager.GetServerHealth(name);
                if (health == null)
                {
                    return Results.NotFound(new { error = $"Server '{name}' not found" });
                }
                return Results.Ok(health);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to get server health", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Server Management");
    }

    private static void RegisterServiceEndpoints(WebApplication app, IConfigManager configManager)
    {
        app.MapGet("/api/v1/services", () =>
        {
            try
            {
                var config = configManager.GetCurrent();
                return Results.Ok(config.Client.Services);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to get services", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Services Management");

        app.MapPost("/api/v1/services", async ([FromBody] ServiceConfig service, CancellationToken ct) =>
        {
            try
            {
                var config = configManager.GetCurrent();
                config.Client.Services.Add(service);
                await configManager.UpdateAsync(config, ct);
                return Results.Created($"/api/v1/services/{service.Name}", service);
            }
            catch (ArgumentException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to add service", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Services Management");

        app.MapPut("/api/v1/services/{name}", async (string name, [FromBody] ServiceConfig service, CancellationToken ct) =>
        {
            try
            {
                var config = configManager.GetCurrent();
                var index = config.Client.Services.FindIndex(s => s.Name == name);
                if (index < 0)
                {
                    return Results.NotFound(new { error = $"Service '{name}' not found" });
                }
                config.Client.Services[index] = service;
                await configManager.UpdateAsync(config, ct);
                return Results.Ok(service);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to update service", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Services Management");

        app.MapDelete("/api/v1/services/{name}", async (string name, CancellationToken ct) =>
        {
            try
            {
                var config = configManager.GetCurrent();
                var removed = config.Client.Services.RemoveAll(s => s.Name == name);
                if (removed == 0)
                {
                    return Results.NotFound(new { error = $"Service '{name}' not found" });
                }
                await configManager.UpdateAsync(config, ct);
                return Results.NoContent();
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to delete service", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Services Management");
    }

    private static void RegisterConfigEndpoints(WebApplication app, IConfigManager configManager)
    {
        app.MapGet("/api/v1/config", () =>
        {
            try
            {
                var config = configManager.GetCurrent();
                return Results.Ok(config);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to get config", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config Management");

        app.MapPut("/api/v1/config", async ([FromBody] ClientConfig config, CancellationToken ct) =>
        {
            try
            {
                await configManager.UpdateAsync(config, ct);
                return Results.Ok(config);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to update config", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config Management");

        app.MapPost("/api/v1/config/save", async (CancellationToken ct) =>
        {
            try
            {
                await configManager.SaveAsync(ct);
                return Results.Ok(new { message = "Configuration saved successfully" });
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to save config", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config Management");

        app.MapPost("/api/v1/config/export", async (CancellationToken ct) =>
        {
            try
            {
                var tomlBytes = await configManager.ExportAsTomlAsync(ct);
                return Results.File(tomlBytes, "text/toml", "tunnel-client.toml");
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to export config", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config Management");

        app.MapPost("/api/v1/config/import", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var form = await http.Request.ReadFormAsync(ct);
                var file = form.Files.FirstOrDefault();
                if (file == null)
                {
                    return Results.BadRequest(new { error = "No file provided" });
                }
                await using var stream = file.OpenReadStream();
                var config = await configManager.ImportFromStreamAsync(stream, ct);
                return Results.Ok(config);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to import config", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config Management");
    }

    private static void RegisterConfigHistoryEndpoints(WebApplication app, ConfigHistoryService configHistory)
    {
        app.MapGet("/api/v1/config/history", async (int count, CancellationToken ct) =>
        {
            try
            {
                var history = await configHistory.GetHistoryAsync(count, ct);
                return Results.Ok(history);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to get config history", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config History");

        app.MapPost("/api/v1/config/history/{snapshotId}/rollback", async (string snapshotId, CancellationToken ct) =>
        {
            try
            {
                var config = await configHistory.RollbackAsync<ClientConfig>(snapshotId, ct);
                return Results.Ok(new { message = $"Rolled back to snapshot {snapshotId}", config });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to rollback config", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Config History");
    }

    private static void RegisterAlertEndpoints(WebApplication app, AlertService alertService)
    {
        app.MapGet("/api/v1/alerts", ([FromQuery] int count = 100) =>
        {
            try
            {
                var alerts = alertService.GetRecentAlerts(count);
                return Results.Ok(alerts);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Failed to get alerts", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .WithTags("Alerts");
    }
}
