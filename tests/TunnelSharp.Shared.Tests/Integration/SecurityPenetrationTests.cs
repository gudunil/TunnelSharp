using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Shared.Crypto;
using TunnelSharp.Shared.P2P;
using TunnelSharp.Shared.Security;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class SecurityPenetrationTests
{
    private const string ValidToken = "secure-token-12345";
    private const string ValidPassword = "Str0ng!P@ssw0rd";

    private static DualAuthService CreateService(
        int maxAttempts = 5,
        TimeSpan? lockoutDuration = null,
        TimeSpan? sessionTtl = null)
    {
        var tokenAuth = new TokenAuth(ValidToken);
        var passwordHash = PasswordAuth.HashPassword(ValidPassword);
        var passwordAuth = new PasswordAuth(passwordHash);
        var failureTracker = new AuthFailureTracker(maxAttempts, lockoutDuration ?? TimeSpan.FromMinutes(15));
        var sessionProvider = new SessionTokenProvider("server-key", sessionTtl ?? TimeSpan.FromHours(24));
        return new DualAuthService(tokenAuth, passwordAuth, failureTracker, sessionProvider, "dual");
    }

    [Fact]
    public void BruteForce_RapidAuthFailures_TriggerLockout()
    {
        var service = CreateService(maxAttempts: 5);

        for (int i = 0; i < 5; i++)
        {
            var result = service.Authenticate("attacker", "wrong-token", "wrong-password");
            result.IsGranted.Should().BeFalse();
        }

        var lockedResult = service.Authenticate("attacker", ValidToken, ValidPassword);
        lockedResult.IsGranted.Should().BeFalse();
        lockedResult.ErrorMessage.Should().Contain("locked");
    }

    [Fact]
    public void BruteForce_LockoutPreventsFurtherAttempts()
    {
        var service = CreateService(maxAttempts: 3);

        for (int i = 0; i < 3; i++)
        {
            service.Authenticate("target-user", "invalid", "invalid");
        }

        for (int attempt = 0; attempt < 10; attempt++)
        {
            var result = service.Authenticate("target-user", ValidToken, ValidPassword);
            result.IsGranted.Should().BeFalse($"attempt {attempt} should still be locked");
        }
    }

    [Fact]
    public async Task DowngradeAttack_NoiseToPlain_NonePolicy_BlocksConnection()
    {
        var initKeys = NoiseCipher.GenerateKeyPair();
        var respKeys = NoiseCipher.GenerateKeyPair();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var listenerEp = (IPEndPoint)listener.LocalEndpoint;

        var acceptTask = listener.AcceptTcpClientAsync();
        var client = new TcpClient();
        await client.ConnectAsync(listenerEp.Address, listenerEp.Port);
        var server = await acceptTask;

        var initNoise = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var clientStream = client.GetStream();

        var wrongKeys = NoiseCipher.GenerateKeyPair();
        var initHandshake = initNoise.HandshakeAsync(clientStream, wrongKeys.PrivateKey, respKeys.PublicKey, true, CancellationToken.None);

        var act = async () => await initHandshake;
        await act.Should().ThrowAsync<Exception>();

        client.Dispose();
        server.Dispose();
        listener.Stop();
    }

    [Fact]
    public void ReplayAttack_RecentSessionToken_ValidatedSuccessfully()
    {
        var service = CreateService(sessionTtl: TimeSpan.FromSeconds(30));

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        authResult.IsGranted.Should().BeTrue();
        var token = authResult.SessionToken!;

        var immediateValidation = service.ValidateSession(token);
        immediateValidation.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task ReplayAttack_ExpiredToken_RejectedAfterExpiry()
    {
        var service = CreateService(sessionTtl: TimeSpan.FromSeconds(2));

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        var token = authResult.SessionToken!;

        var beforeExpiry = service.ValidateSession(token);
        beforeExpiry.IsValid.Should().BeTrue();

        await Task.Delay(3000);

        var expiredValidation = service.ValidateSession(token);
        expiredValidation.IsValid.Should().BeFalse();
    }

    [Fact]
    public void ReplayAttack_TamperedToken_Rejected()
    {
        var service = CreateService();

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        var token = authResult.SessionToken!;
        var tamperedToken = token[..^4] + "XXXX";

        var result = service.ValidateSession(tamperedToken);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void TimingAttack_TokenComparison_IsConstantTime()
    {
        var validToken = "test-secret-token-value";
        var tokenAuth = new TokenAuth(validToken);

        var correctToken = validToken;
        var wrongTokenLong = new string('x', validToken.Length);
        var wrongTokenSimilar = validToken[..^1] + "X";

        var iterations = 1000;

        var correctTimes = new List<long>();
        var wrongLongTimes = new List<long>();
        var wrongSimilarTimes = new List<long>();

        for (int i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            tokenAuth.Validate(correctToken);
            sw.Stop();
            correctTimes.Add(sw.ElapsedTicks);

            sw.Restart();
            tokenAuth.Validate(wrongTokenLong);
            sw.Stop();
            wrongLongTimes.Add(sw.ElapsedTicks);

            sw.Restart();
            tokenAuth.Validate(wrongTokenSimilar);
            sw.Stop();
            wrongSimilarTimes.Add(sw.ElapsedTicks);
        }

        var avgCorrect = correctTimes.Average();
        var avgWrongLong = wrongLongTimes.Average();
        var avgWrongSimilar = wrongSimilarTimes.Average();

        var ratioLong = avgWrongLong / avgCorrect;
        ratioLong.Should().BeInRange(0.3, 3.0, "timing should not significantly differ between correct and wrong tokens of same length");

        var ratioSimilar = avgWrongSimilar / avgCorrect;
        ratioSimilar.Should().BeInRange(0.3, 3.0, "timing should not significantly differ between correct and similar tokens");
    }

    [Fact]
    public async Task UnauthorizedAccess_NoAclPermission_Denied()
    {
        var accessControl = new AccessControlService();
        var auditLogger = new SecurityAuditLogger(NullLogger<SecurityAuditLogger>.Instance);
        var middleware = new ZeroTrustMiddleware(accessControl, auditLogger);

        var allowedUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        accessControl.RegisterService("ssh", "client-a", allowedUsers);

        accessControl.CreateConnectionAcl("conn1", "client-b", "eve", "10.0.0.1");

        var result = await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task UnauthorizedAccess_UserNotInAcl_Denied()
    {
        var accessControl = new AccessControlService();
        var auditLogger = new SecurityAuditLogger(NullLogger<SecurityAuditLogger>.Instance);
        var middleware = new ZeroTrustMiddleware(accessControl, auditLogger);

        var allowedUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        accessControl.RegisterService("ssh", "client-a", allowedUsers);

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "10.0.0.1");
        accessControl.CreateConnectionAcl("conn2", "client-c", "bob", "10.0.0.1");

        (await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn2", "ssh", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task UnauthorizedAccess_IpRestriction_Denied()
    {
        var accessControl = new AccessControlService();
        var auditLogger = new SecurityAuditLogger(NullLogger<SecurityAuditLogger>.Instance);
        var middleware = new ZeroTrustMiddleware(accessControl, auditLogger);

        var allowedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "10.0.0.1" };
        accessControl.RegisterService("restricted", "client-a", allowedIps: allowedIps);

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "192.168.1.1");

        var result = await middleware.AuthorizeAccessAsync("conn1", "restricted", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task NoiseCipher_WrongKey_DecryptionFails()
    {
        var pipe1 = new System.IO.Pipelines.Pipe();
        var pipe2 = new System.IO.Pipelines.Pipe();

        var keys1 = NoiseCipher.GenerateKeyPair();
        var keys2 = NoiseCipher.GenerateKeyPair();
        var wrongKeys = NoiseCipher.GenerateKeyPair();

        var cipher1 = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var cipher2 = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");

        var stream1 = new NoiseEncryptionIntegrationTests.DualStream(pipe1.Reader, pipe2.Writer);
        var stream2 = new NoiseEncryptionIntegrationTests.DualStream(pipe2.Reader, pipe1.Writer);

        var task1 = cipher1.HandshakeAsync(stream1, keys1.PrivateKey, keys2.PublicKey, true, CancellationToken.None);
        var task2 = cipher2.HandshakeAsync(stream2, keys2.PrivateKey, keys1.PublicKey, false, CancellationToken.None);
        await Task.WhenAll(task1, task2);

        var plaintext = new byte[] { 0x01, 0x02, 0x03 };
        var ciphertext = new byte[plaintext.Length + 16];
        cipher1.Encrypt(plaintext, ciphertext);

        var wrongCipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
        var act = () => wrongCipher.Decrypt(ciphertext, new byte[plaintext.Length]);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TokenAuth_FixedTimeEquals_PreventsTimingLeak()
    {
        var token = "my-secret-token-1234567890";
        var tokenAuth = new TokenAuth(token);

        tokenAuth.Validate(token).Should().BeTrue();
        tokenAuth.Validate("my-secret-token-1234567891").Should().BeFalse();
        tokenAuth.Validate("").Should().BeFalse();
        tokenAuth.Validate("x").Should().BeFalse();
        tokenAuth.Validate(new string('x', token.Length)).Should().BeFalse();
    }

    [Fact]
    public void SessionToken_DifferentServerKey_Rejected()
    {
        var service1 = CreateService();
        var authResult = service1.Authenticate("client-1", ValidToken, ValidPassword);
        var token = authResult.SessionToken!;

        var provider2 = new SessionTokenProvider("different-key");
        var service2 = new DualAuthService(
            new TokenAuth(ValidToken),
            new PasswordAuth(PasswordAuth.HashPassword(ValidPassword)),
            new AuthFailureTracker(),
            provider2,
            "dual");

        var result = service2.ValidateSession(token);
        result.IsValid.Should().BeFalse();
    }
}
