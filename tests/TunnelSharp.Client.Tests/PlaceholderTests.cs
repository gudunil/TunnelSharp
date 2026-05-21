using FluentAssertions;

namespace TunnelSharp.Client.Tests;

public sealed class PlaceholderTests
{
    [Fact]
    public void Placeholder_ShouldPass()
    {
        true.Should().BeTrue();
    }
}
