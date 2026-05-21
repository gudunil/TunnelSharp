using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Security;

namespace TunnelSharp.Shared.Tests.Security;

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
    public async Task FullFlow_RegisterService_CreateConnection_CheckAccess_AuditLog()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var ctx = accessControl.RegisterService("ssh", "client-a");
        ctx.Should().NotBeNull();

        var acl = accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        acl.Should().NotBeNull();

        var result = await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Granted);
    }

    [Fact]
    public async Task FullFlow_DeniedAccess_ReturnsDenied()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        accessControl.RegisterService("ssh", "client-a", users);

        accessControl.CreateConnectionAcl("conn1", "client-b", "bob", "1.2.3.4");

        var result = await middleware.AuthorizeAccessAsync("conn1", "ssh", CancellationToken.None);
        result.Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task FullFlow_ServiceNotFound_ReturnsServiceNotFound()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        var result = await middleware.AuthorizeAccessAsync("conn1", "nonexistent", CancellationToken.None);
        result.Should().Be(AuthorizationResult.ServiceNotFound);
    }

    [Fact]
    public async Task FullFlow_CrossClientIsolation_EndToEnd()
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
    public async Task FullFlow_UnregisterService_ThenAccessReturnsServiceNotFound()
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
    public async Task FullFlow_RemoveConnection_ThenAccessReturnsDenied()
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
    public async Task FullFlow_IpRestriction_EndToEnd()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "10.0.0.1" };
        accessControl.RegisterService("restricted", "client-a", allowedIps: ips);

        accessControl.CreateConnectionAcl("conn-allowed", "client-b", "alice", "10.0.0.1");
        accessControl.CreateConnectionAcl("conn-denied", "client-c", "bob", "192.168.1.1");

        (await middleware.AuthorizeAccessAsync("conn-allowed", "restricted", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn-denied", "restricted", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task FullFlow_MultipleServices_PartialAccess()
    {
        var (accessControl, _, middleware) = CreateMiddleware();

        var restrictedUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        accessControl.RegisterService("public-svc", "client-a");
        accessControl.RegisterService("private-svc", "client-a", restrictedUsers);

        accessControl.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        accessControl.CreateConnectionAcl("conn2", "client-c", "bob", "1.2.3.4");

        (await middleware.AuthorizeAccessAsync("conn1", "public-svc", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn1", "private-svc", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);

        (await middleware.AuthorizeAccessAsync("conn2", "public-svc", CancellationToken.None))
            .Should().Be(AuthorizationResult.Granted);
        (await middleware.AuthorizeAccessAsync("conn2", "private-svc", CancellationToken.None))
            .Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public async Task FullFlow_AuditLogger_CalledOnAccessAttempt()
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
    public async Task FullFlow_AuditLogger_CalledOnDeniedAccess()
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
}
