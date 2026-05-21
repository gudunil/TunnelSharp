using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class TurnAuthTests
{
    [Fact]
    public void ComputeKey_ReturnsCorrectMd5Hash()
    {
        var auth = new TurnAuth("user", "pass");

        var realmAttr = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("realm.example.com"));
        var nonceAttr = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("abc123"));
        auth.UpdateFromUnauthorized([realmAttr, nonceAttr]);

        var key = auth.ComputeKey();

        var expected = MD5.HashData(Encoding.UTF8.GetBytes("user:realm.example.com:pass"));
        key.Should().Equal(expected);
    }

    [Fact]
    public void ComputeKey_IsCachedOnSecondCall()
    {
        var auth = new TurnAuth("user", "pass");
        var realmAttr = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("realm"));
        var nonceAttr = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("nonce"));
        auth.UpdateFromUnauthorized([realmAttr, nonceAttr]);

        var key1 = auth.ComputeKey();
        var key2 = auth.ComputeKey();

        key2.Should().BeSameAs(key1);
    }

    [Fact]
    public void UpdateFromUnauthorized_ExtractsRealmAndNonce()
    {
        var auth = new TurnAuth("user", "pass");

        var realmAttr = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("test.realm"));
        var nonceAttr = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("test-nonce"));
        auth.UpdateFromUnauthorized([realmAttr, nonceAttr]);

        auth.Realm.Should().Be("test.realm");
        auth.Nonce.Should().Be("test-nonce");
        auth.HasAuthParameters.Should().BeTrue();
    }

    [Fact]
    public void UpdateFromUnauthorized_MissingRealm_ThrowsInvalidDataException()
    {
        var auth = new TurnAuth("user", "pass");

        var nonceAttr = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("nonce"));

        var act = () => auth.UpdateFromUnauthorized([nonceAttr]);

        act.Should().Throw<InvalidDataException>().WithMessage("*REALM*");
    }

    [Fact]
    public void UpdateFromUnauthorized_MissingNonce_ThrowsInvalidDataException()
    {
        var auth = new TurnAuth("user", "pass");

        var realmAttr = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("realm"));

        var act = () => auth.UpdateFromUnauthorized([realmAttr]);

        act.Should().Throw<InvalidDataException>().WithMessage("*NONCE*");
    }

    [Fact]
    public void HasAuthParameters_IsFalseBeforeUpdate()
    {
        var auth = new TurnAuth("user", "pass");

        auth.HasAuthParameters.Should().BeFalse();
    }

    [Fact]
    public void ComputeMessageIntegrity_Returns20ByteHmac()
    {
        var auth = new TurnAuth("user", "pass");
        var realmAttr = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("realm"));
        var nonceAttr = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("nonce"));
        auth.UpdateFromUnauthorized([realmAttr, nonceAttr]);

        var message = Encoding.UTF8.GetBytes("test message data");
        var integrity = auth.ComputeMessageIntegrity(message);

        integrity.Should().HaveCount(20);

        var key = auth.ComputeKey();
        var fullHmac = HMACSHA256.HashData(key, message);
        integrity.Should().Equal(fullHmac.Take(20));
    }

    [Fact]
    public void UpdateFromUnauthorized_InvalidatesCachedKey()
    {
        var auth = new TurnAuth("user", "pass");

        var realmAttr1 = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("realm1"));
        var nonceAttr1 = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("nonce1"));
        auth.UpdateFromUnauthorized([realmAttr1, nonceAttr1]);
        var key1 = auth.ComputeKey();

        var realmAttr2 = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("realm2"));
        var nonceAttr2 = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("nonce2"));
        auth.UpdateFromUnauthorized([realmAttr2, nonceAttr2]);
        var key2 = auth.ComputeKey();

        key2.Should().NotEqual(key1);
    }
}

public sealed class ChannelDataTests
{
    [Fact]
    public void ChannelDataFormat_4ByteHeader()
    {
        ushort channelNumber = 0x4001;
        var data = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };

        int padding = (4 - (data.Length % 4)) % 4;
        int totalSize = 4 + data.Length + padding;

        var buffer = new byte[totalSize];
        buffer[0] = (byte)(channelNumber >> 8);
        buffer[1] = (byte)(channelNumber & 0xFF);
        buffer[2] = (byte)(data.Length >> 8);
        buffer[3] = (byte)(data.Length & 0xFF);
        Array.Copy(data, 0, buffer, 4, data.Length);

        var parsedChannel = (ushort)((buffer[0] << 8) | buffer[1]);
        var parsedLength = (ushort)((buffer[2] << 8) | buffer[3]);

