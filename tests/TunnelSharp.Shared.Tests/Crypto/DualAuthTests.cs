using FluentAssertions;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class DualAuthTests
{
    private static DualAuthService CreateService(
        string method = "dual",
        int maxAttempts = 5,
        TimeSpan? lockoutDuration = null,
        TimeSpan? sessionTtl = null)
    {
        var tokenAuth = new TokenAuth("test-token");
        var passwordAuth = new PasswordAuth(PasswordAuth.HashPassword("test-password"));
        var failureTracker = new AuthFailureTracker(maxAttempts, lockoutDuration);
        var sessionProvider = new SessionTokenProvider("test-token", sessionTtl);
        return new DualAuthService(tokenAuth, passwordAuth, failureTracker, sessionProvider, method);
    }

    [Fact]
    public void DualAuth_BothValid_ReturnsSuccess()
    {
        var service = CreateService("dual");
        var result = service.Authenticate("client1", "test-token", "test-password");

        result.IsGranted.Should().BeTrue();
        result.Methods.Should().Contain("token");
        result.Methods.Should().Contain("password");
        result.SessionToken.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void DualAuth_InvalidToken_ReturnsFailure()
    {
        var service = CreateService("dual");
        var result = service.Authenticate("client1", "wrong-token", "test-password");

        result.IsGranted.Should().BeFalse();
        result.ErrorMessage.Should().Be("Authentication failed");
    }

    [Fact]
    public void DualAuth_InvalidPassword_ReturnsFailure()
    {
        var service = CreateService("dual");
        var result = service.Authenticate("client1", "test-token", "wrong-password");

        result.IsGranted.Should().BeFalse();
        result.ErrorMessage.Should().Be("Authentication failed");
    }

    [Fact]
    public void DualAuth_BothInvalid_ReturnsFailure()
    {
        var service = CreateService("dual");
        var result = service.Authenticate("client1", "wrong-token", "wrong-password");

        result.IsGranted.Should().BeFalse();
    }

    [Fact]
    public void TokenOnlyAuth_ValidToken_ReturnsSuccess()
    {
        var service = CreateService("token");
        var result = service.Authenticate("client1", "test-token", null);

        result.IsGranted.Should().BeTrue();
        result.Methods.Should().Contain("token");
        result.Methods.Should().NotContain("password");
    }

    [Fact]
    public void TokenOnlyAuth_InvalidToken_ReturnsFailure()
    {
        var service = CreateService("token");
        var result = service.Authenticate("client1", "wrong-token", null);

        result.IsGranted.Should().BeFalse();
    }

    [Fact]
    public void PasswordOnlyAuth_ValidPassword_ReturnsSuccess()
    {
        var service = CreateService("password");
        var result = service.Authenticate("client1", null, "test-password");

        result.IsGranted.Should().BeTrue();
        result.Methods.Should().Contain("password");
        result.Methods.Should().NotContain("token");
    }

    [Fact]
    public void PasswordOnlyAuth_InvalidPassword_ReturnsFailure()
    {
        var service = CreateService("password");
        var result = service.Authenticate("client1", null, "wrong-password");

        result.IsGranted.Should().BeFalse();
    }

    [Fact]
    public void FailureCounting_IncrementsOnFailure()
    {
        var tracker = new AuthFailureTracker(5, TimeSpan.FromMinutes(15));

        tracker.RecordFailure("client1");
        tracker.RecordFailure("client1");
        tracker.RecordFailure("client1");

        tracker.GetFailureCount("client1").Should().Be(3);
    }

    [Fact]
    public void FailureCounting_ResetsOnSuccess()
    {
        var service = CreateService("token", maxAttempts: 5);

        service.Authenticate("client1", "wrong", null);
        service.Authenticate("client1", "wrong", null);
        service.Authenticate("client1", "test-token", null);

        var result = service.Authenticate("client1", "wrong", null);
        result.IsGranted.Should().BeFalse();
    }

    [Fact]
    public void AccountLockout_AfterMaxFailures_LocksAccount()
    {
        var service = CreateService("token", maxAttempts: 3, lockoutDuration: TimeSpan.FromMinutes(15));

        service.Authenticate("client1", "wrong", null);
        service.Authenticate("client1", "wrong", null);
        service.Authenticate("client1", "wrong", null);

        var result = service.Authenticate("client1", "test-token", null);
        result.IsGranted.Should().BeFalse();
        result.ErrorMessage.Should().Contain("locked");
    }

    [Fact]
    public void AccountLockout_DifferentClients_Independent()
    {
        var service = CreateService("token", maxAttempts: 2, lockoutDuration: TimeSpan.FromMinutes(15));

        service.Authenticate("client1", "wrong", null);
        service.Authenticate("client1", "wrong", null);

        var client2Result = service.Authenticate("client2", "test-token", null);
        client2Result.IsGranted.Should().BeTrue();
    }

    [Fact]
    public void SessionToken_SigningAndValidation_Success()
    {
        var provider = new SessionTokenProvider("server-secret", TimeSpan.FromHours(1));
        string token = provider.GenerateToken("client1");

        var result = provider.ValidateSessionToken(token);

        result.IsValid.Should().BeTrue();
        result.ClientId.Should().Be("client1");
        result.ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
    }

    [Fact]
    public void SessionToken_Expired_Rejected()
    {
        var provider = new SessionTokenProvider("server-secret", TimeSpan.FromMilliseconds(1));
        string token = provider.GenerateToken("client1");

        Thread.Sleep(10);

        var result = provider.ValidateSessionToken(token);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SessionToken_Tampered_Rejected()
    {
        var provider = new SessionTokenProvider("server-secret", TimeSpan.FromHours(1));
        string token = provider.GenerateToken("client1");

        string tampered = token + "x";

        var result = provider.ValidateSessionToken(tampered);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SessionToken_WrongKey_Rejected()
    {
        var provider1 = new SessionTokenProvider("secret1", TimeSpan.FromHours(1));
        var provider2 = new SessionTokenProvider("secret2", TimeSpan.FromHours(1));

        string token = provider1.GenerateToken("client1");
        var result = provider2.ValidateSessionToken(token);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SessionToken_NullOrEmpty_Rejected()
    {
        var provider = new SessionTokenProvider("server-secret", TimeSpan.FromHours(1));

        provider.ValidateSessionToken(null!).IsValid.Should().BeFalse();
        provider.ValidateSessionToken("").IsValid.Should().BeFalse();
    }

    [Fact]
    public void DualAuthService_ValidateSession_DelegatesToProvider()
    {
        var service = CreateService();
        var authResult = service.Authenticate("client1", "test-token", "test-password");

        authResult.IsGranted.Should().BeTrue();
        authResult.SessionToken.Should().NotBeNullOrEmpty();

        var sessionResult = service.ValidateSession(authResult.SessionToken!);
        sessionResult.IsValid.Should().BeTrue();
        sessionResult.ClientId.Should().Be("client1");
    }

    [Fact]
    public void UnknownAuthMethod_ReturnsFailure()
    {
        var service = CreateService("unknown");
        var result = service.Authenticate("client1", "test-token", "test-password");

        result.IsGranted.Should().BeFalse();
        result.ErrorMessage.Should().Contain("Unknown auth method");
    }
}
