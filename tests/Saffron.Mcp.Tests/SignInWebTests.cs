using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0043, AC-3 to AC-9, AC-15, AC-18, AC-21 and AC-25: what is asked of a server and its service, and of nobody else.</summary>
public sealed class SignInWebTests : IAsyncDisposable
{
    private const string Return = "http://127.0.0.1:4711/abc";
    private const string Probe = "POST " + SignInScript.Server + "/mcp";
    private const string Details = "GET " + SignInScript.Server + SignInScript.Details;
    private const string RootDetails = "GET " + SignInScript.Server + SignInScript.RootDetails;
    private const string ServiceDetails = "GET " + SignInScript.Service + SignInScript.ServiceDetails;
    private const string Register = "POST " + SignInScript.Service + "/register";
    private const string TokenAt = "POST " + SignInScript.Service + "/token";
    private const string RevokeAt = "POST " + SignInScript.Service + "/revoke";

    private readonly SignInScript _script = new();
    private readonly ManualTimeProvider _time = new();
    private readonly Lines _log = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SignInWeb Web => new(_time, _log, _script.Plumbing);

    public ValueTask DisposeAsync() => _script.DisposeAsync();

    private Task<SignInFound> FindAsync(ConnectionDefinition? connection = null, SignInChallenge? heard = null) => Web.FindAsync(connection ?? _script.Connection(), heard, Token);

    private async Task<SignInException> EndsAsync(string code, ConnectionDefinition? connection = null, SignInChallenge? heard = null)
    {
        SignInException refused = await Should.ThrowAsync<SignInException>(() => FindAsync(connection, heard));
        refused.Code.ShouldBe(code);
        refused.InnerException.ShouldBeNull();
        return refused;
    }

    private void Says(string line, string body) => _script.Answers[line] = asked => asked.JsonAsync(body);

    private void NamesNoPlace() => _script.Answers[Probe] = asked => asked.AnswerAsync(401, headers: ("WWW-Authenticate", "Bearer"));

    private SignInEntry Entry(string way = SignInDocuments.NoSecret, string? secret = null, bool wasPrivate = false, string address = "") =>
        new(address.Length > 0 ? address : _script.At(SignInScript.Server, "/mcp"), "i", _script.At(SignInScript.Server, "/mcp"), new SignInClient("a client", secret is null ? null : new SecretText(secret), way), SignInRules.ReadAddress(_script.At(SignInScript.Service, "/token"))!, new SecretText("access-0"))
        {
            Refresh = new SecretText("refresh-0"),
            RevocationAddress = SignInRules.ReadAddress(_script.At(SignInScript.Service, "/revoke")),
            WasPrivate = wasPrivate,
        };

    // --- finding out (AC-5, AC-6, AC-15)

    [Fact]
    public async Task The_server_and_the_service_it_names_are_asked_and_nothing_is_registered()
    {
        SignInFound found = await FindAsync();

        _script.Lines.ShouldBe([Probe, Details, ServiceDetails]);
        (found.Resource, found.IsForMore, found.WasPrivate, string.Join(' ', found.Scopes)).ShouldBe((_script.At(SignInScript.Server, "/mcp"), false, false, "read write"));
        (found.Service.Issuer, found.Service.Page.Text, found.Service.Registration?.Text).ShouldBe((_script.At(SignInScript.Service, "/t"), _script.At(SignInScript.Service, "/authorize"), _script.At(SignInScript.Service, "/register")));
    }

    /// <summary>AC-3: also of a connection that has a key for another header, which isn't sent.</summary>
    [Fact]
    public async Task No_request_of_a_sign_in_has_a_key_a_cookie_or_anything_that_says_which_Saffron_it_is()
    {
        await FindAsync(_script.Connection(headers: "X-Key"));

        _script.Asked.SelectMany(asked => asked.Headers).Select(header => header.Name).Distinct().Order(StringComparer.Ordinal).ShouldBe(["Accept", "Content-Length", "Content-Type", "Host", "User-Agent"]);
        _script.Asked.Select(asked => asked.Header("User-Agent")).Distinct().ShouldBe(["Saffron"]);
    }

