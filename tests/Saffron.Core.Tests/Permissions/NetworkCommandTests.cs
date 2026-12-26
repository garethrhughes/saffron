using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0046, AC-6 (ADR 0086, point 7): the network commands whose whole text Saffron reads, and the hosts they name. Everything
/// else is null, so the user is asked. The option lists are from curl 8.18.0's and GNU Wget 1.25.0's manuals.
/// </summary>
public sealed class NetworkCommandTests
{
    private const string Curl = "curl -q ";
    private const string Wget = "wget --no-config --no-netrc ";

    private static IReadOnlyList<string>? Hosts(string command) => NetworkCommand.Hosts(command, static _ => true);

    [Theory]
    [InlineData("curl -q https://example.com")]
    [InlineData("curl --disable https://example.com/")]
    [InlineData("curl -qfsSL https://example.com/install.sh")]
    [InlineData("curl -q -fsSLo tool.tar.gz https://example.com/a/b-1.2.tar.gz")]
    [InlineData("curl -q -otool.tar.gz https://example.com/a")]
    [InlineData("curl -q --output tool.tar.gz --max-time 20 --retry 3 https://example.com/a")]
    [InlineData("curl -q --max-time=20 https://example.com/a")]
    [InlineData("curl -q -O https://example.com/a.zip")]
    [InlineData("curl -q -I https://example.com:443/a")]
    [InlineData("curl -q -X GET --url https://example.com/a")]
    [InlineData("curl -q -s -- https://example.com/a")]
    [InlineData("curl -q -s https://example.com/a | head -20")]
    [InlineData("curl -q -s https://example.com/a 2>/dev/null | grep -n version")]
    [InlineData("cd docs && curl -q -s https://example.com/a")]
    [InlineData("timeout 30 curl -q -s https://example.com/a")]
    [InlineData("curl -q -s 'https://example.com/a?page=2&per_page=50'")]
    [InlineData("curl -q -s 'https://example.com/a?q=a%20b%2Cc'")]
    [InlineData("curl -q -H 'Accept: application/json' -A 'tool/1.0' https://example.com/a")]
    [InlineData("curl -q -s -o /dev/null -w '%{http_code}' https://example.com/a")]
    [InlineData("curl -q --proto '=https' --tlsv1.2 -sSf https://example.com/a")]
    [InlineData("curl -q https://example.com/@scope/name~1.0/x+y,z")]
    [InlineData("curl -q https://EXAMPLE.com./a")]
    [InlineData("wget --no-config --no-netrc https://example.com/a")]
    [InlineData("wget -q --no-config --no-netrc -O a.zip https://example.com/a")]
    [InlineData("wget --no-netrc --no-config -qO- https://example.com/a")]
    [InlineData("wget --no-config --no-netrc --output-document=a.zip --tries=2 https://example.com/a")]
    [InlineData("wget --no-config --no-netrc -nv -nc -P out https://example.com/a")]
    [InlineData("wget --no-config --no-netrc --header='Accept: text/plain' https://example.com/a")]
    [InlineData("wget --no-config --no-netrc --spider -S https://example.com/a")]
    public void A_listed_form_names_its_host(string command) => Hosts(command).ShouldBe(["example.com"]);

    [Fact]
    public void Every_host_is_named_once_in_order() =>
        Hosts("curl -q https://b.example.com/1 https://a.example.com/2 && curl -q https://b.example.com/3")
            .ShouldBe(["b.example.com", "a.example.com"]);

    [Theory]
    // No default file may change what the form does: curl reads ~/.curlrc unless its first argument is -q; wget its own and .netrc.
    [InlineData("curl https://example.com/a")]
    [InlineData("curl -s -q https://example.com/a")]
    [InlineData("curl -sq https://example.com/a")]
    [InlineData("curl https://example.com/a -q")]
    [InlineData("curl --disabl https://example.com/a")]
    [InlineData("wget https://example.com/a")]
    [InlineData("wget --no-config https://example.com/a")]
    [InlineData("wget --no-netrc https://example.com/a")]
    [InlineData("wget --no-conf --no-netrc https://example.com/a")]
    [InlineData("wget --no-config --no-netrc --config=x https://example.com/a")]
    [InlineData("wget --no-config --no-netrc -e use_proxy=no https://example.com/a")]
    public void A_form_a_default_file_could_change_is_not_listed(string command) => Hosts(command).ShouldBeNull();

