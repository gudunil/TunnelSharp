using FluentAssertions;

namespace TunnelSharp.Server.Tests;

public sealed class PlaceholderTests
{
    [Fact]
    public void Placeholder_ShouldPass()
    {
        true.Should().BeTrue();
    }
}
