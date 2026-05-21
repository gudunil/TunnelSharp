using FluentAssertions;
using TunnelSharp.Shared.Crypto;

namespace TunnelSharp.Shared.Tests.Crypto;

public sealed class PasswordAuthTests
{
    [Fact]
    public void HashPassword_ReturnsNonEmptyString()
    {
        var hash = PasswordAuth.HashPassword("test-password");
        hash.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void HashPassword_ReturnsDifferentHashesForDifferentPasswords()
    {
        var hash1 = PasswordAuth.HashPassword("password1");
        var hash2 = PasswordAuth.HashPassword("password2");
        hash1.Should().NotBe(hash2);
    }

    [Fact]
    public void Validate_WithCorrectPassword_ReturnsTrue()
    {
        var hash = PasswordAuth.HashPassword("my-password");
        var auth = new PasswordAuth(hash);
        auth.Validate("my-password").Should().BeTrue();
    }

    [Fact]
    public void Validate_WithIncorrectPassword_ReturnsFalse()
    {
        var hash = PasswordAuth.HashPassword("my-password");
        var auth = new PasswordAuth(hash);
        auth.Validate("wrong-password").Should().BeFalse();
    }

    [Fact]
    public void Validate_WithNullPassword_ReturnsFalse()
    {
        var auth = new PasswordAuth(PasswordAuth.HashPassword("test"));
        auth.Validate(null!).Should().BeFalse();
    }

    [Fact]
    public void Validate_WithEmptyPassword_ReturnsFalse()
    {
        var auth = new PasswordAuth(PasswordAuth.HashPassword("test"));
        auth.Validate(string.Empty).Should().BeFalse();
    }

    [Fact]
    public void Validate_WithEmptyHash_ReturnsFalse()
    {
        var auth = new PasswordAuth(string.Empty);
        auth.Validate("any-password").Should().BeFalse();
    }

    [Fact]
    public void Validate_WithNullHash_ReturnsFalse()
    {
        var auth = new PasswordAuth(null!);
        auth.Validate("any-password").Should().BeFalse();
    }
}