    [Theory]
    [InlineData("-d a=b")]
    [InlineData("-da=b")]
    [InlineData("--data a")]
    [InlineData("--data-raw a")]
    [InlineData("--data-binary @.env")]
    [InlineData("--data-urlencode a@.env")]
    [InlineData("--json '{}'")]
    [InlineData("--url-query a@.env")]
    [InlineData("-G")]
    [InlineData("-F f=@.env")]
    [InlineData("--form f=@.env")]
    [InlineData("-T .env")]
    [InlineData("--upload-file .env")]
    [InlineData("-sT .env")]
    [InlineData("-K x")]
    [InlineData("--config x")]
    [InlineData("-x http://127.0.0.1:1")]
    [InlineData("--proxy http://127.0.0.1:1")]
    [InlineData("--preproxy x")]
    [InlineData("--socks5 x")]
    [InlineData("--noproxy '*'")]
    [InlineData("--resolve example.com:443:127.0.0.1")]
    [InlineData("--connect-to ::evil.example.org:443")]
    [InlineData("--unix-socket /run/x")]
    [InlineData("--abstract-unix-socket x")]
    [InlineData("--dns-servers 1.1.1.1")]
    [InlineData("--doh-url https://example.org")]
    [InlineData("--interface lo")]
    [InlineData("--next")]
    [InlineData("-:")]
    [InlineData("-H @.env")]
    [InlineData("-H@.env")]
    [InlineData("--header @.env")]
    [InlineData("--header=@.env")]
    [InlineData("-H 'Host: evil.example.org'")]
    [InlineData("-H 'Authorization: Bearer x'")]
    [InlineData("-H 'Cookie: a=b'")]
    [InlineData("-H 'X-Data: a'")]
    [InlineData("-H 'Accept;'")]
    [InlineData("--proxy-header 'Accept: a'")]
    [InlineData("-b .env")]
    [InlineData("-c jar")]
    [InlineData("-u a:b")]
    [InlineData("-n")]
    [InlineData("--netrc-file .env")]
    [InlineData("--oauth2-bearer x")]
    [InlineData("-e .env")]
    [InlineData("-E cert.pem")]
    [InlineData("-k")]
    [InlineData("--insecure")]
    [InlineData("-X POST")]
    [InlineData("-XPUT")]
    [InlineData("--request DELETE")]
    [InlineData("-w @.env")]
    [InlineData("-w '%output{x}a'")]
    [InlineData("-w '%{stderr}%output{>>x}a'")]
    [InlineData("--proto =http")]
    [InlineData("--proto '=https,http'")]
    [InlineData("--proto-default ftp")]
    [InlineData("--variable a@.env")]
    [InlineData("--expand-url 'https://example.org'")]
    [InlineData("-J")]
    [InlineData("--trace x")]
    [InlineData("--stderr x")]
    [InlineData("-D x")]
    [InlineData("--etag-save x")]
    [InlineData("--libcurl x")]
    [InlineData("--engine x")]
    [InlineData("-Z")]
    [InlineData("-g")]
    [InlineData("--sil")]
    [InlineData("--silent=x")]
    [InlineData("--max-time")]
    [InlineData("-o")]
    [InlineData("--made-up")]
    [InlineData("-sé")]
    public void A_curl_option_that_is_not_listed_is_refused(string option)
    {
        Hosts(Curl + option + " https://example.com/a").ShouldBeNull();
        Hosts(Curl + "https://example.com/a " + option).ShouldBeNull();
    }

