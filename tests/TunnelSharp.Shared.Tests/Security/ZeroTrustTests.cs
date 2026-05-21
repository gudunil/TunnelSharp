using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Security;

namespace TunnelSharp.Shared.Tests.Security;

public sealed class ZeroTrustTests
{
    [Fact]
    public void ServiceContext_DefaultAllowedUsers_AllowsAll()
    {
        var ctx = new ServiceContext("ssh", "client-a");

        ctx.IsAccessAllowed("any-user", "1.2.3.4").Should().BeTrue();
    }

    [Fact]
    public void ServiceContext_SpecificAllowedUsers_AllowsOnlyListed()
    {
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice", "bob" };
        var ctx = new ServiceContext("ssh", "client-a", users);

        ctx.IsAccessAllowed("alice", "1.2.3.4").Should().BeTrue();
        ctx.IsAccessAllowed("bob", "1.2.3.4").Should().BeTrue();
        ctx.IsAccessAllowed("charlie", "1.2.3.4").Should().BeFalse();
    }

    [Fact]
    public void ServiceContext_WildcardAllowedUsers_AllowsAll()
    {
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" };
        var ctx = new ServiceContext("ssh", "client-a", users);

        ctx.IsAccessAllowed("anyone", "1.2.3.4").Should().BeTrue();
    }

    [Fact]
    public void ServiceContext_EmptyAllowedIps_AllowsAll()
    {
        var ctx = new ServiceContext("ssh", "client-a", allowedIps: new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        ctx.IsAccessAllowed("user1", "1.2.3.4").Should().BeTrue();
        ctx.IsAccessAllowed("user1", "5.6.7.8").Should().BeTrue();
    }

    [Fact]
    public void ServiceContext_SpecificAllowedIps_AllowsOnlyListed()
    {
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1.2.3.4", "10.0.0.1" };
        var ctx = new ServiceContext("ssh", "client-a", allowedIps: ips);

        ctx.IsAccessAllowed("user1", "1.2.3.4").Should().BeTrue();
        ctx.IsAccessAllowed("user1", "10.0.0.1").Should().BeTrue();
        ctx.IsAccessAllowed("user1", "5.6.7.8").Should().BeFalse();
    }

    [Fact]
    public void ServiceContext_UserAndIpBothRestricted_BothMustPass()
    {
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1.2.3.4" };
        var ctx = new ServiceContext("ssh", "client-a", users, ips);

        ctx.IsAccessAllowed("alice", "1.2.3.4").Should().BeTrue();
        ctx.IsAccessAllowed("alice", "5.6.7.8").Should().BeFalse();
        ctx.IsAccessAllowed("bob", "1.2.3.4").Should().BeFalse();
        ctx.IsAccessAllowed("bob", "5.6.7.8").Should().BeFalse();
    }

    [Fact]
    public void ServiceContext_PropertiesSetCorrectly()
    {
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1.2.3.4" };
        var ctx = new ServiceContext("web", "client-b", users, ips);

        ctx.ServiceName.Should().Be("web");
        ctx.OwnerClientId.Should().Be("client-b");
        ctx.AllowedUsers.Should().Contain("alice");
        ctx.AllowedIps.Should().Contain("1.2.3.4");
    }

    [Fact]
    public void ConnectionAcl_GrantAccess_BeforeSeal_Succeeds()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");

        acl.GrantAccess("ssh").Should().BeTrue();
        acl.HasAccess("ssh").Should().BeTrue();
    }

    [Fact]
    public void ConnectionAcl_GrantAccess_Duplicate_ReturnsFalse()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");

