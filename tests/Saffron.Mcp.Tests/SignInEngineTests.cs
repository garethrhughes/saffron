using System.Net;
using System.Net.Sockets;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0043, AC-17 to AC-22 and AC-25, from the user's press to an agent's call, with everything Saffron's own real.</summary>
public sealed class SignInEngineTests : IAsyncLifetime
{
    private readonly SignInEngine _engine = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly ConnectionAnswer Done = new("done", IsError: false, 4);

    public async ValueTask InitializeAsync() => await _engine.StartAsync();

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    private async Task<ConnectionOffer> SignedInAsync()
    {
        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.WantsSignIn);
        (await _engine.SignInAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
        await _engine.WhenRunningAsync();
        ConnectionOffer offer = await _engine.OfferAsync();
        offer.Problem.ShouldBeNull();
        return offer;
    }

    [Fact]
    public async Task Once_the_user_has_signed_in_the_agent_calls_the_tool_with_the_access()
    {
        ConnectionOffer offer = await SignedInAsync();

        (await _engine.CallAsync(offer)).ShouldBe(Done);

        WebAsked call = _engine.Script.Asked.Single(asked => asked.Asks == RequestLedger.CallMethod);
        call.Header("Authorization").ShouldBe("Bearer access-canary-1");
        _engine.Script.Asked.Where(asked => asked.Header("Authorization")?.Contains("access-canary", StringComparison.Ordinal) == true).ShouldAllBe(asked => asked.Header("Host")!.StartsWith(SignInScript.Server) && asked.Target == "/mcp");
        _engine.Script.Asked.ShouldAllBe(asked => !asked.Target.Contains("canary", StringComparison.Ordinal));
    }