    [Fact]
    public async Task A_server_that_names_no_place_is_asked_by_its_path_and_then_without()
    {
        NamesNoPlace();
        _script.Answers[Details] = asked => asked.AnswerAsync(404);
        Says(RootDetails, SignInScript.DetailsOf(_script.At(SignInScript.Server, ""), _script.At(SignInScript.Service, "/t")));

        SignInFound found = await FindAsync();

        _script.Lines.ShouldBe([Probe, Details, RootDetails, ServiceDetails]);
        (found.Resource, found.IsForMore, string.Join(' ', found.Scopes)).ShouldBe((_script.At(SignInScript.Server, ""), true, "all"));
    }

    [Fact]
    public async Task A_server_with_no_details_anywhere_ends_it()
    {
        NamesNoPlace();
        _script.Answers.TryRemove(Details, out _);

        await EndsAsync(SignInCodes.NoDetails);
    }

    /// <summary>AC-5: on a host many share, one of them can't speak for all of it. What the host itself says counts.</summary>
    [Fact]
    public async Task A_document_for_the_whole_host_that_was_read_elsewhere_is_read_again_where_only_the_host_can_put_it()
    {
        Says(Details, SignInScript.DetailsOf(_script.At(SignInScript.Server, ""), _script.At("other.test", "")));
        Says(RootDetails, SignInScript.DetailsOf(_script.At(SignInScript.Server, ""), _script.At(SignInScript.Service, "/t")));

        SignInFound found = await FindAsync();

        (found.Service.Issuer, found.IsForMore).ShouldBe((_script.At(SignInScript.Service, "/t"), true));
        _script.Lines.ShouldBe([Probe, Details, RootDetails, ServiceDetails]);
    }

    [Fact]
    public async Task A_hostile_document_for_the_whole_host_counts_for_nothing_when_the_host_has_none()
    {
        Says(Details, SignInScript.DetailsOf(_script.At(SignInScript.Server, ""), _script.At("other.test", "")));

        await EndsAsync(SignInCodes.NoDetails);

        _script.Lines.ShouldBe([Probe, Details, RootDetails]);
    }

    /// <summary>It is read once there: what it says of another part again isn't followed.</summary>
    [Fact]
    public async Task A_document_read_again_that_speaks_for_another_part_ends_it()
    {
        _script.Answers["POST " + SignInScript.Server + "/a/mcp"] = asked => asked.AnswerAsync(401, headers: ("WWW-Authenticate", $"Bearer resource_metadata=\"{_script.At(SignInScript.Server, SignInScript.Details)}\""));
        Says(Details, SignInScript.DetailsOf(_script.At(SignInScript.Server, "/a"), _script.At("other.test", "")));
        Says(RootDetails + "/a", SignInScript.DetailsOf(_script.At(SignInScript.Server, ""), _script.At("other.test", "")));

        await EndsAsync(SignInCodes.DetailsRefused, _script.Connection(path: "/a/mcp"));

        _script.Lines.Skip(1).ShouldBe([Details, RootDetails + "/a"]);
    }

    [Theory]
    [InlineData("other.test", SignInScript.Details)]
    [InlineData(SignInScript.Server, "/a%2f")]
    public async Task Details_on_another_host_or_with_an_odd_path_are_not_asked_for(string host, string path)
    {
        _script.Answers[Probe] = asked => asked.AnswerAsync(401, headers: ("WWW-Authenticate", $"Bearer resource_metadata=\"{_script.At(host, path)}\""));

        await EndsAsync(SignInCodes.DetailsRefused);

        _script.Lines.ShouldBe([Probe]);
    }

    [Fact]
    public async Task Details_of_another_address_are_refused()
    {
        Says(Details, SignInScript.DetailsOf(_script.At("other.test", "/mcp"), _script.At(SignInScript.Service, "/t")));

        await EndsAsync(SignInCodes.DetailsRefused);
    }

