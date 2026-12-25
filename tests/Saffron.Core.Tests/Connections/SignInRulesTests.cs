using System.Security.Cryptography;
using System.Text;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0043, AC-2, AC-4 to AC-10, AC-12, AC-14, AC-15 and AC-17: what needs no network.</summary>
public sealed class SignInRulesTests
{
    private const string Issuer = "https://accounts.test/tenant";

    private static WebAddress At(string address) => SignInRules.ReadAddress(address).ShouldNotBeNull(address);

    private static ReadOnlyMemory<byte> Json(string text) => Encoding.UTF8.GetBytes(text);

    // --- what a refusal asks for (AC-2)

    [Theory]
    [InlineData("Bearer", null, "", false)]
    [InlineData("bearer resource_metadata=\"https://a.test/x\", scope=\"read  write read\"", "https://a.test/x", "read,write", false)]
    [InlineData("Basic realm=\"a, b=\\\"c\", Bearer error=insufficient_scope, scope=files:write", null, "files:write", true)]
    [InlineData("Negotiate abc==, Bearer resource_metadata = \"https://a.test/x\"", "https://a.test/x", "", false)]
    [InlineData("Bearer error=\"insufficient_scope\",scope=\"a\", DPoP resource_metadata=\"https://b.test/\"", null, "a", true)]
    public void A_refusal_says_what_it_asks_for(string header, string? metadata, string scopes, bool more)
    {
        SignInChallenge challenge = SignInChallenge.Read([header]).ShouldNotBeNull();

        (challenge.IsReadable, challenge.ResourceMetadata, string.Join(',', challenge.Scopes), challenge.WantsMore).ShouldBe((true, metadata, scopes, more));
    }

    [Theory]
    [InlineData("Basic realm=\"x\"")]
    [InlineData("DPoP resource_metadata=\"https://a.test/x\"")]
    [InlineData("")]
    [InlineData("=x")]
    public void One_with_no_bearer_asks_for_no_sign_in(string header) => SignInChallenge.Read([header]).ShouldBeNull();

    [Theory]
    [InlineData("Bearer scope=a, scope=b")]
    [InlineData("Bearer resource_metadata=\"https://a.test/\", Bearer resource_metadata=\"https://a.test/x\"")]
    [InlineData("Bearer scope=\"a")]
    [InlineData("Bearer scope=\"a\" b")]
    [InlineData("Bearer scope=\"é\"")]
    public void One_that_can_be_read_in_two_ways_is_not_used(string header) => SignInChallenge.Read([header]).ShouldNotBeNull().IsReadable.ShouldBeFalse();

    [Fact]
    public void Its_scopes_and_its_address_are_bounded()
    {
        Read(64, 256, 2048).IsReadable.ShouldBeTrue();
        Read(65, 1, 10).IsReadable.ShouldBeFalse();
        Read(1, 257, 10).IsReadable.ShouldBeFalse();
        Read(1, 1, 2049).IsReadable.ShouldBeFalse();

        static SignInChallenge Read(int scopes, int longest, int address) => SignInChallenge.Read(
            [$"Bearer scope=\"{string.Join(' ', Enumerable.Range(0, scopes).Select(number => number.ToString("D2", null).PadRight(longest, 'a')))}\", resource_metadata=\"{new string('b', address)}\""])!;
    }

    // --- addresses (AC-4, AC-5)

    [Theory]
    [InlineData("http://a.test/")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("https://user@a.test/")]
    [InlineData("https://user:word@a.test/")]
    [InlineData("https://a.test/#x")]
    [InlineData("https://a.test/a%2fb")]
    [InlineData("https://a.test/a%5Cb")]
    [InlineData("https://a.test/a/%2E%2e/b")]
    [InlineData("https://a.test/a/./b")]
    [InlineData("https://a.test/a/..")]
    [InlineData("a.test/x")]
    [InlineData("javascript:alert(1)")]
    public void An_address_of_a_sign_in_is_https_and_reads_one_way(string address) => SignInRules.ReadAddress(address).ShouldBeNull();

    [Fact]
    public void Its_query_may_have_anything_and_a_services_name_has_none()
    {
        SignInRules.ReadAddress("https://a.test/token?key=1&p=a%2Fb").ShouldNotBeNull();
        SignInRules.ReadIssuer("https://a.test/x").ShouldNotBeNull();
        SignInRules.ReadIssuer("https://a.test/x?").ShouldBeNull();
        SignInRules.ReadAddress("https://a.test/" + new string('a', 2048)).ShouldBeNull();
    }

