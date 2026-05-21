using System.Diagnostics;
using System.Text;
using FluentAssertions;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class TokenAuthTests
{
    [Fact]
    public void Validate_WithCorrectToken_ReturnsTrue()
    {
        var auth = new TokenAuth("my-secret-token");
        auth.Validate("my-secret-token").Should().BeTrue();
    }

    [Fact]
    public void Validate_WithIncorrectToken_ReturnsFalse()
    {
        var auth = new TokenAuth("my-secret-token");
        auth.Validate("wrong-token").Should().BeFalse();
    }

    [Fact]
    public void Validate_WithNullToken_ReturnsFalse()
    {
        var auth = new TokenAuth("my-secret-token");
        auth.Validate((string)null!).Should().BeFalse();
    }

    [Fact]
    public void Validate_WithEmptyToken_ReturnsFalse()
    {
        var auth = new TokenAuth("my-secret-token");
        auth.Validate(string.Empty).Should().BeFalse();
    }

    [Fact]
    public void Validate_WithNullValidToken_AcceptsEmptyString()
    {
        var auth = new TokenAuth(null!);
        auth.Validate(string.Empty).Should().BeTrue();
    }

    [Fact]
    public void Validate_ByteOverload_WithCorrectToken_ReturnsTrue()
    {
        var auth = new TokenAuth("my-secret-token");
        var tokenBytes = Encoding.UTF8.GetBytes("my-secret-token");
        auth.Validate(tokenBytes).Should().BeTrue();
    }

    [Fact]
    public void Validate_ByteOverload_WithIncorrectToken_ReturnsFalse()
    {
        var auth = new TokenAuth("my-secret-token");
        var tokenBytes = Encoding.UTF8.GetBytes("wrong-token");
        auth.Validate(tokenBytes).Should().BeFalse();
    }

    [Fact]
    public void Validate_TimingConsistency_ForCorrectVsIncorrect()
    {
        var auth = new TokenAuth("my-secret-token-12345");
        var correctToken = "my-secret-token-12345";
        var incorrectToken = "my-secret-token-12346";

        var correctSw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            auth.Validate(correctToken);
        correctSw.Stop();

        var incorrectSw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            auth.Validate(incorrectToken);
        incorrectSw.Stop();

        var ratio = (double)incorrectSw.ElapsedTicks / correctSw.ElapsedTicks;
        ratio.Should().BeInRange(0.5, 2.0,
            "FixedTimeEquals should make timing roughly consistent between correct and incorrect tokens");
    }
}
