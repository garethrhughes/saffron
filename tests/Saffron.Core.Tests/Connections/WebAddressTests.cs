using System.Net;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0042, AC-2: one canonical address, and every refusal with a sentence that never repeats it.</summary>
public sealed class WebAddressTests
{
    [Theory]
    [InlineData("https://mcp.example.com/mcp", "https://mcp.example.com/mcp")]
    [InlineData("HTTPS://MCP.Example.COM:443", "https://mcp.example.com/")]
    [InlineData("https://example.com:8443/a/../b", "https://example.com:8443/b")]
    [InlineData("https://example.com/a%2Fb?x=1&y=ä", "https://example.com/a%2Fb?x=1&y=%C3%A4")]
    [InlineData("https://bücher.example/mcp", "https://xn--bcher-kva.example/mcp")]
    [InlineData("https://192.0.2.7/mcp", "https://192.0.2.7/mcp")]
    [InlineData("https://[2001:DB8::1]/mcp", "https://[2001:db8::1]/mcp")]
    [InlineData("http://localhost:3000/mcp", "http://localhost:3000/mcp")]
    [InlineData("http://LOCALHOST/mcp", "http://localhost/mcp")]
    [InlineData("http://127.0.0.1:80/", "http://127.0.0.1/")]
    [InlineData("http://127.8.9.1/", "http://127.8.9.1/")]
    [InlineData("http://[::1]:3000/", "http://[::1]:3000/")]
    [InlineData("https://example.com/@scope/mcp", "https://example.com/@scope/mcp")]
    public void One_form_is_given_and_is_given_again(string written, string canonical)
    {
        Read(written).Text.ShouldBe(canonical);
        Read(canonical).ShouldBe(Read(written));
    }

    [Theory]
    [InlineData("", WebAddressFault.TooLong)]
    [InlineData("https://exa mple.com/", WebAddressFault.HiddenCharacter)]
    [InlineData("https://example.com/\u200b", WebAddressFault.HiddenCharacter)]
    [InlineData("https://example.com/\n", WebAddressFault.HiddenCharacter)]
    [InlineData("https://example.com/\u202e", WebAddressFault.HiddenCharacter)]
    [InlineData("https:\\\\example.com/", WebAddressFault.HiddenCharacter)]
    [InlineData("example.com/mcp", WebAddressFault.NotWeb)]
    [InlineData("ftp://example.com/", WebAddressFault.NotWeb)]
    [InlineData("file:///etc/passwd", WebAddressFault.NotWeb)]
    [InlineData("https://me:canary@example.com/", WebAddressFault.HasUserName)]
    [InlineData("https://canary@example.com/", WebAddressFault.HasUserName)]
    [InlineData("https://example.com/#canary", WebAddressFault.HasFragment)]
    [InlineData("https://example.com./", WebAddressFault.TrailingDot)]
    [InlineData("https://2130706433/", WebAddressFault.OddNumber)]
    [InlineData("https://0x7f.1/", WebAddressFault.OddNumber)]
    [InlineData("https://127.1/", WebAddressFault.OddNumber)]
    [InlineData("https://0177.0.0.1/", WebAddressFault.OddNumber)]
    [InlineData("https:///mcp", WebAddressFault.NotAnAddress)]
    [InlineData("https://example.com:0/", WebAddressFault.NotAnAddress)]
    [InlineData("https://[fe80::1%25eth0]/", WebAddressFault.NotAnAddress)]
    [InlineData("http://example.com/", WebAddressFault.NotEncrypted)]
    [InlineData("http://192.168.1.2/", WebAddressFault.NotEncrypted)]
    [InlineData("http://localhost.example.com/", WebAddressFault.NotEncrypted)]
    [InlineData("http://my.localhost/", WebAddressFault.NotEncrypted)]
    [InlineData("https://0.0.0.0/", WebAddressFault.Unspecified)]
    [InlineData("http://[::]/", WebAddressFault.Unspecified)]
    [InlineData("http://[::ffff:127.0.0.1]/", WebAddressFault.Version4InVersion6)]
    [InlineData("https://[::127.0.0.1]/", WebAddressFault.Version4InVersion6)]
    [InlineData("https://[64:ff9b::7f00:1]/", WebAddressFault.Version4InVersion6)]
    [InlineData("https://[2002:7f00:1::]/", WebAddressFault.Version4InVersion6)]
    [InlineData("https://example.com/?api_key=canary", WebAddressFault.KeyInQuery)]
    [InlineData("https://example.com/?a=1&b=2;%74oken=canary", WebAddressFault.KeyInQuery)]
    public void One_that_can_not_be_used_says_why_and_repeats_nothing(string written, WebAddressFault fault)
    {
        WebAddress.TryRead(written, out WebAddress? address, out WebAddressFault found).ShouldBeFalse();

        (address, found).ShouldBe((null, fault));
        string said = WebAddress.Sentence(found);
        said.ShouldNotBeEmpty();
        said.ShouldNotContain("canary");
        said.ShouldNotContain("example.com");
    }

