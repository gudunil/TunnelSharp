using System.Collections.Concurrent;

namespace TunnelSharp.Server.Proxy;

public sealed class WebSocketRouteMatcher
{
    private readonly ConcurrentDictionary<string, string> _routes = new();
    private readonly ConcurrentDictionary<string, WildcardRoute> _wildcardRoutes = new();

    public void AddRoute(string pattern, string clientId)
    {
        if (pattern.Contains('*'))
        {
            var segments = pattern.Split('/');
            _wildcardRoutes[pattern] = new WildcardRoute(pattern, clientId, segments);
        }
        else
        {
            _routes[pattern] = clientId;
        }
    }

    public void RemoveRoute(string pattern)
    {
        _routes.TryRemove(pattern, out _);
        _wildcardRoutes.TryRemove(pattern, out _);
    }

    public RouteMatchResult? Match(string path)
    {
        if (_routes.TryGetValue(path, out var exactClientId))
        {
            return new RouteMatchResult(exactClientId, path, Array.Empty<string>());
        }

        foreach (var kvp in _wildcardRoutes)
        {
            var route = kvp.Value;
            if (TryMatchWildcard(route, path, out var capturedSegments))
            {
                return new RouteMatchResult(route.ClientId, route.Pattern, capturedSegments);
            }
        }

        return null;
    }

    public IReadOnlyList<RouteInfo> GetAllRoutes()
    {
        var routes = new List<RouteInfo>();

        foreach (var kvp in _routes)
        {
            routes.Add(new RouteInfo(kvp.Key, kvp.Value, false));
        }

        foreach (var kvp in _wildcardRoutes)
        {
            routes.Add(new RouteInfo(kvp.Key, kvp.Value.ClientId, true));
        }

        return routes;
    }

    public void Clear()
    {
        _routes.Clear();
        _wildcardRoutes.Clear();
    }

    private static bool TryMatchWildcard(WildcardRoute route, string path, out string[] capturedSegments)
    {
        capturedSegments = Array.Empty<string>();

        var pathSegments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var patternSegments = route.Segments;

        if (patternSegments.Length == 0)
        {
            return pathSegments.Length == 0;
        }

        var lastPatternSegment = patternSegments[^1];
        var endsWithWildcard = lastPatternSegment == "*";

        if (!endsWithWildcard && pathSegments.Length != patternSegments.Length)
        {
            return false;
        }

        if (endsWithWildcard && pathSegments.Length < patternSegments.Length - 1)
        {
            return false;
        }

        var captures = new List<string>();
        var pathIndex = 0;

        for (var i = 0; i < patternSegments.Length; i++)
        {
            var patternSegment = patternSegments[i];

            if (patternSegment == "*")
            {
                if (i == patternSegments.Length - 1)
                {
                    while (pathIndex < pathSegments.Length)
                    {
                        captures.Add(pathSegments[pathIndex++]);
                    }
                }
                else if (pathIndex < pathSegments.Length)
                {
                    captures.Add(pathSegments[pathIndex++]);
                }
            }
            else if (pathIndex < pathSegments.Length)
            {
                if (!string.Equals(patternSegment, pathSegments[pathIndex], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                pathIndex++;
            }
            else
            {
                return false;
            }
        }

        capturedSegments = captures.ToArray();
        return true;
    }

    private sealed class WildcardRoute
    {
        public string Pattern { get; }
        public string ClientId { get; }
        public string[] Segments { get; }

        public WildcardRoute(string pattern, string clientId, string[] segments)
        {
            Pattern = pattern;
            ClientId = clientId;
            Segments = segments;
        }
    }
}

public readonly struct RouteMatchResult
{
    public string ClientId { get; }
    public string MatchedPattern { get; }
    public string[] CapturedSegments { get; }

    public RouteMatchResult(string clientId, string matchedPattern, string[] capturedSegments)
    {
        ClientId = clientId;
        MatchedPattern = matchedPattern;
        CapturedSegments = capturedSegments;
    }
}

public readonly struct RouteInfo
{
    public string Pattern { get; }
    public string ClientId { get; }
    public bool IsWildcard { get; }

    public RouteInfo(string pattern, string clientId, bool isWildcard)
    {
        Pattern = pattern;
        ClientId = clientId;
        IsWildcard = isWildcard;
    }
}
