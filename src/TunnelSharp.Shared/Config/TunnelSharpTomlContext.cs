using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config;

[TomlSerializable(typeof(ServerConfig))]
[TomlSerializable(typeof(ClientConfig))]
[TomlSerializable(typeof(ServerSection))]
[TomlSerializable(typeof(ClientSection))]
[TomlSerializable(typeof(ServerEndpointConfig))]
[TomlSerializable(typeof(ServiceConfig))]
[TomlSerializable(typeof(TransportConfig))]
[TomlSerializable(typeof(AuthConfig))]
[TomlSerializable(typeof(LimitsConfig))]
[TomlSerializable(typeof(MultiTenancyConfig))]
[TomlSerializable(typeof(P2pConfig))]
[TomlSerializable(typeof(TurnServerConfig))]
[TomlSerializable(typeof(MetricsConfig))]
[TomlSerializable(typeof(InspectorConfig))]
[TomlSerializable(typeof(NoiseConfig))]
[TomlSerializable(typeof(QuicServerConfig))]
[TomlSerializable(typeof(ServerUiConfig))]
[TomlSerializable(typeof(ClientUiConfig))]
[TomlSerializable(typeof(RelayConfig))]
[TomlSerializable(typeof(ConnectionPolicy))]
[TomlSerializable(typeof(QuicClientConfig))]
public sealed partial class TunnelSharpTomlContext : TomlSerializerContext;