    [Theory]
    [InlineData("https://a.test/", "https://a.test/.well-known/oauth-protected-resource")]
    [InlineData("https://a.test:8443/public/mcp", "https://a.test:8443/.well-known/oauth-protected-resource/public/mcp https://a.test:8443/.well-known/oauth-protected-resource")]
    [InlineData("https://a.test/mcp?t=1", "https://a.test/.well-known/oauth-protected-resource/mcp?t=1 https://a.test/.well-known/oauth-protected-resource")]
    [InlineData("https://a.test/?t=1", "https://a.test/.well-known/oauth-protected-resource?t=1 https://a.test/.well-known/oauth-protected-resource")]
    public void A_servers_details_are_looked_for_by_its_path_and_then_without(string server, string places) =>
        string.Join(' ', SignInRules.ResourceDocuments(At(server)).Select(each => each.Text)).ShouldBe(places);

    [Theory]
    [InlineData("https://a.test", "https://a.test/.well-known/oauth-authorization-server https://a.test/.well-known/openid-configuration")]
    [InlineData("https://a.test/", "https://a.test/.well-known/oauth-authorization-server https://a.test/.well-known/openid-configuration")]
    [InlineData("https://a.test/t/1/", "https://a.test/.well-known/oauth-authorization-server/t/1 https://a.test/.well-known/openid-configuration/t/1 https://a.test/t/1/.well-known/openid-configuration")]
    public void A_services_details_are_looked_for_in_the_protocols_order(string issuer, string places) =>
        string.Join(' ', SignInRules.ServiceDocuments(At(issuer)).Select(each => each.Text)).ShouldBe(places);

    // --- whose details (AC-5)

    private const string Known = "https://a.test/.well-known/oauth-protected-resource";

