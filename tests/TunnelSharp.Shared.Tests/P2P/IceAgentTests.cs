using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class IceCandidateTests
{
    [Fact]
    public void ComputePriority_Host_ReturnsHighestPriority()
    {
        var priority = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);

        priority.Should().Be((126L << 24) + (65535L << 8) + 255);
    }

    [Fact]
    public void ComputePriority_ServerReflexive_ReturnsLowerThanHost()
    {
        var hostPriority = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var srflxPriority = IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1);

        srflxPriority.Should().BeLessThan(hostPriority);
    }

    [Fact]
    public void ComputePriority_Relay_ReturnsLowestPriority()
    {
        var relayPriority = IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1);

        relayPriority.Should().Be((0L << 24) + (0L << 8) + 255);
    }

    [Fact]
    public void ComputePriority_PeerReflexive_BetweenHostAndSrflx()
    {
        var hostPriority = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var prflxPriority = IceCandidate.ComputePriority(IceCandidateType.PeerReflexive, 65535, 1);
        var srflxPriority = IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1);

        prflxPriority.Should().BeLessThan(hostPriority);
        prflxPriority.Should().BeGreaterThan(srflxPriority);
    }

    [Fact]
    public void ComputePriority_ComponentId2_LowerThanComponentId1()
    {
        var p1 = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var p2 = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 2);

        p2.Should().BeLessThan(p1);
        (p1 - p2).Should().Be(1);
    }

    [Fact]
    public void ComputePriority_Rfc5245Example()
    {
        var priority = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var typePref = IceCandidate.GetTypePreference(IceCandidateType.Host);

        var expected = (typePref << 24) + (65535 << 8) + (256 - 1);
        priority.Should().Be(expected);
    }

    [Fact]
    public void GetTypePreference_ReturnsCorrectValues()
    {
        IceCandidate.GetTypePreference(IceCandidateType.Host).Should().Be(126);
        IceCandidate.GetTypePreference(IceCandidateType.PeerReflexive).Should().Be(110);
        IceCandidate.GetTypePreference(IceCandidateType.ServerReflexive).Should().Be(100);
        IceCandidate.GetTypePreference(IceCandidateType.Relay).Should().Be(0);
    }

    [Fact]
    public void GetDefaultLocalPreference_RelayIsZero()
    {
        IceCandidate.GetDefaultLocalPreference(IceCandidateType.Relay).Should().Be(0);
        IceCandidate.GetDefaultLocalPreference(IceCandidateType.Host).Should().Be(65535);
        IceCandidate.GetDefaultLocalPreference(IceCandidateType.ServerReflexive).Should().Be(65535);
        IceCandidate.GetDefaultLocalPreference(IceCandidateType.PeerReflexive).Should().Be(65535);
    }

    [Fact]
    public void ComputePairPriority_ControllingHigher_ReturnsCorrectValue()
    {
        long controlling = 1000;
        long controlled = 500;

        var pairPriority = IceCandidate.ComputePairPriority(controlling, controlled);

        var min = Math.Min(controlling, controlled);
        var max = Math.Max(controlling, controlled);
        var expected = (min << 32) + (max << 1) + 1;
        pairPriority.Should().Be(expected);
    }

    [Fact]
    public void ComputePairPriority_ControlledHigher_ReturnsCorrectValue()
    {
        long controlling = 500;
        long controlled = 1000;

        var pairPriority = IceCandidate.ComputePairPriority(controlling, controlled);

        var min = Math.Min(controlling, controlled);
        var max = Math.Max(controlling, controlled);
        var expected = (min << 32) + (max << 1) + 0;
        pairPriority.Should().Be(expected);
    }

    [Fact]
    public void ComputePairPriority_SymmetricValues_TieBreakerIsZero()
    {
        long priority = 1000;
        var pairPriority = IceCandidate.ComputePairPriority(priority, priority);

        var expected = (priority << 32) + (priority << 1) + 0;
        pairPriority.Should().Be(expected);
    }

    [Fact]
    public void ComputePairPriority_HigherPairPrioritiesComeFirst()
    {
        var pair1 = IceCandidate.ComputePairPriority(1000, 500);
        var pair2 = IceCandidate.ComputePairPriority(500, 1000);

        pair1.Should().BeGreaterThan(pair2);
    }

    [Fact]
    public void ComputeFoundation_ReturnsConsistentFormat()
    {
        var addr = IPAddress.Parse("192.168.1.1");
        var foundation = IceCandidate.ComputeFoundation(IceCandidateType.Host, addr);

        foundation.Should().Be($"{(int)IceCandidateType.Host}-udp-192.168.1.1");
    }

    [Fact]
    public void ComputeFoundation_DifferentTypes_ReturnDifferentFoundations()
    {
        var addr = IPAddress.Parse("192.168.1.1");
        var f1 = IceCandidate.ComputeFoundation(IceCandidateType.Host, addr);
        var f2 = IceCandidate.ComputeFoundation(IceCandidateType.ServerReflexive, addr);

        f1.Should().NotBe(f2);
    }

    [Fact]
    public void ToSdpString_HostCandidate_ReturnsCorrectFormat()
    {
        var candidate = new IceCandidate(
            IceCandidateType.Host,
            IPAddress.Parse("192.168.1.1"),
            5000,
            2130706431,
            "1-udp-192.168.1.1",
            1);

        var sdp = candidate.ToSdpString();

        sdp.Should().Be("a=candidate:1-udp-192.168.1.1 1 udp 2130706431 192.168.1.1 5000 typ host");
    }

    [Fact]
    public void ToSdpString_SrflxCandidate_IncludesRelatedAddress()
    {
        var candidate = new IceCandidate(
            IceCandidateType.ServerReflexive,
            IPAddress.Parse("1.2.3.4"),
            6000,
            1694498815,
            "2-udp-1.2.3.4",
            1,
            relatedAddress: IPAddress.Parse("192.168.1.1"),
            relatedPort: 5000);

        var sdp = candidate.ToSdpString();

        sdp.Should().Contain("typ srflx");
        sdp.Should().Contain("raddr 192.168.1.1");
        sdp.Should().Contain("rport 5000");
    }

    [Fact]
    public void ToSdpString_RelayCandidate_IncludesRelatedAddress()
    {
        var candidate = new IceCandidate(
            IceCandidateType.Relay,
            IPAddress.Parse("5.6.7.8"),
            7000,
            255,
            "3-udp-5.6.7.8",
            1,
            relatedAddress: IPAddress.Parse("192.168.1.1"),
            relatedPort: 5000);

        var sdp = candidate.ToSdpString();

        sdp.Should().Contain("typ relay");
        sdp.Should().Contain("raddr 192.168.1.1");
        sdp.Should().Contain("rport 5000");
    }

    [Fact]
    public void FromSdpString_HostCandidate_ParsesCorrectly()
    {
        var sdp = "a=candidate:1-udp-192.168.1.1 1 udp 2130706431 192.168.1.1 5000 typ host";

        var candidate = IceCandidate.FromSdpString(sdp);

        candidate.Should().NotBeNull();
        candidate!.Type.Should().Be(IceCandidateType.Host);
        candidate.Address.Should().Be(IPAddress.Parse("192.168.1.1"));
        candidate.Port.Should().Be(5000);
        candidate.Priority.Should().Be(2130706431);
        candidate.Foundation.Should().Be("1-udp-192.168.1.1");
        candidate.ComponentId.Should().Be(1);
        candidate.RelatedAddress.Should().BeNull();
        candidate.RelatedPort.Should().BeNull();
    }

    [Fact]
    public void FromSdpString_SrflxCandidate_ParsesRelatedAddress()
    {
        var sdp = "a=candidate:2-udp-1.2.3.4 1 udp 1694498815 1.2.3.4 6000 typ srflx raddr 192.168.1.1 rport 5000";

        var candidate = IceCandidate.FromSdpString(sdp);

        candidate.Should().NotBeNull();
        candidate!.Type.Should().Be(IceCandidateType.ServerReflexive);
        candidate.RelatedAddress.Should().Be(IPAddress.Parse("192.168.1.1"));
        candidate.RelatedPort.Should().Be(5000);
    }

    [Fact]
    public void FromSdpString_RelayCandidate_ParsesCorrectly()
    {
        var sdp = "a=candidate:3-udp-5.6.7.8 1 udp 255 5.6.7.8 7000 typ relay raddr 192.168.1.1 rport 5000";

        var candidate = IceCandidate.FromSdpString(sdp);

        candidate.Should().NotBeNull();
        candidate!.Type.Should().Be(IceCandidateType.Relay);
        candidate.Address.Should().Be(IPAddress.Parse("5.6.7.8"));
        candidate.RelatedAddress.Should().Be(IPAddress.Parse("192.168.1.1"));
        candidate.RelatedPort.Should().Be(5000);
    }

    [Fact]
    public void FromSdpString_PeerReflexiveCandidate_ParsesCorrectly()
    {
        var sdp = "a=candidate:4-udp-9.8.7.6 1 udp 1862270975 9.8.7.6 8000 typ prflx";

        var candidate = IceCandidate.FromSdpString(sdp);

        candidate.Should().NotBeNull();
        candidate!.Type.Should().Be(IceCandidateType.PeerReflexive);
    }

    [Fact]
    public void FromSdpString_InvalidFormat_ReturnsNull()
    {
        IceCandidate.FromSdpString("").Should().BeNull();
        IceCandidate.FromSdpString("invalid").Should().BeNull();
        IceCandidate.FromSdpString("a=candidate:too few parts").Should().BeNull();
    }

    [Fact]
    public void FromSdpString_InvalidPort_ReturnsNull()
    {
        var sdp = "a=candidate:f 1 udp 100 1.2.3.4 notaport typ host";
        IceCandidate.FromSdpString(sdp).Should().BeNull();
    }

    [Fact]
    public void FromSdpString_InvalidAddress_ReturnsNull()
    {
        var sdp = "a=candidate:f 1 udp 100 not_an_ip 5000 typ host";
        IceCandidate.FromSdpString(sdp).Should().BeNull();
    }

    [Fact]
    public void FromSdpString_InvalidType_ReturnsNull()
    {
        var sdp = "a=candidate:f 1 udp 100 1.2.3.4 5000 typ invalid";
        IceCandidate.FromSdpString(sdp).Should().BeNull();
    }

    [Fact]
    public void ToSdpString_FromSdpString_RoundTrip()
    {
        var original = new IceCandidate(
            IceCandidateType.ServerReflexive,
            IPAddress.Parse("203.0.113.1"),
            12345,
            1694498815,
            "2-udp-203.0.113.1",
            1,
            relatedAddress: IPAddress.Parse("10.0.0.1"),
            relatedPort: 54321);

        var sdp = original.ToSdpString();
        var parsed = IceCandidate.FromSdpString(sdp);

        parsed.Should().NotBeNull();
        parsed!.Type.Should().Be(original.Type);
        parsed.Address.Should().Be(original.Address);
        parsed.Port.Should().Be(original.Port);
        parsed.Priority.Should().Be(original.Priority);
        parsed.Foundation.Should().Be(original.Foundation);
        parsed.ComponentId.Should().Be(original.ComponentId);
        parsed.RelatedAddress.Should().Be(original.RelatedAddress);
        parsed.RelatedPort.Should().Be(original.RelatedPort);
    }

    [Fact]
    public void SerializeCandidates_DeserializeCandidates_RoundTrip()
    {
        var candidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000,
                IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.Host, IPAddress.Parse("192.168.1.1")), 1),

            new(IceCandidateType.ServerReflexive, IPAddress.Parse("1.2.3.4"), 6000,
                IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.ServerReflexive, IPAddress.Parse("1.2.3.4")), 1,
                relatedAddress: IPAddress.Parse("192.168.1.1"), relatedPort: 5000),

            new(IceCandidateType.Relay, IPAddress.Parse("5.6.7.8"), 7000,
                IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.Relay, IPAddress.Parse("5.6.7.8")), 1,
                relatedAddress: IPAddress.Parse("192.168.1.1"), relatedPort: 5000)
        };

        var data = IceCandidate.SerializeCandidates(candidates);
        var deserialized = IceCandidate.DeserializeCandidates(data);

        deserialized.Should().HaveCount(3);
        deserialized[0].Type.Should().Be(IceCandidateType.Host);
        deserialized[0].Address.Should().Be(IPAddress.Parse("192.168.1.1"));
        deserialized[0].Port.Should().Be(5000);

        deserialized[1].Type.Should().Be(IceCandidateType.ServerReflexive);
        deserialized[1].RelatedAddress.Should().Be(IPAddress.Parse("192.168.1.1"));
        deserialized[1].RelatedPort.Should().Be(5000);

        deserialized[2].Type.Should().Be(IceCandidateType.Relay);
        deserialized[2].RelatedAddress.Should().Be(IPAddress.Parse("192.168.1.1"));
    }

    [Fact]
    public void SerializeCandidates_EmptyList_ReturnsEmptyDeserialized()
    {
        var candidates = new List<IceCandidate>();
        var data = IceCandidate.SerializeCandidates(candidates);
        var deserialized = IceCandidate.DeserializeCandidates(data);

        deserialized.Should().BeEmpty();
    }

    [Fact]
    public void ToString_ReturnsReadableFormat()
    {
        var candidate = new IceCandidate(
            IceCandidateType.Host,
            IPAddress.Parse("192.168.1.1"),
            5000,
            2130706431,
            "1-udp-192.168.1.1");

        candidate.ToString().Should().Contain("Host");
        candidate.ToString().Should().Contain("192.168.1.1");
        candidate.ToString().Should().Contain("5000");
    }
}

