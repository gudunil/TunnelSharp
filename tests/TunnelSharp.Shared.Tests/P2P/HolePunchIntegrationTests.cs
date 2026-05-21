using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

[Trait("Category", "Integration")]
public sealed class HolePunchIntegrationTests
{
    [Fact]
    public async Task HolePunch_TwoLocalEndpoints_ConeNat_Succeeds()
    {
        using var udpA = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var udpB = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

        var localEPA = (IPEndPoint)udpA.Client.LocalEndPoint!;
        var localEPB = (IPEndPoint)udpB.Client.LocalEndPoint!;

        udpA.Client.ReceiveTimeout = 5000;
        udpB.Client.ReceiveTimeout = 5000;

        var punchBytes = Encoding.UTF8.GetBytes("PUNCH");
        var punchAckBytes = Encoding.UTF8.GetBytes("PUNCH_ACK");

        var tcsA = new TaskCompletionSource<bool>();
        var tcsB = new TaskCompletionSource<bool>();

        _ = Task.Run(async () =>
        {
            try
            {
                for (int i = 0; i < 50; i++)
                {
                    await udpA.SendAsync(punchBytes, localEPB);
                    await Task.Delay(10);
                }

                var result = await udpA.ReceiveAsync();
                if (HolePuncher.IsPunchMessage(result.Buffer) || HolePuncher.IsPunchAck(result.Buffer))
                {
                    await udpA.SendAsync(punchAckBytes, localEPB);
                    tcsA.SetResult(true);
                }
                else
                {
                    tcsA.SetResult(false);
                }
            }
            catch (Exception ex)
            {
                tcsA.SetException(ex);
            }
        });

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await udpB.ReceiveAsync();
                if (HolePuncher.IsPunchMessage(result.Buffer))
                {
                    await udpB.SendAsync(punchAckBytes, localEPA);
                    tcsB.SetResult(true);
                }
                else
                {
                    tcsB.SetResult(false);
                }
            }
            catch (Exception ex)
            {
                tcsB.SetException(ex);
            }
        });

        var resultA = await tcsA.Task;
        var resultB = await tcsB.Task;

        resultA.Should().BeTrue();
        resultB.Should().BeTrue();
    }

    [Fact]
    public async Task P2pSignalMessage_CandidateExchange_RoundTripThroughSerialization()
    {
        var senderId = "client-integration-test";
        var publicAddress = "203.0.113.1:5000";
        var natType = NatType.PortRestrictedCone;

        var message = P2pSignalMessage.CreateCandidateExchange(senderId, publicAddress, natType);
        var data = message.Serialize();
        var parsed = P2pSignalMessage.Deserialize(data);

        parsed.Type.Should().Be(P2pSignalType.CandidateExchange);
        parsed.SenderId.Should().Be(senderId);

        var candidateInfo = parsed.ParseCandidateInfo();
        candidateInfo.Should().NotBeNull();
        candidateInfo!.PublicAddress.Should().Be(publicAddress);
        candidateInfo.NatType.Should().Be(natType);
    }

    [Fact]
    public async Task P2pKeepAlive_SendAndReceive_BetweenTwoEndpoints()
    {
        using var udpA = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var udpB = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

        var epA = (IPEndPoint)udpA.Client.LocalEndPoint!;
        var epB = (IPEndPoint)udpB.Client.LocalEndPoint!;

        udpA.Client.ReceiveTimeout = 3000;
        udpB.Client.ReceiveTimeout = 3000;

        var loggerA = Substitute.For<ILogger>();
        var loggerB = Substitute.For<ILogger>();

        var keepAliveA = new P2pKeepAlive(udpA, epB, loggerA, TimeSpan.FromMilliseconds(200));
        var keepAliveB = new P2pKeepAlive(udpB, epA, loggerB, TimeSpan.FromMilliseconds(200));

        keepAliveA.Start();

        var receivedB = new TaskCompletionSource();
        _ = Task.Run(async () =>
        {
            try
            {
                while (!receivedB.Task.IsCompleted)
                {
                    var result = await udpB.ReceiveAsync();
                    if (P2pKeepAlive.IsKeepAliveMessage(result.Buffer))
                    {
                        keepAliveB.HandleMessage(result.Buffer, result.RemoteEndPoint);
                        receivedB.TrySetResult();
                    }
                }
            }
            catch
            {
            }
        });

        await receivedB.Task.WaitAsync(TimeSpan.FromSeconds(3));

        keepAliveA.Stop();
        keepAliveB.Stop();

        await keepAliveA.DisposeAsync();
        await keepAliveB.DisposeAsync();
    }

    [Fact]
    public async Task HolePuncher_PunchAsync_Timeout_ReturnsFailure()
    {
        var logger = Substitute.For<ILogger<HolePuncher>>();
        var puncher = new HolePuncher(logger);

        var localEP = new IPEndPoint(IPAddress.Loopback, 0);
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 19990);

        var result = await puncher.PunchAsync(
            localEP, remoteEP,
            NatType.FullCone, NatType.FullCone,
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.Error.Should().NotBeNull();
    }

    [Fact]
    public async Task HolePuncher_PunchAsync_Cancelled_ReturnsFailure()
    {
        var logger = Substitute.For<ILogger<HolePuncher>>();
        var puncher = new HolePuncher(logger);

        var localEP = new IPEndPoint(IPAddress.Loopback, 0);
        var remoteEP = new IPEndPoint(IPAddress.Loopback, 19989);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await puncher.PunchAsync(
            localEP, remoteEP,
            NatType.FullCone, NatType.FullCone,
            cts.Token);

        result.Success.Should().BeFalse();
    }
}