    [Theory]
    [InlineData("text/html", 0)]
    [InlineData("application/json", 70_000)]
    public async Task Details_that_are_not_JSON_or_have_no_end_are_refused(string type, int more)
    {
        string text = SignInScript.DetailsOf(_script.At(SignInScript.Server, "/mcp"), _script.At(SignInScript.Service, "/t")) + new string(' ', more);
        _script.Answers[Details] = asked => asked.AnswerAsync(200, type, text);

        await EndsAsync(SignInCodes.DetailsRefused);
    }

    [Fact]
    public async Task A_redirect_is_not_followed()
    {
        _script.Answers[Details] = asked => asked.AnswerAsync(302, headers: ("Location", _script.At("other.test", "/")));

        await EndsAsync(SignInCodes.NoDetails);

        _script.LookedUp.ShouldNotContain("other.test");
    }

    [Fact]
    public async Task The_services_details_are_asked_for_in_the_protocols_order_until_one_can_be_used()
    {
        Says(ServiceDetails, _script.ServiceOf(issuer: _script.At("other.test", "/t")));
        Says("GET " + SignInScript.Service + "/t/.well-known/openid-configuration", _script.ServiceOf(""","scopes_supported":["offline_access"]"""));

        (await FindAsync()).Service.OffersOfflineAccess.ShouldBeTrue();

        _script.Lines.Skip(2).ShouldBe([ServiceDetails, "GET " + SignInScript.Service + "/.well-known/openid-configuration/t", "GET " + SignInScript.Service + "/t/.well-known/openid-configuration"]);
    }

    [Fact]
    public async Task Of_a_service_that_cannot_be_used_the_first_reason_is_told()
    {
        Says(ServiceDetails, _script.ServiceOf(issuer: _script.At("other.test", "/t")));
        await EndsAsync(SignInCodes.ServiceRefused);

        _script.Answers.TryRemove(ServiceDetails, out _);
        await EndsAsync(SignInCodes.NoService);
    }

    [Fact]
    public async Task A_server_that_asks_for_nothing_has_no_sign_in_but_for_what_it_asked_before()
    {
        _script.Answers[Probe] = asked => asked.JsonAsync("""{"jsonrpc":"2.0","id":1,"result":{}}""");
        await EndsAsync(SignInCodes.NotAskedFor);

        SignInFound found = await FindAsync(heard: new SignInChallenge(_script.At(SignInScript.Server, SignInScript.Details), ["more"], WantsMore: true));
        found.Scopes.ShouldBe(["more"]);
    }

    /// <summary>AC-22: what it wanted more is asked for, though without an access it now says something else.</summary>
    [Fact]
    public async Task What_the_access_was_not_enough_for_comes_before_what_it_says_to_nobody() =>
        (await FindAsync(heard: new SignInChallenge(null, ["admin"], WantsMore: true))).Scopes.ShouldBe(["admin"]);

    [Fact]
    public async Task A_connection_over_http_or_with_an_Authorization_of_its_own_contacts_nobody()
    {
        await EndsAsync(SignInCodes.HasKey, _script.Connection(headers: "authorization"));
        WebAddress.TryRead("http://127.0.0.1:1/", out WebAddress? http, out _);
        await EndsAsync(SignInCodes.NotEncrypted, ConnectionDefinition.OfWeb("a", new ConnectionWeb(http!, []), new Dictionary<string, Contracts.Connections.ConnectionSwitch>(), []));

        _script.Lines.ShouldBeEmpty();
    }

    // --- where it may lead (AC-4)

    private static readonly IPAddress[] Private = [IPAddress.Parse("10.1.2.3")];
    private static readonly IPAddress[] Here = [IPAddress.Loopback];

