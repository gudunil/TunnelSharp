using System.Text;

namespace TunnelSharp.Shared.Protocol;

public sealed class OpenTunnelRequest
{
    private static readonly HashSet<string> ValidServiceTypes = ["tcp", "udp", "http", "https", "stcp", "xtcp"];

    public string ServiceName { get; init; } = string.Empty;
    public int BindPort { get; init; }
    public string BindAddr { get; init; } = "0.0.0.0";
    public string ServiceType { get; init; } = "tcp";

    public static OpenTunnelRequest Parse(ReadOnlySpan<byte> payload)
    {
        var text = Encoding.UTF8.GetString(payload);
        var parts = text.Split('\n');

        if (parts.Length < 2)
            throw new FormatException("Invalid OpenTunnel request format: expected at least serviceName\\nport");

        var serviceName = parts[0];
        if (string.IsNullOrWhiteSpace(serviceName))
            throw new FormatException("Invalid OpenTunnel request: serviceName is empty");

        if (!int.TryParse(parts[1], out var bindPort) || bindPort < 0 || bindPort > 65535)
            throw new FormatException($"Invalid OpenTunnel request: invalid bindPort '{parts[1]}'");

        var bindAddr = parts.Length > 2 ? parts[2] : "0.0.0.0";
        var serviceType = parts.Length > 3 ? parts[3] : "tcp";

        if (!ValidServiceTypes.Contains(serviceType))
            throw new FormatException($"Invalid OpenTunnel request: unsupported serviceType '{serviceType}'");

        return new OpenTunnelRequest
        {
            ServiceName = serviceName,
            BindPort = bindPort,
            BindAddr = string.IsNullOrWhiteSpace(bindAddr) ? "0.0.0.0" : bindAddr,
            ServiceType = serviceType
        };
    }

    public byte[] Serialize()
    {
        return Encoding.UTF8.GetBytes($"{ServiceName}\n{BindPort}\n{BindAddr}\n{ServiceType}");
    }
}

public sealed class OpenTunnelResponse
{
    public bool Success { get; init; }
    public int ActualPort { get; init; }
    public ErrorCode ErrorCode { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;

    public static OpenTunnelResponse Ok(int actualPort)
    {
        return new OpenTunnelResponse
        {
            Success = true,
            ActualPort = actualPort,
            ErrorCode = ErrorCode.None
        };
    }

    public static OpenTunnelResponse Fail(ErrorCode errorCode, string message)
    {
        return new OpenTunnelResponse
        {
            Success = false,
            ErrorCode = errorCode,
            ErrorMessage = message
        };
    }

    public static OpenTunnelResponse Parse(ReadOnlySpan<byte> payload)
    {
        var text = Encoding.UTF8.GetString(payload);
        var parts = text.Split('\n');

        if (parts.Length == 0)
            throw new FormatException("Empty OpenTunnel response");

        if (parts[0] == "OK")
        {
            var actualPort = parts.Length > 1 && int.TryParse(parts[1], out var port) ? port : 0;
            return Ok(actualPort);
        }

        if (parts[0] == "ERROR")
        {
            var errorCode = parts.Length > 1 && uint.TryParse(parts[1], out var code)
                ? (ErrorCode)code
                : ErrorCode.InternalError;
            var errorMessage = parts.Length > 2 ? parts[2] : "Unknown error";
            return Fail(errorCode, errorMessage);
        }

        throw new FormatException($"Invalid OpenTunnel response format: '{parts[0]}'");
    }

    public byte[] Serialize()
    {
        if (Success)
            return Encoding.UTF8.GetBytes($"OK\n{ActualPort}");

        return Encoding.UTF8.GetBytes($"ERROR\n{(uint)ErrorCode}\n{ErrorMessage}");
    }
}
