using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0043, AC-1, AC-2, AC-8 to AC-11, AC-21, AC-22, AC-25 and AC-27: a sign-in from the press on Sign in to its end, whichever that is.</summary>
public sealed class SignInAttemptsTests : IAsyncLifetime
{
    private SignInFixture _engine = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ConnectionRef Notes => SignInFixture.Notes;

    private static SecretText Code => new("code-canary");

    public async ValueTask InitializeAsync() => _engine = await SignInFixture.OpenAsync();

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    private Task<ConnectionChange> OpenAsync(ConnectionSignInQuestion question, ConnectionRef? connection = null) => _engine.Page.SignIn.OpenBrowserAsync(connection ?? Notes, question.Id, Token);

    /// <summary>Has the sign-in stop at <paramref name="step"/>, and completes when it is there.</summary>
    private Task HoldAt(string step, bool isForGood = false)
    {
        TaskCompletionSource there = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Web.At = each =>
        {
            if (each != step)
            {
                return Task.CompletedTask;
            }

            there.TrySetResult();
            return isForGood ? Task.CompletedTask : new TaskCompletionSource().Task;
        };
        return there.Task.WaitAsync(Token);
    }

    private Task<ConnectionSignInRow> EndedAsync(ConnectionRef? connection = null) => _engine.WhenAsync(row => row.Attempt is null, connection);

    [Fact]
    public async Task The_order_is_details_question_port_registration_browser_and_the_port_is_closed_before_the_code_is_given_back()
    {
        await _engine.AskedAsync();

        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        _engine.Web.Steps.ShouldBe(["find"], "nothing is registered or opened before the user's press");
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        (await OpenAsync(question)).ShouldBe(ConnectionChange.Done);
        ConnectionSignInRow row = await EndedAsync();

        _engine.Web.Steps.Take(4).ShouldBe(["find", "listen", "register", "wait"]);
        _engine.Web.Steps.Skip(4).ShouldBe(["open", "close", "exchange"]);
        (row.State, row.Service, row.Since, row.Problem).ShouldBe((ConnectionSignInState.SignedIn, new ConnectionSite("accounts.example.org"), _engine.Time.GetUtcNow(), null));
        _engine.Servers.Done.ShouldBe(["values notes", "start notes"]);
    }