    [Theory]
    [InlineData(null, true, true, null)]
    [InlineData(null, false, true, SignInCodes.PlaceRefused)]
    [InlineData("p1", false, true, SignInCodes.PlaceRefused)]
    [InlineData("p1", true, true, SignInCodes.PlaceRefused)]
    [InlineData("p1", false, false, null)]
    public async Task A_service_in_the_private_network_is_only_for_the_users_own_server_that_is_there_too(string? project, bool isServerPrivate, bool isServicePrivate, string? problem)
    {
        if (isServerPrivate)
        {
            _script.Places[SignInScript.Server] = Private;
        }

        if (isServicePrivate)
        {
            _script.Places[SignInScript.Service] = Private;
        }

        if (problem is null)
        {
            (await FindAsync(_script.Connection(projectId: project))).WasPrivate.ShouldBe(isServerPrivate);
        }
        else
        {
            (await EndsAsync(problem, _script.Connection(projectId: project))).IsLasting.ShouldBeFalse();
            _script.Dialled.ShouldNotContain(project is null && !isServerPrivate ? Private[0] : IPAddress.Loopback);
        }
    }

    /// <summary>A name that leads elsewhere by the time it is asked again is looked at again: at each document and each endpoint.</summary>
    [Fact]
    public async Task Each_address_is_looked_at_when_it_is_dialled()
    {
        SignInFound found = await FindAsync();
        _script.Places[SignInScript.Service] = Private;

        (await Should.ThrowAsync<SignInException>(() => Web.RegisterAsync(found, Return, Token))).Code.ShouldBe(SignInCodes.PlaceRefused);
        (await Should.ThrowAsync<SignInException>(() => Web.ExchangeAsync(found, new SignInClient("c", null, "none"), new SecretText("c"), new SecretText("v"), Return, Token))).Code.ShouldBe(SignInCodes.PlaceRefused);
        (await Should.ThrowAsync<SignInException>(() => Web.RenewAsync(Entry(), isUsersOwn: true, Token))).Code.ShouldBe(SignInCodes.PlaceRefused);
        (await Web.RevokeAsync(Entry(), isUsersOwn: true, Token)).ShouldBeFalse();

        _script.Dialled.ShouldNotContain(Private[0]);
    }