        acl.GrantAccess("ssh").Should().BeTrue();
        acl.GrantAccess("ssh").Should().BeFalse();
    }

    [Fact]
    public void ConnectionAcl_RevokeAccess_BeforeSeal_Succeeds()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");

        acl.GrantAccess("ssh");
        acl.RevokeAccess("ssh").Should().BeTrue();
        acl.HasAccess("ssh").Should().BeFalse();
    }

    [Fact]
    public void ConnectionAcl_RevokeAccess_NonExistent_ReturnsFalse()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");

        acl.RevokeAccess("ssh").Should().BeFalse();
    }

    [Fact]
    public void ConnectionAcl_Seal_PreventsGrantAndRevoke()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");
        acl.GrantAccess("ssh");
        acl.Seal();

        acl.GrantAccess("web").Should().BeFalse();
        acl.RevokeAccess("ssh").Should().BeFalse();
        acl.HasAccess("ssh").Should().BeTrue();
        acl.HasAccess("web").Should().BeFalse();
    }

    [Fact]
    public void ConnectionAcl_PropertiesSetCorrectly()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");

        acl.ConnectionId.Should().Be("conn1");
        acl.ClientId.Should().Be("client-a");
        acl.UserId.Should().Be("alice");
        acl.ClientIp.Should().Be("1.2.3.4");
        acl.IsSealed.Should().BeFalse();
    }

    [Fact]
    public void ConnectionAcl_GetAccessibleServices_ReturnsSnapshot()
    {
        var acl = new ConnectionAcl("conn1", "client-a", "alice", "1.2.3.4");
        acl.GrantAccess("ssh");
        acl.GrantAccess("web");

        var services = acl.GetAccessibleServices();
        services.Should().Contain("ssh");
        services.Should().Contain("web");
    }

    [Fact]
    public void AccessControlService_RegisterService_Succeeds()
    {
        var service = new AccessControlService();

        var ctx = service.RegisterService("ssh", "client-a");
        ctx.Should().NotBeNull();
        ctx!.ServiceName.Should().Be("ssh");
        ctx.OwnerClientId.Should().Be("client-a");
        service.ServiceCount.Should().Be(1);
    }

    [Fact]
    public void AccessControlService_RegisterService_Duplicate_ReturnsNull()
    {
        var service = new AccessControlService();

        service.RegisterService("ssh", "client-a");
        var second = service.RegisterService("ssh", "client-b");

        second.Should().BeNull();
        service.ServiceCount.Should().Be(1);
    }

    [Fact]
    public void AccessControlService_UnregisterService_Succeeds()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");

        service.UnregisterService("ssh").Should().BeTrue();
        service.ServiceCount.Should().Be(0);
    }

    [Fact]
    public void AccessControlService_UnregisterService_NonExistent_ReturnsFalse()
    {
        var service = new AccessControlService();

        service.UnregisterService("ssh").Should().BeFalse();
    }

    [Fact]
    public void AccessControlService_GetService_ReturnsContext()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");

        var ctx = service.GetService("ssh");
        ctx.Should().NotBeNull();
        ctx!.ServiceName.Should().Be("ssh");
    }

    [Fact]
    public void AccessControlService_GetService_NonExistent_ReturnsNull()
    {
        var service = new AccessControlService();

        service.GetService("ssh").Should().BeNull();
    }

    [Fact]
    public void AccessControlService_CreateConnectionAcl_Succeeds()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");

        var acl = service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        acl.Should().NotBeNull();
        acl!.ConnectionId.Should().Be("conn1");
        service.ConnectionCount.Should().Be(1);
    }

    [Fact]
    public void AccessControlService_CreateConnectionAcl_Duplicate_ReturnsNull()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");
        service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        var second = service.CreateConnectionAcl("conn1", "client-c", "bob", "5.6.7.8");
        second.Should().BeNull();
    }

    [Fact]
    public void AccessControlService_CreateConnectionAcl_GrantsAccessibleServices()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");
        service.RegisterService("web", "client-a");

        var acl = service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        acl.Should().NotBeNull();
        acl!.HasAccess("ssh").Should().BeTrue();
        acl.HasAccess("web").Should().BeTrue();
    }

    [Fact]
    public void AccessControlService_CreateConnectionAcl_RespectsUserRestriction()
    {
        var service = new AccessControlService();
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        service.RegisterService("ssh", "client-a", users);

        var aclBob = service.CreateConnectionAcl("conn1", "client-b", "bob", "1.2.3.4");
        aclBob.Should().NotBeNull();
        aclBob!.HasAccess("ssh").Should().BeFalse();

        var aclAlice = service.CreateConnectionAcl("conn2", "client-c", "alice", "1.2.3.4");
        aclAlice.Should().NotBeNull();
        aclAlice!.HasAccess("ssh").Should().BeTrue();
    }

    [Fact]
    public void AccessControlService_CreateConnectionAcl_RespectsIpRestriction()
    {
        var service = new AccessControlService();
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1.2.3.4" };
        service.RegisterService("ssh", "client-a", allowedIps: ips);

        var aclAllowed = service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        aclAllowed.Should().NotBeNull();
        aclAllowed!.HasAccess("ssh").Should().BeTrue();

        var aclDenied = service.CreateConnectionAcl("conn2", "client-c", "alice", "5.6.7.8");
        aclDenied.Should().NotBeNull();
        aclDenied!.HasAccess("ssh").Should().BeFalse();
    }

    [Fact]
    public void AccessControlService_CheckAccess_Granted()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");
        service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        service.CheckAccess("conn1", "ssh").Should().Be(AuthorizationResult.Granted);
    }

    [Fact]
    public void AccessControlService_CheckAccess_Denied()
    {
        var service = new AccessControlService();
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" };
        service.RegisterService("ssh", "client-a", users);
        service.CreateConnectionAcl("conn1", "client-b", "bob", "1.2.3.4");

        service.CheckAccess("conn1", "ssh").Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public void AccessControlService_CheckAccess_ServiceNotFound()
    {
        var service = new AccessControlService();
        service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        service.CheckAccess("conn1", "nonexistent").Should().Be(AuthorizationResult.ServiceNotFound);
    }

    [Fact]
    public void AccessControlService_CheckAccess_UnknownConnection_Denied()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");

        service.CheckAccess("unknown-conn", "ssh").Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public void AccessControlService_RemoveConnection_Succeeds()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");
        service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        service.RemoveConnection("conn1").Should().BeTrue();
        service.ConnectionCount.Should().Be(0);
        service.CheckAccess("conn1", "ssh").Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public void AccessControlService_RemoveConnection_NonExistent_ReturnsFalse()
    {
        var service = new AccessControlService();

        service.RemoveConnection("nonexistent").Should().BeFalse();
    }

    [Fact]
    public void AccessControlService_CrossClientIsolation_ClientACannotAccessClientBService()
    {
        var service = new AccessControlService();
        var usersA = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "client-a-user" };
        service.RegisterService("ssh-a", "client-a", usersA);

        var usersB = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "client-b-user" };
        service.RegisterService("ssh-b", "client-b", usersB);

        var aclA = service.CreateConnectionAcl("conn-a", "client-a", "client-a-user", "1.1.1.1");
        var aclB = service.CreateConnectionAcl("conn-b", "client-b", "client-b-user", "2.2.2.2");

        aclA!.HasAccess("ssh-a").Should().BeTrue();
        aclA!.HasAccess("ssh-b").Should().BeFalse();

        aclB!.HasAccess("ssh-b").Should().BeTrue();
        aclB!.HasAccess("ssh-a").Should().BeFalse();

        service.CheckAccess("conn-a", "ssh-a").Should().Be(AuthorizationResult.Granted);
        service.CheckAccess("conn-a", "ssh-b").Should().Be(AuthorizationResult.Denied);
        service.CheckAccess("conn-b", "ssh-b").Should().Be(AuthorizationResult.Granted);
        service.CheckAccess("conn-b", "ssh-a").Should().Be(AuthorizationResult.Denied);
    }

    [Fact]
    public void AccessControlService_AclWithAllowedUsersRestriction()
    {
        var service = new AccessControlService();
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice", "bob" };
        service.RegisterService("restricted-ssh", "client-a", users);

        var aclAlice = service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        var aclBob = service.CreateConnectionAcl("conn2", "client-c", "bob", "1.2.3.4");
        var aclCharlie = service.CreateConnectionAcl("conn3", "client-d", "charlie", "1.2.3.4");

        aclAlice!.HasAccess("restricted-ssh").Should().BeTrue();
        aclBob!.HasAccess("restricted-ssh").Should().BeTrue();
        aclCharlie!.HasAccess("restricted-ssh").Should().BeFalse();
    }

    [Fact]
    public void AccessControlService_AclWithAllowedIpsRestriction()
    {
        var service = new AccessControlService();
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "10.0.0.1", "10.0.0.2" };
        service.RegisterService("ip-restricted", "client-a", allowedIps: ips);

        var aclAllowed1 = service.CreateConnectionAcl("conn1", "client-b", "alice", "10.0.0.1");
        var aclAllowed2 = service.CreateConnectionAcl("conn2", "client-c", "bob", "10.0.0.2");
        var aclDenied = service.CreateConnectionAcl("conn3", "client-d", "charlie", "192.168.1.1");

        aclAllowed1!.HasAccess("ip-restricted").Should().BeTrue();
        aclAllowed2!.HasAccess("ip-restricted").Should().BeTrue();
        aclDenied!.HasAccess("ip-restricted").Should().BeFalse();
    }

    [Fact]
    public void AccessControlService_CreatedAclIsSealed()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");

        var acl = service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");
        acl.Should().NotBeNull();
        acl!.IsSealed.Should().BeTrue();
    }

    [Fact]
    public void AccessControlService_GetConnectionAcl_ReturnsAcl()
    {
        var service = new AccessControlService();
        service.RegisterService("ssh", "client-a");
        service.CreateConnectionAcl("conn1", "client-b", "alice", "1.2.3.4");

        var acl = service.GetConnectionAcl("conn1");
        acl.Should().NotBeNull();
        acl!.UserId.Should().Be("alice");
    }

    [Fact]
    public void AccessControlService_GetConnectionAcl_NonExistent_ReturnsNull()
    {
        var service = new AccessControlService();

        service.GetConnectionAcl("nonexistent").Should().BeNull();
    }
}
