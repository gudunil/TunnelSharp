using System.Collections.Concurrent;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Server;

public sealed class ServiceMapping
{
    public string ServiceName { get; }
    public string ClientId { get; }
    public int BindPort { get; }
    public string BindAddr { get; }
    public string ServiceType { get; }
    public ServerControlConnection? ControlConnection { get; }
    public DateTime CreatedAt { get; }

    public ServiceMapping(
        string serviceName,
        string clientId,
        int bindPort,
        string bindAddr,
        string serviceType,
        ServerControlConnection? controlConnection = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        ServiceName = serviceName;
        ClientId = clientId;
        BindPort = bindPort;
        BindAddr = bindAddr;
        ServiceType = serviceType;
        ControlConnection = controlConnection;
        CreatedAt = DateTime.UtcNow;
    }
}

public sealed class ServiceMappingTable
{
    private readonly ConcurrentDictionary<string, ServiceMapping> _byServiceName = new();
    private readonly ConcurrentDictionary<int, ServiceMapping> _byPort = new();
    private readonly object _lock = new();

    public bool TryAdd(ServiceMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        lock (_lock)
        {
            if (_byServiceName.ContainsKey(mapping.ServiceName))
                return false;
            if (_byPort.ContainsKey(mapping.BindPort))
                return false;

            _byServiceName[mapping.ServiceName] = mapping;
            _byPort[mapping.BindPort] = mapping;
            return true;
        }
    }

    public bool TryRemoveByServiceName(string serviceName, out ServiceMapping? mapping)
    {
        lock (_lock)
        {
            if (!_byServiceName.TryRemove(serviceName, out var m))
            {
                mapping = null;
                return false;
            }

            _byPort.TryRemove(m.BindPort, out _);
            mapping = m;
            return true;
        }
    }

    public bool TryRemoveByPort(int port, out ServiceMapping? mapping)
    {
        lock (_lock)
        {
            if (!_byPort.TryRemove(port, out var m))
            {
                mapping = null;
                return false;
            }

            _byServiceName.TryRemove(m.ServiceName, out _);
            mapping = m;
            return true;
        }
    }

    public int RemoveAllForClient(string clientId)
    {
        List<ServiceMapping> toRemove;

        lock (_lock)
        {
            toRemove = _byServiceName.Values
                .Where(m => m.ClientId == clientId)
                .ToList();

            foreach (var m in toRemove)
            {
                _byServiceName.TryRemove(m.ServiceName, out _);
                _byPort.TryRemove(m.BindPort, out _);
            }
        }

        return toRemove.Count;
    }

    public ServiceMapping? GetByServiceName(string serviceName)
    {
        return _byServiceName.TryGetValue(serviceName, out var mapping) ? mapping : null;
    }

    public ServiceMapping? GetByPort(int port)
    {
        return _byPort.TryGetValue(port, out var mapping) ? mapping : null;
    }

    public IReadOnlyList<ServiceMapping> GetAll()
    {
        return _byServiceName.Values.ToList();
    }

    public int Count => _byServiceName.Count;
}
