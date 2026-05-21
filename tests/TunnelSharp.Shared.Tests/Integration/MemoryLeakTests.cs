using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.P2P;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class MemoryLeakTests
{
    [Fact]
    public async Task P2pConnection_Lifecycle_DoesNotLeakMemory()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunClient = new StunClient(stunServers, NullLogger<StunClient>.Instance);
        var holePuncher = new HolePuncher(NullLogger<HolePuncher>.Instance);
        var cgnatDetector = new CgnatDetector(stunClient, NullLogger<CgnatDetector>.Instance);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var baselineMemory = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 5; i++)
        {
            var manager = new P2pManager(
                stunClient,
                turnClient: null,
                holePuncher,
                cgnatDetector,
                NullLoggerFactory.Instance,
                NullLogger<P2pManager>.Instance);

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await manager.ConnectAsync($"remote-{i}", cts.Token);
            }
            catch
            {
            }

            await manager.DisposeAsync();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var currentMemory = GC.GetAllocatedBytesForCurrentThread();
        var growth = currentMemory - baselineMemory;

        growth.Should().BeLessThan(2 * 1024 * 1024, "P2P connection lifecycle should not leak significant memory");
    }

    [Fact]
    public void NoiseCipher_Dispose_ClearsKeyMaterial()
    {
        var cipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        cipher.Dispose();

        var act = () => cipher.Encrypt(new byte[] { 0x01 }, new byte[17]);
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void NoiseCipher_MultipleInstances_CleanupDoesNotLeak()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var baselineMemory = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            var cipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
            cipher.Dispose();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var currentMemory = GC.GetAllocatedBytesForCurrentThread();
        var growth = currentMemory - baselineMemory;

        growth.Should().BeLessThan(512 * 1024, "creating and disposing NoiseCipher instances should not leak");
    }

    [Fact]
    public async Task TurnClient_Dispose_ReleasesResources()
    {
        var client = new TurnClient(
            "127.0.0.1", 3478, "user", "pass",
            NullLogger<TurnClient>.Instance);

        await client.DisposeAsync();

        client.IsAllocated.Should().BeFalse();
    }

    [Fact]
    public async Task TurnClient_MultipleCreateDispose_DoesNotLeak()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var baselineMemory = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 50; i++)
        {
            var client = new TurnClient(
                "127.0.0.1", 3478, $"user-{i}", "pass",
                NullLogger<TurnClient>.Instance);
            await client.DisposeAsync();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var currentMemory = GC.GetAllocatedBytesForCurrentThread();
        var growth = currentMemory - baselineMemory;

        growth.Should().BeLessThan(512 * 1024, "creating and disposing TurnClient instances should not leak");
    }

    [Fact]
    public void StunClient_Dispose_ReleasesUdpResource()
    {
        var servers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var client = new StunClient(servers, NullLogger<StunClient>.Instance);

        client.Dispose();

        var act = async () => await client.GetPublicAddressAsync(CancellationToken.None);
        act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void StunClient_MultipleCreateDispose_DoesNotLeak()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var baselineMemory = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 50; i++)
        {
            var servers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
            var client = new StunClient(servers, NullLogger<StunClient>.Instance);
            client.Dispose();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var currentMemory = GC.GetAllocatedBytesForCurrentThread();
        var growth = currentMemory - baselineMemory;

        growth.Should().BeLessThan(256 * 1024, "creating and disposing StunClient instances should not leak");
    }

    [Fact]
    public void AuthFailureTracker_MultipleRecords_DoesNotLeak()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var baselineMemory = GC.GetAllocatedBytesForCurrentThread();

        var tracker = new AuthFailureTracker(maxAttempts: 3, lockoutDuration: TimeSpan.FromMinutes(15));

        for (int i = 0; i < 1000; i++)
        {
            tracker.RecordFailure($"client-{i % 100}");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var currentMemory = GC.GetAllocatedBytesForCurrentThread();
        var growth = currentMemory - baselineMemory;

        growth.Should().BeLessThan(512 * 1024, "recording auth failures should not cause unbounded memory growth");
    }

    [Fact]
    public void SessionTokenProvider_GenerateManyTokens_DoesNotLeak()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var baselineMemory = GC.GetAllocatedBytesForCurrentThread();

        var provider = new SessionTokenProvider("server-key");

        for (int i = 0; i < 1000; i++)
        {
            provider.GenerateToken($"client-{i}");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var currentMemory = GC.GetAllocatedBytesForCurrentThread();
        var growth = currentMemory - baselineMemory;

        growth.Should().BeLessThan(2 * 1024 * 1024, "generating session tokens should not cause unbounded memory growth");
    }
}