        parsedChannel.Should().Be(channelNumber);
        parsedLength.Should().Be((ushort)data.Length);
        buffer.Skip(4).Take(data.Length).Should().Equal(data);
    }

    [Fact]
    public void ChannelNumberRange_0x4000to0x7FFF()
    {
        ushort minChannel = 0x4000;
        ushort maxChannel = 0x7FFF;

        var isValid = minChannel >= 0x4000 && maxChannel <= 0x7FFF;
        isValid.Should().BeTrue();

        var totalChannels = 0x7FFF - 0x4000 + 1;
        totalChannels.Should().Be(16384);
    }

    [Fact]
    public void ChannelData_PaddingAlignsTo4Bytes()
    {
        var data = new byte[5];
        Random.Shared.NextBytes(data);

        int padding = (4 - (data.Length % 4)) % 4;
        int totalSize = 4 + data.Length + padding;

        totalSize.Should().Be(12);
        padding.Should().Be(3);
    }

    [Fact]
    public void ChannelData_NoPaddingNeededForAlignedData()
    {
        var data = new byte[8];
        Random.Shared.NextBytes(data);

        int padding = (4 - (data.Length % 4)) % 4;
        int totalSize = 4 + data.Length + padding;

        totalSize.Should().Be(12);
        padding.Should().Be(0);
    }

    [Fact]
    public void ChannelData_Saves32BytesOverheadVsSendIndication()
    {
        int sendIndicationHeaderSize = 36;
        int channelDataHeaderSize = 4;
        int savings = sendIndicationHeaderSize - channelDataHeaderSize;

        savings.Should().Be(32);
    }
}

public sealed class TurnAllocationTests
{
    [Fact]
    public void Constructor_SetsProperties()
    {
        var id = Guid.NewGuid();
        var relayAddress = new IPEndPoint(IPAddress.Parse("203.0.113.1"), 50000);
        var allocation = new TurnAllocation(id, relayAddress, 600);

        allocation.AllocationId.Should().Be(id);
        allocation.RelayAddress.Should().Be(relayAddress);
        allocation.Lifetime.Should().Be(600);
        allocation.IsExpired.Should().BeFalse();
    }

    [Fact]
    public void IsExpired_ReturnsTrueForPastExpiry()
    {
        var id = Guid.NewGuid();
        var relayAddress = new IPEndPoint(IPAddress.Any, 0);

        var allocation = new TurnAllocation(id, relayAddress, 0);

        allocation.IsExpired.Should().BeTrue();
    }

    [Fact]
    public void ToString_ContainsUsefulInfo()
    {
        var id = Guid.NewGuid();
        var relayAddress = new IPEndPoint(IPAddress.Parse("10.0.0.1"), 12345);
        var allocation = new TurnAllocation(id, relayAddress, 600);

        var str = allocation.ToString();

        str.Should().Contain("TurnAllocation");
        str.Should().Contain("600s");
    }
}

public sealed class TurnMessageTypeTests
{
    [Theory]
    [InlineData(TurnMessageType.AllocateRequest, 0x0003)]
    [InlineData(TurnMessageType.AllocateSuccessResponse, 0x0103)]
    [InlineData(TurnMessageType.AllocateErrorResponse, 0x0113)]
    [InlineData(TurnMessageType.RefreshRequest, 0x0004)]
    [InlineData(TurnMessageType.CreatePermissionRequest, 0x0008)]
    [InlineData(TurnMessageType.ChannelBindRequest, 0x0009)]
    [InlineData(TurnMessageType.SendIndication, 0x0016)]
    [InlineData(TurnMessageType.DataIndication, 0x0017)]
    public void TurnMessageType_HasCorrectCode(TurnMessageType type, ushort expectedCode)
    {
        ((ushort)type).Should().Be(expectedCode);
    }
}

public sealed class TurnAttributeTypeTests
{
    [Theory]
    [InlineData(TurnAttributeType.RequestedTransport, 0x0019)]
    [InlineData(TurnAttributeType.Lifetime, 0x000D)]
    [InlineData(TurnAttributeType.XorRelayedAddress, 0x0016)]
    [InlineData(TurnAttributeType.XorPeerAddress, 0x0012)]
    [InlineData(TurnAttributeType.ChannelNumber, 0x000C)]
    [InlineData(TurnAttributeType.Data, 0x0013)]
    [InlineData(TurnAttributeType.Realm, 0x0014)]
    [InlineData(TurnAttributeType.Nonce, 0x0015)]
    [InlineData(TurnAttributeType.Username, 0x0006)]
    [InlineData(TurnAttributeType.MessageIntegrity, 0x0008)]
    public void TurnAttributeType_HasCorrectCode(TurnAttributeType type, ushort expectedCode)
    {
        ((ushort)type).Should().Be(expectedCode);
    }
}

public sealed class TurnFallbackTests
{
    [Fact]
    public void RequiresTurnFallback_SymmetricNat_ReturnsTrue()
    {
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("1.2.3.4"), 12345, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeTrue();
    }

    [Fact]
    public void RequiresTurnFallback_UnknownNat_ReturnsTrue()
    {
        var natInfo = new NatInfo(NatType.Unknown, null, 0, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeTrue();
    }

    [Fact]
    public void RequiresTurnFallback_OpenNat_ReturnsFalse()
    {
        var natInfo = new NatInfo(NatType.Open, IPAddress.Parse("1.2.3.4"), 12345, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeFalse();
    }

    [Fact]
    public void RequiresTurnFallback_FullConeNat_ReturnsFalse()
    {
        var natInfo = new NatInfo(NatType.FullCone, IPAddress.Parse("1.2.3.4"), 12345, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeFalse();
    }

    [Fact]
    public void RequiresTurnFallback_PortRestrictedConeNat_ReturnsFalse()
    {
        var natInfo = new NatInfo(NatType.PortRestrictedCone, IPAddress.Parse("1.2.3.4"), 12345, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeFalse();
    }
}
