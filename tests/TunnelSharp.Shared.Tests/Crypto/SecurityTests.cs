using System.Diagnostics;
using System.Text;
using FluentAssertions;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class SecurityTests
{
    [Fact]
    public void BruteForceProtection_LockoutAfterNFailures()
    {
        var tracker = new AuthFailureTracker(3, TimeSpan.FromMinutes(15));

        tracker.RecordFailure("attacker");
        tracker.RecordFailure("attacker");
        tracker.IsLocked("attacker").Should().BeFalse();

        tracker.RecordFailure("attacker");
        tracker.IsLocked("attacker").Should().BeTrue();
    }

    [Fact]
    public void BruteForceProtection_LockedClientCannotAuthenticate()
    {
        var tokenAuth = new TokenAuth("secret-token");
        var passwordAuth = new PasswordAuth(PasswordAuth.HashPassword("secret-pass"));
        var tracker = new AuthFailureTracker(2, TimeSpan.FromMinutes(15));
        var sessionProvider = new SessionTokenProvider("server-key");
        var service = new DualAuthService(tokenAuth, passwordAuth, tracker, sessionProvider, "token");

        service.Authenticate("attacker", "wrong1", null);
        service.Authenticate("attacker", "wrong2", null);

        var lockedResult = service.Authenticate("attacker", "secret-token", null);
        lockedResult.IsGranted.Should().BeFalse();
        lockedResult.ErrorMessage.Should().Contain("locked");
    }

    [Fact]
    public void BruteForceProtection_SuccessfulAuthResetsCounter()
    {
        var tracker = new AuthFailureTracker(3, TimeSpan.FromMinutes(15));

        tracker.RecordFailure("client1");
        tracker.RecordFailure("client1");
        tracker.ResetFailures("client1");

        tracker.GetFailureCount("client1").Should().Be(0);
        tracker.IsLocked("client1").Should().BeFalse();
    }

    [Fact]
    public void BruteForceProtection_LockoutExpires()
    {
        var tracker = new AuthFailureTracker(1, TimeSpan.FromMilliseconds(100));

        tracker.RecordFailure("client1");
        tracker.IsLocked("client1").Should().BeTrue();

        Thread.Sleep(150);

        tracker.IsLocked("client1").Should().BeFalse();
    }

    [Fact]
    public void TimingAttackResistance_TokenValidation()
    {
        var auth = new TokenAuth("my-secret-token-12345");
        var correctToken = "my-secret-token-12345";
        var incorrectToken = "my-secret-token-12346";

        var correctSw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            auth.Validate(correctToken);
        correctSw.Stop();

        var incorrectSw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            auth.Validate(incorrectToken);
        incorrectSw.Stop();

        var ratio = (double)incorrectSw.ElapsedTicks / correctSw.ElapsedTicks;
        ratio.Should().BeInRange(0.5, 2.0,
            "FixedTimeEquals should make timing roughly consistent between correct and incorrect tokens");
    }

    [Fact]
    public void TimingAttackResistance_PasswordValidation()
    {
        var hash = PasswordAuth.HashPassword("correct-password-xyz");
        var auth = new PasswordAuth(hash);

        var correctSw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            auth.Validate("correct-password-xyz");
        correctSw.Stop();

        var incorrectSw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            auth.Validate("wrong-password-abcde");
        incorrectSw.Stop();

        var ratio = (double)incorrectSw.ElapsedTicks / correctSw.ElapsedTicks;
        ratio.Should().BeInRange(0.5, 2.0,
            "Password validation should have consistent timing to resist timing attacks");
    }

    [Fact]
    public void LogSanitization_AuthFailure_NoSensitiveData()
    {
        string clientId = "user@example.com";
        string failureType = "token_invalid";
        string log = SecurityLogHelper.FormatAuthFailure(clientId, failureType);

        log.Should().NotContain("user@example.com");
        log.Should().NotContain("password");
        log.Should().Contain("AuthFailure");
        log.Should().Contain("token_invalid");
    }

    [Fact]
    public void LogSanitization_AuthSuccess_NoSensitiveData()
    {
        string clientId = "sensitive-client-id";
        string log = SecurityLogHelper.FormatAuthSuccess(clientId, ["token", "password"]);

        log.Should().NotContain("sensitive-client-id");
        log.Should().Contain("AuthSuccess");
        log.Should().Contain("token,password");
    }

    [Fact]
    public void LogSanitization_AccountLocked_NoSensitiveData()
    {
        string clientId = "secret-user";
        string log = SecurityLogHelper.FormatAccountLocked(clientId, 5);

        log.Should().NotContain("secret-user");
        log.Should().Contain("AccountLocked");
        log.Should().Contain("failures=5");
    }

    [Fact]
    public void LogSanitization_HashClientId_Deterministic()
    {
        string id = "test-client";
        string hash1 = SecurityLogHelper.HashClientId(id);
        string hash2 = SecurityLogHelper.HashClientId(id);

        hash1.Should().Be(hash2);
        hash1.Length.Should().Be(8);
    }

    [Fact]
    public void LogSanitization_HashClientId_DifferentInputsDifferentOutputs()
    {
        string hash1 = SecurityLogHelper.HashClientId("client-a");
        string hash2 = SecurityLogHelper.HashClientId("client-b");

        hash1.Should().NotBe(hash2);
    }

    [Fact]
    public void SessionToken_CannotBeForged_WithDifferentKey()
    {
        var provider1 = new SessionTokenProvider("real-secret", TimeSpan.FromHours(1));
        var provider2 = new SessionTokenProvider("attacker-secret", TimeSpan.FromHours(1));

        string forgedToken = provider2.GenerateToken("victim");
        var result = provider1.ValidateSessionToken(forgedToken);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SessionToken_CannotBeReplayed_AfterExpiry()
    {
        var provider = new SessionTokenProvider("server-key", TimeSpan.FromMilliseconds(50));
        string token = provider.GenerateToken("client1");

        Thread.Sleep(100);

        var result = provider.ValidateSessionToken(token);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SessionToken_TamperedClientId_Rejected()
    {
        var provider = new SessionTokenProvider("server-key", TimeSpan.FromHours(1));
        string token = provider.GenerateToken("client1");

        var parts = token.Split(':');
        parts.Length.Should().Be(3);

        string tampered = $"client2:{parts[1]}:{parts[2]}";
        var result = provider.ValidateSessionToken(tampered);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SessionToken_TamperedExpiry_Rejected()
    {
        var provider = new SessionTokenProvider("server-key", TimeSpan.FromHours(1));
        string token = provider.GenerateToken("client1");

        var parts = token.Split(':');
        parts.Length.Should().Be(3);

        long futureEpoch = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds();
        string tampered = $"{parts[0]}:{futureEpoch}:{parts[2]}";
        var result = provider.ValidateSessionToken(tampered);

        result.IsValid.Should().BeFalse();
    }
}