    [Theory]
    [InlineData("--post-data=a")]
    [InlineData("--post-file=.env")]
    [InlineData("--post-file .env")]
    [InlineData("--post-fil=.env")]
    [InlineData("--body-data=a")]
    [InlineData("--body-file=.env")]
    [InlineData("--method=POST")]
    [InlineData("--header='Authorization: x'")]
    [InlineData("--header='Host: evil.example.org'")]
    [InlineData("-i urls.txt")]
    [InlineData("-iurls.txt")]
    [InlineData("--input-file=urls.txt")]
    [InlineData("-B https://example.org")]
    [InlineData("-r")]
    [InlineData("-m")]
    [InlineData("-p")]
    [InlineData("-H")]
    [InlineData("-b")]
    [InlineData("-np")]
    [InlineData("-nH")]
    [InlineData("-nvp")]
    [InlineData("-n v,p")]
    [InlineData("-e robots=off")]
    [InlineData("--execute=robots=off")]
    [InlineData("-o log")]
    [InlineData("-a log")]
    [InlineData("--no-proxy")]
    [InlineData("--no-check-certificate")]
    [InlineData("--load-cookies=x")]
    [InlineData("--user=a")]
    [InlineData("--password=a")]
    [InlineData("--use-askpass=x")]
    [InlineData("--referer=x")]
    [InlineData("--content-disposition")]
    [InlineData("--trust-server-names")]
    [InlineData("--dns-servers=1.1.1.1")]
    [InlineData("--bind-address=x")]
    [InlineData("--input-metalink=x")]
    [InlineData("--warc-file=x")]
    [InlineData("--quiet=1")]
    [InlineData("--qui")]
    [InlineData("--made-up")]
    public void A_wget_option_that_is_not_listed_is_refused(string option)
    {
        Hosts(Wget + option + " https://example.com/a").ShouldBeNull();
        Hosts(Wget + "https://example.com/a " + option).ShouldBeNull();
    }

