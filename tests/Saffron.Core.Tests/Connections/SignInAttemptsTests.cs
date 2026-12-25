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

    /// <summary>
    /// The user's next sign-in, up to where the keychain is about to take the access (<paramref name="isStored"/>: just took it) and waits: for ever, or with
    /// <paramref name="hears"/> until the call is cancelled. What the keychain is asked after that it answers at once.
    /// </summary>
    /// <param name="replaces">One is signed in to before, which the server wants more than.</param>
    /// <returns>Has the keychain go on.</returns>
    private async Task<TaskCompletionSource> ReachKeychainAsync(bool isStored, bool hears, bool replaces)
    {
        await _engine.AskedAsync();
        if (replaces)
        {
            await _engine.SignInAsync();
            await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        }

        return await ReachKeychainAsync(isStored, hears);
    }

    private async Task<TaskCompletionSource> ReachKeychainAsync(bool isStored, bool hears, ConnectionRef? connection = null)
    {
        ConnectionSignInQuestion question = await _engine.QuestionAsync(connection);
        _engine.Web.Answer = new TaskCompletionSource<SignInAnswer>();
        _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
        TaskCompletionSource there = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Keychain.Setting = async (stored, cancelled) =>
        {
            // The user answers this prompt, whatever they did with one before.
            _engine.Keychain.Problem = SecretStoreProblem.None;
            if (stored == isStored)
            {
                _engine.Keychain.Setting = null;
                there.SetResult();
                await on.Task.WaitAsync(hears ? cancelled : CancellationToken.None);
            }
        };
        await OpenAsync(question, connection);
        await there.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
        return on;
    }

    /// <summary>AC-11, AC-21: until the keychain has taken it, and at that very moment, Cancel counts. What was there before stays.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public async Task Cancel_while_the_keychain_takes_the_access_ends_it_and_what_was_there_stays(bool isStored, bool hears, bool replaces)
    {
        TaskCompletionSource on = await ReachKeychainAsync(isStored, hears, replaces);
        string? before = replaces ? "access-1" : null;
        int started = _engine.Servers.Done.Count;

        Task<ConnectionChange> cancels = _engine.Page.SignIn.CancelAsync(Notes, Token);
        if (!hears)
        {
            on.SetResult();
        }

        (await cancels.WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe([replaces ? "access-2" : "access-1"]);
        _engine.Servers.Done.Count.ShouldBe(started);
        for (int run = 0; run < 2; run++)
        {
            ConnectionSignInRow row = await _engine.RowAsync();
            (row.Attempt, row.Problem, row.State, row.IsOnlyUntilClosed).ShouldBe((null, null, replaces ? ConnectionSignInState.SignedIn : ConnectionSignInState.Needed, false));
            ((await _engine.SentAsync())?.Value.Reveal()).ShouldBe(before);
            (_engine.InKeychain()?.Contains("access-1", StringComparison.Ordinal)).ShouldBe(replaces ? true : null);
            (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
            await _engine.BeginAsync();
        }
    }

    /// <summary>The prompt to unlock was open, and closed with it: the keychain is locked still, and has nothing of this.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_with_the_keychains_prompt_open_leaves_no_trace(bool replaces)
    {
        await ReachKeychainAsync(isStored: false, hears: true, replaces);
        _engine.Keychain.Problem = SecretStoreProblem.Locked;

        (await _engine.Page.SignIn.CancelAsync(Notes, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty("there is nothing to delete");
        _engine.Keychain.Problem = SecretStoreProblem.None;
        await _engine.BeginAsync();
        (await _engine.RowAsync()).State.ShouldBe(replaces ? ConnectionSignInState.SignedIn : ConnectionSignInState.Needed);
        ((await _engine.SentAsync())?.Value.Reveal()).ShouldBe(replaces ? "access-1" : null);
    }

    /// <summary>The one before is overwritten and can't be put back, so the user would have none: then Cancel says that it came too late.</summary>
    [Fact]
    public async Task Cancel_that_would_leave_the_user_without_either_access_came_too_late()
    {
        TaskCompletionSource on = await ReachKeychainAsync(isStored: true, hears: false, replaces: true);
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Failed, false);

        Task<ConnectionChange> cancels = _engine.Page.SignIn.CancelAsync(Notes, Token);
        on.SetResult();

        ConnectionChange change = await cancels.WaitAsync(Engine.Testing.Patience.Limit, Token);
        (change.Outcome, change.Reason).ShouldBe((ConnectionChangeOutcome.NotAccepted, "The access was kept already, so you are signed in. Sign out to end that."));
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        ConnectionSignInRow row = await _engine.RowAsync();
        (row.State, row.Problem, row.IsOnlyUntilClosed).ShouldBe((ConnectionSignInState.SignedIn, null, false));
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-2");
        _engine.Servers.Done[^1].ShouldBe("start notes");
    }

    [Fact]
    public async Task Cancel_once_the_access_is_kept_says_that_it_came_too_late()
    {
        await _engine.AskedAsync();
        Task<ConnectionChange>? cancels = null;
        _engine.Servers.Starting = _ => cancels = _engine.Page.SignIn.CancelAsync(Notes, Token);

        (await _engine.SignInAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);

        (await cancels.ShouldNotBeNull()).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        _engine.InKeychain().ShouldNotBeNull();
    }

    /// <summary>Done once the access is there to stay, before the sign-in goes on. While the keychain takes it, whatever ends the sign-in has it taken back.</summary>
    private void OnceKept(Action does)
    {
        bool isDone = false;
        _engine.Kept.Changed += () =>
        {
            if (!isDone && _engine.Kept.All.Any(kept => kept is { HasEntry: true, Owed: false, Needed: false }))
            {
                isDone = true;
                does();
            }
        };
    }

    /// <summary>It was kept, and is deleted again as the file changed: then the user isn't signed in, and Cancel says no such thing.</summary>
    [Fact]
    public async Task Cancel_as_what_was_kept_is_deleted_again_ends_it()
    {
        await _engine.AskedAsync();
        Task<ConnectionChange>? cancels = null;
        _engine.Keychain.AfterDelete = () => cancels = _engine.Page.SignIn.CancelAsync(Notes, Token);
        OnceKept(() => _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp")).GetAwaiter().GetResult());

        await _engine.SignInAsync();

        (await cancels.ShouldNotBeNull()).ShouldBe(ConnectionChange.Done);
        _engine.InKeychain().ShouldBeNull();
    }

    /// <summary>Nobody can say which of the two the keychain has by now, so neither counts after this run.</summary>
    [Fact]
    public async Task After_a_Cancel_the_keychain_cant_answer_for_the_earlier_access_is_used_until_Saffron_closes()
    {
        await ReachKeychainAsync(isStored: true, hears: true, replaces: true);
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Failed, false);

        (await _engine.Page.SignIn.CancelAsync(Notes, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-1");
        (await _engine.RowAsync()).IsOnlyUntilClosed.ShouldBeTrue();
        await _engine.BeginAsync();
        (await _engine.SentAsync()).ShouldBeNull();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
    }

    /// <summary>The first one, and the keychain doesn't let it go: it is on the list, and used for nothing.</summary>
    [Fact]
    public async Task After_a_Cancel_what_the_keychain_doesnt_give_up_is_on_the_list()
    {
        TaskCompletionSource on = await ReachKeychainAsync(isStored: true, hears: false, replaces: false);
        _engine.Keychain.Problem = SecretStoreProblem.Locked;

        Task<ConnectionChange> cancels = _engine.Page.SignIn.CancelAsync(Notes, Token);
        on.SetResult();

        (await cancels.WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);
        _engine.Keychain.Problem = SecretStoreProblem.None;
        (await _engine.SentAsync()).ShouldBeNull();
        (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem().IsKept.ShouldBeTrue();
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);
        _engine.InKeychain().ShouldBeNull();
    }

    /// <summary>
    /// The user signed out of it, and the locked keychain has it still. Another sign-in that ends with the keychain locked leaves it there, so it stays on the list, and
    /// Sign out or Remove can delete it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_Cancel_what_the_user_signed_out_of_before_is_on_the_list_still(bool removes)
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);
        await ReachKeychainAsync(isStored: false, hears: true);
        _engine.Keychain.Problem = SecretStoreProblem.Locked;

        (await _engine.Page.SignIn.CancelAsync(Notes, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        await IsLeftUntilDeletedAsync(removes);
    }

    /// <summary>The keychain has the new one though it said that it failed, and is locked by the time it is to be deleted.</summary>
    [Fact]
    public async Task What_a_keychain_that_failed_has_and_wont_give_up_is_on_the_list()
    {
        await _engine.AskedAsync();
        _engine.Keychain.AnswerSet = _ =>
        {
            _engine.Keychain.AnswerSet = null;
            _engine.Keychain.Problem = SecretStoreProblem.Locked;
            return (SecretStoreProblem.Failed, true);
        };

        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotKept);

        _engine.Kept.All.ShouldHaveSingleItem().LastIssuer.ShouldBeNull("the user never was signed in to it");
        await IsLeftUntilDeletedAsync(removes: false);
    }

    private async Task IsLeftUntilDeletedAsync(bool removes)
    {
        for (int run = 0; run < 2; run++)
        {
            _engine.InKeychain().ShouldNotBeNull().ShouldContain("access-1");
            (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem().IsKept.ShouldBeTrue();
            (await _engine.SentAsync()).ShouldBeNull();
            await _engine.BeginAsync();
        }

        _engine.Keychain.Problem = SecretStoreProblem.None;
        ConnectionChange change = removes ? await _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), Notes, Token) : await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        change.IsDone.ShouldBeTrue();
        _engine.InKeychain().ShouldBeNull();
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
    }

    /// <summary>The earlier access was no good any more, so it isn't put to use again when nobody can say whether the keychain has it (AC-20).</summary>
    [Fact]
    public async Task After_a_Cancel_an_access_that_needed_another_sign_in_needs_it_still()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: false, SignInFixture.Asks, Token);
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
        await ReachKeychainAsync(isStored: true, hears: true);
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Failed, false);

        (await _engine.Page.SignIn.CancelAsync(Notes, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
        (await _engine.Kept.ReadAsync(await _engine.DefinitionAsync(), SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
    }

    /// <summary>What the user signed out of doesn't count as signed in: the row of the new one is written before the keychain is asked, and without it nothing is kept.</summary>
    [Fact]
    public async Task With_a_database_that_takes_nothing_what_the_user_signed_out_of_isnt_replaced()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        _engine.Keychain.Problem = SecretStoreProblem.None;
        _engine.Store.FailWrite = _ => true;

        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotSaved);

        _engine.InKeychain().ShouldNotBeNull().ShouldContain("access-1");
        (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem();
    }

    /// <summary>The keychain asks the user about one sign-in, for as long as they like. Meanwhile another connection's access is used for nothing once it is to go.</summary>
    [Theory]
    [InlineData("out", true, false)]
    [InlineData("out", true, true)]
    [InlineData("out", false, false)]
    [InlineData("removed", true, false)]
    [InlineData("removed", false, true)]
    [InlineData("address", true, false)]
    [InlineData("address", false, true)]
    public async Task Nothing_uses_an_access_that_is_to_go_while_the_keychain_asks_about_another(string what, bool isHere, bool hasRunOut)
    {
        ConnectionRef site = await _engine.AddProjectAsync();
        await _engine.AskedAsync(site);
        (await _engine.SignInAsync(site)).State.ShouldBe(ConnectionSignInState.SignedIn);
        await _engine.Kept.WorkedAsync(await _engine.DefinitionAsync(site), await _engine.SentAsync(site));
        await _engine.WriteProjectAsync(SignInFixture.FileOf("https://other.test/mcp"));
        IReadOnlyList<ConnectionDefinition> moved = (await _engine.ProjectFiles.ReadFileAsync(_engine.Project, Token)).Proposed.Connections;
        await _engine.WriteProjectAsync(SignInFixture.FileOf());
        if (!isHere)
        {
            await _engine.BeginAsync();
        }

        TaskCompletionSource on = await ReachKeychainAsync(isStored: false, hears: false, replaces: false);
        _engine.Time.Advance(hasRunOut ? TimeSpan.FromHours(2) : TimeSpan.Zero);
        ConnectionDefinition connection = await _engine.DefinitionAsync(site);

        Task<SecretStoreProblem> goes = what switch
        {
            "out" => _engine.Kept.SignOutAsync(site, Token),
            "removed" => _engine.Kept.AcceptedAsync(_engine.Project, []),
            _ => _engine.Kept.AcceptedAsync(_engine.Project, moved),
        };

        goes.IsCompleted.ShouldBeFalse("the keychain asks about the other one");
        (await _engine.Kept.ReadAsync(connection, SecretPrompt.Never, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        _engine.Kept.Here(connection).ShouldBeNull();
        (await _engine.RowAsync(site)).State.ShouldBe(ConnectionSignInState.Needed);
        _engine.Web.Steps.ShouldNotContain("renew");
        on.SetResult();
        (await goes.WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(SecretStoreProblem.None);
        _engine.InKeychain(site).ShouldBeNull();
        (await _engine.SentAsync(site)).ShouldBeNull();
    }

    /// <summary>Whoever pressed Sign out went before its turn came: nothing was deleted, so nothing is withheld.</summary>
    [Fact]
    public async Task A_Sign_out_that_is_given_up_before_its_turn_leaves_the_access_as_it_was()
    {
        ConnectionRef site = await _engine.AddProjectAsync();
        await _engine.AskedAsync(site);
        await _engine.SignInAsync(site);
        TaskCompletionSource on = await ReachKeychainAsync(isStored: false, hears: false, replaces: false);
        using CancellationTokenSource gone = new();
        Task<SecretStoreProblem> goes = _engine.Kept.SignOutAsync(site, gone.Token);
        (await _engine.SentAsync(site)).ShouldBeNull();
        ConnectionDefinition connection = await _engine.DefinitionAsync(site);
        bool isTold = false;
        _engine.Kept.Changed += () => isTold |= _engine.Kept.StandingOf(connection).IsUsable;

        await gone.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => goes);
        isTold.ShouldBeTrue("the page shows it again");
        (await _engine.SentAsync(site)).ShouldNotBeNull();
        (await _engine.RowAsync(site)).State.ShouldBe(ConnectionSignInState.SignedIn);
        on.SetResult();
        await EndedAsync();
    }

    /// <summary>Signs out of <paramref name="connection"/> on the page, which holds up every other change until the returned one is completed: the keychain asks the user.</summary>
    private async Task<(TaskCompletionSource GoOn, Task<ConnectionChange> Goes)> SignOutAskedAsync(ConnectionRef connection)
    {
        TaskCompletionSource there = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Keychain.AfterRead = () =>
        {
            _engine.Keychain.AfterRead = null;
            there.SetResult();
            return on.Task;
        };
        Task<ConnectionChange> goes = _engine.Page.SignIn.SignOutAsync(connection, Token);
        await there.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
        return (on, goes);
    }

    /// <summary>Two are signed in to, of which the user's own is in use already.</summary>
    private async Task<ConnectionRef> TwoAsync()
    {
        ConnectionRef site = await _engine.AddProjectAsync();
        await _engine.AskedAsync(site);
        await _engine.SignInAsync(site);
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.BeginAsync();
        (await _engine.SentAsync()).ShouldNotBeNull();
        return site;
    }

    /// <summary>The page makes one change at a time, and another Sign out can wait for the user. This one counts from the press on all the same, without a gap until it is done.</summary>
    [Fact]
    public async Task Nothing_uses_an_access_from_the_press_on_Sign_out_on_though_another_Sign_out_is_asked_about()
    {
        ConnectionRef site = await TwoAsync();
        ConnectionDefinition notes = await _engine.DefinitionAsync();
        (TaskCompletionSource on, Task<ConnectionChange> first) = await SignOutAskedAsync(site);

        Task<ConnectionChange> goes = _engine.Page.SignIn.SignOutAsync(Notes, Token);

        bool isUsable = _engine.Kept.StandingOf(notes).IsUsable;
        _engine.Kept.Changed += () => isUsable |= _engine.Kept.StandingOf(notes).IsUsable;
        ConnectionTokenRead read = await _engine.Kept.ReadAsync(notes, SecretPrompt.Never, Token);
        ConnectionSignInState state = (await _engine.RowAsync()).State;
        goes.IsCompleted.ShouldBeFalse();
        on.SetResult();
        (await first).ShouldBe(ConnectionChange.Done);
        (await goes).ShouldBe(ConnectionChange.Done);
        read.ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        state.ShouldBe(ConnectionSignInState.Needed);
        isUsable.ShouldBeFalse();
        _engine.InKeychain().ShouldBeNull();
    }

    /// <summary>
    /// The user presses Sign out while something else is being done to the same connection. From then on nothing uses its access, whatever the other makes of it; it is
    /// deleted, and a later sign-in counts.
    /// </summary>
    [Theory]
    [InlineData("address", ConnectionChangeOutcome.Done)]
    [InlineData("address, being deleted", ConnectionChangeOutcome.Gone)]
    [InlineData("removed", ConnectionChangeOutcome.Gone)]
    [InlineData("before it is stored", ConnectionChangeOutcome.Done)]
    [InlineData("as it is stored", ConnectionChangeOutcome.Done)]
    [InlineData("once it is kept", ConnectionChangeOutcome.Done)]
    public async Task Sign_out_counts_from_the_press_on_while_the_same_connection_is_being_changed(string during, ConnectionChangeOutcome outcome)
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        ConnectionDefinition before = await _engine.DefinitionAsync();
        string version = await _engine.VersionAsync();
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ConnectionChange>? change = null;
        bool isUsable = false;
        Task<ConnectionChange>? goes = null;
        if (during == "address")
        {
            // Once the file has the new address, and before the access to the old one is looked at.
            _engine.Servers.Changed += PressOnce;
            change = _engine.Page.Settings.SetAddressAsync(version, Notes, "https://other.test/mcp", Token);
            (await change).IsDone.ShouldBeTrue();
        }
        else if (during is "address, being deleted" or "removed")
        {
            TaskCompletionSource there = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _engine.Store.HoldWrite = _ =>
            {
                there.TrySetResult();
                return on.Task;
            };
            change = during != "removed" ? _engine.Page.Settings.SetAddressAsync(version, Notes, "https://other.test/mcp", Token) : _engine.Page.Settings.RemoveAsync(version, Notes, Token);
            await there.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
            Press();
        }
        else if (during == "once it is kept")
        {
            TaskCompletionSource pressed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _engine.Servers.Starting = _ =>
            {
                _engine.Servers.Starting = null;
                Press();
                pressed.SetResult();
            };
            await OpenAsync(await AnsweredAsync());
            await pressed.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
        }
        else
        {
            on = await ReachKeychainAsync(isStored: during == "as it is stored", hears: false);
            Press();
        }

        ConnectionTokenRead read = await _engine.Kept.ReadAsync(before, SecretPrompt.Never, Token);
        on.TrySetResult();
        (await goes.ShouldNotBeNull().WaitAsync(Engine.Testing.Patience.Limit, Token)).Outcome.ShouldBe(outcome);
        if (change is not null)
        {
            (await change).IsDone.ShouldBeTrue();
        }

        read.Token.ShouldBeNull();
        isUsable.ShouldBeFalse();
        await _engine.Kept.SettledAsync();
        _engine.InKeychain().ShouldBeNull();
        _engine.Kept.All.ShouldNotContain(kept => kept.HasEntry || kept.Owed);
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
        await _engine.WriteAsync(SignInFixture.FileOf());
        await _engine.AskedAsync();
        (await _engine.SignInAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
        (await _engine.SentAsync()).ShouldNotBeNull("no mark is left");

        void PressOnce()
        {
            _engine.Servers.Changed -= PressOnce;
            Press();
        }

        void Press()
        {
            goes = _engine.Page.SignIn.SignOutAsync(Notes, Token);
            isUsable = _engine.Kept.StandingOf(before).IsUsable;
            _engine.Kept.Changed += () => isUsable |= !goes.IsCompleted && _engine.Kept.StandingOf(before).IsUsable;
        }

        async Task<ConnectionSignInQuestion> AnsweredAsync()
        {
            ConnectionSignInQuestion question = await _engine.QuestionAsync();
            _engine.Web.Answer = new TaskCompletionSource<SignInAnswer>();
            _engine.Web.Answer.SetResult(new SignInAnswer(Code, null));
            return question;
        }
    }

    /// <summary>Whoever listens fails as they are told: the Sign out didn't happen, so nothing is withheld for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Sign_out_that_fails_as_it_begins_withholds_nothing(bool isOnThePage)
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        _engine.Kept.Changed += Fail;

        await Should.ThrowAsync<TimeZoneNotFoundException>(async () => await (isOnThePage ? _engine.Page.SignIn.SignOutAsync(Notes, Token) : (Task)_engine.Kept.SignOutAsync(Notes, Token)));

        _engine.Kept.Changed -= Fail;
        (await _engine.SentAsync()).ShouldNotBeNull();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);

        static void Fail() => throw new TimeZoneNotFoundException("No other code throws this.");
    }

    /// <summary>For a connection that is gone too, the deletion's turn ends the mark, and not the end of the Sign out: what is signed in to in between counts.</summary>
    [Fact]
    public async Task Signing_out_of_a_connection_that_is_gone_withholds_nothing_that_comes_after_the_deletion()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        ConnectionDefinition notes = await _engine.DefinitionAsync();
        SignInEntry another = SignInEntry.Read(new SecretText(_engine.InKeychain()!)).ShouldNotBeNull();
        _engine.Servers.Stand(new ConnectionServerStatus(notes, ConnectionServerStage.Running, 0));
        await _engine.WriteAsync("connections:\n  other:\n    url: https://other.test/mcp\n");
        bool? isUsable = null;
        _engine.Servers.Changed += () =>
        {
            // The server is ended after the deletion, and before the Sign out is over.
            if (isUsable is null)
            {
                _engine.Kept.All.ShouldBeEmpty();
                _engine.Kept.KeepAsync(Notes, another, null, () => true, Token).GetAwaiter().GetResult().ShouldBe(SecretStoreProblem.None);
                isUsable = _engine.Kept.StandingOf(notes).IsUsable;
            }
        };

        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);

        isUsable.ShouldBe(true);
    }

    [Fact]
    public async Task A_Sign_out_on_the_page_that_is_given_up_before_its_turn_leaves_the_access_as_it_was()
    {
        ConnectionRef site = await TwoAsync();
        (TaskCompletionSource on, Task<ConnectionChange> first) = await SignOutAskedAsync(site);
        using CancellationTokenSource gone = new();
        Task<ConnectionChange> goes = _engine.Page.SignIn.SignOutAsync(Notes, gone.Token);
        ConnectionToken? meanwhile = await _engine.SentAsync();

        await gone.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => goes);
        ConnectionToken? after = await _engine.SentAsync();
        on.SetResult();
        await first;
        meanwhile.ShouldBeNull();
        after.ShouldNotBeNull();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
    }

    /// <summary>It is withheld until its turn, and from there the row says how it stands: a sign-in that comes next isn't withheld with it.</summary>
    [Fact]
    public async Task Once_it_is_signed_out_of_nothing_says_that_it_is_still_to_go()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        ConnectionDefinition notes = await _engine.DefinitionAsync();
        List<bool> isToGo = [];
        _engine.Kept.Changed += () =>
        {
            if (_engine.Kept.All.Single() is { HasEntry: false, Owed: false })
            {
                isToGo.Add(_engine.Kept.StandingOf(notes).Kept!.Owed);
            }
        };

        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);

        isToGo.ShouldNotBeEmpty();
        isToGo.ShouldAllBe(each => !each);
    }

    /// <summary>
    /// The user signed out, which the keychain refused, and cancelled a sign-in at another service for more just as the keychain took it. What it has by now is no access
    /// they have, so all that is asked for next is new to them, and a project's tools on Allow ask once more (AC-22, AC-27).
    /// </summary>
    [Theory]
    [InlineData("https://another.example/", "notes.read notes.write")]
    [InlineData("https://accounts.example.org/", "notes.read notes.write")]
    [InlineData("https://accounts.example.org/", "")]
    public async Task What_the_keychain_didnt_give_up_counts_as_nothing_the_user_allowed(string second, string scopes)
    {
        string[] asked = scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ConnectionRef theirs = await _engine.AddProjectAsync();
        _engine.Servers.Stand(new ConnectionServerStatus(await _engine.DefinitionAsync(theirs), ConnectionServerStage.Running, 0)
        {
            Listed = new ConnectionOffer(theirs, [FakeTool(theirs)], null),
        });
        _engine.Web.Scopes = asked.Length == 0 ? [] : ["notes.read"];
        await _engine.AskedAsync(theirs);
        await _engine.SignInAsync(theirs);
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        (await _engine.Page.SignIn.SignOutAsync(theirs, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);
        _engine.Keychain.Problem = SecretStoreProblem.None;
        string first = _engine.Web.Issuer;
        _engine.Web.Issuer = second;
        _engine.Web.Scopes = asked;
        await ReachKeychainAsync(isStored: true, hears: true, theirs);
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        (await _engine.Page.SignIn.CancelAsync(theirs, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);
        _engine.Keychain.Problem = SecretStoreProblem.None;
        _engine.InKeychain(theirs).ShouldNotBeNull().ShouldContain("access-2");
        _engine.Kept.All.ShouldHaveSingleItem().Issuer.ShouldBe(first, "the user never was signed in to the other");
        string version = (await _engine.StateAsync()).Groups.Single(group => group.ProjectId == _engine.Project).Version;
        (await _engine.Page.Settings.SetToolAsync(version, theirs, "read", ConnectionSwitch.Allow, "definition", Token)).ShouldBe(ConnectionChange.Done);
        ConnectionDefinition now = await _engine.DefinitionAsync(theirs);
        (await IsKnownAsync(now)).ShouldBeTrue();
        _engine.Web.Issuer = first;

        ConnectionSignInQuestion question = await _engine.QuestionAsync(theirs);

        question.Scopes.Select(scope => (scope.Shown, scope.IsNew)).ShouldBe(asked.Select(scope => (scope, true)));
        await OpenAsync(question, theirs);
        (await EndedAsync(theirs)).State.ShouldBe(ConnectionSignInState.SignedIn);
        (await IsKnownAsync(now)).ShouldBeFalse();
    }

    /// <summary>The keychain has the access to another service than the row names, so what that one allowed isn't what the user had: at either service all is new.</summary>
    [Theory]
    [InlineData("https://another.example/")]
    [InlineData("https://accounts.example.org/")]
    public async Task What_a_keychain_that_failed_has_of_another_service_counts_as_nothing_the_user_allowed(string next)
    {
        _engine.Web.Scopes = ["notes.read"];
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        _engine.Web.Issuer = "https://another.example/";
        _engine.Keychain.AnswerSet = _ =>
        {
            _engine.Keychain.AnswerSet = null;
            _engine.Keychain.Problem = SecretStoreProblem.Locked;
            return (SecretStoreProblem.Failed, true);
        };
        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotKept);
        _engine.Keychain.Problem = SecretStoreProblem.None;
        await _engine.BeginAsync();
        _engine.InKeychain().ShouldNotBeNull().ShouldContain("another.example");
        _engine.Web.Issuer = next;

        (await _engine.QuestionAsync()).Scopes.Select(scope => (scope.Shown, scope.IsNew)).ShouldBe([("notes.read", true)]);
    }

    /// <summary>It only said that it failed, and then that it is locked: it can have the new one, so neither counts after this run.</summary>
    [Fact]
    public async Task What_a_keychain_that_failed_may_have_in_place_of_the_earlier_one_isnt_used_at_the_next_start()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        _engine.Keychain.AnswerSet = _ =>
        {
            _engine.Keychain.AnswerSet = null;
            _engine.Keychain.Problem = SecretStoreProblem.Locked;
            return (SecretStoreProblem.Failed, true);
        };

        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotKept);

        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-1");
        (await _engine.RowAsync()).IsOnlyUntilClosed.ShouldBeTrue();
        _engine.Keychain.Problem = SecretStoreProblem.None;
        await _engine.BeginAsync();
        (await _engine.SentAsync()).ShouldBeNull();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
    }

    /// <summary>What was there before wasn't an access any more, as someone deleted it in the keychain, or one the user had signed out of.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_Cancel_with_nothing_to_put_back_nothing_is_kept(bool wasSignedOut)
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        if (wasSignedOut)
        {
            _engine.Keychain.Problem = SecretStoreProblem.Locked;
            await _engine.Page.SignIn.SignOutAsync(Notes, Token);
            _engine.Keychain.Problem = SecretStoreProblem.None;
        }
        else
        {
            await _engine.Keychain.DeleteAsync(SignIns.KeyOf(Notes), SecretPrompt.Never, Token);
            await _engine.BeginAsync();
            await _engine.SentAsync();
        }

        await ReachKeychainAsync(isStored: true, hears: true, replaces: false);

        (await _engine.Page.SignIn.CancelAsync(Notes, Token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionChange.Done);

        _engine.InKeychain().ShouldBeNull();
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
        (await _engine.SentAsync()).ShouldBeNull();
        (await _engine.RowAsync()).CanStart.ShouldBeTrue();
    }

    /// <summary>The user closed the first prompt, so nobody has seen the earlier access; it isn't deleted unseen, nor taken for no good.</summary>
    [Theory]
    [InlineData(false, true, false, "access-1")]
    [InlineData(false, true, true, "access-1")]
    [InlineData(true, false, false, "access-2")]
    [InlineData(true, true, false, null)]
    public async Task A_Cancel_leaves_an_earlier_access_that_could_not_be_read(bool isStored, bool hears, bool locksAgain, string? sent)
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.BeginAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        TaskCompletionSource on = await ReachKeychainAsync(isStored, hears);
        _engine.Keychain.Problem = locksAgain ? SecretStoreProblem.Locked : SecretStoreProblem.None;

        Task<ConnectionChange> cancels = _engine.Page.SignIn.CancelAsync(Notes, Token);
        if (!hears)
        {
            on.SetResult();
        }

        ConnectionChange change = await cancels.WaitAsync(Engine.Testing.Patience.Limit, Token);
        change.Outcome.ShouldBe(sent == "access-2" ? ConnectionChangeOutcome.NotAccepted : ConnectionChangeOutcome.Done, "with the new one there and the old one gone, the user would have neither");
        _engine.Keychain.Problem = SecretStoreProblem.None;
        ((await _engine.SentAsync())?.Value.Reveal()).ShouldBe(sent);
        (await _engine.RowAsync()).State.ShouldBe(sent is null ? ConnectionSignInState.Again : ConnectionSignInState.SignedIn, "nobody can say of the last one what the keychain had, so the new one is deleted");
        await _engine.BeginAsync();
        ((await _engine.SentAsync())?.Value.Reveal()).ShouldBe(sent);
    }

    /// <summary>A keychain that hears of nothing, and never answers.</summary>
    [Fact]
    public async Task Quitting_waits_for_the_keychain_no_longer_than_for_the_rest()
    {
        TaskCompletionSource on = await ReachKeychainAsync(isStored: false, hears: false, replaces: false);

        Task ends = _engine.Page.EndSignInAsync();
        ends.IsCompleted.ShouldBeFalse();
        _engine.Time.Advance(ConnectionLimits.Quit);

        await ends.WaitAsync(Engine.Testing.Patience.Limit, Token);
        on.SetResult();
        await EndedAsync();
        _engine.InKeychain().ShouldBeNull();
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

    /// <summary>AC-21: there is one that is kept, and another under way. Neither is left.</summary>
    [Theory]
    [InlineData("find")]
    [InlineData("exchange")]
    public async Task Signing_out_ends_the_sign_in_under_way_too(string step)
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        await ReachAsync(step, Notes);

        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);

        ConnectionSignInRow row = await _engine.RowAsync();
        (row.Attempt, row.State).ShouldBe((null, ConnectionSignInState.Needed));
        _engine.InKeychain().ShouldBeNull();
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
    }

    /// <summary>However it ends, the connections file is no longer watched for it. Each watch has a timer, by which it can be counted.</summary>
    [Theory]
    [InlineData("done")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    [InlineData("refused")]
    public async Task Nothing_watches_the_file_for_a_sign_in_that_is_over(string how)
    {
        await _engine.AskedAsync();
        int before = _engine.Time.ArmedTimers;
        if (how == "failed")
        {
            _engine.Web.At = _ => throw new SignInException(SignInCodes.NotReached);
            await _engine.Page.SignIn.StartAsync(Notes, Token);
            await EndedAsync();
        }
        else if (how == "done")
        {
            await _engine.SignInAsync();
        }
        else
        {
            await _engine.QuestionAsync();
            int during = _engine.Time.ArmedTimers;
            during.ShouldBeGreaterThan(before);
            if (how == "refused")
            {
                (await _engine.Page.SignIn.StartAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.SignInRunning);
                _engine.Time.ArmedTimers.ShouldBe(during, "the second one never began");
            }

            await _engine.Page.SignIn.CancelAsync(Notes, Token);
        }

        _engine.Time.ArmedTimers.ShouldBe(before);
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
        _engine.Keychain.Labels.ShouldBeEmpty("the keychain was never given it");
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

    [Fact]
    public async Task Why_one_ended_is_forgotten_with_its_connection()
    {
        await _engine.AskedAsync();
        await _engine.QuestionAsync();
        await _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp"));
        (await EndedAsync()).ProblemCode.ShouldBe(SignInCodes.Changed);

        (await _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), Notes, Token)).IsDone.ShouldBeTrue();
        (await _engine.Page.Settings.AddWebAsync(await _engine.VersionAsync(), "notes", SignInFixture.Address, [], Token)).IsDone.ShouldBeTrue();

        (await _engine.RowAsync()).Problem.ShouldBeNull();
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
        if (isKept)
        {
            OnceKept(Break);
        }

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

    /// <summary>A keychain that only says that it failed may have it all the same: then it is deleted, or what was there is put back.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_keychain_has_though_it_failed_is_taken_back(bool replaces)
    {
        await _engine.AskedAsync();
        if (replaces)
        {
            await _engine.SignInAsync();
            await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync(), isForbidden: true, SignInFixture.Asks with { WantsMore = true }, Token);
        }

        _engine.Keychain.AnswerSet = _ =>
        {
            _engine.Keychain.AnswerSet = null;
            return (SecretStoreProblem.Failed, true);
        };

        (await _engine.SignInAsync()).ProblemCode.ShouldBe(SignInCodes.NotKept);

        (_engine.InKeychain()?.Contains("access-1", StringComparison.Ordinal)).ShouldBe(replaces ? true : null);
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
        await _engine.BeginAsync();
        ((await _engine.SentAsync())?.Value.Reveal()).ShouldBe(replaces ? "access-1" : null);
        (await _engine.RowAsync()).State.ShouldBe(replaces ? ConnectionSignInState.SignedIn : ConnectionSignInState.Needed);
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

    /// <summary>AC-10: one host or port that isn't the others' is enough, and the page the browser is sent to is named when it is that one.</summary>
    [Theory]
    [InlineData("https://notes.test/", "https://notes.test/authorize", false, null)]
    [InlineData("https://notes.test/", "https://login.example/authorize", true, "login.example")]
    [InlineData("https://accounts.example.org/", "https://accounts.example.org/authorize", true, null)]
    [InlineData("https://accounts.example.org/", "https://login.example:8443/authorize", true, "login.example:8443")]
    [InlineData("https://notes.test/", "https://notes.test:8443/authorize", true, "notes.test:8443")]
    [InlineData("https://notes.test:8443/", "https://notes.test:8443/authorize", true, null)]
    [InlineData("https://notes.test:8443/", "https://notes.test/authorize", true, "notes.test")]
    [InlineData("https://notes.test:443/", "https://notes.test/authorize", false, null)]
    public async Task The_question_names_the_page_when_it_is_elsewhere_and_marks_any_host_or_port_that_differs(string issuer, string page, bool differs, string? named)
    {
        await _engine.AskedAsync();
        _engine.Web.Issuer = issuer;
        _engine.Web.Finds = found => found with { Service = found.Service with { Page = SignInRules.ReadAddress(page)! } };

        ConnectionSignInQuestion question = await _engine.QuestionAsync();

        (question.HostsDiffer, question.Page).ShouldBe((differs, named is null ? null : new ConnectionSite(named)));
    }

    /// <summary>AC-5: an access to a whole site is said to be one, by its own address.</summary>
    [Fact]
    public async Task The_question_says_when_the_access_is_for_more_than_the_connections_address()
    {
        await _engine.AskedAsync();
        (await _engine.QuestionAsync()).ForAllOf.ShouldBeNull();
        await _engine.Page.SignIn.CancelAsync(Notes, Token);
        _engine.Web.Finds = found => found with { IsForMore = true, Resource = "https://notes.test/" };

        (await _engine.QuestionAsync()).ForAllOf.ShouldBe("https://notes.test/");
    }

    /// <summary>AC-27: everybody who has the connection has the access: the user's agents, and those of their projects.</summary>
    [Fact]
    public async Task The_question_counts_the_agents_of_the_user_and_of_projects()
    {
        await _engine.AddProjectAsync("connections:\n  other:\n    url: https://other.test/mcp\n");
        await _engine.WriteAsync(SignInFixture.FileOf(more: "    agents: [assistant]\n"));
        ConnectionAgentRef reviewer = new(ConnectionAgentRoot.Project, "reviewer") { ProjectId = _engine.Project };
        (await _engine.Page.Settings.SetAgentAsync(await _engine.VersionAsync(), Notes, reviewer, given: true, Token)).ShouldBe(ConnectionChange.Done);
        await _engine.AskedAsync();

        (await _engine.QuestionAsync()).Agents.ShouldBe(2);
    }

    [Fact]
    public async Task Another_service_than_the_last_is_named_also_after_signing_out()
    {
        await _engine.AskedAsync();
        await _engine.SignInAsync();
        await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        _engine.Web.Issuer = "https://evil.example/";

        ConnectionSignInQuestion question = await _engine.QuestionAsync();
        (question.LastService, question.LastServiceAddress, question.ServiceAddress).ShouldBe((new ConnectionSite("accounts.example.org"), "https://accounts.example.org/", "https://evil.example/"));
    }

    /// <summary>Many services can be at one host, each with a path or a port of its own: then the addresses tell which. One address written in two ways is one service.</summary>
    [Theory]
    [InlineData("https://accounts.example.org/birch", "https://accounts.example.org/orchard", "accounts.example.org", "https://accounts.example.org/birch", "https://accounts.example.org/orchard")]
    [InlineData("https://accounts.example.org:8443/", "https://accounts.example.org/", "accounts.example.org:8443", "https://accounts.example.org:8443/", "https://accounts.example.org/")]
    [InlineData("https://accounts.example.org/b", "https://accounts.example.org/\u0431", "accounts.example.org", "https://accounts.example.org/b", "https://accounts.example.org/%D0%B1")]
    [InlineData("https://accounts.example.org", "https://accounts.example.org/", null, null, "https://accounts.example.org/")]
    public async Task Another_service_at_the_same_host_is_told_by_its_address(string before, string now, string? last, string? lastAddress, string address)
    {
        await _engine.AskedAsync();
        _engine.Web.Finds = found => found with { Service = found.Service with { Issuer = before } };
        await _engine.SignInAsync();
        await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        _engine.Web.Finds = found => found with { Service = found.Service with { Issuer = now } };

        ConnectionSignInQuestion question = await _engine.QuestionAsync();

        (question.LastService, question.LastServiceAddress, question.ServiceAddress).ShouldBe((last is null ? null : new ConnectionSite(last), lastAddress, address));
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
