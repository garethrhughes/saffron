using Saffron.Contracts.Common;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Contracts;

public sealed class SecretTextTests
{
    private const string Token = "seeded-token-value";

    [Fact]
    public void Reveal_gives_the_value_back()
    {
        new SecretText(Token).Reveal().ShouldBe(Token);
    }

    [Fact]
    public void Printing_it_never_shows_the_value()
    {
        SecretText secret = new(Token);

        secret.ToString().ShouldBe("[redacted]");
        $"{secret}".ShouldNotContain(Token);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(" ", false)]
    [InlineData(Token, false)]
    public void Is_empty_only_when_it_holds_no_character(string value, bool expected)
    {
        new SecretText(value).IsEmpty.ShouldBe(expected);
    }
}
