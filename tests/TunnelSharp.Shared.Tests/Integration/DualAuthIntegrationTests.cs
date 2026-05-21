using FluentAssertions;
using TunnelSharp.Shared.Crypto;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class DualAuthIntegrationTests
{
    private const string ValidToken = "test-secret-token";
    private const string ValidPassword = "P@ssw0rd!2024";
    private const string ServerToken = "server-hmac-key";

    private static DualAuthService CreateService(
        string method = "dual",
        int maxAttempts = 5,
        TimeSpan? lockoutDuration = null,
        TimeSpan? sessionTtl = null)
    {
        var tokenAuth = new TokenAuth(ValidToken);
        var passwordHash = PasswordAuth.HashPassword(ValidPassword);
        var passwordAuth = new PasswordAuth(passwordHash);
        var failureTracker = new AuthFailureTracker(maxAttempts, lockoutDuration ?? TimeSpan.FromMinutes(15));
        var sessionProvider = new SessionTokenProvider(ServerToken, sessionTtl ?? TimeSpan.FromHours(24));
        return new DualAuthService(tokenAuth, passwordAuth, failureTracker, sessionProvider, method);
    }

    [Fact]
    public void DualMode_ValidTokenAndPassword_ReturnsSuccessWithSessionToken()
    {
        var service = CreateService();

        var result = service.Authenticate("client-1", ValidToken, ValidPassword);

        result.IsGranted.Should().BeTrue();
        result.Methods.Should().BeEquivalentTo("token", "password");
        result.SessionToken.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void DualMode_ValidSessionToken_SubsequentAuthSucceeds()
    {
        var service = CreateService();

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        authResult.IsGranted.Should().BeTrue();

        var sessionResult = service.ValidateSession(authResult.SessionToken!);
        sessionResult.IsValid.Should().BeTrue();
        sessionResult.ClientId.Should().Be("client-1");
    }

    [Fact]
    public void DualMode_InvalidToken_ValidPassword_ReturnsFailure()
    {
        var service = CreateService();

        var result = service.Authenticate("client-1", "wrong-token", ValidPassword);

        result.IsGranted.Should().BeFalse();
        result.SessionToken.Should().BeNull();
    }

    [Fact]
    public void DualMode_ValidToken_InvalidPassword_ReturnsFailure()
    {
        var service = CreateService();

        var result = service.Authenticate("client-1", ValidToken, "wrong-password");

        result.IsGranted.Should().BeFalse();
        result.SessionToken.Should().BeNull();
    }

    [Fact]
    public void AuthFailure_ExceedsMaxAttempts_TriggersLockout()
    {
        var service = CreateService(maxAttempts: 3, lockoutDuration: TimeSpan.FromSeconds(30));

        for (int i = 0; i < 3; i++)
        {
            var result = service.Authenticate("client-1", "wrong", "wrong");
            result.IsGranted.Should().BeFalse();
        }

        var lockedResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        lockedResult.IsGranted.Should().BeFalse();
        lockedResult.ErrorMessage.Should().Contain("locked");
    }

    [Fact]
    public async Task AuthFailure_LockoutExpires_RetrySucceeds()
    {
        var service = CreateService(maxAttempts: 2, lockoutDuration: TimeSpan.FromMilliseconds(200));

        service.Authenticate("client-1", "wrong", "wrong");
        service.Authenticate("client-1", "wrong", "wrong");

        var lockedResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        lockedResult.IsGranted.Should().BeFalse();

        await Task.Delay(300);

        var retryResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        retryResult.IsGranted.Should().BeTrue();
    }

    [Fact]
    public void SessionToken_ImmediatelyAfterCreation_ValidationSucceeds()
    {
        var service = CreateService(sessionTtl: TimeSpan.FromSeconds(30));

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        authResult.IsGranted.Should().BeTrue();

        var sessionResult = service.ValidateSession(authResult.SessionToken!);
        sessionResult.IsValid.Should().BeTrue();
        sessionResult.ClientId.Should().Be("client-1");
    }

    [Fact]
    public async Task SessionToken_AfterExpiry_ValidationFails()
    {
        var service = CreateService(sessionTtl: TimeSpan.FromSeconds(2));

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        authResult.IsGranted.Should().BeTrue();

        var sessionResult = service.ValidateSession(authResult.SessionToken!);
        sessionResult.IsValid.Should().BeTrue();

        await Task.Delay(3000);

        var expiredResult = service.ValidateSession(authResult.SessionToken!);
        expiredResult.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task SessionToken_AfterExpiry_ReAuthRequired()
    {
        var service = CreateService(sessionTtl: TimeSpan.FromSeconds(2));

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        var token = authResult.SessionToken!;

        await Task.Delay(3000);

        var sessionResult = service.ValidateSession(token);
        sessionResult.IsValid.Should().BeFalse();

        var reAuthResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        reAuthResult.IsGranted.Should().BeTrue();
        reAuthResult.SessionToken.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void TokenOnlyMode_ValidToken_ReturnsSuccess()
    {
        var service = CreateService(method: "token");

        var result = service.Authenticate("client-1", ValidToken, null);

        result.IsGranted.Should().BeTrue();
        result.Methods.Should().BeEquivalentTo("token");
        result.SessionToken.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void PasswordOnlyMode_ValidPassword_ReturnsSuccess()
    {
        var service = CreateService(method: "password");

        var result = service.Authenticate("client-1", null, ValidPassword);

        result.IsGranted.Should().BeTrue();
        result.Methods.Should().BeEquivalentTo("password");
        result.SessionToken.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void DifferentClients_FailuresAreIsolated()
    {
        var service = CreateService(maxAttempts: 2);

        service.Authenticate("client-1", "wrong", "wrong");
        service.Authenticate("client-1", "wrong", "wrong");

        var lockedResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        lockedResult.IsGranted.Should().BeFalse();

        var client2Result = service.Authenticate("client-2", ValidToken, ValidPassword);
        client2Result.IsGranted.Should().BeTrue();
    }

    [Fact]
    public void SuccessfulAuth_ResetsFailureCount()
    {
        var service = CreateService(maxAttempts: 3);

        service.Authenticate("client-1", "wrong", "wrong");
        service.Authenticate("client-1", "wrong", "wrong");

        var successResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        successResult.IsGranted.Should().BeTrue();

        service.Authenticate("client-1", "wrong", "wrong");

        var stillOkResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        stillOkResult.IsGranted.Should().BeTrue();
    }

    [Fact]
    public void InvalidSessionToken_ValidationFails()
    {
        var service = CreateService();

        var result = service.ValidateSession("invalid-token-data");

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void TamperedSessionToken_ValidationFails()
    {
        var service = CreateService();

        var authResult = service.Authenticate("client-1", ValidToken, ValidPassword);
        var token = authResult.SessionToken!;
        var tamperedToken = token[..^2] + (char)(token[^2] + 1) + token[^1..];

        var result = service.ValidateSession(tamperedToken);

        result.IsValid.Should().BeFalse();
    }
}