    [Fact]
    public void Every_fault_has_a_sentence_of_its_own() => Enum.GetValues<WebAddressFault>().Select(WebAddress.Sentence).ShouldBeUnique();

    [Fact]
    public void One_that_is_too_long_is_refused_and_the_longest_is_not()
    {
        const string Start = "https://example.com/";
        Read(Start + new string('a', WebAddress.MostLength - Start.Length)).Text.Length.ShouldBe(WebAddress.MostLength);
        WebAddress.TryRead(Start + new string('a', WebAddress.MostLength - Start.Length + 1), out _, out WebAddressFault fault).ShouldBeFalse();
        fault.ShouldBe(WebAddressFault.TooLong);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("KEY")]
    [InlineData("apiKey")]
    [InlineData("APIKey")]
    [InlineData("X-Api-Key")]
    [InlineData("api_key")]
    [InlineData("access_token")]
    [InlineData("accesstoken")]
    [InlineData("AccessKeyId")]
    [InlineData("client.secret")]
    [InlineData("user[password]")]
    [InlineData("passwd")]
    [InlineData("passphrase")]
    [InlineData("pass")]
    [InlineData("db_pwd")]
    [InlineData("credential")]
    [InlineData("credentials")]
    [InlineData("auth")]
    [InlineData("auth_code")]
    [InlineData("authCode")]
    [InlineData("authorization")]
    [InlineData("bearer")]
    [InlineData("jwt")]
    [InlineData("sig")]
    [InlineData("x-signature")]
    [InlineData("session")]
    [InlineData("sessionId")]
    [InlineData("SID")]
    [InlineData("code")]
    [InlineData("Code")]
    [InlineData("%6B%65%79")]
    [InlineData("my+key")]
    public void A_name_that_looks_like_a_keys_is_one(string name) => WebAddress.IsKeysName(name).ShouldBeTrue();

    [Theory]
    [InlineData("design")]
    [InlineData("author")]
    [InlineData("monkey")]
    [InlineData("compass")]
    [InlineData("language_code")]
    [InlineData("codec")]
    [InlineData("assignee")]
    [InlineData("keyboard")]
    [InlineData("project")]
    [InlineData("obsession")]
    [InlineData("")]
    public void An_ordinary_name_is_none(string name) => WebAddress.IsKeysName(name).ShouldBeFalse();

    [Fact]
    public void A_key_belongs_to_the_scheme_the_host_and_the_port()
    {
        Read("https://example.com/a?x=1").Origin.ShouldBe("https://example.com:443");
        Read("https://example.com:8443/b").Origin.ShouldBe("https://example.com:8443");
        Read("http://[::1]/").Origin.ShouldBe("http://[::1]:80");
    }

    [Fact]
    public void The_host_is_told_in_ascii_and_as_it_reads()
    {
        WebAddress address = Read("https://bücher.example/");

        (address.Host, address.ReadableHost).ShouldBe(("xn--bcher-kva.example", "bücher.example"));
        Read("https://example.com/").ReadableHost.ShouldBeNull();
        address.ToString().ShouldNotContain("cher");
    }

    [Theory]
    [InlineData("93.184.216.34", true, true)]
    [InlineData("2606:4700::1111", true, true)]
    [InlineData("10.0.0.1", false, true)]
    [InlineData("172.16.0.1", false, true)]
    [InlineData("172.32.0.1", true, true)]
    [InlineData("192.168.1.1", false, true)]
    [InlineData("100.64.0.1", false, true)]
    [InlineData("fd00::1", false, true)]
    [InlineData("::ffff:10.0.0.1", false, true)]
    [InlineData("64:ff9b::a00:1", false, true)]
    [InlineData("2002:a00:1::", false, true)]
    [InlineData("127.0.0.1", false, false)]
    [InlineData("::1", false, false)]
    [InlineData("::ffff:127.0.0.1", false, false)]
    [InlineData("64:ff9b::7f00:1", false, false)]
    [InlineData("2002:7f00:1::", false, false)]
    [InlineData("169.254.169.254", false, false)]
    [InlineData("64:ff9b::a9fe:a9fe", false, false)]
    [InlineData("fe80::1", false, false)]
    [InlineData("0.0.0.0", false, false)]
    [InlineData("::", false, false)]
    [InlineData("0.1.2.3", false, false)]
    [InlineData("224.0.0.1", false, false)]
    [InlineData("ff02::1", false, false)]
    [InlineData("255.255.255.255", false, false)]
    [InlineData("2001:0:1::1", false, false)]
    public void A_projects_address_may_lead_to_public_places_and_the_users_own_into_their_network_too(string number, bool project, bool users)
    {
        IPAddress address = IPAddress.Parse(number);

        (WebPlaces.MayBeContacted(address, isUsersOwn: false), WebPlaces.MayBeContacted(address, isUsersOwn: true)).ShouldBe((project, users));
    }

    private static WebAddress Read(string written) =>
        WebAddress.TryRead(written, out WebAddress? address, out WebAddressFault fault) ? address : throw new ShouldAssertException($"{written}: {fault}");
}
