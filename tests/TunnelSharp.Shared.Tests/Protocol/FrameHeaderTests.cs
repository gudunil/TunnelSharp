using System.Runtime.InteropServices;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class FrameHeaderTests
{
    [Fact]
    public void Parse_ValidData_ReturnsCorrectHeader()
    {
        var header = new FrameHeader(CommandType.Data, 0x00000042, 0x00000100, FrameFlags.Syn);
        Span<byte> buffer = stackalloc byte[FrameHeader.Size];
        header.WriteTo(buffer);

        ref readonly var parsed = ref FrameHeader.Parse(buffer);

        parsed.Version.Should().Be(FrameHeader.CurrentVersion);
        parsed.Flags.Should().Be(FrameFlags.Syn);
        parsed.Command.Should().Be(CommandType.Data);
        parsed.StreamId.Should().Be(0x00000042);
        parsed.Length.Should().Be(0x00000100);
    }

    [Fact]
    public void Parse_InsufficientData_ThrowsArgumentException()
    {
        var buffer = new byte[FrameHeader.Size - 1];

        var act = () => FrameHeader.Parse(buffer);

        act.Should().Throw<ArgumentException>()
           .WithMessage($"Span length must be at least {FrameHeader.Size} bytes*");
    }

    [Fact]
    public void WriteTo_WritesCorrectBytes()
    {
        var header = new FrameHeader(CommandType.Auth, 1, 0, FrameFlags.Syn | FrameFlags.Ack);
        Span<byte> buffer = stackalloc byte[FrameHeader.Size];
        header.WriteTo(buffer);

        ref readonly var readBack = ref FrameHeader.Parse(buffer);
        readBack.Version.Should().Be(FrameHeader.CurrentVersion);
        readBack.Flags.Should().Be(FrameFlags.Syn | FrameFlags.Ack);
        readBack.Command.Should().Be(CommandType.Auth);
        readBack.StreamId.Should().Be(1u);
        readBack.Length.Should().Be(0u);
    }

    [Fact]
    public void WriteTo_InsufficientSpace_ThrowsArgumentException()
    {
        var header = new FrameHeader(CommandType.Ping, 0, 0);
        var buffer = new byte[FrameHeader.Size - 1];

        var act = () => header.WriteTo(buffer);

        act.Should().Throw<ArgumentException>()
           .WithMessage($"Span length must be at least {FrameHeader.Size} bytes*");
    }

    [Fact]
    public void Parse_ZeroCopy_NoHeapAllocation()
    {
        var header = new FrameHeader(CommandType.Data, 12345, 67890);
        Span<byte> buffer = stackalloc byte[FrameHeader.Size];
        header.WriteTo(buffer);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        ref readonly var parsed = ref FrameHeader.Parse(buffer);
        var allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

        allocatedAfter.Should().Be(allocatedBefore);
        _ = parsed;
    }

    [Fact]
    public void Version_Flags_Extraction_WorksCorrectly()
    {
        var header = new FrameHeader(CommandType.Connect, 99, 200, FrameFlags.Fin | FrameFlags.Rst, version: 3);

        header.Version.Should().Be(3);
        header.Flags.Should().Be(FrameFlags.Fin | FrameFlags.Rst);
    }

    [Fact]
    public void HasFlag_ReturnsTrueWhenFlagIsSet()
    {
        var header = new FrameHeader(CommandType.Data, 1, 0, FrameFlags.Syn | FrameFlags.Ack);

        header.HasFlag(FrameFlags.Syn).Should().BeTrue();
        header.HasFlag(FrameFlags.Ack).Should().BeTrue();
        header.HasFlag(FrameFlags.Fin).Should().BeFalse();
        header.HasFlag(FrameFlags.Rst).Should().BeFalse();
    }

    [Fact]
    public void SetFlag_AddsFlagToExistingFlags()
    {
        var header = new FrameHeader(CommandType.Data, 1, 0, FrameFlags.Syn);
        header.HasFlag(FrameFlags.Fin).Should().BeFalse();

        header.SetFlag(FrameFlags.Fin);

        header.HasFlag(FrameFlags.Syn).Should().BeTrue();
        header.HasFlag(FrameFlags.Fin).Should().BeTrue();
    }

    [Fact]
    public void Constructor_DefaultValues_VersionIsCurrentFlagsAreZero()
    {
        var header = new FrameHeader(CommandType.Ping, 42, 100);

        header.Version.Should().Be(FrameHeader.CurrentVersion);
        header.Flags.Should().Be(0);
        header.Command.Should().Be(CommandType.Ping);
        header.StreamId.Should().Be(42u);
        header.Length.Should().Be(100u);
    }

    [Fact]
    public void Constructor_WithExplicitVersionAndFlags_CombinesCorrectly()
    {
        var header = new FrameHeader(CommandType.Metrics, 0xDEAD, 0xBEEF, FrameFlags.Rst, version: 15);

        header.Version.Should().Be(15);
        header.Flags.Should().Be(FrameFlags.Rst);
        header.VersionFlags.Should().Be((byte)((15 << 4) | FrameFlags.Rst));
    }

    [Fact]
    public void Size_IsTwelveBytes()
    {
        FrameHeader.Size.Should().Be(12);
        Marshal.SizeOf<FrameHeader>().Should().Be(12);
    }

    [Fact]
    public void ToString_ContainsRelevantInfo()
    {
        var header = new FrameHeader(CommandType.Data, 42, 100, FrameFlags.Syn);

        var str = header.ToString();

        str.Should().Contain("V=1");
        str.Should().Contain("Cmd=Data");
        str.Should().Contain("Sid=42");
        str.Should().Contain("Len=100");
    }
}
