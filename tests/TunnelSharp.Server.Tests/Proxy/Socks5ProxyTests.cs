using System.Net;
using System.Text;
using FluentAssertions;
using TunnelSharp.Server.Proxy;

namespace TunnelSharp.Server.Tests.Proxy;

public sealed class Socks5ProxyTests
{
    [Fact]
    public async Task Constructor_WithValidParameters_CreatesProxy()
    {
        var endPoint = new IPEndPoint(IPAddress.Loopback, 1080);
        await using var proxy = new Socks5Proxy(endPoint, (_, _, _) => ValueTask.FromResult<Stream?>(null));
        proxy.LocalEndPoint.Port.Should().Be(1080);
        proxy.LocalEndPoint.Address.Should().Be(IPAddress.Loopback);
    }

    [Fact]
    public async Task AddAuthenticationMethod_RegistersMethod()
    {
        var endPoint = new IPEndPoint(IPAddress.Loopback, 1080);
        await using var proxy = new Socks5Proxy(endPoint, (_, _, _) => ValueTask.FromResult<Stream?>(null));
        proxy.AddAuthenticationMethod(new Socks5NoAuth());
        proxy.ActiveConnections.Should().Be(0);
    }

    [Fact]
    public async Task RemoveAuthenticationMethod_RemovesMethod()
    {
        var endPoint = new IPEndPoint(IPAddress.Loopback, 1080);
        await using var proxy = new Socks5Proxy(endPoint, (_, _, _) => ValueTask.FromResult<Stream?>(null));
        var auth = new Socks5NoAuth();
        proxy.AddAuthenticationMethod(auth);
        proxy.RemoveAuthenticationMethod(auth.MethodCode);
        proxy.ActiveConnections.Should().Be(0);
    }
}

public sealed class Socks5NoAuthTests
{
    [Fact]
    public void MethodCode_ReturnsZero()
    {
        var auth = new Socks5NoAuth();

        auth.MethodCode.Should().Be(0x00);
    }

    [Fact]
    public void Name_ReturnsNoAuthentication()
    {
        var auth = new Socks5NoAuth();

        auth.Name.Should().Be("No Authentication");
    }

    [Fact]
    public async Task AuthenticateAsync_ReturnsSuccess()
    {
        var auth = new Socks5NoAuth();
        using var stream = new MemoryStream();

        var result = await auth.AuthenticateAsync(stream, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Username.Should().BeNull();
    }
}

public sealed class Socks5UsernamePasswordAuthTests
{
    [Fact]
    public void MethodCode_ReturnsTwo()
    {
        var auth = new Socks5UsernamePasswordAuth((_, _) => true);

        auth.MethodCode.Should().Be(0x02);
    }

    [Fact]
    public void Name_ReturnsUsernamePasswordAuthentication()
    {
        var auth = new Socks5UsernamePasswordAuth((_, _) => true);

        auth.Name.Should().Be("Username/Password Authentication");
    }

    [Fact]
    public async Task AuthenticateAsync_WithValidCredentials_ReturnsSuccess()
    {
        var auth = new Socks5UsernamePasswordAuth((u, p) => u == "testuser" && p == "testpass");
        using var stream = new MemoryStream();

        var request = BuildAuthRequest("testuser", "testpass");
        await stream.WriteAsync(request);
        stream.Position = 0;

        var result = await auth.AuthenticateAsync(stream, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Username.Should().Be("testuser");
    }

    [Fact]
    public async Task AuthenticateAsync_WithInvalidCredentials_ReturnsFailure()
    {
        var auth = new Socks5UsernamePasswordAuth((u, p) => u == "testuser" && p == "testpass");
        using var stream = new MemoryStream();

        var request = BuildAuthRequest("wronguser", "wrongpass");
        await stream.WriteAsync(request);
        stream.Position = 0;

        var result = await auth.AuthenticateAsync(stream, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Be("Invalid credentials");
    }

    [Fact]
    public async Task AuthenticateAsync_WithTooShortRequest_ReturnsFailure()
    {
        var auth = new Socks5UsernamePasswordAuth((_, _) => true);
        using var stream = new MemoryStream(new byte[] { 0x01 });

        var result = await auth.AuthenticateAsync(stream, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Contain("too short");
    }

    [Fact]
    public async Task AuthenticateAsync_WithWrongVersion_ReturnsFailure()
    {
        var auth = new Socks5UsernamePasswordAuth((_, _) => true);
        using var stream = new MemoryStream(new byte[] { 0x02, 0x00 });

        var result = await auth.AuthenticateAsync(stream, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Contain("Unsupported authentication version");
    }

    private static byte[] BuildAuthRequest(string username, string password)
    {
        var usernameBytes = Encoding.UTF8.GetBytes(username);
        var passwordBytes = Encoding.UTF8.GetBytes(password);

        var request = new byte[3 + usernameBytes.Length + passwordBytes.Length];
        request[0] = 0x01;
        request[1] = (byte)usernameBytes.Length;
        Buffer.BlockCopy(usernameBytes, 0, request, 2, usernameBytes.Length);
        request[2 + usernameBytes.Length] = (byte)passwordBytes.Length;
        Buffer.BlockCopy(passwordBytes, 0, request, 3 + usernameBytes.Length, passwordBytes.Length);

        return request;
    }
}

public sealed class Socks5HandshakeResultTests
{
    [Fact]
    public void Ok_CreatesSuccessfulResult()
    {
        var result = Socks5HandshakeResult.Ok(0x00, false);

        result.IsSuccess.Should().BeTrue();
        result.SelectedMethod.Should().Be(0x00);
        result.RequiresAuthentication.Should().BeFalse();
    }

    [Fact]
    public void Fail_CreatesFailedResult()
    {
        var result = Socks5HandshakeResult.Fail("Test error");

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Be("Test error");
    }
}

public sealed class Socks5CommandResultTests
{
    [Fact]
    public void Ok_CreatesSuccessfulResult()
    {
        var result = Socks5CommandResult.Ok();

        result.IsSuccess.Should().BeTrue();
        result.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void Fail_CreatesFailedResult()
    {
        var result = Socks5CommandResult.Fail("Test error");

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Be("Test error");
    }
}

public sealed class Socks5AuthResultTests
{
    [Fact]
    public void Successful_CreatesSuccessfulResult()
    {
        var result = Socks5AuthResult.Successful("testuser");

        result.IsSuccess.Should().BeTrue();
        result.Username.Should().Be("testuser");
        result.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void Fail_CreatesFailedResult()
    {
        var result = Socks5AuthResult.Fail("Test error");

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Be("Test error");
        result.Username.Should().BeNull();
    }
}

public sealed class Socks5UdpPacketTests
{
    [Fact]
    public void Constructor_SetsProperties()
    {
        var payload = new byte[] { 1, 2, 3, 4 };
        var packet = new Socks5UdpPacket("example.com", 8080, payload, 1);

        packet.TargetHost.Should().Be("example.com");
        packet.TargetPort.Should().Be(8080);
        packet.Payload.Should().BeEquivalentTo(payload);
        packet.Fragment.Should().Be(1);
    }

    [Fact]
    public void Constructor_WithDefaultFragment_SetsFragmentToZero()
    {
        var packet = new Socks5UdpPacket("example.com", 8080, Array.Empty<byte>());

        packet.Fragment.Should().Be(0);
    }
}
