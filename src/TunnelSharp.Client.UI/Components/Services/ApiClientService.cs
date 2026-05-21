using TunnelSharp.Shared.ServerManagement;
using TunnelSharp.Shared.Events;

namespace TunnelSharp.Client.UI.Services;

public sealed class ApiClientService
{
    private readonly HttpClient _http;
    private readonly ILogger<ApiClientService>? _logger;
    private const string DefaultBaseUrl = "http://localhost:7600";

    public ApiClientService(HttpClient? httpClient = null, ILogger<ApiClientService>? logger = null)
    {
        _http = httpClient ?? new HttpClient { BaseAddress = new Uri(DefaultBaseUrl) };
        _logger = logger;
    }

    public string BaseUrl
    {
        get => _http.BaseAddress?.ToString() ?? DefaultBaseUrl;
        set
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                _http.BaseAddress = uri;
            }
        }
    }

    #region Server Management

    public async Task<List<ServerConfig>> GetServersAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<List<ServerConfig>>("/api/servers", ct) ?? [];
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "获取服务器列表失败");
            return [];
        }
    }

    public async Task<bool> AddServerAsync(ServerConfig server, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("/api/servers", server, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "添加服务器失败");
            return false;
        }
    }

    public async Task<bool> DeleteServerAsync(string serverName, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.DeleteAsync($"/api/servers/{Uri.EscapeDataString(serverName)}", ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "删除服务器失败");
            return false;
        }
    }

    public async Task<bool> ConnectServerAsync(string serverName, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsync($"/api/servers/{Uri.EscapeDataString(serverName)}/connect", null, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "连接服务器失败");
            return false;
        }
    }

    public async Task<bool> DisconnectServerAsync(string serverName, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsync($"/api/servers/{Uri.EscapeDataString(serverName)}/disconnect", null, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "断开服务器连接失败");
            return false;
        }
    }

    public async Task<ServerHealthInfo?> GetServerHealthAsync(string serverName, CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<ServerHealthInfo>($"/api/servers/{Uri.EscapeDataString(serverName)}/health", ct);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "获取服务器健康状态失败");
            return null;
        }
    }

    #endregion

    #region Service Management

    public async Task<List<ServiceConfig>> GetServicesAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<List<ServiceConfig>>("/api/services", ct) ?? [];
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "获取服务列表失败");
            return [];
        }
    }

    public async Task<bool> AddServiceAsync(ServiceConfig service, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("/api/services", service, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "添加服务失败");
            return false;
        }
    }

    public async Task<bool> UpdateServiceAsync(ServiceConfig service, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PutAsJsonAsync($"/api/services/{Uri.EscapeDataString(service.Name)}", service, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "更新服务失败");
            return false;
        }
    }

    public async Task<bool> DeleteServiceAsync(string serviceName, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.DeleteAsync($"/api/services/{Uri.EscapeDataString(serviceName)}", ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "删除服务失败");
            return false;
        }
    }

    #endregion

    #region Configuration Management

    public async Task<ClientConfig?> GetConfigAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<ClientConfig>("/api/config", ct);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "获取配置失败");
            return null;
        }
    }

    public async Task<bool> UpdateConfigAsync(ClientConfig config, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PutAsJsonAsync("/api/config", config, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "更新配置失败");
            return false;
        }
    }

    public async Task<bool> SaveConfigAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsync("/api/config/save", null, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "保存配置失败");
            return false;
        }
    }

    public async Task<byte[]?> ExportConfigAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetByteArrayAsync("/api/config/export", ct);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "导出配置失败");
            return null;
        }
    }

    public async Task<bool> ImportConfigAsync(byte[] configData, CancellationToken ct = default)
    {
        try
        {
            var content = new ByteArrayContent(configData);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            var response = await _http.PostAsync("/api/config/import", content, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "导入配置失败");
            return false;
        }
    }

    #endregion

    #region Configuration History

    public async Task<List<ConfigHistoryEntry>> GetConfigHistoryAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<List<ConfigHistoryEntry>>("/api/config/history", ct) ?? [];
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "获取配置历史失败");
            return [];
        }
    }

    public async Task<bool> RollbackConfigAsync(int historyId, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsync($"/api/config/history/{historyId}/rollback", null, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "回滚配置失败");
            return false;
        }
    }

    #endregion

    #region Alerts

    public async Task<List<AlertInfo>> GetAlertsAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<List<AlertInfo>>("/api/alerts", ct) ?? [];
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "获取告警列表失败");
            return [];
        }
    }

    #endregion
}

public sealed class ServerConfig
{
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public int Port { get; set; } = 7000;
    public int Priority { get; set; } = 1;
    public string TransportType { get; set; } = "tcp";
    public string Token { get; set; } = string.Empty;
    public bool AutoConnect { get; set; } = true;
    public string NoisePattern { get; set; } = "Noise_XX_25519_ChaChaPoly_SHA256";
    public string NoiseRemotePublicKey { get; set; } = string.Empty;
    public bool TlsInsecure { get; set; } = false;
    public string Password { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public ServerConnectionState ConnectionState { get; set; } = ServerConnectionState.Disconnected;
    public double LatencyMs { get; set; }
    public double PacketLoss { get; set; }
    public int ActiveConnections { get; set; }
    public TimeSpan? Uptime { get; set; }
}

public sealed class ServerHealthInfo
{
    public string ServerName { get; set; } = string.Empty;
    public bool IsConnected { get; set; }
    public double LatencyMs { get; set; }
    public double PacketLoss { get; set; }
    public DateTime LastCheckTime { get; set; }
}

public sealed class ServiceConfig
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "tcp";
    public int LocalPort { get; set; }
    public int? RemotePort { get; set; }
    public string? LocalAddress { get; set; } = "127.0.0.1";
    public bool Enabled { get; set; } = true;
}

public sealed class ClientConfig
{
    public string LogLevel { get; set; } = "info";
    public string LogFilePath { get; set; } = string.Empty;
    public string Language { get; set; } = "zh-CN";
    public string Theme { get; set; } = "light";
    public List<ServerConfig> Servers { get; set; } = [];
    public List<ServiceConfig> Services { get; set; } = [];
}

public sealed class ConfigHistoryEntry
{
    public int Id { get; set; }
    public DateTime Timestamp { get; set; }
    public string Description { get; set; } = string.Empty;
    public string ChangedBy { get; set; } = string.Empty;
}

public sealed class AlertInfo
{
    public int Id { get; set; }
    public string Level { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsRead { get; set; }
}
