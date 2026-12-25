using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0042, AC-3, AC-5 and AC-16: a header's name, what its value can be, and what a typed one becomes.</summary>
public sealed class ConnectionHeadersTests
{
    private const string Refused =
        """
        Host Content-Type Content-Length Content-Encoding Accept Accept-Encoding Accept-Language Connection Keep-Alive Transfer-Encoding TE
        Upgrade Trailer Expect Via Range If-Match If-None-Match Cookie Set-Cookie Origin Referer User-Agent Proxy-Authorization Proxy-Connection Sec-Fetch-Mode Alt-Svc
        Forwarded X-Forwarded-For X-Forwarded-Host X-Real-IP X-HTTP-Method-Override X-HTTP-Method X-Method-Override X-Original-URL X-Rewrite-URL traceparent tracestate
        baggage Mcp-Session-Id Mcp-Protocol-Version Mcp-Name Mcp-Param-x Last-Event-ID Allow Expires Last-Modified
        """;

    public static TheoryData<string> RefusedNames => [.. Refused.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void A_header_that_is_not_a_keys_to_set_is_refused_in_any_case(string name)
    {
        ConnectionHeaderNames.HasForm(name).ShouldBeTrue();
        ConnectionHeaderNames.IsRefused(name).ShouldBeTrue();
        ConnectionHeaderNames.IsRefused(name.ToUpperInvariant()).ShouldBeTrue();
        ConnectionHeaderNames.IsRefused(name.ToLowerInvariant()).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Authorization")]
    [InlineData("X-Api-Key")]
    [InlineData("CONTEXT7_API_KEY")]
    [InlineData("Api-Token")]
    [InlineData("X-Goog-Api-Key")]
    [InlineData("Private-Token")]
    [InlineData("Hostname")]
    public void An_ordinary_name_is_taken(string name) => (ConnectionHeaderNames.HasForm(name), ConnectionHeaderNames.IsRefused(name)).ShouldBe((true, false));

    [Theory]
    [InlineData("")]
    [InlineData("X Api")]
    [InlineData("X-Api:")]
    [InlineData("X-Api\r\nHost")]
    [InlineData("X-Äpi")]
    [InlineData("X(Api)")]
    [InlineData("X\"Api")]
    public void What_is_no_token_is_no_name(string name) => ConnectionHeaderNames.HasForm(name).ShouldBeFalse();

    [Fact]
    public void A_name_has_a_longest_length()
    {
        ConnectionHeaderNames.HasForm(new string('x', ConnectionHeaderNames.MostCharacters)).ShouldBeTrue();
        ConnectionHeaderNames.HasForm(new string('x', ConnectionHeaderNames.MostCharacters + 1)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("canary", true)]
    [InlineData("Bearer canary~!", true)]
    [InlineData("", false)]
    [InlineData("canary\r\nX: 1", false)]
    [InlineData("canary\n", false)]
    [InlineData("canary\tx", false)]
    [InlineData("canary\0", false)]
    [InlineData("canary\u007f", false)]
    [InlineData("canaryé", false)]
    [InlineData(" canary", false)]
    [InlineData("canary ", false)]
    public void A_value_is_visible_ascii_on_one_line(string value, bool can)
    {
        string? reason = HeaderValue.WhyNot(new SecretText(value));

        (reason is null).ShouldBe(can);
        reason?.ShouldNotContain("canary");
    }

    [Fact]
    public void A_value_has_a_longest_length()
    {
        HeaderValue.WhyNot(new SecretText(new string('x', HeaderValue.MostCharacters))).ShouldBeNull();
        HeaderValue.WhyNot(new SecretText(new string('x', HeaderValue.MostCharacters + 1))).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("k1", "Bearer k1", HeaderValueForm.Bearer)]
    [InlineData("  k1\n", "Bearer k1", HeaderValueForm.Bearer)]
    [InlineData("Bearer k1", "Bearer k1", HeaderValueForm.Bearer)]
    [InlineData("bearer   k1", "Bearer k1", HeaderValueForm.Bearer)]
    [InlineData("Authorization: Bearer k1", "Bearer k1", HeaderValueForm.Bearer)]
    [InlineData("authorization:k1", "Bearer k1", HeaderValueForm.Bearer)]
    [InlineData("Authorization: Basic abc", "Basic abc", HeaderValueForm.AsTyped)]
    [InlineData("Token k1", "Token k1", HeaderValueForm.AsTyped)]
    [InlineData("BearerX", "Bearer BearerX", HeaderValueForm.Bearer)]
    [InlineData("Bearer", "", HeaderValueForm.Bearer)]
    [InlineData("Authorization:", "", HeaderValueForm.Bearer)]
    public void A_typed_key_for_authorization_gets_its_bearer_once(string typed, string sent, HeaderValueForm form)
    {
        (SecretText value, HeaderValueForm found) = HeaderValue.OfTyped("AUTHORIZATION", new SecretText(typed));

        (value.Reveal(), found).ShouldBe((sent, form));
    }

    [Fact]
    public void A_typed_key_for_another_header_is_only_trimmed()
    {
        (SecretText value, HeaderValueForm form) = HeaderValue.OfTyped("X-Api-Key", new SecretText(" Authorization: k1 "));

        (value.Reveal(), form).ShouldBe(("Authorization: k1", HeaderValueForm.AsTyped));
    }
}