    [Fact]
    public async Task A_renewal_goes_into_the_private_network_only_as_the_sign_in_did_and_only_for_the_users_own()
    {
        _script.Places[SignInScript.Service] = Private;

        (await Web.RenewAsync(Entry(wasPrivate: true), isUsersOwn: true, Token)).Access.Reveal().ShouldBe("access-1");
        (await Should.ThrowAsync<SignInException>(() => Web.RenewAsync(Entry(wasPrivate: true), isUsersOwn: false, Token))).IsLasting.ShouldBeFalse();
        (await Web.RevokeAsync(Entry(wasPrivate: true), isUsersOwn: true, Token)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("localhost", null)]
    [InlineData(SignInScript.Server, SignInCodes.PlaceRefused)]
    public async Task This_computer_is_only_for_a_server_whose_address_names_it(string server, string? problem)
    {
        foreach (string line in _script.Answers.Keys.Where(line => line.Contains(SignInScript.Service, StringComparison.Ordinal)).ToList())
        {
            _script.Answers[line.Replace(SignInScript.Service, "localhost", StringComparison.Ordinal)] = _script.Answers[line];
        }

        _script.Answers["POST localhost/mcp"] = asked => asked.AnswerAsync(401, headers: ("WWW-Authenticate", $"Bearer resource_metadata=\"{_script.At("localhost", SignInScript.Details)}\""));
        Says("GET localhost" + SignInScript.Details, SignInScript.DetailsOf(_script.At("localhost", "/mcp"), _script.At("localhost", "/t")));
        Says(Details, SignInScript.DetailsOf(_script.At(SignInScript.Server, "/mcp"), _script.At("localhost", "/t")));
        Says("GET localhost" + SignInScript.ServiceDetails, _script.ServiceOf(issuer: _script.At("localhost", "/t"), host: "localhost"));

        if (problem is null)
        {
            (await FindAsync(_script.Connection(server))).Service.Issuer.ShouldBe(_script.At("localhost", "/t"));
        }
        else
        {
            await EndsAsync(problem, _script.Connection(server));
        }
    }

    [Fact]
    public async Task A_name_that_leads_to_this_computer_is_refused_for_every_server()
    {
        _script.Places[SignInScript.Service] = Here;

        await EndsAsync(SignInCodes.PlaceRefused);
    }

    // --- registering and the tokens (AC-8, AC-9, AC-15, AC-21)

    [Fact]
    public async Task Saffron_registers_as_an_app_of_this_computer_for_one_return_address()
    {
        SignInClient client = await Web.RegisterAsync(await FindAsync(), Return, Token);

        (client.Id, client.Secret, client.Way, client.IsOwn).ShouldBe(("client-1", null, "none", true));
        _script.Only(Register).Body.ShouldBe($$"""{"client_name":"Saffron","application_type":"native","redirect_uris":["{{Return}}"],"grant_types":["authorization_code","refresh_token"],"response_types":["code"],"token_endpoint_auth_method":"none"}""");
    }

    [Theory]
    [InlineData(400, """{"error":"invalid_redirect_uri"}""")]
    [InlineData(201, """{"client_id":"c","redirect_uris":["http://127.0.0.1/abc"]}""")]
    [InlineData(302, """{"client_id":"c","redirect_uris":["http://127.0.0.1:4711/abc"]}""")]
    public async Task A_registration_that_is_refused_or_for_another_address_ends_it(int status, string body)
    {
        SignInFound found = await FindAsync();
        _script.Answers[Register] = asked => asked.JsonAsync(body, status);

        (await Should.ThrowAsync<SignInException>(() => Web.RegisterAsync(found, Return, Token))).Code.ShouldBe(SignInCodes.NotRegistered);
    }

    [Theory]
    [InlineData(SignInDocuments.NoSecret, null, null, "a client", null)]
    [InlineData(SignInDocuments.InBody, "s:e+c", null, "a client", "s:e+c")]
    [InlineData(SignInDocuments.InHead, "s:e+c", "a+client:s%3Ae%2Bc", null, null)]
    public async Task The_code_is_given_back_with_its_proof_and_the_client_says_who_it_is_in_its_way(string way, string? secret, string? head, string? id, string? inBody)
    {
        SignInFound found = await FindAsync();

        SignInTokens tokens = await Web.ExchangeAsync(found, new SignInClient("a client", secret is null ? null : new SecretText(secret), way), new SecretText("the code"), new SecretText("the verifier"), Return, Token);

        (tokens.Access.Reveal(), tokens.Refresh?.Reveal(), tokens.Lifetime).ShouldBe(("access-1", "refresh-1", TimeSpan.FromHours(1)));
        WebAsked asked = _script.Only(TokenAt);
        List<(string, string)> form = [("grant_type", "authorization_code"), ("code", "the code"), ("redirect_uri", Return), ("code_verifier", "the verifier"), ("resource", _script.At(SignInScript.Server, "/mcp"))];
        form.AddRange(id is null ? [] : [("client_id", id)]);
        form.AddRange(inBody is null ? [] : [("client_secret", inBody)]);
        asked.Form.ShouldBe(form);
        asked.Header("Content-Type").ShouldBe("application/x-www-form-urlencoded");
        asked.Header("Authorization").ShouldBe(head is null ? null : "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(head)));
    }

    [Fact]
    public async Task A_renewal_asks_for_the_same_and_asks_nobody_anything_else()
    {
        SignInTokens tokens = await Web.RenewAsync(Entry(), isUsersOwn: true, Token);

        tokens.Access.Reveal().ShouldBe("access-1");
        _script.Lines.ShouldBe([TokenAt]);
        _script.Only(TokenAt).Form.ShouldBe([("grant_type", "refresh_token"), ("refresh_token", "refresh-0"), ("resource", _script.At(SignInScript.Server, "/mcp")), ("client_id", "a client")]);
    }

    /// <summary>AC-18: only the service's own refusal, in the protocol's words, says that the user has to sign in again.</summary>
    [Theory]
    [InlineData(400, "application/json", """{"error":"invalid_grant"}""", SignInCodes.NotGiven, true)]
    [InlineData(401, "application/json", """{"error":"invalid_client"}""", SignInCodes.NotGiven, true)]
    [InlineData(400, "text/html", "<html>", SignInCodes.NotGiven, false)]
    [InlineData(403, "application/json", """{"error":"x"}""", SignInCodes.NotGiven, false)]
    [InlineData(429, "application/json", """{"error":"x"}""", SignInCodes.NotGiven, false)]
    [InlineData(503, "application/json", """{"error":"x"}""", SignInCodes.NotGiven, false)]
    [InlineData(200, "application/json", """{"access_token":"a","token_type":"mac"}""", SignInCodes.NotUsable, true)]
    public async Task A_renewal_that_fails_says_whether_the_tokens_are_over(int status, string type, string body, string code, bool isLasting)
    {
        _script.Answers[TokenAt] = asked => asked.AnswerAsync(status, type, body);

        SignInException refused = await Should.ThrowAsync<SignInException>(() => Web.RenewAsync(Entry(), isUsersOwn: true, Token));

        (refused.Code, refused.IsLasting).ShouldBe((code, isLasting));
    }

    [Fact]
    public async Task A_service_that_does_not_answer_is_given_up_after_a_time()
    {
        TaskCompletionSource asked = new();
        _script.Answers[TokenAt] = async request =>
        {
            asked.SetResult();
            await request.ClosedAsync();
        };

        Task<SignInTokens> renewal = Web.RenewAsync(Entry(), isUsersOwn: true, Token);
        await asked.Task;
        _time.Advance(ConnectionLimits.SignInAnswer);

        (await Should.ThrowAsync<SignInException>(() => renewal)).IsLasting.ShouldBeFalse();
    }

    [Fact]
    public async Task Both_tokens_are_withdrawn_the_one_that_gets_others_first()
    {
        (await Web.RevokeAsync(Entry(SignInDocuments.InBody, "s"), isUsersOwn: true, Token)).ShouldBeTrue();

        _script.Lines.ShouldBe([RevokeAt, RevokeAt]);
        _script.Asked.Select(asked => string.Join(' ', asked.Form.Select(each => each.Value))).ShouldBe(["refresh-0 refresh_token a client s", "access-0 access_token a client s"]);
    }

    [Fact]
    public async Task Tokens_a_service_does_not_withdraw_are_not_said_to_be()
    {
        _script.Answers[RevokeAt] = asked => asked.AnswerAsync(503);
        (await Web.RevokeAsync(Entry(), isUsersOwn: true, Token)).ShouldBeFalse();

        (await Web.RevokeAsync(Entry() with { RevocationAddress = null }, isUsersOwn: true, Token)).ShouldBeFalse();
    }

    // --- the log (AC-25)

    [Fact]
    public async Task The_log_has_which_step_and_how_it_ended_and_nothing_that_was_said()
    {
        SignInFound found = await FindAsync();
        await Web.RegisterAsync(found, Return, Token);
        _script.Answers[TokenAt] = asked => asked.JsonAsync("""{"error":"canary","error_description":"canary"}""", 400);
        await Should.ThrowAsync<SignInException>(() => Web.RenewAsync(Entry(), isUsersOwn: true, Token));

        _log.All.ShouldBe(["Sign-in, find: done", "Sign-in, register: done", "Sign-in, renew: sign_in_not_given (lasting: True)"]);
    }

    private sealed class Lines : ILogger<SignInWeb>
    {
        public List<string> All { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => All.Add(formatter(state, exception) + exception);
    }
}
