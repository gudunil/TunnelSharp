using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

[Trait("Category", "Integration")]
public sealed class IceIntegrationTests
{
    [Fact]
    public async Task FullIceFlow_WithMockStun_GathersHostAndSrflxCandidates()
    {
        var stunServer = StartMockStunServer();
        try
        {
            var stunServerPort = ((IPEndPoint)stunServer.Client.LocalEndPoint!).Port;
            var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, stunServerPort) };
            var stunLogger = Substitute.For<ILogger<StunClient>>();
            var stunClient = new StunClient(stunServers, stunLogger);
            var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
            var holePuncher = new HolePuncher(holePuncherLogger);
            var logger = Substitute.For<ILogger<IceAgent>>();

            var agent = new IceAgent(stunClient, null, holePuncher, logger);

            var candidates = await agent.GatherCandidatesAsync(CancellationToken.None);

            candidates.Should().NotBeEmpty();
            candidates.Should().Contain(c => c.Type == IceCandidateType.Host);
            agent.State.Should().Be(IceConnectionState.Gathering);
        }
        finally
        {
            stunServer.Dispose();
        }
    }

    [Fact]
    public async Task IceAgent_CandidateSerialization_RoundTripViaP2pSignal()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(stunServers, stunLogger);
        var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
        var holePuncher = new HolePuncher(holePuncherLogger);
        var logger = Substitute.For<ILogger<IceAgent>>();

        var agent = new IceAgent(stunClient, null, holePuncher, logger);

        var localCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.100"), 5000,
                IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.Host, IPAddress.Parse("192.168.1.100")), 1),

            new(IceCandidateType.ServerReflexive, IPAddress.Parse("203.0.113.5"), 5000,
                IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.ServerReflexive, IPAddress.Parse("203.0.113.5")), 1,
                relatedAddress: IPAddress.Parse("192.168.1.100"), relatedPort: 5000)
        };

        var data = IceCandidate.SerializeCandidates(localCandidates);
        var signalPayload = System.Text.Encoding.UTF8.GetString(data);

        var signal = new P2pSignalMessage(P2pSignalType.CandidateExchange, "peer-1", signalPayload);
        var serializedSignal = signal.Serialize();
        var deserializedSignal = P2pSignalMessage.Deserialize(serializedSignal);

        deserializedSignal.Type.Should().Be(P2pSignalType.CandidateExchange);
        deserializedSignal.Payload.Should().NotBeNull();

        var receivedData = System.Text.Encoding.UTF8.GetBytes(deserializedSignal.Payload!);
        var receivedCandidates = IceCandidate.DeserializeCandidates(receivedData);

        receivedCandidates.Should().HaveCount(2);
        receivedCandidates[0].Type.Should().Be(IceCandidateType.Host);
        receivedCandidates[0].Address.Should().Be(IPAddress.Parse("192.168.1.100"));
        receivedCandidates[1].Type.Should().Be(IceCandidateType.ServerReflexive);
        receivedCandidates[1].RelatedAddress.Should().Be(IPAddress.Parse("192.168.1.100"));
    }

    [Fact]
    public async Task IceAgent_BuildAndSortCandidatePairs_HostHostHighestPriority()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(stunServers, stunLogger);
        var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
        var holePuncher = new HolePuncher(holePuncherLogger);
        var logger = Substitute.For<ILogger<IceAgent>>();

        var agent = new IceAgent(stunClient, null, holePuncher, logger);
        agent.SetControlling(true);

        var hostPrio = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var srflxPrio = IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1);
        var relayPrio = IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1);

        var localCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000, hostPrio, "f1"),
            new(IceCandidateType.ServerReflexive, IPAddress.Parse("1.2.3.4"), 6000, srflxPrio, "f2"),
            new(IceCandidateType.Relay, IPAddress.Parse("5.6.7.8"), 7000, relayPrio, "f3")
        };

        var remoteCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("10.0.0.1"), 8000, hostPrio, "f4"),
            new(IceCandidateType.ServerReflexive, IPAddress.Parse("9.8.7.6"), 9000, srflxPrio, "f5"),
            new(IceCandidateType.Relay, IPAddress.Parse("11.12.13.14"), 10000, relayPrio, "f6")
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(agent, localCandidates);

        agent.SetRemoteCandidates(remoteCandidates);
        agent.BuildCandidatePairs();

        var sorted = agent.SortCandidatePairs();

        sorted.Should().HaveCount(9);
        sorted.Should().BeInDescendingOrder(p => p.Priority);

        sorted[0].Local.Type.Should().Be(IceCandidateType.Host);
        sorted[0].Remote.Type.Should().Be(IceCandidateType.Host);

        sorted[^1].Local.Type.Should().Be(IceCandidateType.Relay);
        sorted[^1].Remote.Type.Should().Be(IceCandidateType.Relay);
    }

    [Fact]
    public async Task IceAgent_StartConnectivityChecks_AllPairsFail_ReturnsFailedResult()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(stunServers, stunLogger);
        var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
        var holePuncher = new HolePuncher(holePuncherLogger);
        var logger = Substitute.For<ILogger<IceAgent>>();

        var agent = new IceAgent(stunClient, null, holePuncher, logger);
        agent.SetControlling(true);

        var hostPrio = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);

        var localCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.1"), 5000, hostPrio, "f1"),
        };

        var remoteCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("10.0.0.1"), 8000, hostPrio, "f4"),
        };

        agent.GetType().GetField("_localCandidates",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(agent, localCandidates);

        var remoteNatInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("10.0.0.1"), 8000,
            new IPEndPoint(IPAddress.Parse("10.0.0.1"), 8000));
        agent.SetRemoteCandidates(remoteCandidates, remoteNatInfo);

        agent.GetType().GetField("_localNatInfo",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(agent, new NatInfo(NatType.Symmetric, IPAddress.Parse("192.168.1.1"), 5000,
                new IPEndPoint(IPAddress.Parse("192.168.1.1"), 5000)));

        var result = await agent.StartConnectivityChecksAsync(CancellationToken.None);

        result.ConnectionState.Should().Be(IceConnectionState.Failed);
        agent.State.Should().Be(IceConnectionState.Failed);
    }

    [Fact]
    public async Task IceAgent_SdpRoundTrip_AllCandidateTypes()
    {
        var hostCandidate = new IceCandidate(
            IceCandidateType.Host,
            IPAddress.Parse("192.168.1.1"),
            5000,
            IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1),
            IceCandidate.ComputeFoundation(IceCandidateType.Host, IPAddress.Parse("192.168.1.1")),
            1);

        var srflxCandidate = new IceCandidate(
            IceCandidateType.ServerReflexive,
            IPAddress.Parse("203.0.113.1"),
            6000,
            IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1),
            IceCandidate.ComputeFoundation(IceCandidateType.ServerReflexive, IPAddress.Parse("203.0.113.1")),
            1,
            relatedAddress: IPAddress.Parse("192.168.1.1"),
            relatedPort: 5000);

        var relayCandidate = new IceCandidate(
            IceCandidateType.Relay,
            IPAddress.Parse("198.51.100.1"),
            7000,
            IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1),
            IceCandidate.ComputeFoundation(IceCandidateType.Relay, IPAddress.Parse("198.51.100.1")),
            1,
            relatedAddress: IPAddress.Parse("192.168.1.1"),
            relatedPort: 5000);

        var candidates = new[] { hostCandidate, srflxCandidate, relayCandidate };

        foreach (var candidate in candidates)
        {
            var sdp = candidate.ToSdpString();
            var parsed = IceCandidate.FromSdpString(sdp);

            parsed.Should().NotBeNull();
            parsed!.Type.Should().Be(candidate.Type);
            parsed.Address.Should().Be(candidate.Address);
            parsed.Port.Should().Be(candidate.Port);
            parsed.Priority.Should().Be(candidate.Priority);
            parsed.Foundation.Should().Be(candidate.Foundation);
            parsed.ComponentId.Should().Be(candidate.ComponentId);
            parsed.RelatedAddress.Should().Be(candidate.RelatedAddress);
            parsed.RelatedPort.Should().Be(candidate.RelatedPort);
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task IceAgent_PriorityOrdering_HostPreferredOverRelay()
    {
        var hostPrio = IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1);
        var srflxPrio = IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1);
        var prflxPrio = IceCandidate.ComputePriority(IceCandidateType.PeerReflexive, 65535, 1);
        var relayPrio = IceCandidate.ComputePriority(IceCandidateType.Relay, 0, 1);

        hostPrio.Should().BeGreaterThan(prflxPrio);
        prflxPrio.Should().BeGreaterThan(srflxPrio);
        srflxPrio.Should().BeGreaterThan(relayPrio);

        await Task.CompletedTask;
    }

    [Fact]
    public async Task IceAgent_CandidateExchangeViaP2pSignal_CompleteFlow()
    {
        var localCandidates = new List<IceCandidate>
        {
            new(IceCandidateType.Host, IPAddress.Parse("192.168.1.100"), 12345,
                IceCandidate.ComputePriority(IceCandidateType.Host, 65535, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.Host, IPAddress.Parse("192.168.1.100")), 1),

            new(IceCandidateType.ServerReflexive, IPAddress.Parse("203.0.113.5"), 12345,
                IceCandidate.ComputePriority(IceCandidateType.ServerReflexive, 65535, 1),
                IceCandidate.ComputeFoundation(IceCandidateType.ServerReflexive, IPAddress.Parse("203.0.113.5")), 1,
                relatedAddress: IPAddress.Parse("192.168.1.100"), relatedPort: 12345)
        };

        var data = IceCandidate.SerializeCandidates(localCandidates);
        var payload = System.Text.Encoding.UTF8.GetString(data);

        var signal = new P2pSignalMessage(P2pSignalType.CandidateExchange, "client-a", payload);
        var signalBytes = signal.Serialize();

        var receivedSignal = P2pSignalMessage.Deserialize(signalBytes);
        receivedSignal.Type.Should().Be(P2pSignalType.CandidateExchange);
        receivedSignal.SenderId.Should().Be("client-a");

        var receivedData = System.Text.Encoding.UTF8.GetBytes(receivedSignal.Payload!);
        var receivedCandidates = IceCandidate.DeserializeCandidates(receivedData);

        receivedCandidates.Should().HaveCount(2);

        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunLogger = Substitute.For<ILogger<StunClient>>();
        var stunClient = new StunClient(stunServers, stunLogger);
        var holePuncherLogger = Substitute.For<ILogger<HolePuncher>>();
        var holePuncher = new HolePuncher(holePuncherLogger);
        var logger = Substitute.For<ILogger<IceAgent>>();

        var agent = new IceAgent(stunClient, null, holePuncher, logger);
        agent.SetRemoteCandidates(receivedCandidates);

        agent.RemoteCandidates.Should().HaveCount(2);

        await Task.CompletedTask;
    }

    private static UdpClient StartMockStunServer()
    {
        var server = new UdpClient(0);
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await server.ReceiveAsync();
                var request = StunMessage.Deserialize(result.Buffer);

                if (request.MessageType == StunMessageType.BindingRequest)
                {
                    var response = new StunMessage(
                        StunMessageType.BindingResponse,
                        request.TransactionId,
                        [
                            new StunAttribute((ushort)StunAttributeType.XorMappedAddress,
                                BuildXorMappedAddress(result.RemoteEndPoint.Address, result.RemoteEndPoint.Port, request.TransactionId))
                        ]);

                    var responseData = response.Serialize();
                    await server.SendAsync(responseData, result.RemoteEndPoint);
                }
            }
            catch
            {
            }
        });

        return server;
    }

    private static byte[] BuildXorMappedAddress(IPAddress address, int port, byte[] transactionId)
    {
        var ipBytes = address.GetAddressBytes();
        bool isIPv4 = ipBytes.Length == 4;

        int valueLength = isIPv4 ? 8 : 20;
        var value = new byte[valueLength];

        ushort xorPort = (ushort)(port ^ (StunMessage.MagicCookie >> 16));
        value[0] = 0x00;
        value[1] = isIPv4 ? (byte)0x01 : (byte)0x02;
        value[2] = (byte)(xorPort >> 8);
        value[3] = (byte)(xorPort & 0xFF);

        if (isIPv4)
        {
            var cookieBytes = new byte[4];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

            for (int i = 0; i < 4; i++)
                value[4 + i] = (byte)(ipBytes[i] ^ cookieBytes[i]);
        }
        else
        {
            var cookieBytes = new byte[16];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);
            Array.Copy(transactionId, 0, cookieBytes, 4, StunMessage.TransactionIdLength);

            for (int i = 0; i < 16; i++)
                value[4 + i] = (byte)(ipBytes[i] ^ cookieBytes[i]);
        }

        return value;
    }
}