    /// <summary>AC-20.</summary>
    [Fact]
    public async Task A_server_that_wants_a_sign_in_is_asked_once_and_then_not_contacted_until_there_is_one()
    {
        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.WantsSignIn);
        int contacts = _engine.Contacts;

        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.MustSignIn);
        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.MustSignIn);

        _engine.Contacts.ShouldBe(contacts);
    }

    /// <summary>The user's own press asks all the same: the server may have changed its mind.</summary>
    [Fact]
    public async Task The_users_restart_contacts_a_server_that_wants_a_sign_in()
    {
        await _engine.OfferAsync();
        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.MustSignIn);
        TaskCompletionSource contacted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string mcp = "POST " + SignInScript.Server + "/mcp";
        Func<WebAsked, Task> before = _engine.Script.Answers[mcp];
        _engine.Script.Answers[mcp] = asked =>
        {
            contacted.TrySetResult();
            return before(asked);
        };

        await _engine.Servers.RestartAsync(SignInEngine.Notes, cutOffCalls: false, Token);

        await contacted.Task.WaitAsync(Patience.Limit, Token);
    }

    /// <summary>AC-18 and AC-19: one approved call is one request.</summary>
    [Fact]
    public async Task A_call_refused_as_the_access_ran_out_isnt_sent_again_and_the_next_one_works()
    {
        ConnectionOffer offer = await SignedInAsync();
        _engine.Expire();

        (await _engine.CallAsync(offer)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.AccessRenewed));

        _engine.Script.Asked.Count(asked => asked.Asks == RequestLedger.CallMethod).ShouldBe(1);
        _engine.Asks("refresh_token").ShouldBe(1);
        (await _engine.CallAsync(offer)).ShouldBe(Done);
        _engine.Script.Asked.Last(asked => asked.Asks == RequestLedger.CallMethod).Header("Authorization").ShouldBe("Bearer access-canary-2");
    }

    [Fact]
    public async Task A_listing_refused_as_the_access_ran_out_is_asked_once_more()
    {
        await SignedInAsync();
        _engine.Expire();
        int before = _engine.Script.Asked.Count(asked => asked.Asks == RequestLedger.ListMethod);

        (await _engine.OfferAsync()).Problem.ShouldBeNull();

        _engine.Script.Asked.Count(asked => asked.Asks == RequestLedger.ListMethod).ShouldBe(before + 2);
        _engine.Asks("refresh_token").ShouldBe(1);
    }

    [Fact]
    public async Task An_access_whose_time_is_up_is_renewed_before_the_last_word_and_the_call_which_then_works()
    {
        ConnectionOffer offer = await SignedInAsync();
        _engine.Expire();
        _engine.Time.Advance(TimeSpan.FromHours(2));
        List<int> renewed = [];

        (await _engine.CallAsync(offer, lastWord: () => renewed.Add(_engine.Asks("refresh_token")))).ShouldBe(Done);

        renewed.ShouldNotBeEmpty();
        renewed.ShouldAllBe(count => count == 1);

        _engine.Script.Asked.Count(asked => asked.Asks == RequestLedger.CallMethod).ShouldBe(1);
    }

    /// <summary>Infosec L-5: after the last look nothing is waited for. What became another meanwhile would not be seen.</summary>
    [Fact]
    public async Task A_call_whose_access_runs_out_after_the_last_look_isnt_sent()
    {
        _engine.Lasts = 30;
        ConnectionOffer offer = await SignedInAsync();
        bool isLast = true;

        ConnectionCallResult result = await _engine.CallAsync(offer, lastWord: () =>
        {
            if (isLast)
            {
                isLast = false;
                _engine.Time.Advance(TimeSpan.FromSeconds(30));
            }
        });

        result.ShouldBe(new ConnectionCallFailed(ConnectionCodes.AccessRenewed));
        _engine.Script.Asked.ShouldNotContain(asked => asked.Asks == RequestLedger.CallMethod);
        (await _engine.CallAsync(offer)).ShouldBe(Done);
    }

    [Fact]
    public async Task The_last_word_to_a_server_with_a_session_has_the_access_too()
    {
        Func<WebAsked, Task> allowed = _engine.OnAllowed;
        _engine.OnAllowed = asked => asked.Asks == "initialize"
            ? asked.ResultAsync("""{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"s","version":"1"}}""", ("Mcp-Session-Id", "session"))
            : allowed(asked);
        await SignedInAsync();

        await _engine.Servers.EndAsync(SignInEngine.Notes, forget: false, Token);

        _engine.Script.Asked.Single(asked => asked.Method == "DELETE").Header("Authorization").ShouldBe("Bearer access-canary-1");
    }

    /// <summary>A server that refuses whatever it is sent gets one renewal, and then nothing.</summary>
    [Fact]
    public async Task Endless_401s_end()
    {
        ConnectionOffer offer = await SignedInAsync();
        _engine.Takes = false;
        _engine.Expire();
        (await _engine.CallAsync(offer)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.AccessRenewed));
        (await _engine.CallAsync(offer)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.MustSignIn));
        int contacts = _engine.Contacts;

        (await _engine.CallAsync(offer)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.MustSignIn));
        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.MustSignIn);

        _engine.Contacts.ShouldBe(contacts);
        _engine.Asks("refresh_token").ShouldBe(1);
        (await _engine.WhenAsync(_ => true)).State.ShouldBe(ConnectionSignInState.Again);
    }

    /// <summary>The service's answer waits until the returned one is completed; the first task completes once it was asked.</summary>
    private (Task Asked, TaskCompletionSource Answers) HoldTokens()
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answers = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.BeforeGiven = _ =>
        {
            asked.TrySetResult();
            return answers.Task;
        };
        return (asked.Task.WaitAsync(Patience.Limit, Token), answers);
    }

    [Fact]
    public async Task Stop_during_a_renewal_stops_the_call_and_the_renewal_is_kept()
    {
        ConnectionOffer offer = await SignedInAsync();
        _engine.Expire();
        (Task asked, TaskCompletionSource answers) = HoldTokens();
        using CancellationTokenSource stop = new();
        Task<ConnectionCallResult> call = _engine.CallAsync(offer, stop.Token);
        await asked;

        await stop.CancelAsync();
        (await call).ShouldBeOfType<ConnectionCallCancelled>();
        answers.SetResult();

        (await _engine.CallAsync(offer)).ShouldBe(Done);
        _engine.Asks("refresh_token").ShouldBe(1);
    }

    [Fact]
    public async Task Sign_out_during_a_renewal_leaves_nothing_and_withdraws_what_came()
    {
        ConnectionOffer offer = await SignedInAsync();
        _engine.Expire();
        (Task asked, TaskCompletionSource answers) = HoldTokens();
        Task<ConnectionCallResult> call = _engine.CallAsync(offer);
        await asked;

        (await _engine.Engine.ConnectionSignIn.SignOutAsync(SignInEngine.Notes, Token)).ShouldBe(ConnectionChange.Done);
        answers.SetResult();

        (await call).ShouldBeOfType<ConnectionCallFailed>();
        _engine.EntriesKept.ShouldBe(0);
        (await _engine.OfferAsync()).Problem.ShouldBe(ConnectionCodes.MustSignIn);
        _engine.EntriesKept.ShouldBe(0);
    }

    [Fact]
    public async Task A_file_changed_as_the_code_is_given_back_ends_the_sign_in()
    {
        await _engine.OfferAsync();
        _engine.BeforeGiven = async _ => await _engine.WriteAsync("https://other.test/mcp");

        ConnectionSignInRow row = await _engine.SignInAsync();

        row.ProblemCode.ShouldBe(SignInCodes.Changed);
        _engine.EntriesKept.ShouldBe(0);
    }

    [Fact]
    public async Task A_403_that_wants_more_renews_nothing_and_offers_another_sign_in_for_both()
    {
        ConnectionOffer offer = await SignedInAsync();
        Func<WebAsked, Task> allowed = _engine.OnAllowed;
        _engine.OnAllowed = asked => asked.Asks == RequestLedger.CallMethod ? asked.AnswerAsync(403, headers: ("WWW-Authenticate", "Bearer error=\"insufficient_scope\", scope=\"admin\"")) : allowed(asked);

        (await _engine.CallAsync(offer)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.WantsMoreAccess));

        _engine.Asks("refresh_token").ShouldBe(0);
        (await _engine.WhenAsync(_ => true)).WantsMore.ShouldBeTrue();
        (await _engine.QuestionAsync()).Scopes.Select(scope => (scope.Shown, scope.IsNew)).ShouldBe([("read", false), ("write", false), ("admin", true)]);
    }

    /// <summary>AC-25: the tokens, the code, the client's secret, what guards the answer and the address that was opened, in everything Saffron writes.</summary>
    [Fact]
    public async Task Nothing_secret_of_a_sign_in_is_in_a_log_an_event_or_any_file()
    {
        _engine.Script.Answers["GET " + SignInScript.Service + SignInScript.ServiceDetails] = asked => asked.JsonAsync(_engine.Script.ServiceOf(""","token_endpoint_auth_methods_supported":["client_secret_post"]"""));
        _engine.Script.Answers["POST " + SignInScript.Service + "/register"] = asked =>
            asked.JsonAsync($$"""{"client_id":"client-1","client_secret":"secret-canary","token_endpoint_auth_method":"client_secret_post","redirect_uris":{{asked.Message!.Value.GetProperty("redirect_uris").GetRawText()}}}""", 201);
        ConnectionOffer offer = await SignedInAsync();
        CommandReply refused = await _engine.ThreadCallsAsync(_engine.Expire);
        CommandReply answered = await _engine.ThreadCallsAsync(() => { });
        (refused.IsError, answered.IsError).ShouldBe((true, false), refused.Text + " / " + answered.Text);
        _engine.BeforeGiven = _ => throw new InvalidOperationException("the service is gone");
        _engine.Expire();
        (await _engine.CallAsync(offer)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.AccessNotRenewed));
        await _engine.Engine.ConnectionSignIn.SignOutAsync(SignInEngine.Notes, Token);

        Dictionary<string, string> opened = SignInEngine.QueryOf(_engine.Opened.ShouldHaveSingleItem());
        string verifier = _engine.Script.Asked.Single(asked => asked.Target == "/token" && asked.Form.Contains(("grant_type", "authorization_code"))).Form.Single(each => each.Name == "code_verifier").Value;
        string path = new Uri(opened["redirect_uri"]).AbsolutePath;
        _engine.Script.Asked.Last(asked => asked.Target == "/token").Form.ShouldContain(("client_secret", "secret-canary"));
        string log = _engine.Log.All + refused.Text + answered.Text;
        string left = await _engine.LeftOnDiskAsync();
        left.ShouldContain("A sign-in ended", Case.Sensitive, "the log file is among what is looked at");
        left.ShouldContain("notes__send", Case.Sensitive, "so are the thread's events");
        foreach (string where in new[] { log, _engine.Log.All, left })
        {
            foreach (string secret in new[] { "canary", opened["state"], opened["code_challenge"], verifier, path, "code_challenge" })
            {
                where.Contains(secret, StringComparison.Ordinal).ShouldBeFalse(secret);
            }
        }

        foreach (string host in new[] { SignInScript.Server, SignInScript.Service })
        {
            _engine.Log.All.ShouldNotContain(host);
        }
    }

    [Fact]
    public async Task The_engine_ends_while_a_sign_in_goes_on_and_nothing_is_kept()
    {
        await _engine.OfferAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        (Task asked, _) = HoldTokens();
        await _engine.Engine.ConnectionSignIn.OpenBrowserAsync(SignInEngine.Notes, question.Id, Token);
        await asked;

        await _engine.Engine.StopAsync(Token).WaitAsync(Patience.Limit, Token);

        _engine.EntriesKept.ShouldBe(0);
    }

    /// <summary>AC-11: leaving the app closes the port, while the user is still in their browser.</summary>
    [Fact]
    public async Task The_port_closes_with_Saffron()
    {
        await _engine.OfferAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        _engine.ComesBack = false;
        await _engine.Engine.ConnectionSignIn.OpenBrowserAsync(SignInEngine.Notes, question.Id, Token);
        await _engine.BrowserOpened.Task.WaitAsync(Patience.Limit, Token);
        int port = new Uri(SignInEngine.QueryOf(_engine.Opened.ShouldHaveSingleItem())["redirect_uri"]).Port;
        using Socket browser = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await browser.ConnectAsync(IPAddress.Loopback, port, Token);

        await _engine.Engine.StopAsync(Token).WaitAsync(Patience.Limit, Token);

        // By a connection there was, as anybody can have the port's number by now.
        (await HeardAsync().WaitAsync(Patience.Limit, Token)).ShouldBe(0);

        async Task<int> HeardAsync()
        {
            try
            {
                return await browser.ReceiveAsync(new byte[1], Token);
            }
            catch (SocketException)
            {
                return 0;
            }
        }
    }

    /// <summary>The keychain's prompt is open as the user quits: it is closed, nothing is kept, and no server is started with the access.</summary>
    [Fact]
    public async Task The_engine_ends_while_the_keychain_waits_for_the_user_and_nothing_is_kept()
    {
        await _engine.OfferAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        TaskCompletionSource prompts = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Keychain.Setting = (_, cancelled) =>
        {
            prompts.TrySetResult();
            return Task.Delay(Timeout.InfiniteTimeSpan, cancelled);
        };
        await _engine.Engine.ConnectionSignIn.OpenBrowserAsync(SignInEngine.Notes, question.Id, Token);
        await prompts.Task.WaitAsync(Patience.Limit, Token);
        int contacts = _engine.Contacts;

        await _engine.Engine.StopAsync(Token).WaitAsync(Patience.Limit, Token);

        _engine.EntriesKept.ShouldBe(0);
        _engine.Contacts.ShouldBe(contacts);
    }

    /// <summary>A keychain that doesn't even hear that the user quits is waited for beside the servers and not before them, so quitting takes one wait and not two.</summary>
    [Fact]
    public async Task The_servers_end_while_the_keychain_is_still_waited_for()
    {
        Func<WebAsked, Task> allowed = _engine.OnAllowed;
        _engine.OnAllowed = asked => asked.Asks switch
        {
            "initialize" => asked.ResultAsync("""{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"s","version":"1"}}""", ("Mcp-Session-Id", "session")),
            RequestLedger.CallMethod => asked.AnswerAsync(403, headers: ("WWW-Authenticate", "Bearer error=\"insufficient_scope\", scope=\"admin\"")),
            _ => allowed(asked),
        };
        await _engine.CallAsync(await SignedInAsync());
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        TaskCompletionSource prompts = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answers = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Keychain.Setting = (_, _) =>
        {
            prompts.TrySetResult();
            return answers.Task;
        };
        TaskCompletionSource ends = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Script.Answers["DELETE " + SignInScript.Server + "/mcp"] = asked =>
        {
            ends.TrySetResult();
            return asked.AnswerAsync(200);
        };
        await _engine.Engine.ConnectionSignIn.OpenBrowserAsync(SignInEngine.Notes, question.Id, Token);
        await prompts.Task.WaitAsync(Patience.Limit, Token);

        Task stops = _engine.Engine.StopAsync(Token);

        try
        {
            await ends.Task.WaitAsync(Patience.Limit, Token);
            stops.IsCompleted.ShouldBeFalse("the keychain hasn't answered");
        }
        finally
        {
            answers.SetResult();
            await stops.WaitAsync(Patience.Limit, Token);
        }
    }

    /// <summary>AC-18: the service has given new tokens, or is about to, and may never take the old one again. The database closes after they are kept.</summary>
    [Fact]
    public async Task The_engine_ends_only_once_a_renewal_is_kept()
    {
        ConnectionOffer offer = await SignedInAsync();
        _engine.Expire();
        (Task asked, TaskCompletionSource answers) = HoldTokens();
        using CancellationTokenSource stop = new();
        Task<ConnectionCallResult> call = _engine.CallAsync(offer, stop.Token);
        await asked;
        await stop.CancelAsync();
        await call;
        await _engine.Servers.EndAsync(SignInEngine.Notes, forget: false, Token);

        Task stops = _engine.Engine.StopAsync(Token);
        await Task.WhenAny(stops, _engine.Time.ArmedAsync(wait => wait == ConnectionLimits.Quit, Token));
        stops.IsCompleted.ShouldBeFalse("it waits for the renewal");
        answers.SetResult();
        await stops.WaitAsync(Patience.Limit, Token);

        _engine.Keychain.Labels.Count(label => label.StartsWith("Sign-in", StringComparison.Ordinal)).ShouldBe(2, "the first access, and the new one before Saffron ended");
    }
}
