using FluentAssertions;
using TunnelSharp.Server.Certificates;
using Xunit;

namespace TunnelSharp.Server.Tests.Certificates;

public class SniParserTests
{
    [Fact]
    public void ParseSni_WithValidClientHello_ShouldExtractSni()
    {
        var clientHello = CreateClientHelloWithSni("example.com");
        
        var sni = SniParser.ParseSni(clientHello);
        
        sni.Should().Be("example.com");
    }

    [Fact]
    public void ParseSni_WithWildcardDomain_ShouldExtractSni()
    {
        var clientHello = CreateClientHelloWithSni("*.example.com");
        
        var sni = SniParser.ParseSni(clientHello);
        
        sni.Should().Be("*.example.com");
    }

    [Fact]
    public void ParseSni_WithNoSniExtension_ShouldReturnNull()
    {
        var clientHello = CreateClientHelloWithoutSni();
        
        var sni = SniParser.ParseSni(clientHello);
        
        sni.Should().BeNull();
    }

    [Fact]
    public void ParseSni_WithInvalidContentType_ShouldThrow()
    {
        var clientHello = new byte[] { 0x15, 0x03, 0x01, 0x00, 0x05 };
        
        var act = () => SniParser.ParseSni(clientHello);
        
        act.Should().Throw<ArgumentException>()
            .WithMessage("Expected handshake content type*");
    }

    [Fact]
    public void ParseSni_WithTooShortMessage_ShouldThrow()
    {
        var clientHello = new byte[] { 0x16 };
        
        var act = () => SniParser.ParseSni(clientHello);
        
        act.Should().Throw<ArgumentException>()
            .WithMessage("ClientHello message too short*");
    }

    [Fact]
    public void TryParseSni_WithValidClientHello_ShouldReturnTrue()
    {
        var clientHello = CreateClientHelloWithSni("test.example.com");
        
        var result = SniParser.TryParseSni(clientHello, out var sni);
        
        result.Should().BeTrue();
        sni.Should().Be("test.example.com");
    }

    [Fact]
    public void TryParseSni_WithInvalidClientHello_ShouldReturnFalse()
    {
        var clientHello = new byte[] { 0x15, 0x03, 0x01 };
        
        var result = SniParser.TryParseSni(clientHello, out var sni);
        
        result.Should().BeFalse();
        sni.Should().BeNull();
    }

    [Fact]
    public void ParseSni_WithLongDomainName_ShouldExtractCorrectly()
    {
        var longDomain = "subdomain.with.very.long.name.example.com";
        var clientHello = CreateClientHelloWithSni(longDomain);
        
        var sni = SniParser.ParseSni(clientHello);
        
        sni.Should().Be(longDomain);
    }

    [Fact]
    public void ParseSni_WithInternationalDomainName_ShouldExtractCorrectly()
    {
        var idn = "xn--n3h.com";
        var clientHello = CreateClientHelloWithSni(idn);
        
        var sni = SniParser.ParseSni(clientHello);
        
        sni.Should().Be(idn);
    }

    private static byte[] CreateClientHelloWithSni(string hostname)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write((byte)0x16);
        writer.Write((byte)0x03);
        writer.Write((byte)0x01);

        var handshakeLengthPos = ms.Position;
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        writer.Write((byte)0x01);
        
        var clientHelloLengthPos = ms.Position;
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        writer.Write((byte)0x03);
        writer.Write((byte)0x03);

        writer.Write(new byte[32]);

        writer.Write((byte)0x00);

        writer.Write((byte)0x00);
        writer.Write((byte)0x02);

        writer.Write((byte)0x01);

        var extensionsStart = ms.Position;
        
        var sniExtension = CreateSniExtension(hostname);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)((sniExtension.Length >> 8) & 0xFF));
        writer.Write((byte)(sniExtension.Length & 0xFF));
        writer.Write(sniExtension);

        var extensionsLength = (int)(ms.Position - extensionsStart);
        
        ms.Position = handshakeLengthPos;
        var handshakeLength = (int)(ms.Length - 5);
        writer.Write((byte)((handshakeLength >> 8) & 0xFF));
        writer.Write((byte)(handshakeLength & 0xFF));
        
        ms.Position = clientHelloLengthPos;
        var clientHelloLength = handshakeLength - 4;
        writer.Write((byte)((clientHelloLength >> 16) & 0xFF));
        writer.Write((byte)((clientHelloLength >> 8) & 0xFF));
        writer.Write((byte)(clientHelloLength & 0xFF));

        return ms.ToArray();
    }

    private static byte[] CreateSniExtension(string hostname)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        var hostnameBytes = System.Text.Encoding.ASCII.GetBytes(hostname);
        
        writer.Write((byte)0x00);
        writer.Write((byte)((hostnameBytes.Length >> 8) & 0xFF));
        writer.Write((byte)(hostnameBytes.Length & 0xFF));
        writer.Write(hostnameBytes);

        var sniList = ms.ToArray();
        
        ms.Position = 0;
        ms.SetLength(0);
        
        writer.Write((byte)((sniList.Length >> 8) & 0xFF));
        writer.Write((byte)(sniList.Length & 0xFF));
        writer.Write(sniList);

        return ms.ToArray();
    }

    private static byte[] CreateClientHelloWithoutSni()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write((byte)0x16);
        writer.Write((byte)0x03);
        writer.Write((byte)0x01);

        var handshakeLengthPos = ms.Position;
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        writer.Write((byte)0x01);
        
        var clientHelloLengthPos = ms.Position;
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        writer.Write((byte)0x03);
        writer.Write((byte)0x03);

        writer.Write(new byte[32]);

        writer.Write((byte)0x00);

        writer.Write((byte)0x00);
        writer.Write((byte)0x02);

        writer.Write((byte)0x01);

        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        var handshakeLength = (int)(ms.Length - 5);
        ms.Position = handshakeLengthPos;
        writer.Write((byte)((handshakeLength >> 8) & 0xFF));
        writer.Write((byte)(handshakeLength & 0xFF));
        
        ms.Position = clientHelloLengthPos;
        var clientHelloLength = handshakeLength - 4;
        writer.Write((byte)((clientHelloLength >> 16) & 0xFF));
        writer.Write((byte)((clientHelloLength >> 8) & 0xFF));
        writer.Write((byte)(clientHelloLength & 0xFF));

        return ms.ToArray();
    }
}
