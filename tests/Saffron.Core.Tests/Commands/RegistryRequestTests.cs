using System.Text;
using Saffron.Core.Commands.Registry;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0025, AC-3: the proxy accepts only <c>CONNECT host:443 HTTP/1.1</c> to a host on the list. Anything else gets a 405,
/// any other port a 403, a host not on the list a 403; a request it cannot read plainly a 400. The head ends at the first empty
/// line and is capped at 8 KiB.
/// </summary>
public sealed class RegistryRequestTests
{
    private static readonly RegistryList List = new(["registry.npmjs.org", "*.pythonhosted.org"]);

    private static RegistryRequest Parse(string head) => RegistryRequest.Parse(Encoding.Latin1.GetBytes(head), List);

    [Fact]
    public void A_connect_to_a_listed_host_on_443_is_accepted_with_its_canonical_host()
    {
        Parse("CONNECT Registry.NPMJS.org.:443 HTTP/1.1\r\nHost: registry.npmjs.org:443\r\nUser-Agent: npm\r\n\r\n")
            .ShouldBe(new RegistryRequest(RegistryRequest.Accepted, "registry.npmjs.org", "registry.npmjs.org"));
    }

    [Fact]
    public void A_connect_to_a_subdomain_of_a_star_entry_is_accepted()
    {
        Parse("CONNECT files.pythonhosted.org:443 HTTP/1.1\r\n\r\n").Status.ShouldBe(RegistryRequest.Accepted);
    }

    [Theory]
    [InlineData("GET http://registry.npmjs.org/ HTTP/1.1\r\nHost: registry.npmjs.org\r\n\r\n")]
    [InlineData("POST registry.npmjs.org:443 HTTP/1.1\r\n\r\n")]
    [InlineData("connect registry.npmjs.org:443 HTTP/1.1\r\n\r\n")]
    [InlineData("PRI * HTTP/2.0\r\n\r\n")]
    public void Any_method_but_connect_gets_a_405(string head)
    {
        Parse(head).ShouldBe(new RegistryRequest(405, null, null));
    }

    [Theory]
    [InlineData("CONNECT registry.npmjs.org:80 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT registry.npmjs.org:0443 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT registry.npmjs.org:8443 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT registry.npmjs.org:+443 HTTP/1.1\r\n\r\n")]
    public void Any_port_but_443_gets_a_403(string head)
    {
        Parse(head).Status.ShouldBe(403);
    }

    [Fact]
    public void A_host_not_on_the_list_gets_a_403_and_is_named()
    {
        Parse("CONNECT Example.com:443 HTTP/1.1\r\n\r\n").ShouldBe(new RegistryRequest(403, null, "example.com"));
    }

    [Theory]
    [InlineData("CONNECT 10.0.0.1:443 HTTP/1.1\r\n\r\n", "10.0.0.1")]
    [InlineData("CONNECT 127.0.0.1:443 HTTP/1.1\r\n\r\n", "127.0.0.1")]
    [InlineData("CONNECT [::1]:443 HTTP/1.1\r\n\r\n", "[::1]")]
    [InlineData("CONNECT 0x7f000001:443 HTTP/1.1\r\n\r\n", "0x7f000001")]
    [InlineData("CONNECT user@registry.npmjs.org:443 HTTP/1.1\r\n\r\n", "user@registry.npmjs.org")]
    public void An_address_or_anything_not_a_host_name_gets_a_403_named_as_it_was_asked(string head, string shown)
    {
        Parse(head).ShouldBe(new RegistryRequest(403, null, shown));
    }

    [Theory]
    [InlineData("CONNECT registry.npmjs.org HTTP/1.1\r\n\r\n")] // no port
    [InlineData("CONNECT registry.npmjs.org:443 HTTP/1.0\r\n\r\n")]
    [InlineData("CONNECT registry.npmjs.org:443 HTTP/1.1 x\r\n\r\n")]
    [InlineData("CONNECT  registry.npmjs.org:443 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT registry.npmjs.org:443\r\n\r\n")]
    [InlineData("CONNECT registry.npmjs.org:443 HTTP/1.1\n\n")] // bare line feeds
    [InlineData("CONNECT registry.npmjs.org:443 HTTP/1.1\r\nHost: x\ry\r\n\r\n")] // a lone carriage return
    [InlineData("CONNECT registry.npmjs.org:443 HTTP/1.1\r\nHost: \u0000\r\n\r\n")] // a control byte in a header
    [InlineData("CONNECT registry.npmjs.org:443 HTTP/1.1\r\nHost: rég\r\n\r\n")] // a byte past ASCII
    [InlineData("CONNECT régistry.npmjs.org:443 HTTP/1.1\r\n\r\n")] // a byte past ASCII in the target
    [InlineData("\r\n\r\n")]
    public void A_request_that_cannot_be_read_plainly_gets_a_400(string head)
    {
        Parse(head).ShouldBe(new RegistryRequest(400, null, null));
    }

    [Fact]
    public void The_head_ends_after_the_first_empty_line()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("CONNECT a:443 HTTP/1.1\r\nX: y\r\n\r\nTLS");

        RegistryRequest.HeadLength(bytes).ShouldBe(bytes.Length - 3);
    }

    [Fact]
    public void An_empty_line_split_across_reads_is_found_when_only_the_newest_read_is_searched()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("CONNECT a:443 HTTP/1.1\r\nX: y\r\n\r\n");

        RegistryRequest.HeadLength(bytes, newFrom: bytes.Length - 1).ShouldBe(bytes.Length);
    }

    [Fact]
    public void Bytes_already_searched_are_not_searched_again()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("\r\n\r\nCONNECT a:443 HTTP/1.1\r\n");

        RegistryRequest.HeadLength(bytes, newFrom: 10).ShouldBe(-1);
    }

    [Fact]
    public void A_head_without_its_empty_line_has_no_length_yet()
    {
        RegistryRequest.HeadLength(Encoding.ASCII.GetBytes("CONNECT a:443 HTTP/1.1\r\nX: y\r\n")).ShouldBe(-1);
    }

    [Fact]
    public void The_head_is_capped_at_8_kib()
    {
        RegistryRequest.MostHeadBytes.ShouldBe(8 * 1024);
    }
}