public sealed class IceResultTests
{
    [Fact]
    public void DirectConnection_IsDirectConnectionTrue()
    {
        using var udp = new UdpClient(0);
        var local = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1");
        var remote = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 6000, 1000, "f2");

        var result = new IceResult(local, remote, IceConnectionState.Connected, connectedUdpClient: udp);

        result.IsDirectConnection.Should().BeTrue();
        result.IsRelayConnection.Should().BeFalse();
        result.SelectedLocalCandidate.Should().BeSameAs(local);
        result.SelectedRemoteCandidate.Should().BeSameAs(remote);
    }

    [Fact]
    public void RelayConnection_IsRelayConnectionTrue()
    {
        var local = new IceCandidate(IceCandidateType.Relay, IPAddress.Loopback, 5000, 1000, "f1");
        var remote = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 6000, 1000, "f2");

        var turnLogger = Substitute.For<ILogger>();
        var turnClient = new TurnClient("localhost", 3478, "user", "pass", turnLogger);

        var result = new IceResult(local, remote, IceConnectionState.Connected, relayTurnClient: turnClient);

        result.IsDirectConnection.Should().BeFalse();
        result.IsRelayConnection.Should().BeTrue();
    }

    [Fact]
    public void FailedResult_NoConnectionObjects()
    {
        var local = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1");
        var remote = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 6000, 1000, "f2");

        var result = new IceResult(local, remote, IceConnectionState.Failed);

        result.IsDirectConnection.Should().BeFalse();
        result.IsRelayConnection.Should().BeFalse();
        result.ConnectedUdpClient.Should().BeNull();
        result.RelayTurnClient.Should().BeNull();
    }

    [Fact]
    public void ToString_ContainsStateInfo()
    {
        var local = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1");
        var remote = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 6000, 1000, "f2");

        var result = new IceResult(local, remote, IceConnectionState.Connected);

        result.ToString().Should().Contain("Connected");
    }
}

