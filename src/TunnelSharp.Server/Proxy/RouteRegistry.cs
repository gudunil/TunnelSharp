using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// 路由注册表实现，使用 ConcurrentDictionary 存储路由映射
/// 支持精确匹配和通配符匹配 (*.example.com)
/// </summary>
public sealed class RouteRegistry : IRouteRegistry
{
    private readonly ConcurrentDictionary<string, RouteEntry> _routesById = new();
    private readonly ConcurrentDictionary<string, RouteEntry> _routesByHost = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Regex pattern, RouteEntry entry)> _wildcardRoutes = [];
    private readonly object _wildcardLock = new();

    /// <inheritdoc/>
    public int RouteCount => _routesById.Count;

    /// <inheritdoc/>
    public event Action<RouteEntry>? OnRouteAdded;

    /// <inheritdoc/>
    public event Action<string>? OnRouteRemoved;

    /// <inheritdoc/>
    public bool AddRoute(RouteEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrEmpty(entry.RouteId) || string.IsNullOrEmpty(entry.Host) || string.IsNullOrEmpty(entry.ClientId))
            return false;

        if (!_routesById.TryAdd(entry.RouteId, entry))
            return false;

        if (IsWildcardHost(entry.Host))
        {
            var pattern = ConvertWildcardToRegex(entry.Host);
            lock (_wildcardLock)
            {
                _wildcardRoutes.Add((pattern, entry));
            }
        }
        else
        {
            _routesByHost[entry.Host] = entry;
        }

        OnRouteAdded?.Invoke(entry);
        return true;
    }

    /// <inheritdoc/>
    public bool RemoveRoute(string routeId)
    {
        if (string.IsNullOrEmpty(routeId))
            return false;

        if (!_routesById.TryRemove(routeId, out var entry))
            return false;

        if (IsWildcardHost(entry.Host))
        {
            lock (_wildcardLock)
            {
                _wildcardRoutes.RemoveAll(x => x.entry.RouteId == routeId);
            }
        }
        else
        {
            _routesByHost.TryRemove(entry.Host, out _);
        }

        OnRouteRemoved?.Invoke(routeId);
        return true;
    }

    /// <inheritdoc/>
    public RouteEntry? GetRoute(string routeId)
    {
        return _routesById.TryGetValue(routeId, out var entry) ? entry : null;
    }

    /// <inheritdoc/>
    public RouteEntry? FindRouteByHost(string host)
    {
        if (string.IsNullOrEmpty(host))
            return null;

        var portIndex = host.IndexOf(':');
        var hostWithoutPort = portIndex > 0 ? host.Substring(0, portIndex) : host;

        if (_routesByHost.TryGetValue(hostWithoutPort, out var entry))
            return entry.IsEnabled ? entry : null;

        lock (_wildcardLock)
        {
            foreach (var (pattern, routeEntry) in _wildcardRoutes)
            {
                if (pattern.IsMatch(hostWithoutPort) && routeEntry.IsEnabled)
                    return routeEntry;
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public IReadOnlyList<RouteEntry> GetRoutesByClient(string clientId)
    {
        return _routesById.Values
            .Where(r => r.ClientId == clientId)
            .ToList();
    }

    /// <inheritdoc/>
    public IReadOnlyList<RouteEntry> GetAllRoutes()
    {
        return _routesById.Values.ToList();
    }

    /// <inheritdoc/>
    public void Clear()
    {
        _routesById.Clear();
        _routesByHost.Clear();
        lock (_wildcardLock)
        {
            _wildcardRoutes.Clear();
        }
    }

    private static bool IsWildcardHost(string host)
    {
        return host.StartsWith('*') || host.Contains('*');
    }

    private static Regex ConvertWildcardToRegex(string wildcard)
    {
        var pattern = Regex.Escape(wildcard)
            .Replace(@"\*", ".*")
            .Replace(@"\?", ".");
        return new Regex($"^{pattern}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
}
