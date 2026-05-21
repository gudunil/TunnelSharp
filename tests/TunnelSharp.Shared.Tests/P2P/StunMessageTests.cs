using System.Net;
using System.Text;
using FluentAssertions;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class StunMessageTests
{
    [Fact]
    public void CreateBindingRequest_GeneratesValidMessage()
    {
        var message = StunMessage.CreateBindingRequest();

        message.MessageType.Should().Be(StunMessageType.BindingRequest);
        message.TransactionId.Should().HaveCount(StunMessage.TransactionIdLength);
        message.Attributes.Should().BeEmpty();
    }

    [Fact]
    public void CreateBindingRequest_GeneratesUniqueTransactionIds()
    {
        var msg1 = StunMessage.CreateBindingRequest();
        var msg2 = StunMessage.CreateBindingRequest();

        msg1.TransactionId.Should().NotEqual(msg2.TransactionId);
    }

    [Fact]
    public void Serialize_BindingRequest_ProducesCorrectFormat()
    {
        var message = StunMessage.CreateBindingRequest();
        var data = message.Serialize();

        data.Should().HaveCount(StunMessage.HeaderSize);

        var messageType = (data[0] << 8) | data[1];
        messageType.Should().Be((ushort)StunMessageType.BindingRequest);

        var length = (data[2] << 8) | data[3];
        length.Should().Be(0);

        var cookie = (uint)((data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7]);
        cookie.Should().Be(StunMessage.MagicCookie);

        data.Skip(8).Take(StunMessage.TransactionIdLength).Should().Equal(message.TransactionId);
    }

    [Fact]
    public void Serialize_WithAttributes_IncludesAttributeData()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var softwareValue = Encoding.UTF8.GetBytes("TestServer");
        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.Software, softwareValue)]);

        var data = message.Serialize();

        var length = (data[2] << 8) | data[3];
        var attrWithPadding = 4 + softwareValue.Length + ((4 - (softwareValue.Length % 4)) % 4);
        length.Should().Be(attrWithPadding);

        data.Should().HaveCount(StunMessage.HeaderSize + attrWithPadding);
    }

    [Fact]
    public void Deserialize_BindingRequest_RoundTrips()
    {
        var original = StunMessage.CreateBindingRequest();
        var data = original.Serialize();
        var parsed = StunMessage.Deserialize(data);

        parsed.MessageType.Should().Be(original.MessageType);
        parsed.TransactionId.Should().Equal(original.TransactionId);
        parsed.Attributes.Should().BeEmpty();
    }

    [Fact]
    public void Deserialize_WithAttributes_RoundTrips()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var softwareValue = Encoding.UTF8.GetBytes("TestServer v1.0");
        var original = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.Software, softwareValue)]);

        var data = original.Serialize();
        var parsed = StunMessage.Deserialize(data);

        parsed.MessageType.Should().Be(StunMessageType.BindingResponse);
        parsed.TransactionId.Should().Equal(transactionId);
        parsed.Attributes.Should().HaveCount(1);
        parsed.Attributes[0].Type.Should().Be((ushort)StunAttributeType.Software);
        parsed.Attributes[0].Value.Should().Equal(softwareValue);
    }

    [Fact]
    public void Deserialize_TooShort_ThrowsInvalidDataException()
    {
        var data = new byte[StunMessage.HeaderSize - 1];

        var act = () => StunMessage.Deserialize(data);

        act.Should().Throw<InvalidDataException>()
           .WithMessage("*too short*");
    }

    [Fact]
    public void Deserialize_InvalidMagicCookie_ThrowsInvalidDataException()
    {
        var data = new byte[StunMessage.HeaderSize];
        data[4] = 0xFF;

        var act = () => StunMessage.Deserialize(data);

        act.Should().Throw<InvalidDataException>()
           .WithMessage("*magic cookie*");
    }

    [Fact]
    public void Deserialize_TruncatedMessage_ThrowsInvalidDataException()
    {
        var message = StunMessage.CreateBindingRequest();
        var data = message.Serialize();
        var truncatedData = data.Take(StunMessage.HeaderSize - 2).ToArray();

        var act = () => StunMessage.Deserialize(truncatedData);

        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void GetXorMappedAddress_IPv4_DecodesCorrectly()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var publicIp = IPAddress.Parse("203.0.113.1");
        var publicPort = 12345;

        var xorPort = (ushort)(publicPort ^ (StunMessage.MagicCookie >> 16));
        var ipBytes = publicIp.GetAddressBytes();
        var cookieBytes = new byte[4];
        cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
        cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
        cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
        cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

        var xorIpBytes = new byte[4];
        for (int i = 0; i < 4; i++)
            xorIpBytes[i] = (byte)(ipBytes[i] ^ cookieBytes[i]);

        var attrValue = new byte[8];
        attrValue[1] = 0x01;
        attrValue[2] = (byte)(xorPort >> 8);
        attrValue[3] = (byte)(xorPort & 0xFF);
        Array.Copy(xorIpBytes, 0, attrValue, 4, 4);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.XorMappedAddress, attrValue)]);

        var result = message.GetXorMappedAddress();

        result.Should().NotBeNull();
        result!.Address.Should().Be(publicIp);
        result.Port.Should().Be(publicPort);
    }

    [Fact]
    public void GetXorMappedAddress_IPv6_DecodesCorrectly()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var publicIp = IPAddress.Parse("2001:db8::1");
        var publicPort = 54321;

        var xorPort = (ushort)(publicPort ^ (StunMessage.MagicCookie >> 16));
        var ipBytes = publicIp.GetAddressBytes();

        var cookieBytes = new byte[16];
        cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
        cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
        cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
        cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);
        Array.Copy(transactionId, 0, cookieBytes, 4, StunMessage.TransactionIdLength);

        var xorIpBytes = new byte[16];
        for (int i = 0; i < 16; i++)
            xorIpBytes[i] = (byte)(ipBytes[i] ^ cookieBytes[i]);

        var attrValue = new byte[20];
        attrValue[1] = 0x02;
        attrValue[2] = (byte)(xorPort >> 8);
        attrValue[3] = (byte)(xorPort & 0xFF);
        Array.Copy(xorIpBytes, 0, attrValue, 4, 16);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.XorMappedAddress, attrValue)]);

        var result = message.GetXorMappedAddress();

        result.Should().NotBeNull();
        result!.Address.Should().Be(publicIp);
        result.Port.Should().Be(publicPort);
    }

    [Fact]
    public void GetXorMappedAddress_NotPresent_ReturnsNull()
    {
        var message = StunMessage.CreateBindingRequest();

        message.GetXorMappedAddress().Should().BeNull();
    }

    [Fact]
    public void GetMappedAddress_IPv4_DecodesCorrectly()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var publicIp = IPAddress.Parse("198.51.100.1");
        var publicPort = 54321;

        var ipBytes = publicIp.GetAddressBytes();
        var attrValue = new byte[8];
        attrValue[1] = 0x01;
        attrValue[2] = (byte)(publicPort >> 8);
        attrValue[3] = (byte)(publicPort & 0xFF);
        Array.Copy(ipBytes, 0, attrValue, 4, 4);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.MappedAddress, attrValue)]);

        var result = message.GetMappedAddress();

        result.Should().NotBeNull();
        result!.Address.Should().Be(publicIp);
        result.Port.Should().Be(publicPort);
    }

    [Fact]
    public void GetMappedAddress_NotPresent_ReturnsNull()
    {
        var message = StunMessage.CreateBindingRequest();

        message.GetMappedAddress().Should().BeNull();
    }

    [Fact]
    public void GetSoftware_ReturnsCorrectString()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var softwareName = "TestSTUN/1.0";
        var softwareValue = Encoding.UTF8.GetBytes(softwareName);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.Software, softwareValue)]);

        message.GetSoftware().Should().Be(softwareName);
    }

    [Fact]
    public void GetSoftware_NotPresent_ReturnsNull()
    {
        var message = StunMessage.CreateBindingRequest();

        message.GetSoftware().Should().BeNull();
    }

    [Fact]
    public void GetMappedEndpoint_PrefersXorMappedAddress()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var xorIp = IPAddress.Parse("203.0.113.1");
        var xorPort = 12345;
        var mappedIp = IPAddress.Parse("198.51.100.1");
        var mappedPort = 54321;

        var xorAttrValue = BuildXorMappedAddressAttr(xorIp, xorPort, transactionId);
        var mappedAttrValue = BuildMappedAddressAttr(mappedIp, mappedPort);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [
                new StunAttribute((ushort)StunAttributeType.XorMappedAddress, xorAttrValue),
                new StunAttribute((ushort)StunAttributeType.MappedAddress, mappedAttrValue)
            ]);

        var result = message.GetMappedEndpoint();

        result.Should().NotBeNull();
        result!.Address.Should().Be(xorIp);
        result.Port.Should().Be(xorPort);
    }

    [Fact]
    public void GetMappedEndpoint_FallsBackToMappedAddress()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var mappedIp = IPAddress.Parse("198.51.100.1");
        var mappedPort = 54321;

        var mappedAttrValue = BuildMappedAddressAttr(mappedIp, mappedPort);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute((ushort)StunAttributeType.MappedAddress, mappedAttrValue)]);

        var result = message.GetMappedEndpoint();

        result.Should().NotBeNull();
        result!.Address.Should().Be(mappedIp);
        result.Port.Should().Be(mappedPort);
    }

    [Fact]
    public void Constructor_InvalidTransactionId_ThrowsArgumentException()
    {
        var shortId = new byte[6];

        var act = () => new StunMessage(StunMessageType.BindingRequest, shortId);

        act.Should().Throw<ArgumentException>()
           .WithMessage("*Transaction ID must be*");
    }

    [Fact]
    public void Serialize_AttributePadding_AlignsToFourBytes()
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var value = new byte[5];
        Random.Shared.NextBytes(value);

        var message = new StunMessage(
            StunMessageType.BindingResponse,
            transactionId,
            [new StunAttribute(0x8000, value)]);

        var data = message.Serialize();

        var length = (data[2] << 8) | data[3];
        length.Should().Be(12);

        data.Should().HaveCount(StunMessage.HeaderSize + 12);
    }

    private static byte[] BuildXorMappedAddressAttr(IPAddress ip, int port, byte[] transactionId)
    {
        var xorPort = (ushort)(port ^ (StunMessage.MagicCookie >> 16));
        var ipBytes = ip.GetAddressBytes();

        if (ipBytes.Length == 4)
        {
            var cookieBytes = new byte[4];
            cookieBytes[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
            cookieBytes[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
            cookieBytes[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
            cookieBytes[3] = (byte)(StunMessage.MagicCookie & 0xFF);

            var xorIpBytes = new byte[4];
            for (int i = 0; i < 4; i++)
                xorIpBytes[i] = (byte)(ipBytes[i] ^ cookieBytes[i]);

            var attrValue = new byte[8];
            attrValue[1] = 0x01;
            attrValue[2] = (byte)(xorPort >> 8);
            attrValue[3] = (byte)(xorPort & 0xFF);
            Array.Copy(xorIpBytes, 0, attrValue, 4, 4);
            return attrValue;
        }

        var cookieBytes16 = new byte[16];
        cookieBytes16[0] = (byte)((StunMessage.MagicCookie >> 24) & 0xFF);
        cookieBytes16[1] = (byte)((StunMessage.MagicCookie >> 16) & 0xFF);
        cookieBytes16[2] = (byte)((StunMessage.MagicCookie >> 8) & 0xFF);
        cookieBytes16[3] = (byte)(StunMessage.MagicCookie & 0xFF);
        Array.Copy(transactionId, 0, cookieBytes16, 4, StunMessage.TransactionIdLength);

        var xorIpBytes16 = new byte[16];
        for (int i = 0; i < 16; i++)
            xorIpBytes16[i] = (byte)(ipBytes[i] ^ cookieBytes16[i]);

        var attrValue16 = new byte[20];
        attrValue16[1] = 0x02;
        attrValue16[2] = (byte)(xorPort >> 8);
        attrValue16[3] = (byte)(xorPort & 0xFF);
        Array.Copy(xorIpBytes16, 0, attrValue16, 4, 16);
        return attrValue16;
    }

    private static byte[] BuildMappedAddressAttr(IPAddress ip, int port)
    {
        var ipBytes = ip.GetAddressBytes();
        var attrValue = new byte[ipBytes.Length == 4 ? 8 : 20];
        attrValue[1] = (byte)(ipBytes.Length == 4 ? 0x01 : 0x02);
        attrValue[2] = (byte)(port >> 8);
        attrValue[3] = (byte)(port & 0xFF);
        Array.Copy(ipBytes, 0, attrValue, 4, ipBytes.Length);
        return attrValue;
    }
}