public sealed class IceAgentPriorityTests
{
    [Fact]
    public void BuildCandidatePairs_CreatesCorrectPairs()
    {
        var agent = CreateAgent();

        var local = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000, 1000, "f1"),
            new(IceCandidateType.ServerReflexive, IPAddress.Parse("1.2.3.4"), 6000, 800, "f2")
        };

        var remote = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("10.0.0.1"), 7000, 900, "f3"),
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(agent, local);

        agent.SetRemoteCandidates(remote);
        agent.BuildCandidatePairs();

        var sorted = agent.SortCandidatePairs();
        sorted.Should().HaveCount(2);
    }

    [Fact]
    public void SortCandidatePairs_HigherPriorityFirst()
    {
        var agent = CreateAgent();
        agent.SetControlling(true);

        var hostPrio = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var srflxPrio = IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1);
        var relayPrio = IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1);

        var local = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000, hostPrio, "f1"),
            new(IceCandidateType.ServerReflexive, IPAddress.Parse("1.2.3.4"), 6000, srflxPrio, "f2"),
            new(IceCandidateType.Relay, IPAddress.Parse("5.6.7.8"), 7000, relayPrio, "f3")
        };

        var remote = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("10.0.0.1"), 8000, hostPrio, "f4")
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(agent, local);

        agent.SetRemoteCandidates(remote);
        agent.BuildCandidatePairs();

        var sorted = agent.SortCandidatePairs();

        sorted.Should().BeInDescendingOrder(p => p.Priority);
    }

    [Fact]
    public void SortCandidatePairs_HostHostPair_HasHighestPriority()
    {
        var agent = CreateAgent();
        agent.SetControlling(true);

        var hostPrio = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var relayPrio = IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1);

        var local = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000, hostPrio, "f1"),
            new(IceCandidateType.Relay, IPAddress.Parse("5.6.7.8"), 7000, relayPrio, "f3")
        };

        var remote = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("10.0.0.1"), 8000, hostPrio, "f4")
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(agent, local);

        agent.SetRemoteCandidates(remote);
        agent.BuildCandidatePairs();

        var sorted = agent.SortCandidatePairs();

        sorted[0].Local.Type.Should().Be(IceCandidateType.Host);
        sorted[0].Remote.Type.Should().Be(IceCandidateType.Host);
    }

    [Fact]
    public void BuildCandidatePairs_FiltersDifferentAddressFamilies()
    {
        var agent = CreateAgent();

        var local = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000, 1000, "f1"),
        };

        var remote = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("::1"), 8000, 1000, "f4")
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(agent, local);

        agent.SetRemoteCandidates(remote);
        agent.BuildCandidatePairs();

        var sorted = agent.SortCandidatePairs();
        sorted.Should().BeEmpty("IPv4 and IPv6 candidates should not be paired");
    }

    private static IceAgent CreateAgent()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(stunServers, stunLogger);
        var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
        var holePuncher = new HolePuncher(holePuncherLogger);
        var logger = Substitute.For<ILogger<IceAgent>>();

        return new IceAgent(stunClient, null, holePuncher, logger);
    }
}