    [Theory]
    [InlineData("https://a.test/t/mcp", "https://a.test/t/mcp", "https://a.test/t/anything.json", SignInResourceVerdict.Same)]
    [InlineData("https://a.test/", "https://a.test", Known, SignInResourceVerdict.Same)]
    [InlineData("https://a.test/", "https://a.test/", Known, SignInResourceVerdict.Same)]
    [InlineData("https://a.test/t/mcp", "https://a.test", Known, SignInResourceVerdict.Parent)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t", Known + "/t", SignInResourceVerdict.Parent)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t/", Known + "/t/", SignInResourceVerdict.Parent)]
    [InlineData("https://a.test/t/mcp?x=1", "https://a.test/t/mcp", Known + "/t/mcp", SignInResourceVerdict.Parent)]
    [InlineData("https://a.test/t/mcp", "https://a.test", Known + "/t/mcp", SignInResourceVerdict.ParentReadElsewhere)]
    [InlineData("https://a.test/t/mcp", "https://a.test", "https://a.test/t/evil.json", SignInResourceVerdict.ParentReadElsewhere)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t", Known, SignInResourceVerdict.ParentReadElsewhere)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t/mc", Known + "/t/mc", SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t/mcp/", Known + "/t/mcp/", SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test/other", Known + "/other", SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t?x=1", Known + "/t?x=1", SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://b.test", "https://b.test/.well-known/oauth-protected-resource", SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test:8443", Known, SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://A.test/t/mcp", Known, SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test:443/t/mcp", Known, SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test/t%2Fmcp", Known, SignInResourceVerdict.Refused)]
    [InlineData("https://a.test/t/mcp", "https://a.test/x/../t/mcp", Known, SignInResourceVerdict.Refused)]
    public void Details_count_for_the_address_and_for_a_part_that_holds_it_read_at_its_own_place(string server, string resource, string readAt, SignInResourceVerdict verdict)
    {
        SignInRules.Judge(resource, At(readAt), At(server), out WebAddress? accepted).ShouldBe(verdict);

        (accepted is null).ShouldBe(verdict == SignInResourceVerdict.Refused);
    }

    [Fact]
    public void A_server_whose_own_path_has_an_encoded_slash_has_no_details_that_count()
    {
        WebAddress.TryRead("https://a.test/t%2Fmcp", out WebAddress? server, out _).ShouldBeTrue();

        SignInRules.Judge("https://a.test/t%2Fmcp", At(Known), server!, out _).ShouldBe(SignInResourceVerdict.Refused);
        SignInRules.Judge("https://a.test", At(Known), server!, out _).ShouldBe(SignInResourceVerdict.Refused);
    }

    [Fact]
    public void A_servers_details_name_the_first_of_its_services()
    {
        SignInResource said = SignInDocuments.ReadResource(Json("""{"resource":"https://a.test","authorization_servers":["https://one.test","https://two.test"],"scopes_supported":["a","b"],"more":{"x":1}}""")).ShouldNotBeNull();

        (said.Resource, said.Issuer, string.Join(',', said.Scopes)).ShouldBe(("https://a.test", "https://one.test", "a,b"));
    }

    [Theory]
    [InlineData("""{"resource":"https://a.test"}""")]
    [InlineData("""{"resource":"https://a.test","authorization_servers":[]}""")]
    [InlineData("""{"resource":"https://a.test","authorization_servers":"https://one.test"}""")]
    [InlineData("""{"resource":"https://a.test","authorization_servers":["https://one.test",1]}""")]
    [InlineData("""{"resource":["https://a.test"],"authorization_servers":["https://one.test"]}""")]
    [InlineData("""{"authorization_servers":["https://one.test"]}""")]
    [InlineData("""{"resource":"https://a.test","authorization_servers":["https://one.test"],"scopes_supported":["a b"]}""")]
    [InlineData("""{"resource":"https://a.test","resource":"https://a.test","authorization_servers":["https://one.test"]}""")]
    [InlineData("""{"resource":"https://a.test","authorization_servers":["https://one.test"],"x":{"y":1,"y":2}}""")]
    [InlineData("""[]""")]
    [InlineData("""<html>""")]
    public void Details_that_lack_something_or_say_it_twice_are_none(string text) => SignInDocuments.ReadResource(Json(text)).ShouldBeNull();

    [Fact]
    public void A_document_has_64_KiB_at_most()
    {
        const string Start = """{"resource":"https://a.test","authorization_servers":["https://one.test"],"x":" """;
        SignInDocuments.ReadResource(Json(Start.PadRight((64 * 1024) - 2) + "\"}")).ShouldNotBeNull();
        SignInDocuments.ReadResource(Json(Start.PadRight((64 * 1024) - 1) + "\"}")).ShouldBeNull();
    }

    // --- the service (AC-6)

    private static string Service(string more = "", string issuer = Issuer, string page = "https://accounts.test/authorize", string proofs = """["plain","S256"]""") =>
        $$"""{"issuer":"{{issuer}}","authorization_endpoint":"{{page}}","token_endpoint":"https://tokens.test/token","code_challenge_methods_supported":{{proofs}}{{more}}}""";

    private static (SignInService? Service, string? Problem) Read(string text) => SignInDocuments.ReadService(Json(text), Issuer, "https://a.test");

    [Fact]
    public void A_services_details_are_read_whole()
    {
        SignInService service = Read(Service(""","registration_endpoint":"https://accounts.test/register","revocation_endpoint":"https://x.test/revoke","scopes_supported":["a","offline_access"],"authorization_response_iss_parameter_supported":true,"protected_resources":["https://b.test","https://a.test/"]""")).Service.ShouldNotBeNull();

        (service.Issuer, service.Page.Text, service.Token.Text, service.Registration?.Text, service.Revocation?.Text, service.NamesItself, service.OffersOfflineAccess)
            .ShouldBe((Issuer, "https://accounts.test/authorize", "https://tokens.test/token", "https://accounts.test/register", "https://x.test/revoke", true, true));
    }

    [Fact]
    public void What_it_does_not_say_it_does_not_do()
    {
        SignInService service = Read(Service()).Service.ShouldNotBeNull();

        (service.Registration, service.Revocation, service.NamesItself, service.OffersOfflineAccess).ShouldBe((null, null, false, false));
    }

    [Theory]
    [InlineData("https://accounts.test/tenant/")]
    [InlineData("https://Accounts.test/tenant")]
    [InlineData("https://accounts.test:443/tenant")]
    [InlineData("https://other.test/tenant")]
    public void Another_name_even_one_that_means_the_same_is_another_service(string issuer) => Read(Service(issuer: issuer)).Problem.ShouldBe(SignInCodes.ServiceRefused);

    [Theory]
    [InlineData("""["plain"]""")]
    [InlineData("[]")]
    [InlineData("""["s256"]""")]
    [InlineData("null")]
    public void Without_S256_there_is_no_sign_in(string proofs) => Read(Service(proofs: proofs)).Problem.ShouldBe(SignInCodes.NoProof);

    [Theory]
    [InlineData("https://user@accounts.test/authorize")]
    [InlineData("https://accounts.test/authorize#x")]
    [InlineData("http://accounts.test/authorize")]
    [InlineData("https://accounts.test/authorize?state=x")]
    [InlineData("https://accounts.test/authorize?a=1&%73tate=x")]
    [InlineData("https://accounts.test/authorize?a=1;redirect_uri=x")]
    [InlineData("https://accounts.test/authorize?RESOURCE")]
    [InlineData("https://accounts.test/authorize?+scope=x")]
    [InlineData("https://accounts.test/authorize?client_id[]=x")]
    [InlineData("https://accounts.test/authorize?code_challenge_method=plain")]
    public void A_page_that_would_say_what_Saffron_says_or_hides_something_is_refused(string page) => Read(Service(page: page)).Problem.ShouldBe(SignInCodes.ServiceRefused);

    [Theory]
    [InlineData(""","registration_endpoint":"http://accounts.test/register" """)]
    [InlineData(""","revocation_endpoint":"https://a:b@accounts.test/revoke" """)]
    [InlineData(""","revocation_endpoint":7 """)]
    [InlineData(""","protected_resources":["https://b.test"] """)]
    [InlineData(""","protected_resources":[] """)]
    [InlineData(""","protected_resources":"https://a.test" """)]
    [InlineData(""","token_endpoint":"https://tokens.test/token" """)]
    [InlineData(""","authorization_response_iss_parameter_supported":"true" """)]
    public void A_service_with_a_part_that_cannot_be_used_is_refused_whole(string more) => Read(Service(more)).Problem.ShouldBe(SignInCodes.ServiceRefused);

    // --- registration and tokens (AC-8, AC-9, AC-17)

    private const string Return = "http://127.0.0.1:4711/abc";

    [Theory]
    [InlineData("""{"client_id":"c","redirect_uris":["http://127.0.0.1:4711/abc"]}""", "c", null, "none")]
    [InlineData("""{"client_id":"c","client_secret":"s","redirect_uris":["https://x","http://127.0.0.1:4711/abc"],"registration_access_token":"r"}""", "c", "s", "client_secret_basic")]
    [InlineData("""{"client_id":"c","client_secret":"s","token_endpoint_auth_method":"client_secret_post","redirect_uris":["http://127.0.0.1:4711/abc"]}""", "c", "s", "client_secret_post")]
    [InlineData("""{"client_id":"c","client_secret":"s","token_endpoint_auth_method":"none","redirect_uris":["http://127.0.0.1:4711/abc"]}""", "c", null, "none")]
    public void A_registration_says_who_Saffron_is(string text, string id, string? secret, string way)
    {
        SignInClient client = SignInDocuments.ReadClient(Json(text), Return).ShouldNotBeNull();

        (client.Id, client.Secret?.Reveal(), client.Way, client.IsOwn).ShouldBe((id, secret, way, true));
    }

    [Theory]
    [InlineData("""{"client_id":"c"}""")]
    [InlineData("""{"client_id":"c","redirect_uris":["http://127.0.0.1/abc"]}""")]
    [InlineData("""{"client_id":"","redirect_uris":["http://127.0.0.1:4711/abc"]}""")]
    [InlineData("""{"client_id":"a\nb","redirect_uris":["http://127.0.0.1:4711/abc"]}""")]
    [InlineData("""{"client_id":"c","token_endpoint_auth_method":"private_key_jwt","redirect_uris":["http://127.0.0.1:4711/abc"]}""")]
    [InlineData("""{"client_id":"c","token_endpoint_auth_method":"client_secret_post","redirect_uris":["http://127.0.0.1:4711/abc"]}""")]
    public void A_registration_for_another_return_address_or_way_is_none(string text) => SignInDocuments.ReadClient(Json(text), Return).ShouldBeNull();

    [Fact]
    public void Tokens_are_read_without_the_identity_token()
    {
        SignInTokens tokens = SignInDocuments.ReadTokens(Json("""{"access_token":"aaa.b-c_d~e+f/g==","token_type":"bearer","expires_in":3600,"refresh_token":"r r","scope":"a b","id_token":"who"}""")).ShouldNotBeNull();

        (tokens.Access.Reveal(), tokens.Refresh?.Reveal(), tokens.Lifetime, string.Join(',', tokens.Scopes!)).ShouldBe(("aaa.b-c_d~e+f/g==", "r r", TimeSpan.FromHours(1), "a,b"));
        SignInDocuments.ReadTokens(Json("""{"access_token":"a","token_type":"Bearer","expires_in":"60"}"""))!.Lifetime.ShouldBe(TimeSpan.FromMinutes(1));
        SignInDocuments.ReadTokens(Json("""{"access_token":"a","token_type":"Bearer","expires_in":1e300}"""))!.Lifetime.ShouldBe(TimeSpan.FromDays(3650));
        SignInTokens least = SignInDocuments.ReadTokens(Json("""{"access_token":"a","token_type":"Bearer"}""")).ShouldNotBeNull();
        (least.Refresh, least.Lifetime, least.Scopes).ShouldBe((null, null, null));
    }

    [Theory]
    [InlineData("""{"token_type":"Bearer"}""")]
    [InlineData("""{"access_token":"a"}""")]
    [InlineData("""{"access_token":"a","token_type":"DPoP"}""")]
    [InlineData("""{"access_token":"a\nb","token_type":"Bearer"}""")]
    [InlineData("""{"access_token":"a b","token_type":"Bearer"}""")]
    [InlineData("""{"access_token":"é","token_type":"Bearer"}""")]
    [InlineData("""{"access_token":"a","token_type":"Bearer","expires_in":-1}""")]
    [InlineData("""{"access_token":"a","token_type":"Bearer","refresh_token":1}""")]
    [InlineData("""{"access_token":"a","access_token":"b","token_type":"Bearer"}""")]
    public void A_token_that_is_not_Bearer_or_fits_in_no_header_is_none(string text) => SignInDocuments.ReadTokens(Json(text)).ShouldBeNull();

    [Fact]
    public void A_token_too_long_for_a_header_is_none()
    {
        SignInDocuments.ReadTokens(Json($$"""{"access_token":"{{new string('a', (8 * 1024) - 7)}}","token_type":"Bearer"}""")).ShouldNotBeNull();
        SignInDocuments.ReadTokens(Json($$"""{"access_token":"{{new string('a', (8 * 1024) - 6)}}","token_type":"Bearer"}""")).ShouldBeNull();
    }

    // --- the browser (AC-10, AC-12, AC-15)

    [Fact]
    public void Each_sign_in_has_its_own_long_random_parts_and_a_digest_of_the_verifier()
    {
        SignInSecrets one = new();
        SignInSecrets other = new();

        (one.State.Reveal().Length, one.Verifier.Reveal().Length, one.Path.Length).ShouldBe((43, 43, 23));
        new[] { one.State.Reveal(), one.Verifier.Reveal(), one.Path[1..], other.State.Reveal(), other.Verifier.Reveal(), other.Path[1..] }.Distinct().Count().ShouldBe(6);
        string digest = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(one.Verifier.Reveal()))).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        one.Challenge.ShouldBe(digest);
    }

    [Theory]
    [InlineData("https://accounts.test/authorize", "https://accounts.test/authorize?response_type=code")]
    [InlineData("https://accounts.test/authorize?p=1", "https://accounts.test/authorize?p=1&response_type=code")]
    [InlineData("https://accounts.test/authorize?", "https://accounts.test/authorize?response_type=code")]
    public void The_page_is_opened_with_the_challenge_and_never_the_verifier(string page, string start)
    {
        SignInSecrets secrets = new();

        string address = SignInRules.PageAddress(At(page), "a&b", secrets, Return, "https://a.test", ["x", "offline_access"]).ShouldNotBeNull().Reveal();

        address.ShouldBe($"{start}&client_id=a%26b&redirect_uri=http%3A%2F%2F127.0.0.1%3A4711%2Fabc&state={secrets.State.Reveal()}&code_challenge={secrets.Challenge}&code_challenge_method=S256&resource=https%3A%2F%2Fa.test&scope=x%20offline_access");
        address.ShouldNotContain(secrets.Verifier.Reveal());
        SignInRules.PageAddress(At(page), "a", secrets, Return, "https://a.test", [])!.Reveal().ShouldNotContain("scope");
    }

    [Fact]
    public void An_address_to_open_has_8192_characters_at_most()
    {
        SignInSecrets secrets = new();
        int rest = Page(string.Empty)!.Reveal().Length;

        Page(new string('a', 8192 - rest))!.Reveal().Length.ShouldBe(8192);
        Page(new string('a', 8193 - rest)).ShouldBeNull();

        SecretText? Page(string id) => SignInRules.PageAddress(At("https://accounts.test/authorize"), id, secrets, Return, "https://a.test", []);
    }

    // --- the answer (AC-12, AC-14)

    private static SignInAnswer? Answer(string target, bool namesItself = false) => new SignInReturn("/path", new SecretText("right"), Issuer, namesItself).Read(target);

    [Theory]
    [InlineData("/path?code=c%2Bd&state=right", "c+d")]
    [InlineData("/path?state=right&code=c+d&iss=https%3A%2F%2Faccounts.test%2Ftenant&session_state=1&session_state=2", "c d")]
    [InlineData("/path?&%73tate=right&code=c", "c")]
    public void A_right_answer_gives_its_code(string target, string code)
    {
        SignInAnswer answer = Answer(target).ShouldNotBeNull();

        (answer.Code?.Reveal(), answer.Problem).ShouldBe((code, null));
    }

    [Theory]
    [InlineData("/path")]
    [InlineData("/other?code=c&state=right")]
    [InlineData("/path/?code=c&state=right")]
    [InlineData("/PATH?code=c&state=right")]
    [InlineData("/path?code=c")]
    [InlineData("/path?code=c&state=Right")]
    [InlineData("/path?code=c&state=right&state=right")]
    [InlineData("/path?code=c&%63ode=d&state=right")]
    [InlineData("/path?code=c&state=right&iss=a&iss=a")]
    [InlineData("/path?error=a&error=b&state=right")]
    [InlineData("/path?state=right")]
    [InlineData("/path?state=right&code=")]
    [InlineData("/path?error=access_denied")]
    public void Anything_else_is_no_answer(string target) => Answer(target).ShouldBeNull();

    [Theory]
    [InlineData("/path?code=c&state=right&iss=https%3A%2F%2Fother.test", false, SignInCodes.WrongService)]
    [InlineData("/path?code=c&state=right&iss=https%3A%2F%2Faccounts.test%2Ftenant%2F", false, SignInCodes.WrongService)]
    [InlineData("/path?error=access_denied&state=right&iss=https%3A%2F%2Fother.test", false, SignInCodes.WrongService)]
    [InlineData("/path?code=c&state=right&iss=", false, SignInCodes.WrongService)]
    [InlineData("/path?code=c&state=right", true, SignInCodes.WrongService)]
    [InlineData("/path?error=access_denied&state=right", false, SignInCodes.Denied)]
    [InlineData("/path?error=made_up%20words&error_description=x&state=right&code=c", false, SignInCodes.ServiceError)]
    public void Who_it_is_from_comes_before_what_it_says(string target, bool namesItself, string problem)
    {
        SignInAnswer answer = Answer(target, namesItself).ShouldNotBeNull();

        (answer.Code, answer.Problem).ShouldBe((null, problem));
    }

    [Fact]
    public void Nothing_that_holds_a_secret_says_it_when_it_is_written_as_text()
    {
        const string Canary = "canary-91c";
        SecretText secret = new(Canary);
        string[] texts =
        [
            new SignInAnswer(secret, null).ToString(), new SignInClient(Canary, secret, Canary).ToString(), new SignInTokens(secret, secret, null, [Canary]).ToString(),
            new SignInReturn("/" + Canary, secret, Canary, false).ToString(), new SignInResource(Canary, Canary, []).ToString(), new SignInChallenge(Canary, [Canary], false).ToString(),
            new SignInService(Canary, At("https://a.test/" + Canary), At("https://a.test/" + Canary)).ToString(), new SignInException(SignInCodes.Denied).ToString(),
        ];

        string.Concat(texts).ShouldNotContain(Canary);
    }

    [Fact]
    public void Each_reason_has_a_sentence_of_its_own()
    {
        string[] codes = [.. typeof(SignInCodes).GetFields().Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!)];

        codes.ShouldAllBe(code => SignInCodes.IsKnown(code));
        codes.Select(SignInCodes.Sentence).Distinct().Count().ShouldBe(codes.Length);
        SignInCodes.IsKnown("a service's words").ShouldBeFalse();
    }
}
