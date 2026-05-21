using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Security;
using Xunit;

namespace TunnelSharp.Shared.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class ZeroTrustIntegrationTests
{
    private static (AccessControlService acl, SecurityAuditLogger logger, ZeroTrustMiddleware middleware) CreateMiddleware()
    {
        var accessControl = new AccessControlService();
        var logger = new SecurityAuditLogger(Substitute.For<ILogger<SecurityAuditLogger>>());
        var middleware = new ZeroTrustMiddleware(accessControl, logger);
        return (accessControl, logger, middleware);
    }

    [Fact]
    public async Task CrossClient_ServiceIsolation_ClientCannotAccessOtherClientService()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var usersA = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "user-a" };
        accessControl.RegisterService("service-a", "client-a", usersA);

        var usersB = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "user-b" };
        accessControl.RegisterService("service-b", "client-b", usersB);

        accessControl.CreateConnectionAcl("conn-a", "client-a", "user-a", "1.1.1.1");
        accessControl.CreateConnectionAcl("conn-b", "client-b", "user-b", "2.2.2.2");

        (await middleware.AuthorizeAccessAsync("conn-a", "service-a", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn-a", "service-b", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
        (await middleware.AuthorizeAccessAsync("conn-b", "service-b", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn-b", "service-a", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task AclEnforcement_UserNotAllowed_ReturnsDenied()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var allowedUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        accessControl.RegisterService("ssh", "client-a", allowedUsers);

        accessControl.CreateConnectionAcl("conn1", "client-b", "bob", "1.2.3.4");

        var result = await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task AclEnforcement_IpNotAllowed_ReturnsDenied()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var allowedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "10.0.0.1" };
        accessControl.RegisterService("restricted", "client-a", allowedIps: allowedIps);

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "192.168.1.1");

        var result = await middleware.AuthorizeAccessAsync("conn1", "restricted", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task AclEnforcement_BothUserAndIpAllowed_ReturnsGranted()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var allowedUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        var allowedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "10.0.0.1" };
        accessControl.RegisterService("restricted", "client-a", allowedUsers, allowedIps);

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "10.0.0.1");

        var result = await middleware.AuthorizeAccessAsync("conn1", "restricted", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Granted);
    }

    [Fact]
    public async Task AclEnforcement_ServiceRemoved_SubsequentAccessReturnsServiceNotFound()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        accessControl.RegisterService("ssh", "client-a");
        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        (await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);

        accessControl.UnregisterService("ssh");

        (await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None))
            .Should().Be(AuthorizationResult.ServiceNotFound);
    }

    [Fact]
    public async Task AclEnforcement_ConnectionRemoved_SubsequentAccessReturnsDenied()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        accessControl.RegisterService("ssh", "client-a");
        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        (await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);

        accessControl.RemoveConnection("conn1");

        (await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task AuditLog_GrantedAccess_GeneratesInfoLog()
    {
        var accessControl = new AccessControlService();
        var mockLogger = Substitute.For<ILogger<SecurityAuditLogger>>();
        var auditLogger = new SecurityAuditLogger(mockLogger);
        var middleware = new ZeroTrustMiddleware(accessControl, auditLogger);

        accessControl.RegisterService("ssh", "client-a");
        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None);

        mockLogger.Received().Log(
            LogLevel.Information,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("AccessGranted")),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task AuditLog_DeniedAccess_GeneratesWarningLog()
    {
        var accessControl = new AccessControlService();
        var mockLogger = Substitute.For<ILogger<SecurityAuditLogger>>();
        var auditLogger = new SecurityAuditLogger(mockLogger);
        var middleware = new ZeroTrustMiddleware(accessControl, auditLogger);

        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        accessControl.RegisterService("ssh", "client-a", users);
        accessControl.CreateConnectionAcl("conn1", "client-b", "bob", "1.2.3.4");

        await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None);

        mockLogger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("AccessDenied")),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task AuditLog_ServiceNotFound_GeneratesWarningLog()
    {
        var accessControl = new AccessControlService();
        var mockLogger = Substitute.For<ILogger<SecurityAuditLogger>>();
        var auditLogger = new SecurityAuditLogger(mockLogger);
        var middleware = new ZeroTrustMiddleware(accessControl, auditLogger);

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        await middleware.AuthorizeAccessAsync("conn1", "nonexistent", CancellationToken.None);

        mockLogger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("AccessDenied")),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task CrossClient_MultipleServicesPerClient_IsolationEnforced()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var usersA = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "user1", "user2" };
        var usersB = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "user3" };
        accessControl.RegisterService("ssh-a", "client-a", usersA);
        accessControl.RegisterService("web-a", "client-a", usersA);
        accessControl.RegisterService("ssh-b", "client-b", usersB);

        accessControl.CreateConnectionAcl("conn-a1", "client-a", "user1", "1.1.1.1");
        accessControl.CreateConnectionAcl("conn-a2", "client-a", "user2", "1.1.1.2");
        accessControl.CreateConnectionAcl("conn-b1", "client-b", "user3", "2.2.2.1");

        (await middleware.AuthorizeAccessAsync("conn-a1", "ssh-a", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn-a1", "web-a", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn-a1", "ssh-b", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
        (await middleware.AuthorizeAccessAsync("conn-b1", "ssh-b", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn-b1", "ssh-a", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
    }
}