public sealed class IceConnectionStateTests
{
    [Fact]
    public void IceConnectionState_EnumValues_AreCorrect()
    {
        ((int)IceConnectionState.New).Should().Be(0);
        ((int)IceConnectionState.Gathering).Should().Be(1);
        ((int)IceConnectionState.Checking).Should().Be(2);
        ((int)IceConnectionState.Connected).Should().Be(3);
        ((int)IceConnectionState.Failed).Should().Be(4);
        ((int)IceConnectionState.Disconnected).Should().Be(5);
    }
}

public sealed class IceCandidatePairTests
{
    [Fact]
    public void Constructor_SetsProperties()
    {
        var local = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1");
        var remote = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 6000, 900, "f2");

        var pair = new IceCandidatePair(local, remote, 5000);

        pair.Local.Should().BeSameAs(local);
        pair.Remote.Should().BeSameAs(remote);
        pair.Priority.Should().Be(5000);
        pair.State.Should().Be(IceCandidatePairState.Waiting);
        pair.Result.Should().BeNull();
    }

    [Fact]
    public void State_CanBeUpdated()
    {
        var local = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1");
        var remote = new IceCandidate(IceCandidateType.Host, IPAddress.Loopback, 6000, 900, "f2");

        var pair = new IceCandidatePair(local, remote, 5000);

        pair.State = IceCandidatePairState.InProgress;
        pair.State.Should().Be(IceCandidatePairState.InProgress);

        pair.State = IceCandidatePairState.Succeeded;
        pair.State.Should().Be(IceCandidatePairState.Succeeded);

        pair.State = IceCandidatePairState.Failed;
        pair.State.Should().Be(IceCandidatePairState.Failed);
    }
}

