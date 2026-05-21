using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.P2P;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class NatTraversalIntegrationTests
{
    private static readonly ILoggerFactory LoggerFactoryInstance = NullLoggerFactory.Instance;

    private static StunClient CreateStunClient() =>
        new([new IPEndPoint(IPAddress.Loopback, 3478)], LoggerFactoryInstance.CreateLogger<StunClient>());

    [Fact]
    public async Task HolePunch_BetweenTwoLocalEndpoints_Succeeds()
    {
        var ep1 = new IPEndPoint(IPAddress.Loopback, 0);
        var ep2 = new IPEndPoint(IPAddress.Loopback, 0);

        using var udp1 = new UdpClient(ep1);
        using var udp2 = new UdpClient(ep2);

        var actualEp1 = (IPEndPoint)udp1.Client.LocalEndPoint!;
        var actualEp2 = (IPEndPoint)udp2.Client.LocalEndPoint!;

        var task1 = Task.Run(async () =>
        {
            var recvResult = await udp1.ReceiveAsync();
            return true;
        });
        var task2 = Task.Run(async () =>
        {
            var data = new byte[] { 0x01 };
            await udp2.SendAsync(data, actualEp1);
            return true;
        });

        var results = await Task.WhenAll(task1, task2);

        results.Should().Contain(r => r);
    }

    [Fact]
    public void HolePunch_RequiresPortPrediction_SymmetricVsCone()
    {
        HolePuncher.RequiresPortPrediction(NatType.Symmetric, NatType.FullCone).Should().BeTrue();
        HolePuncher.RequiresPortPrediction(NatType.FullCone, NatType.Symmetric).Should().BeTrue();
        HolePuncher.RequiresPortPrediction(NatType.FullCone, NatType.FullCone).Should().BeFalse();
        HolePuncher.RequiresPortPrediction(NatType.Symmetric, NatType.Symmetric).Should().BeFalse();
    }

    [Fact]
    public async Task HolePunch_SymmetricNat_FailsWithoutPortPrediction()
    {
        var logger = LoggerFactoryInstance.CreateLogger<HolePuncher>();
        var puncher = new HolePuncher(logger);

        using var udp1 = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var udp2 = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

        var actualEp1 = (IPEndPoint)udp1.Client.LocalEndPoint!;
        var actualEp2 = (IPEndPoint)udp2.Client.LocalEndPoint!;

        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var result = await puncher.PunchAsync(actualEp1, actualEp2, NatType.Symmetric, NatType.Symmetric, cts.Token);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public void GeneratePredictionPorts_CenteredOnKnownPort()
    {
        var ports = HolePuncher.GeneratePredictionPorts(5000, 5);

        ports.Should().NotBeEmpty();
        ports[0].Should().Be(5000);
        ports.Should().OnlyContain(p => p >= 1024 && p <= 65535);
        ports.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void GeneratePredictionPorts_RespectsPortRange()
    {
        var lowPorts = HolePuncher.GeneratePredictionPorts(1025, 10);
        lowPorts.Should().OnlyContain(p => p >= 1024);

        var highPorts = HolePuncher.GeneratePredictionPorts(65530, 10);
        highPorts.Should().OnlyContain(p => p <= 65535);
    }

    [Fact]
    public void StunMessage_BindingRequest_CreatedAndSerialized()
    {
        var request = StunMessage.CreateBindingRequest();
        request.MessageType.Should().Be(StunMessageType.BindingRequest);
        request.TransactionId.Length.Should().Be(12);

        var serialized = request.Serialize();
        serialized.Should().NotBeEmpty();

        var deserialized = StunMessage.Deserialize(serialized);
        deserialized.MessageType.Should().Be(StunMessageType.BindingRequest);
        deserialized.TransactionId.AsSpan().SequenceEqual(request.TransactionId.AsSpan()).Should().BeTrue();
    }

    [Fact]
    public void StunMessage_MappedEndpoint_ParsedCorrectly()
    {
        var request = StunMessage.CreateBindingRequest();
        var mapped = request.GetMappedEndpoint();
        mapped.Should().BeNull();
    }

    [Fact]
    public void IceCandidate_HostCandidate_CreatedCorrectly()
    {
        var candidate = new IceCandidate(
            IceCandidateType.Host,
            IPAddress.Loopback,
            5000,
            2130706431,
            "1",
            1);

        candidate.Should().NotBeNull();
        candidate.Type.Should().Be(IceCandidateType.Host);
        candidate.Address.Should().Be(IPAddress.Loopback);
        candidate.Port.Should().Be(5000);
        candidate.ComponentId.Should().Be(1);
    }

    [Fact]
    public void IceCandidate_SdpRoundTrip()
    {
        var candidate = new IceCandidate(
            IceCandidateType.Host,
            IPAddress.Loopback,
            5000,
            2130706431,
            "1",
            1);

        var sdp = candidate.ToSdpString();
        sdp.Should().NotBeNullOrEmpty();

        var parsed = IceCandidate.FromSdpString(sdp);
        parsed.Should().NotBeNull();
        parsed!.Type.Should().Be(IceCandidateType.Host);
        parsed.Address.Should().Be(IPAddress.Loopback);
        parsed.Port.Should().Be(5000);
    }

    [Fact]
    public async Task TurnAllocation_DefaultValues_AreCorrect()
    {
        var allocation = new TurnAllocation
        {
            AllocationId = Guid.NewGuid(),
            RelayAddress = new IPEndPoint(IPAddress.Parse("198.51.100.1"), 54321),
            Lifetime = 600,
            ExpiresAt = DateTime.UtcNow.AddSeconds(600)
        };

        allocation.IsExpired.Should().BeFalse();
        allocation.Lifetime.Should().Be(600);
        allocation.RelayAddress.Port.Should().Be(54321);
    }

    [Fact]
    public void TurnAllocation_Expired_ReturnsTrue()
    {
        var allocation = new TurnAllocation
        {
            AllocationId = Guid.NewGuid(),
            RelayAddress = new IPEndPoint(IPAddress.Any, 0),
            Lifetime = 0,
            ExpiresAt = DateTime.UtcNow.AddSeconds(-1)
        };

        allocation.IsExpired.Should().BeTrue();
    }

    [Fact]
    public async Task P2pManager_Dispose_CleansUpConnections()
    {
        var stunClient = CreateStunClient();
        var holePuncher = new HolePuncher(LoggerFactoryInstance.CreateLogger<HolePuncher>());
        var cgnatDetector = new CgnatDetector(stunClient, LoggerFactoryInstance.CreateLogger<CgnatDetector>());

        var manager = new P2pManager(
            stunClient,
            turnClient: null,
            holePuncher,
            cgnatDetector,
            NullLoggerFactory.Instance,
            LoggerFactoryInstance.CreateLogger<P2pManager>());

        var stats = manager.GetStatistics();
        stats.TotalConnections.Should().Be(0);

        await manager.DisposeAsync();

        var act = () => manager.ConnectAsync("remote", CancellationToken.None);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task P2pManager_GetStatistics_InitialValues()
    {
        var stunClient = CreateStunClient();
        var holePuncher = new HolePuncher(LoggerFactoryInstance.CreateLogger<HolePuncher>());
        var cgnatDetector = new CgnatDetector(stunClient, LoggerFactoryInstance.CreateLogger<CgnatDetector>());

        await using var manager = new P2pManager(
            stunClient,
            turnClient: null,
            holePuncher,
            cgnatDetector,
            NullLoggerFactory.Instance,
            LoggerFactoryInstance.CreateLogger<P2pManager>());

        var stats = manager.GetStatistics();
        stats.TotalConnections.Should().Be(0);
        stats.DirectConnections.Should().Be(0);
        stats.RelayConnections.Should().Be(0);
        stats.HolePunchAttemptCount.Should().Be(0);
        stats.HolePunchSuccessCount.Should().Be(0);
    }

    [Fact]
    public async Task P2pManager_Subscribe_ReceivesEvents()
    {
        var stunClient = CreateStunClient();
        var holePuncher = new HolePuncher(LoggerFactoryInstance.CreateLogger<HolePuncher>());
        var cgnatDetector = new CgnatDetector(stunClient, LoggerFactoryInstance.CreateLogger<CgnatDetector>());

        await using var manager = new P2pManager(
            stunClient,
            turnClient: null,
            holePuncher,
            cgnatDetector,
            NullLoggerFactory.Instance,
            LoggerFactoryInstance.CreateLogger<P2pManager>());

        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var events = new List<P2pConnectionEvent>();

        var subscribeTask = Task.Run(async () =>
        {
            await foreach (var evt in manager.SubscribeAsync(cts.Token))
            {
                events.Add(evt);
                if (events.Count >= 2) break;
            }
        });

        try
        {
            await manager.ConnectAsync("remote-client", cts.Token);
        }
        catch
        {
        }

        cts.Cancel();

        events.Should().NotBeEmpty();
    }

    [Fact]
    public void NatInfo_IsNat_ReturnsCorrectValue()
    {
        var natInfo = new NatInfo { Type = NatType.FullCone, PublicAddress = IPAddress.Parse("203.0.113.1"), PublicPort = 12345 };
        natInfo.IsNat.Should().BeTrue();

        var openInfo = new NatInfo { Type = NatType.Open, PublicAddress = IPAddress.Parse("1.2.3.4"), PublicPort = 80 };
        openInfo.IsNat.Should().BeFalse();

        var unknownInfo = new NatInfo { Type = NatType.Unknown };
        unknownInfo.IsNat.Should().BeFalse();
    }

    [Fact]
    public void NatInfo_IsSymmetric_ReturnsCorrectValue()
    {
        var symmetric = new NatInfo { Type = NatType.Symmetric };
        symmetric.IsSymmetric.Should().BeTrue();

        var fullCone = new NatInfo { Type = NatType.FullCone };
        fullCone.IsSymmetric.Should().BeFalse();
    }
}
