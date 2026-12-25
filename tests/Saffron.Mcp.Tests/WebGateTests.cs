using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0042, AC-4 and AC-5, on the one way out by itself: whatever asks, it goes to the one address or nowhere, and who asked never has the key.</summary>
public sealed class WebGateTests : IAsyncDisposable
{
    private readonly WebScript _script = new(WebServerStub.Certificate("localhost"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _script.DisposeAsync();

    private WebGate Gate(params (string Name, string Value)[] keys)
    {
        WebAddress.TryRead(_script.Address("https", "localhost"), out WebAddress? address, out _).ShouldBeTrue();
        return new WebGate(address!, new WebReach(MayBePrivate: true, MayBeHere: true), keys.ToDictionary(key => key.Name, key => new SecretText(key.Value)), WebPlumbing.OfSystem with { ProxyFor = _ => null, Roots = [WebServerStub.Certificate("localhost")] }, TimeProvider.System);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("PUT", "")]
    [InlineData("HEAD", "")]
    [InlineData("POST", "/more")]
    [InlineData("DELETE", "&b=1")]
    [InlineData("POST", "https://example.com/")]
    public async Task Another_address_or_method_is_refused_before_a_connection_is_opened(string method, string more)
    {
        WebGate gate = Gate();
        using HttpMessageInvoker way = new(gate);
        Uri address = more.Length == 0 ? gate.Address : new Uri(more.StartsWith("https", StringComparison.Ordinal) ? more : gate.Address.OriginalString + more);
        using HttpRequestMessage request = new(new HttpMethod(method), address);

        (await Should.ThrowAsync<WebFailure>(() => way.SendAsync(request, Token))).Code.ShouldBe(ConnectionCodes.PlaceRefused);

        _script.Server.Connections.ShouldBe(0);
    }

    [Fact]
    public void The_app_reaches_the_web_with_the_systems_own_settings()
    {
        WebPlumbing.OfSystem.Roots.ShouldBeNull();
        WebPlumbing.OfSystem.LookUp.ShouldBe(Dns.GetHostAddressesAsync);
    }

    [Fact]
    public void The_app_checks_a_certificate_by_the_systems_roots_and_fetches_nothing_for_it()
    {
        WebAddress.TryRead("https://example.com/", out WebAddress? address, out _).ShouldBeTrue();
        using WebGate gate = new(address!, new WebReach(MayBePrivate: true, MayBeHere: true), new Dictionary<string, SecretText>(), WebPlumbing.OfSystem, TimeProvider.System);

        X509ChainPolicy policy = gate.InnerHandler.ShouldBeOfType<SocketsHttpHandler>().SslOptions.CertificateChainPolicy.ShouldNotBeNull();

        (policy.DisableCertificateDownloads, policy.RevocationMode, policy.TrustMode, policy.VerificationFlags)
            .ShouldBe((true, X509RevocationMode.NoCheck, X509ChainTrustMode.System, X509VerificationFlags.NoFlag));
        policy.CustomTrustStore.ShouldBeEmpty();
        gate.InnerHandler.ShouldBeOfType<SocketsHttpHandler>().SslOptions.RemoteCertificateValidationCallback.ShouldBeNull();
    }

    /// <summary>AC-8. .NET keeps this time by its own clock, so here it is what it was told.</summary>
    [Fact]
    public void Reaching_a_site_has_a_limit()
    {
        using WebGate gate = Gate();

        gate.InnerHandler.ShouldBeOfType<SocketsHttpHandler>().ConnectTimeout.ShouldBe(TimeSpan.FromSeconds(10));
    }

    /// <summary>AC-17: the file's reader refuses such a connection first. Should one come here all the same, its key goes nowhere.</summary>
    [Fact]
    public async Task A_key_is_never_added_to_a_request_over_http()
    {
        await using WebScript script = new();
        WebAddress.TryRead(script.Address(), out WebAddress? address, out _).ShouldBeTrue();
        using WebGate gate = new(address!, new WebReach(MayBePrivate: true, MayBeHere: true), new Dictionary<string, SecretText> { ["X-Key"] = new("made-up") }, WebPlumbing.OfSystem with { ProxyFor = _ => null }, TimeProvider.System);
        using HttpMessageInvoker way = new(gate);
        using HttpRequestMessage request = new(HttpMethod.Post, gate.Address);

        (await Should.ThrowAsync<WebFailure>(() => way.SendAsync(request, Token))).Code.ShouldBe(ConnectionCodes.NeedsValues);

        script.Server.Connections.ShouldBe(0);
    }

    /// <summary>Feature 0043, AC-17: the token is in no header before the last step, goes to an https address only, and never beside or in place of a key of the connection's.</summary>
    [Fact]
    public async Task A_token_is_added_last_as_a_Bearer()
    {
        using X509Certificate2 certificate = WebServerStub.Certificate("localhost");
        await using WebScript script = new(certificate);
        WebAddress.TryRead(script.Address("https", "localhost"), out WebAddress? address, out _).ShouldBeTrue();
        using WebGate gate = new(address!, new WebReach(MayBePrivate: true, MayBeHere: true), new Dictionary<string, SecretText>(), WebPlumbing.OfSystem with { ProxyFor = _ => null, Roots = [certificate] }, TimeProvider.System);
        using HttpMessageInvoker way = new(gate);
        using HttpRequestMessage request = new(HttpMethod.Post, gate.Address);
        request.Options.Set(WebGate.Token, new ConnectionToken(new SecretText("made-up"), address!.Text, this));

        using HttpResponseMessage response = await way.SendAsync(request, Token);

        script.Server.Asked.Single().Header("Authorization").ShouldBe("Bearer made-up");
        request.Headers.ShouldBeEmpty();
        response.RequestMessage.ShouldBe(request);
    }

    [Theory]
    [InlineData("http", "", "made-up", "")]
    [InlineData("https", "authorization", "made-up", "")]
    [InlineData("https", "", "a\nb", "")]
    [InlineData("https", "", "made-up", "/")]
    public async Task A_token_that_may_not_go_there_or_fits_in_no_header_goes_nowhere(string scheme, string key, string token, string another)
    {
        await using WebScript plain = new();
        WebAddress.TryRead(scheme == "http" ? plain.Address() : _script.Address("https", "localhost"), out WebAddress? address, out _).ShouldBeTrue();
        using WebGate gate = new(
            address!, new WebReach(MayBePrivate: true, MayBeHere: true), key.Length == 0 ? new Dictionary<string, SecretText>() : new Dictionary<string, SecretText> { [key] = new("own") },
            WebPlumbing.OfSystem with { ProxyFor = _ => null }, TimeProvider.System);
        using HttpMessageInvoker way = new(gate);
        using HttpRequestMessage request = new(HttpMethod.Post, gate.Address);
        request.Options.Set(WebGate.Token, new ConnectionToken(new SecretText(token), address!.Text + another, this));

        (await Should.ThrowAsync<WebFailure>(() => way.SendAsync(request, Token))).Code.ShouldBe(ConnectionCodes.MustSignIn);

        (plain.Server.Connections, _script.Server.Connections).ShouldBe((0, 0));
    }

    /// <summary>With a policy of Saffron's own, .NET still asks that the certificate is one for a server.</summary>
    [Fact]
    public async Task A_certificate_for_something_else_than_a_server_is_refused()
    {
        using X509Certificate2 certificate = WebServerStub.Certificate(["localhost"], purpose: "1.3.6.1.5.5.7.3.2");
        await using WebScript script = new(certificate);
        WebAddress.TryRead(script.Address("https", "localhost"), out WebAddress? address, out _).ShouldBeTrue();
        using WebGate gate = new(address!, new WebReach(MayBePrivate: true, MayBeHere: true), new Dictionary<string, SecretText>(), WebPlumbing.OfSystem with { ProxyFor = _ => null, Roots = [certificate] }, TimeProvider.System);
        using HttpMessageInvoker way = new(gate);
        using HttpRequestMessage request = new(HttpMethod.Post, gate.Address);

        await Should.ThrowAsync<HttpRequestException>(() => way.SendAsync(request, Token));

        script.Server.Asked.ShouldBeEmpty();
    }

    /// <summary>What was found out after the message had begun to leave is no word that nothing was sent, whatever it says of itself: .NET may have been trying again.</summary>
    [Theory]
    [InlineData(true, ConnectionCodes.Broken)]
    [InlineData(false, ConnectionCodes.NotReached)]
    public void Nothing_was_sent_is_said_only_when_nothing_was(bool begun, string code)
    {
        WebFailure failure = new(ConnectionCodes.NotReached);

        WebTransport.WhyNot(new HttpRequestException("x", failure), begun).ShouldBe(code);
        WebTransport.WhyNot(failure, begun).ShouldBe(code);
        WebTransport.WhyNot(new WebFailure(ConnectionCodes.TooOften), begun).ShouldBe(ConnectionCodes.TooOften);
    }

    [Fact]
    public async Task A_body_is_written_once()
    {
        using OnceContent content = new(Encoding.UTF8.GetBytes("one"));
        content.WasBegun.ShouldBeFalse();
        using MemoryStream first = new();
        await content.CopyToAsync(first, Token);

        content.WasBegun.ShouldBeTrue();
        using MemoryStream second = new();
        await Should.ThrowAsync<NotExpectedException>(() => content.CopyToAsync(second, Token));
        (first.Length, second.Length).ShouldBe((3, 0));
    }
}