public sealed class IceAgentStateTests
{
    [Fact]
    public void InitialState_IsNew()
    {
        var agent = CreateAgent();
        agent.State.Should().Be(IceConnectionState.New);
    }

    [Fact]
    public void SetRemoteCandidates_EmptyList_ThrowsArgumentException()
    {
        var agent = CreateAgent();
        var act = () => agent.SetRemoteCandidates([]);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SetRemoteCandidates_SetsCandidates()
    {
        var agent = CreateAgent();
        var candidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1")
        };

        agent.SetRemoteCandidates(candidates);

        agent.RemoteCandidates.Should().HaveCount(1);
    }

    [Fact]
    public void StartConnectivityChecks_NoLocalCandidates_ThrowsInvalidOperationException()
    {
        var agent = CreateAgent();
        var candidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1")
        };
        agent.SetRemoteCandidates(candidates);

        var act = () => agent.StartConnectivityChecksAsync(CancellationToken.None);

        act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void StartConnectivityChecks_NoRemoteCandidates_ThrowsInvalidOperationException()
    {
        var agent = CreateAgent();

        var localCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Loopback, 5000, 1000, "f1")
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(agent, localCandidates);

        var act = () => agent.StartConnectivityChecksAsync(CancellationToken.None);

        act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void SetControlling_SetsFlag()
    {
        var agent = CreateAgent();
        agent.SetControlling(true);

        agent.GetType().GetField("_isControlling",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .GetValue(agent).Should().Be(true);
    }

    private static IceAgent CreateAgent()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(stunServers, stunLogger);
        var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
        var holePuncher = new HolePuncher(holePuncherLogger);
        var logger = Substitute.For<ILogger<IceAgent>>();

        return new IceAgent(stunClient, null, holePuncher, logger);
    }
}