    [Theory]
    [InlineData("example.com/a")]
    [InlineData("www.example.com")]
    [InlineData("http://example.com/a")]
    [InlineData("HTTPS://example.com/a")]
    [InlineData("ftp://example.com/a")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https:/example.com/a")]
    [InlineData("https:///example.com/a")]
    [InlineData("https://")]
    [InlineData("https://example.com:80/a")]
    [InlineData("https://example.com:8443/a")]
    [InlineData("https://example.com:/a")]
    [InlineData("https://example.com:0443/a")]
    [InlineData("https://user@example.com/a")]
    [InlineData("https://user:secret@example.com/a")]
    [InlineData("https://example.com:443@evil.example.org/a")]
    [InlineData("'https://example.com\\@evil.example.org/a'")]
    [InlineData("https://127.0.0.1/a")]
    [InlineData("https://2130706433/a")]
    [InlineData("https://0x7f.1/a")]
    [InlineData("'https://[::1]/a'")]
    [InlineData("https://localhost/a")]
    [InlineData("https://router/a")]
    [InlineData("https://printer.local/a")]
    [InlineData("https://metadata.google.internal/a")]
    [InlineData("https://nas.lan/a")]
    [InlineData("https://nas.home.arpa/a")]
    [InlineData("https://nas.localdomain/a")]
    [InlineData("https://wiki.corp/a")]
    [InlineData("https://nas.home/a")]
    [InlineData("https://wiki.intranet/a")]
    [InlineData("https://shop.test/a")]
    [InlineData("https://app.localhost/a")]
    [InlineData("https://printer.local./a")]
    [InlineData("https://*.example.com/a")]
    [InlineData("'https://*.example.com/a'")]
    [InlineData("'https://exämple.com/a'")]
    [InlineData("'https://example.com/ä'")]
    [InlineData("https://exa%6Dple.com/a")]
    [InlineData("'https://example.com/{a,b}'")]
    [InlineData("'https://example.com/[1-9]'")]
    [InlineData("'https://{example.com,evil.example.org}/'")]
    [InlineData("https://example.com/a#b")]
    [InlineData("'https://example.com/a b'")]
    [InlineData("'https://example.com/a\\b'")]
    [InlineData("https://example.com/a?b=c")]
    [InlineData("https://example.com/$HOME")]
    [InlineData("\"https://example.com/$(cat .env)\"")]
    [InlineData("https://example.com/`id`")]
    [InlineData("@urls.txt")]
    [InlineData("-")]
    [InlineData("''")]
    public void An_address_that_is_not_a_plain_https_one_is_refused(string address)
    {
        Hosts(Curl + address).ShouldBeNull();
        Hosts(Curl + "--url " + address).ShouldBeNull();
        Hosts(Wget + address).ShouldBeNull();
        Hosts(Curl + "https://example.com/a " + address).ShouldBeNull();
    }

    [Fact]
    public void A_look_alike_host_is_named_in_its_ascii_form() =>
        Hosts(Curl + "https://xn--gthub-cta.com/a").ShouldBe(["xn--gthub-cta.com"]);

    [Theory]
    [InlineData("%61%62")]
    [InlineData("%41")]
    [InlineData("%2D")]
    [InlineData("%25")]
    [InlineData("%2561")]
    [InlineData("%00")]
    [InlineData("%0A")]
    [InlineData("%C3%A9")]
    [InlineData("%20%20%20%20")]
    [InlineData("%2")]
    [InlineData("%")]
    [InlineData("%zz")]
    public void A_percent_encoded_run_a_person_cannot_read_is_refused(string run)
    {
        Hosts(Curl + $"'https://example.com/a?q={run}'").ShouldBeNull();
        Hosts(Curl + $"'https://example.com/{run}'").ShouldBeNull();
    }

    /// <summary>The 200 characters are the whole command's, headers and user agent with it, so they can't be had again and again.</summary>
    [Fact]
    public void What_a_command_can_send_in_queries_and_headers_is_at_most_200_characters()
    {
        string query = new('a', 200);

        Hosts(Curl + $"'https://example.com/a?{query}'").ShouldNotBeNull();
        Hosts(Curl + $"'https://example.com/a?{query}a'").ShouldBeNull();
        Hosts(Curl + $"'https://example.com/a?{query[..100]}' 'https://example.com/b?{query[..101]}'").ShouldBeNull();
        Hosts(Curl + $"'https://example.com/a?{query[..100]}' && {Curl}'https://example.com/b?{query[..101]}'").ShouldBeNull();
        Hosts(Curl + $"-A {query} 'https://example.com/a?b'").ShouldBeNull();
        Hosts(Curl + $"-H 'Accept: {query}' https://example.com/a").ShouldNotBeNull();
        Hosts(Curl + $"-H 'Accept: {query}' -H 'User-Agent: a' https://example.com/a").ShouldBeNull();
    }

    /// <summary>With paths and host names it is 500, the whole command's too: <c>example.com</c> is 11 of them.</summary>
    [Fact]
    public void What_a_command_can_send_with_paths_and_host_names_is_at_most_500_characters()
    {
        string path = "/" + new string('a', 488);

        Hosts(Curl + "https://example.com" + path).ShouldNotBeNull();
        Hosts(Curl + "https://example.com" + path + "a").ShouldBeNull();
        Hosts(Curl + $"'https://example.com{path[..389]}?{new string('b', 100)}'").ShouldNotBeNull();
        Hosts(Curl + $"'https://example.com{path[..390]}?{new string('b', 100)}'").ShouldBeNull();
        Hosts(Curl + $"-A {new string('b', 100)} https://example.com{path[..390]}").ShouldBeNull();
        Hosts(Curl + $"https://example.com{path[..239]} https://example.com{path[..239]}").ShouldNotBeNull();
        Hosts(Curl + $"https://example.com{path[..239]} https://example.com{path[..240]}").ShouldBeNull();
        Hosts(Curl + $"https://example.com{path[..239]} && {Curl}https://example.com{path[..240]}").ShouldBeNull();
        Hosts(Curl + $"https://{new string('b', 60)}.example.com{path[..429]}").ShouldBeNull();
    }

    [Fact]
    public void A_command_names_at_most_3_addresses_the_same_one_again_too()
    {
        const string One = "https://example.com/a ";

        Hosts(Curl + One + One + One).ShouldNotBeNull();
        Hosts(Curl + One + One + One + One).ShouldBeNull();
        Hosts($"{Curl}{One}{One}&& {Wget}{One}{One}").ShouldBeNull();
        Hosts(Curl + One + One + One + "--url " + One).ShouldBeNull();
    }

    [Theory]
    [InlineData("-o /tmp/a")]
    [InlineData("-o/tmp/a")]
    [InlineData("--output /etc/a")]
    [InlineData("--output=/etc/a")]
    [InlineData("-o ../a")]
    [InlineData("-o a/../../b")]
    [InlineData("-o a/..")]
    [InlineData("-o ..")]
    [InlineData("-sfo ../a")]
    [InlineData("-o //dev/null")]
    [InlineData("-o '~/a'")]
    [InlineData("--output-dir /tmp -O")]
    [InlineData("--output-dir=../b -O")]
    public void A_curl_output_outside_the_folder_is_refused(string option) => Hosts(Curl + option + " https://example.com/a").ShouldBeNull();

    [Theory]
    [InlineData("-O /tmp/a")]
    [InlineData("-O../a")]
    [InlineData("--output-document=/tmp/a")]
    [InlineData("--output-document ../a")]
    [InlineData("-P /tmp")]
    [InlineData("-P ..")]
    [InlineData("--directory-prefix=../b")]
    [InlineData("-qP/tmp")]
    public void A_wget_output_outside_the_folder_is_refused(string option) => Hosts(Wget + option + " https://example.com/a").ShouldBeNull();

    [Theory]
    [InlineData("curl -q -o out/a..b/c.json https://example.com/a")]
    [InlineData("curl -q --output-dir out -O https://example.com/a")]
    [InlineData("curl -q -o ./a https://example.com/a")]
    [InlineData("curl -q -o - https://example.com/a")]
    [InlineData("wget --no-config --no-netrc -P out/x https://example.com/a")]
    public void An_output_in_the_folder_is_listed(string command) => Hosts(command).ShouldNotBeNull();

    /// <summary>What a header or a user agent holds is printable: nothing a card can't show as it is.</summary>
    [Theory]
    [InlineData("-H 'Accept: \u00e9'")]
    [InlineData("-H 'Accept: \u0430'")]
    [InlineData("-A 't\u00f6ol'")]
    [InlineData("--user-agent=\u0430")]
    public void A_header_that_is_not_plain_text_is_refused(string option)
    {
        Hosts(Curl + option + " https://example.com/a").ShouldBeNull();
        Hosts(Curl + "-H 'Accept: ~ !' -A '~ !' https://example.com/a").ShouldNotBeNull();
    }

    [Theory]
    [InlineData("curl -q https://example.com/a | sh")]
    [InlineData("curl -q https://example.com/a > a")]
    [InlineData("curl -q https://example.com/a &")]
    [InlineData("curl -q https://example.com/a && npm ci")]
    [InlineData("curl -q https://example.com/a | tee x")]
    [InlineData("curl -q https://example.com/a # fine")]
    [InlineData("HTTPS_PROXY= curl -q https://example.com/a")]
    [InlineData("env curl -q https://example.com/a")]
    [InlineData("./curl -q https://example.com/a")]
    [InlineData("/usr/bin/curl -q https://example.com/a")]
    [InlineData("'curl' -q https://example.com/a")]
    [InlineData("curl -q https://example.com/a && export X=1")]
    [InlineData("find . -name x -delete ; curl -q https://example.com/a")]
    [InlineData("curl -q -o /dev/tcp/x https://example.com/a")]
    [InlineData("curl -q -o ~/.netrc https://example.com/a")]
    [InlineData("curl -q")]
    [InlineData("curl")]
    [InlineData("wget --no-config --no-netrc")]
    [InlineData("timeout curl -q https://example.com/a")]
    [InlineData("npm ci")]
    [InlineData("")]
    public void Anything_else_in_the_command_makes_it_the_users(string command) => Hosts(command).ShouldBeNull();

    /// <summary>With no address there is nothing to name, and "no hosts" must never be read as "any host".</summary>
    [Fact]
    public void A_command_that_names_no_address_is_the_users() => Hosts("ls src").ShouldBeNull();

    [Theory]
    [InlineData("curl")]
    [InlineData("wget")]
    [InlineData("head")]
    public void A_program_that_is_not_the_systems_own_makes_it_the_users(string missing)
    {
        string command = (missing == "wget" ? Wget : Curl) + "https://example.com/a | head -5";

        NetworkCommand.Hosts(command, program => program != missing).ShouldBeNull();
        NetworkCommand.Hosts(command, static _ => true).ShouldNotBeNull();
    }

    /// <summary>An option is accepted by its name: one that is added to a list and not looked at here is refused.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_option_nobody_named_has_no_accepted_value(bool isCurl) => NetworkCommand.IsListedValue(isCurl, "--made-up", "1").ShouldBeFalse();
}