    [Fact]
    public async Task None_begins_unless_the_server_asked_and_then_one_at_a_time_in_the_whole_app()
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        (await _engine.Page.SignIn.StartAsync(Notes, Token)).ShouldBe(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, SignInCodes.Sentence(SignInCodes.NotAskedFor)));
        await _engine.AskedAsync();
        await _engine.AskedAsync(theirs);
        await _engine.QuestionAsync();

        (await _engine.Page.SignIn.StartAsync(theirs, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.SignInRunning);
        (await _engine.Page.SignIn.StartAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.SignInRunning);

        (await _engine.Page.SignIn.CancelAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);
        await _engine.QuestionAsync(theirs);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/mcp", "", SignInCodes.NotEncrypted)]
    [InlineData(SignInFixture.Address, "    headers: [Authorization]\n", SignInCodes.HasKey)]
    public async Task One_that_cant_be_signed_in_to_says_why(string address, string more, string code)
    {
        await _engine.WriteAsync(SignInFixture.FileOf(address, more));
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), null, isForbidden: false, SignInFixture.Asks, Token);

        ConnectionSignInRow row = await _engine.RowAsync();

        (row.CanStart, row.WhyNot).ShouldBe((false, SignInCodes.Sentence(code)));
        (await _engine.Page.SignIn.StartAsync(Notes, Token)).ShouldBe(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, SignInCodes.Sentence(code)));
    }

    [Fact]
    public async Task A_projects_file_nobody_accepted_begins_none()
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        await _engine.AskedAsync(theirs);
        await _engine.WriteProjectAsync(SignInFixture.FileOf(more: "    # another file\n"));

        (await _engine.Page.SignIn.StartAsync(theirs, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        _engine.Web.Steps.ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_the_question_that_was_shown_is_answered_and_once()
    {
        await _engine.AskedAsync();
        ConnectionSignInQuestion first = await _engine.QuestionAsync();
        await _engine.Page.SignIn.CancelAsync(Notes, Token);
        ConnectionSignInQuestion second = await _engine.QuestionAsync();
        Task waits = HoldAt("wait", isForGood: true);

        (await OpenAsync(first)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        (await OpenAsync(second)).ShouldBe(ConnectionChange.Done);
        (await OpenAsync(second)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);

        await waits;
    }

    public static TheoryData<string> Steps => ["find", "register", "open", "exchange"];

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task Cancel_ends_it_at_every_step_and_nothing_is_kept(string step)
    {
        await ReachAsync(step, Notes);

        (await _engine.Page.SignIn.CancelAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);

        ConnectionSignInRow row = await _engine.RowAsync();
        (row.Attempt, row.Problem, row.State).ShouldBe((null, null, ConnectionSignInState.Needed));
        _engine.InKeychain().ShouldBeNull();
        _engine.Web.Steps.Count(each => each == "close").ShouldBe(_engine.Web.Steps.Count(each => each == "listen"));
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task Another_address_ends_it_at_every_step(string step)
    {
        await ReachAsync(step, Notes);

        await _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp"));

        ConnectionSignInRow row = await EndedAsync();
        row.ProblemCode.ShouldBe(SignInCodes.Changed);
        _engine.InKeychain().ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_projects_file_that_isnt_what_was_accepted_any_more_ends_it_at_every_step(string step)
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        await ReachAsync(step, theirs);

        await _engine.WriteProjectAsync(SignInFixture.FileOf(more: "    # another file\n"));

        await foreach (ConnectionsState state in _engine.Page.Settings.ObserveAsync(Token))
        {
            if ((await _engine.Page.SignIn.CancelAsync(theirs, Token)).Outcome == ConnectionChangeOutcome.Gone)
            {
                break;
            }
        }

        _engine.InKeychain(theirs).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task Removing_the_connection_ends_it_at_every_step(string step)
    {
        await ReachAsync(step, Notes);

        (await _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), Notes, Token)).ShouldBe(ConnectionChange.Done with { Version = await _engine.VersionAsync() });

        _engine.InKeychain().ShouldBeNull();
        _engine.Kept.All.ShouldBeEmpty();
        (await _engine.Page.SignIn.CancelAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    private async Task ReachAsync(string step, ConnectionRef connection)
    {
        await _engine.AskedAsync(connection);
        if (step == "find")
        {
            Task finds = HoldAt(step);
            (await _engine.Page.SignIn.StartAsync(connection, Token)).ShouldBe(ConnectionChange.Done);
            await finds;
            return;
        }

        ConnectionSignInQuestion question = await _engine.QuestionAsync(connection);
        if (step != "open")
        {
            // One that came while the browser is being opened would count, and the sign-in go on.
            _engine.Web.Answer.TrySetResult(new SignInAnswer(Code, null));
        }

        Task there = HoldAt(step);
        (await OpenAsync(question, connection)).ShouldBe(ConnectionChange.Done);
        await there;
    }

    /// <summary>The last moment there is: the service gave the tokens as the file became another.</summary>
    [Fact]
    public async Task Tokens_that_come_after_the_change_are_withdrawn_and_never_kept()
    {
        await _engine.AskedAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        _engine.Web.Gives = tokens =>
        {
            _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp")).GetAwaiter().GetResult();
            return tokens;
        };

        await OpenAsync(question);

        (await EndedAsync()).ProblemCode.ShouldBe(SignInCodes.Changed);
        await _engine.Kept.SettledAsync();
        _engine.InKeychain().ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
    }

    /// <summary>The press can come before the reading that led to the question has ended. That end isn't the sign-in's.</summary>
    [Fact]
    public async Task Open_in_browser_pressed_the_moment_the_question_is_there_goes_on()
    {
        await _engine.AskedAsync();
        ConnectionDefinition connection = await _engine.DefinitionAsync();
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        TaskCompletionSource<ConnectionChange> pressed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SignInAttempts attempts = _engine.Page.Attempts;
        attempts.Changed += () =>
        {
            if (attempts.Of(connection).Attempt is { Step: ConnectionSignInStep.Asking, Question.Id: string question })
            {
                pressed.TrySetResult(attempts.OpenBrowser(Notes, question));
            }
        };

        (await _engine.Page.SignIn.StartAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);
        (await pressed.Task.WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        (await EndedAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
    }

    /// <summary>And later than that: the keychain has just taken it.</summary>
    [Fact]
    public async Task A_change_as_the_keychain_takes_it_deletes_it_again()
    {
        await _engine.AskedAsync();
        _engine.Keychain.AfterSet = () => _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp")).GetAwaiter().GetResult();

        ConnectionSignInRow row = await _engine.SignInAsync();

        row.ProblemCode.ShouldBe(SignInCodes.Changed);
        await _engine.Kept.SettledAsync();
        _engine.InKeychain().ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
    }

    [Fact]
    public async Task After_five_minutes_it_is_over_and_the_port_is_closed()
    {
        await _engine.AskedAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        await OpenAsync(question);
        await _engine.WhenAsync(row => row.Attempt is { Step: ConnectionSignInStep.Waiting });
        _engine.Time.Advance(ConnectionLimits.SignIn - TimeSpan.FromTicks(1));
        (await _engine.RowAsync()).Attempt.ShouldNotBeNull();

        _engine.Time.Advance(TimeSpan.FromTicks(1));

        (await EndedAsync()).ProblemCode.ShouldBe(SignInCodes.TimedOut);
        _engine.Web.Steps.ShouldContain("close");
        await _engine.QuestionAsync();
        (await _engine.RowAsync()).Problem.ShouldBeNull("another has begun");
    }

    /// <summary>Infosec M-1: the system may ask which browser to open, and that window can stay for ever.</summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("time")]
    [InlineData("out")]
    [InlineData("remove")]
    [InlineData("accept")]
    public async Task A_browser_that_never_says_whether_it_opened_holds_nothing_up(string how)
    {
        ConnectionRef connection = how == "accept" ? await _engine.AddProjectAsync() : Notes;
        await _engine.AskedAsync(connection);
        await _engine.SignInAsync(connection);
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(connection), await _engine.SentAsync(connection), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        ConnectionSignInQuestion question = await _engine.QuestionAsync(connection);
        _engine.Web.Answer = new TaskCompletionSource<SignInAnswer>();
        _engine.Web.Opening = NeverOpened;
        await OpenAsync(question, connection);
        await NeverOpensAsync(connection);

        Task<ConnectionChange> ends = how switch
        {
            "cancel" => _engine.Page.SignIn.CancelAsync(connection, Token),
            "time" => TimeAsync(),
            "out" => _engine.Page.SignIn.SignOutAsync(connection, Token),
            "remove" => _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), connection, Token),
            _ => AcceptAsync(),
        };

        (await ends.WaitAsync(Engine.Testing.Patience.Limit, Token)).IsDone.ShouldBeTrue();
        _engine.Web.Steps[^1].ShouldNotBe("exchange");
        (_engine.InKeychain(connection) is null).ShouldBe(how is "out" or "remove" or "accept");
        _engine.Web.Steps.Count(step => step == "close").ShouldBe(2);

        async Task<ConnectionChange> TimeAsync()
        {
            _engine.Time.Advance(ConnectionLimits.SignIn);
            (await EndedAsync()).ProblemCode.ShouldBe(SignInCodes.TimedOut);
            await _engine.QuestionAsync();
            return ConnectionChange.Done;
        }

        async Task<ConnectionChange> AcceptAsync()
        {
            await _engine.WriteProjectAsync(SignInFixture.FileOf("https://other.test/mcp"));
            await _engine.AcceptAsync();
            return ConnectionChange.Done;
        }
    }

    /// <summary>The sign-in is where the browser is being opened, and stays there.</summary>
    private async Task NeverOpensAsync(ConnectionRef connection)
    {
        await _engine.WhenAsync(row => row.Attempt is { Step: ConnectionSignInStep.Waiting }, connection);
        await _opening.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
    }

    [Fact]
    public async Task An_answer_counts_also_when_the_browser_hasnt_said_that_it_opened()
    {
        await _engine.AskedAsync();
        _engine.Web.Opening = NeverOpened;

        (await _engine.SignInAsync().WaitAsync(Engine.Testing.Patience.Limit, Token)).State.ShouldBe(ConnectionSignInState.SignedIn);
    }

    private readonly TaskCompletionSource _opening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task<bool> NeverOpened()
    {
        _opening.TrySetResult();
        return new TaskCompletionSource<bool>().Task;
    }

    /// <summary>Infosec L-3: some services would take back the access that stays with the one that is withdrawn.</summary>
    [Fact]
    public async Task One_with_the_users_client_id_that_isnt_kept_is_not_withdrawn_while_an_earlier_one_stays()
    {
        _engine.Web.TakesApps = false;
        await _engine.AskedAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        await _engine.Page.SignIn.SetClientIdAsync(Notes, question.Id, "mine", Token);
        await _engine.Page.SignIn.CancelAsync(Notes, Token);

        // With none before it, nothing can be taken back but what was just given.
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);
        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotKept);
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1"]);

        _engine.Keychain.AnswerSet = null;
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);
        await _engine.SignInAsync();

        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        ConnectionSignInRow row = await _engine.RowAsync();
        (row.State, row.ProblemCode, row.MayCountAt).ShouldBe((ConnectionSignInState.SignedIn, SignInCodes.NotKept, new ConnectionSite("accounts.example.org")));
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-2");
    }

    /// <summary>Infosec L-4: a tool set to Allow while the user signed in would else be used with the new access unasked.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_tools_cant_be_made_to_ask_the_user_isnt_signed_in(bool isWholeDatabase)
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        _engine.Servers.Stand(new ConnectionServerStatus(await _engine.DefinitionAsync(theirs), ConnectionServerStage.Running, 0) { Listed = new ConnectionOffer(theirs, [FakeTool(theirs)], null) });
        await _engine.AskedAsync(theirs);
        string version = (await _engine.StateAsync()).Groups.Single(group => group.ProjectId == _engine.Project).Version;
        (await _engine.Page.Settings.SetToolAsync(version, theirs, "read", ConnectionSwitch.Allow, "definition", Token)).ShouldBe(ConnectionChange.Done);
        _engine.Keychain.AfterSet = () =>
        {
            if (isWholeDatabase)
            {
                _engine.Store.BeforeWrite = _ => throw new Saffron.Core.Storage.StoreWriteException("The test's database takes nothing.");
            }

            _engine.Store.FailWrite = write => write.Ops.Any(op => op is not Saffron.Core.Storage.SetSetting);
        };

        ConnectionSignInRow row = await _engine.SignInAsync(theirs);

        row.ProblemCode.ShouldBe(SignInCodes.NotSaved);
        await _engine.Kept.SettledAsync();
        _engine.InKeychain(theirs).ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        (await _engine.SentAsync(theirs)).ShouldBeNull();
        _engine.Store.BeforeWrite = null;
        await _engine.BeginAsync();
        (await _engine.SentAsync(theirs)).ShouldBeNull();
    }

    /// <summary>The user signs in while their file can't be read, so the page has no row that says how it ended.</summary>
    private async Task<string?> EndedUnseenAsync(ConnectionSignInQuestion question, ConnectionDefinition connection)
    {
        _engine.Web.Answer = new TaskCompletionSource<SignInAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SignInAttempts attempts = _engine.Page.Attempts;
        attempts.Changed += () =>
        {
            if (attempts.Of(connection).Attempt is null)
            {
                ended.TrySetResult();
            }
        };

        await OpenAsync(question, connection.Ref);
        await ended.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
        return attempts.Of(connection).Ended;
    }

    /// <summary>Which tools are on Allow is in the file, so without it nobody can say that they ask: the new access isn't left there for them.</summary>
    [Fact]
    public async Task A_projects_file_that_cant_be_read_once_the_access_is_kept_signs_out_again()
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        await _engine.AskedAsync(theirs);
        _engine.Keychain.AfterSet = () => _engine.WriteProjectAsync("connections: [").GetAwaiter().GetResult();

        (await EndedUnseenAsync(await _engine.QuestionAsync(theirs), await _engine.DefinitionAsync(theirs))).ShouldBe(SignInCodes.FileNotRead);

        await _engine.Kept.SettledAsync();
        _engine.InKeychain(theirs).ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
    }

    /// <summary>A file that can't be used just then ends the sign-in (it could say another address), and deletes no access.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_cant_be_read_ends_it_and_deletes_nothing(bool isKept)
    {
        await _engine.AskedAsync();
        ConnectionDefinition connection = await _engine.DefinitionAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        void Break() => _engine.WriteAsync("connections: [").GetAwaiter().GetResult();
        _engine.Keychain.AfterSet = isKept ? Break : null;
        _engine.Web.Gives = tokens =>
        {
            if (!isKept)
            {
                Break();
            }

            return tokens;
        };

        (await EndedUnseenAsync(question, connection)).ShouldBe(SignInCodes.FileNotRead);

        await _engine.Kept.SettledAsync();
        (_engine.InKeychain() is not null).ShouldBe(isKept);
        _engine.Web.Revoked.ShouldBe(isKept ? [] : ["access-1"]);
        await _engine.WriteAsync(SignInFixture.FileOf());
        (await _engine.RowAsync()).State.ShouldBe(isKept ? ConnectionSignInState.SignedIn : ConnectionSignInState.Needed);
    }

    [Fact]
    public async Task Without_a_browser_or_with_a_refusal_it_ends_and_says_so()
    {
        await _engine.AskedAsync();
        _engine.Web.Opens = false;
        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NoBrowser);
        _engine.Web.Steps[^1].ShouldBe("close");

        _engine.Web.Opens = true;
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        _engine.Web.Answer = new TaskCompletionSource<SignInAnswer>();
        _engine.Web.Answer.SetResult(new SignInAnswer(null, SignInCodes.Denied));
        await OpenAsync(question);
        (await EndedAsync()).ProblemCode.ShouldBe(SignInCodes.Denied);
        _engine.Web.Steps.ShouldNotContain("exchange");
    }

    [Fact]
    public async Task What_the_keychain_or_the_database_doesnt_take_is_no_sign_in_and_is_withdrawn()
    {
        await _engine.AskedAsync();
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);
        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotKept);
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Needed);

        _engine.Keychain.AnswerSet = null;
        _engine.Store.FailWrite = _ => true;
        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotSaved);
        _engine.InKeychain().ShouldBeNull();
    }

    [Fact]
    public async Task A_sign_in_that_ends_otherwise_leaves_the_one_before_as_it_was_and_one_that_works_replaces_and_withdraws_it()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        string before = _engine.InKeychain().ShouldNotBeNull();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, new SignInChallenge(null, ["notes.write"], WantsMore: true), Token);
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);
        (await _engine.SignInAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
        _engine.InKeychain().ShouldBe(before);
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-2"]);

        _engine.Keychain.AnswerSet = null;
        ConnectionSignInRow row = await _engine.SignInAsync();

        (row.State, row.WantsMore).ShouldBe((ConnectionSignInState.SignedIn, false));
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-2", "access-1"]);
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-3");
    }

    [Fact]
    public async Task What_the_server_wants_more_is_asked_for_with_what_was_allowed_and_marked()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, new SignInChallenge(null, ["notes.write"], WantsMore: true), Token);

        ConnectionSignInQuestion question = await _engine.QuestionAsync();

        question.Scopes.ShouldBe([new ConnectionSignInScope("notes.read", IsNew: false), new ConnectionSignInScope("notes.write", IsNew: true)]);

        // What another service allowed is nothing to this one, whatever it is called.
        await _engine.Page.SignIn.CancelAsync(Notes, Token);
        _engine.Web.Issuer = "https://evil.example/";
        (await _engine.QuestionAsync()).Scopes.ShouldBe([new ConnectionSignInScope("notes.write", IsNew: true)]);
    }

    [Fact]
    public async Task The_question_says_who_gets_what_where_and_from_whom()
    {
        await _engine.WriteAsync(SignInFixture.FileOf(more: "    tools:\n      read: allow\n      write: ask\n"));
        await _engine.AskedAsync();
        _engine.Web.OffersOfflineAccess = true;
        _engine.Web.Scopes = ["notes.\u202eread"];

        ConnectionSignInQuestion question = await _engine.QuestionAsync();

        (question.Server, question.Service, question.Page, question.HostsDiffer).ShouldBe((new ConnectionSite("notes.test"), new ConnectionSite("accounts.example.org"), null, true));
        question.Scopes.Select(scope => scope.Shown).ShouldBe(["notes.\ufffdread", "offline_access"]);
        (question.Lasts, question.ProjectName, question.LastService, question.ToolsOnAllow, question.Agents, question.WantsClientId).ShouldBe((true, null, null, 1, 0, false));
    }

    [Fact]
    public async Task Another_service_than_the_last_is_named_also_after_signing_out()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        _engine.Web.Issuer = "https://evil.example/";

        (await _engine.QuestionAsync()).LastService.ShouldBe(new ConnectionSite("accounts.example.org"));
    }

    [Fact]
    public async Task A_service_that_takes_no_app_wants_the_users_client_id_which_is_for_it_alone()
    {
        _engine.Web.TakesApps = false;
        await _engine.AskedAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        (question.WantsClientId, question.ClientId).ShouldBe((true, ConnectionClientIdUse.None));
        (await OpenAsync(question)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await _engine.Page.SignIn.SetClientIdAsync(Notes, question.Id, "a\nb", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);

        (await _engine.Page.SignIn.SetClientIdAsync(Notes, question.Id, " mine ", Token)).ShouldBe(ConnectionChange.Done);

        ConnectionSignInQuestion after = (await _engine.RowAsync()).Attempt.ShouldNotBeNull().Question.ShouldNotBeNull();
        (after.WantsClientId, after.ClientId).ShouldBe((false, ConnectionClientIdUse.Used));
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        await OpenAsync(after);
        (await EndedAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
        _engine.Web.Clients.ShouldBe(["mine"]);
        _engine.Web.Steps.ShouldNotContain("register");
        _engine.Web.Opened.Single().ShouldContain("redirect_uri=http%3A%2F%2F127.0.0.1%3A41234%2Fcallback");

        // Replaced, what was made with it isn't withdrawn: some services would take back the new one too (AC-21).
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        await _engine.SignInAsync();
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBeEmpty();

        // Elsewhere it isn't used.
        await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        _engine.Web.Issuer = "https://evil.example/";
        ConnectionSignInQuestion elsewhere = await _engine.QuestionAsync();
        (elsewhere.WantsClientId, elsewhere.ClientId).ShouldBe((true, ConnectionClientIdUse.ForAnother));
        await _engine.Page.SignIn.CancelAsync(Notes, Token);
        _engine.Web.Issuer = "https://accounts.example.org/";
        await _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp"));
        await _engine.AskedAsync();
        (await _engine.QuestionAsync()).ClientId.ShouldBe(ConnectionClientIdUse.ForAnother);
    }

    /// <summary>AC-27: what a project's tools were allowed for was another access.</summary>
    [Theory]
    [InlineData("first", true)]
    [InlineData("same", false)]
    [InlineData("service", true)]
    [InlineData("scopes", true)]
    public async Task A_projects_tools_on_Allow_ask_once_more_when_the_access_is_another(string what, bool asks)
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        _engine.Servers.Stand(new ConnectionServerStatus(await _engine.DefinitionAsync(theirs), ConnectionServerStage.Running, 0)
        {
            Listed = new ConnectionOffer(theirs, [FakeTool(theirs)], null),
        });
        await _engine.AskedAsync(theirs);
        if (what != "first")
        {
            await _engine.SignInAsync(theirs);
            await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(theirs), await _engine.SentAsync(theirs), isForbidden: true, new SignInChallenge(null, ["notes.read"], WantsMore: true), Token);
        }

        string version = (await _engine.StateAsync()).Groups.Single(group => group.ProjectId == _engine.Project).Version;
        (await _engine.Page.Settings.SetToolAsync(version, theirs, "read", ConnectionSwitch.Allow, "definition", Token)).ShouldBe(ConnectionChange.Done);
        ConnectionDefinition now = await _engine.DefinitionAsync(theirs);
        (await IsKnownAsync(now)).ShouldBeTrue();
        _engine.Web.Issuer = what == "service" ? "https://another.example/" : _engine.Web.Issuer;
        if (what == "scopes")
        {
            await _engine.Kept.RefusedAsync(now, await _engine.SentAsync(theirs), isForbidden: true, new SignInChallenge(null, ["notes.write"], WantsMore: true), Token);
        }

        ConnectionSignInQuestion question = await _engine.QuestionAsync(theirs);
        question.ProjectName.ShouldBe("site");
        _engine.Web.Answer = new TaskCompletionSource<SignInAnswer>();
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        await OpenAsync(question, theirs);
        (await EndedAsync(theirs)).Problem.ShouldBeNull();

        (await IsKnownAsync(now)).ShouldBe(!asks);
    }

    private static ConnectionTool FakeTool(ConnectionRef connection) => Engine.Testing.FakeConnectionServers.Tool(connection.Id, "read") with { Connection = connection };

    private async Task<bool> IsKnownAsync(ConnectionDefinition connection) =>
        await _engine.Tools.ChangeAsync(connection, FakeTool(connection.Ref), token => _engine.Files.ReadAsync(connection.Ref.ProjectId, token), Token) is null;

    [Fact]
    public async Task Nothing_secret_is_in_the_log_the_database_a_file_or_the_state()
    {
        await _engine.AskedAsync();
        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        _engine.Web.Gives = tokens => tokens with { Access = new SecretText("access-canary"), Refresh = new SecretText("refresh-canary") };
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        await OpenAsync(question);
        await EndedAsync();
        await _engine.Kept.WorkedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync());
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: false, SignInFixture.Asks, Token);

        string opened = _engine.Web.Opened.Single();
        string state = System.Web.HttpUtility.ParseQueryString(new Uri(opened).Query)["state"].ShouldNotBeNull();
        foreach (string everywhere in new[] { _engine.Log.All, await _engine.OnDiskAsync(), (await _engine.StateAsync()).ToString(), (await _engine.RowAsync()).ToString(), question.ToString() })
        {
            everywhere.ShouldNotContain("canary");
            everywhere.ShouldNotContain(state);
            everywhere.ShouldNotContain("code_challenge");
        }

        _engine.Log.All.ShouldNotContain("notes.test");
        _engine.Log.All.ShouldNotContain("example.org");
        _engine.InKeychain().ShouldNotBeNull().ShouldContain("canary");
    }
}
