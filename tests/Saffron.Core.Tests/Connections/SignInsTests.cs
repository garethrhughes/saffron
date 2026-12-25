using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0043, AC-16 to AC-22: what was signed in to, as it is sent, renewed, refused and deleted.</summary>
public sealed class SignInsTests : IAsyncLifetime
{
    private SignInFixture _engine = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ConnectionRef Notes => SignInFixture.Notes;

    public async ValueTask InitializeAsync() => _engine = await SignInFixture.OpenAsync();

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    private async Task SignedInAsync(ConnectionRef? connection = null)
    {
        await _engine.AskedAsync(connection);
        (await _engine.SignInAsync(connection)).State.ShouldBe(ConnectionSignInState.SignedIn);
    }

    /// <summary>Signed in, and the server took the access once.</summary>
    private async Task<ConnectionToken> ProvenAsync(ConnectionRef? connection = null)
    {
        await SignedInAsync(connection);
        ConnectionToken token = (await _engine.SentAsync(connection)).ShouldNotBeNull();
        await _engine.Kept.WorkedAsync(await _engine.DefinitionAsync(connection), token);
        return token;
    }

    /// <summary>For a definition that was read before.</summary>
    private async Task<string> RefusedByAsync(ConnectionToken token)
    {
        _engine.AgentsWrite = false;
        ConnectionDefinition before = await _engine.DefinitionAsync();
        _engine.AgentsWrite = true;
        return await _engine.Kept.RefusedAsync(before, token, isForbidden: false, SignInFixture.Asks, Token);
    }

    private async Task<string> RefusedAsync(ConnectionToken? token, ConnectionRef? connection = null, bool isForbidden = false, SignInChallenge? challenge = null, CancellationToken? stop = null) =>
        await _engine.Kept.RefusedAsync(await _engine.DefinitionAsync(connection), token, isForbidden, challenge ?? SignInFixture.Asks, stop ?? Token);

    /// <summary>The next <paramref name="step"/> waits for the returned one to be completed, and says when it is there.</summary>
    private (TaskCompletionSource There, TaskCompletionSource GoOn) Hold(string step)
    {
        TaskCompletionSource there = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Web.At = each =>
        {
            if (each != step)
            {
                return Task.CompletedTask;
            }

            there.TrySetResult();
            return on.Task;
        };
        return (there, on);
    }

    [Fact]
    public async Task What_was_signed_in_to_is_sent_and_is_there_at_the_next_start()
    {
        await SignedInAsync();
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-1");

        await _engine.BeginAsync();

        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
        _engine.Kept.Here(await _engine.DefinitionAsync()).ShouldBeNull("the keychain wasn't asked yet");
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-1");
        _engine.Keychain.Reads.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task With_no_sign_in_a_server_that_asked_for_one_is_not_contacted_in_a_turn_and_is_for_the_users_press()
    {
        ConnectionDefinition notes = await _engine.DefinitionAsync();
        (await _engine.Kept.ReadAsync(notes, SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, null));

        await _engine.AskedAsync();
        await _engine.BeginAsync();

        (await _engine.Kept.ReadAsync(notes, SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        (await _engine.Kept.ReadAsync(notes, SecretPrompt.Allowed, Token)).ShouldBe(new ConnectionTokenRead(null, null));

        await _engine.Kept.WorkedAsync(notes, null);
        (await _engine.Kept.ReadAsync(notes, SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, null));
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.NotAskedFor);
    }

    [Fact]
    public async Task A_locked_keychain_is_no_reason_to_sign_in_again()
    {
        await SignedInAsync();
        await _engine.BeginAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;

        (await _engine.Kept.ReadAsync(await _engine.DefinitionAsync(), SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.AccessNotRead));

        _engine.Keychain.Problem = SecretStoreProblem.None;
        (await _engine.SentAsync()).ShouldNotBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("notes.test")]
    [InlineData("accounts.example.org")]
    public async Task An_entry_that_is_gone_or_for_another_place_is_sent_nowhere(string? changed)
    {
        await SignedInAsync();
        if (changed is null)
        {
            await _engine.Keychain.DeleteAsync(SignIns.KeyOf(Notes), SecretPrompt.Never, Token);
        }
        else
        {
            _engine.Keychain.Put(SignIns.KeyOf(Notes), _engine.InKeychain()!.Replace(changed, "other.test", StringComparison.Ordinal));
        }

        await _engine.BeginAsync();

        (await _engine.Kept.ReadAsync(await _engine.DefinitionAsync(), SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
    }

    [Fact]
    public async Task One_that_ran_out_is_renewed_before_it_is_sent_and_kept_before_it_is_used()
    {
        await ProvenAsync();
        _engine.Time.Advance(TimeSpan.FromHours(2));
        string? kept = null;
        _engine.Keychain.AfterSet = () => kept = _engine.Kept.Here(_engine.DefinitionAsync().GetAwaiter().GetResult())?.Value.Reveal();

        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-2");

        kept.ShouldBeNull("it was in use before the keychain had it");
        _engine.InKeychain().ShouldNotBeNull().ShouldContain("refresh-2");
    }

    [Fact]
    public async Task An_answer_without_a_refresh_token_keeps_the_old_one()
    {
        ConnectionToken token = await ProvenAsync();
        _engine.Web.Gives = tokens => tokens with { Refresh = null };

        (await RefusedAsync(token)).ShouldBe(ConnectionCodes.AccessRenewed);

        _engine.InKeychain().ShouldNotBeNull().ShouldContain("access-2");
        _engine.InKeychain().ShouldNotBeNull().ShouldContain("refresh-1");
    }

    [Fact]
    public async Task However_many_are_refused_with_one_access_it_is_renewed_once()
    {
        ConnectionToken token = await ProvenAsync();
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");

        Task<string>[] refused = [RefusedAsync(token), RefusedAsync(token), RefusedAsync(token)];
        await there.Task.WaitAsync(Token);
        on.SetResult();

        (await Task.WhenAll(refused)).ShouldAllBe(code => code == ConnectionCodes.AccessRenewed);
        (await RefusedAsync(token)).ShouldBe(ConnectionCodes.AccessRenewed, "it was sent before the renewal");
        _engine.Web.Steps.Count(step => step == "renew").ShouldBe(1);
    }

    /// <summary>The new access is there a moment before the renewal is over: a request that comes in between is given it, and renews nothing.</summary>
    [Fact]
    public async Task A_request_that_comes_as_a_renewal_ends_doesnt_begin_another()
    {
        ConnectionToken token = await ProvenAsync();
        ConnectionDefinition connection = await _engine.DefinitionAsync();
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);
        TaskCompletionSource writes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Store.HoldWrite = _ =>
        {
            writes.TrySetResult();
            return written.Task;
        };
        Task<string> refused = RefusedAsync(token);
        await writes.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);

        // Nothing on its way has to wait for anything but the renewal, so it is there, or waits for that, when the call is back.
        Task<ConnectionTokenRead> asks = _engine.Kept.ReadAsync(connection, SecretPrompt.Never, Token);
        written.SetResult();

        (await refused).ShouldBe(ConnectionCodes.AccessRenewed);
        (await asks).Token.ShouldNotBeNull().Value.Reveal().ShouldBe("access-2");
        _engine.Web.Steps.Count(step => step == "renew").ShouldBe(1);
    }

    /// <summary>A server that refuses every access: one renewal, and then nothing until the user signs in.</summary>
    [Fact]
    public async Task An_access_that_is_refused_before_it_ever_worked_isnt_renewed()
    {
        (await RefusedAsync(await ProvenAsync())).ShouldBe(ConnectionCodes.AccessRenewed);

        (await RefusedAsync(await _engine.SentAsync())).ShouldBe(ConnectionCodes.MustSignIn);

        (await _engine.Kept.ReadAsync(await _engine.DefinitionAsync(), SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
        _engine.Web.Steps.Count(step => step == "renew").ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refusal_of_an_access_that_was_replaced_since_says_nothing_of_the_new_one(bool isProven)
    {
        await SignedInAsync();
        ConnectionToken never = (await _engine.SentAsync()).ShouldNotBeNull();
        await RefusedAsync(isProven ? never : null, isForbidden: true, challenge: SignInFixture.Asks with { WantsMore = true });
        await _engine.SignInAsync();

        (await RefusedAsync(never)).ShouldBe(ConnectionCodes.AccessRenewed);

        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
    }

    [Fact]
    public async Task An_agent_that_could_write_the_users_file_gets_no_renewal()
    {
        ConnectionToken token = await ProvenAsync();

        (await RefusedByAsync(token)).ShouldBe(ConnectionCodes.AccessNotRenewed);

        _engine.Web.Steps.ShouldNotContain("renew");
    }

    [Theory]
    [InlineData(true, ConnectionCodes.MustSignIn, ConnectionSignInState.Again)]
    [InlineData(false, ConnectionCodes.AccessNotRenewed, ConnectionSignInState.SignedIn)]
    public async Task What_the_service_refuses_is_over_and_what_only_failed_is_tried_again(bool isLasting, string code, ConnectionSignInState state)
    {
        ConnectionToken token = await ProvenAsync();
        _engine.Web.At = step => step == "renew" ? throw new SignInException(SignInCodes.NotGiven, isLasting) : Task.CompletedTask;

        (await RefusedAsync(token)).ShouldBe(code);

        (await _engine.RowAsync()).State.ShouldBe(state);
        _engine.InKeychain().ShouldNotBeNull();
    }

    [Fact]
    public async Task Stop_in_a_thread_ends_the_wait_and_not_the_renewal()
    {
        ConnectionToken token = await ProvenAsync();
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
        using CancellationTokenSource stop = new();
        Task<string> refused = RefusedAsync(token, stop: stop.Token);
        await there.Task.WaitAsync(Token);

        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => refused);
        on.SetResult();
        await _engine.Kept.SettledAsync();

        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-2");
    }

    [Fact]
    public async Task A_renewal_has_a_limit_of_its_own()
    {
        ConnectionToken token = await ProvenAsync();
        (TaskCompletionSource there, _) = Hold("renew");
        Task<string> refused = RefusedAsync(token);
        await there.Task.WaitAsync(Token);

        _engine.Time.Advance(ConnectionLimits.SignInAnswer);

        (await refused).ShouldBe(ConnectionCodes.AccessNotRenewed);
    }

    [Theory]
    [InlineData("out")]
    [InlineData("removed")]
    [InlineData("address")]
    public async Task What_a_renewal_brings_is_dropped_when_what_it_was_for_is_gone(string what)
    {
        ConnectionToken token = await ProvenAsync();
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
        Task<string> refused = RefusedAsync(token);
        await there.Task.WaitAsync(Token);

        ConnectionChange change = what switch
        {
            "out" => await _engine.Page.SignIn.SignOutAsync(Notes, Token),
            "removed" => await _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), Notes, Token),
            _ => await _engine.Page.Settings.SetAddressAsync(await _engine.VersionAsync(), Notes, "https://other.test/mcp", Token),
        };
        change.IsDone.ShouldBeTrue();
        on.SetResult();

        (await refused).ShouldNotBe(ConnectionCodes.AccessRenewed);
        await _engine.Kept.SettledAsync();
        _engine.InKeychain().ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1", "access-2"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_projects_file_that_changes_during_a_renewal_withholds_the_access_and_drops_what_came()
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        ConnectionDefinition accepted = await _engine.DefinitionAsync(theirs);
        ConnectionToken token = await ProvenAsync(theirs);
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
        Task<string> refused = RefusedAsync(token, theirs);
        await there.Task.WaitAsync(Token);

        await _engine.WriteProjectAsync(SignInFixture.FileOf("https://other.test/mcp"));
        on.SetResult();

        (await refused).ShouldBe(ConnectionCodes.AccessNotRenewed);
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-2"]); // Nobody has it (infosec L-2).
        _engine.InKeychain(theirs).ShouldNotBeNull().ShouldContain("access-1");

        // Nor is one begun, and it counts again with the file.
        (await _engine.Kept.RefusedAsync(accepted, token, isForbidden: false, SignInFixture.Asks, Token)).ShouldBe(ConnectionCodes.AccessNotRenewed);
        _engine.Web.Steps.Count(step => step == "renew").ShouldBe(1);
        await _engine.WriteProjectAsync(SignInFixture.FileOf());
        (await _engine.SentAsync(theirs)).ShouldNotBeNull().Value.Reveal().ShouldBe("access-1");
    }

    [Fact]
    public async Task A_renewal_of_an_entry_that_was_replaced_changes_nothing()
    {
        ConnectionToken token = await ProvenAsync();
        await RefusedAsync(token, isForbidden: true, challenge: SignInFixture.Asks with { WantsMore = true });
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
        Task<string> refused = RefusedAsync(token);
        await there.Task.WaitAsync(Token);

        (await _engine.SignInAsync()).State.ShouldBe(ConnectionSignInState.SignedIn);
        on.SetResult();

        (await refused).ShouldBe(ConnectionCodes.AccessRenewed, "there is another access by now");
        string now = (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal();
        _engine.InKeychain().ShouldNotBeNull().ShouldContain(now);
        now.ShouldBe("access-2");
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1", "access-3"], ignoreOrder: true, "neither is anybody's (infosec L-2)");
    }

    /// <summary>Infosec L-2: what is withdrawn is what was there when the new one took its place.</summary>
    [Fact]
    public async Task One_that_was_renewed_as_another_was_about_to_replace_it_is_withdrawn_as_renewed()
    {
        ConnectionToken token = await ProvenAsync();
        SignInEntry another = SignInEntry.Read(new SecretText(_engine.InKeychain()!.Replace("access-1", "another", StringComparison.Ordinal))).ShouldNotBeNull();
        Task<SecretStoreProblem>? keeps = null;
        _engine.Keychain.AfterSet = () =>
        {
            // It has read what is there, and waits for the renewal's turn to end.
            _engine.Keychain.AfterSet = null;
            keeps = _engine.Kept.KeepAsync(Notes, another, null, () => true, Token);
        };

        (await RefusedAsync(token)).ShouldBe(ConnectionCodes.AccessRenewed);
        (await keeps.ShouldNotBeNull()).ShouldBe(SecretStoreProblem.None);

        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-2"]);
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("another");
    }

    [Fact]
    public async Task Signing_out_while_the_keychain_is_asked_leaves_nothing_to_send()
    {
        await SignedInAsync();
        await _engine.BeginAsync();
        _engine.Keychain.AfterRead = async () =>
        {
            _engine.Keychain.AfterRead = null;
            (await _engine.Kept.SignOutAsync(Notes, Token)).ShouldBe(SecretStoreProblem.None);
        };

        (await _engine.SentAsync()).ShouldBeNull();
    }

    /// <summary>The database is asked before the keychain is, and that takes its time: a request in between finds nothing to send, and has nothing renewed.</summary>
    [Theory]
    [InlineData("out", true, true)]
    [InlineData("out", true, false)]
    [InlineData("out", false, true)]
    [InlineData("out", false, false)]
    [InlineData("removed", true, true)]
    [InlineData("removed", false, true)]
    [InlineData("address", true, true)]
    [InlineData("address", false, true)]
    public async Task Nothing_is_sent_or_renewed_from_the_press_on_Sign_out_on(string what, bool isHere, bool hasRunOut)
    {
        await ProvenAsync();
        if (!isHere)
        {
            await _engine.BeginAsync();
        }

        ConnectionDefinition connection = await _engine.DefinitionAsync();
        string version = await _engine.VersionAsync();
        _engine.Time.Advance(hasRunOut ? TimeSpan.FromHours(2) : TimeSpan.Zero);
        TaskCompletionSource writes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Store.HoldWrite = write =>
        {
            if (!write.Ops.OfType<Saffron.Core.Storage.SetSetting>().Any(set => set.Key.StartsWith(SignIns.SettingPrefix, StringComparison.Ordinal)))
            {
                return null;
            }

            writes.TrySetResult();
            return written.Task;
        };
        (TaskCompletionSource renews, TaskCompletionSource renewed) = Hold("renew");
        Task<ConnectionChange> gone = what switch
        {
            "out" => _engine.Page.SignIn.SignOutAsync(Notes, Token),
            "removed" => _engine.Page.Settings.RemoveAsync(version, Notes, Token),
            _ => _engine.Page.Settings.SetAddressAsync(version, Notes, "https://other.test/mcp", Token),
        };
        await writes.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);

        Task<ConnectionTokenRead> asks = _engine.Kept.ReadAsync(connection, SecretPrompt.Never, Token);
        await Task.WhenAny(asks, renews.Task).WaitAsync(Engine.Testing.Patience.Limit, Token);
        written.SetResult();
        ConnectionChange change = await gone;
        renewed.SetResult();

        change.IsDone.ShouldBeTrue();
        (await asks).Token.ShouldBeNull();
        await _engine.Kept.SettledAsync();
        _engine.Web.Steps.ShouldNotContain("renew");
        _engine.InKeychain().ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        _engine.Kept.All.ShouldNotContain(kept => kept.HasEntry || kept.Owed);
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    /// <summary>The keychain asks the user about another connection's sign-in until the returned one is completed: every other change waits for that.</summary>
    private async Task<(TaskCompletionSource GoOn, Task Asks)> AskAboutAnotherAsync(ConnectionRef another, string address = SignInFixture.Address)
    {
        TaskCompletionSource there = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Keychain.Setting = (_, _) =>
        {
            there.TrySetResult();
            return on.Task;
        };
        SignInEntry entry = SignInEntry.Read(new SecretText(_engine.InKeychain()!.Replace(SignInFixture.Address, address, StringComparison.Ordinal).Replace("access-1", "another", StringComparison.Ordinal))).ShouldNotBeNull();
        Task asks = _engine.Kept.KeepAsync(another, entry, null, () => true, Token);
        await there.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
        return (on, asks);
    }

    /// <summary>The database takes its time over what a refusal says: a request in between isn't given the refused access from the keychain, as one that worked before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_access_that_was_refused_is_given_to_nobody_while_that_is_written_down(bool isTaken)
    {
        await SignedInAsync();
        ConnectionToken token = (await _engine.SentAsync()).ShouldNotBeNull();
        TaskCompletionSource writes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Store.HoldWrite = write =>
        {
            writes.TrySetResult();
            return written.Task;
        };
        _engine.Store.FailWrite = _ => !isTaken;

        Task<string> refused = RefusedAsync(token);
        await Task.WhenAny(writes.Task, refused).WaitAsync(Engine.Testing.Patience.Limit, Token);
        ConnectionTokenRead read = await _engine.Kept.ReadAsync(await _engine.DefinitionAsync(), SecretPrompt.Never, Token);
        written.SetResult();

        read.ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        (await refused).ShouldBe(ConnectionCodes.MustSignIn);
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
        _engine.Web.Steps.ShouldNotContain("renew");
    }

    /// <summary>AC-18: what is put back is as good as it was. One that never worked isn't renewed when it is refused.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_access_that_is_used_again_after_a_Cancel_is_renewed_only_if_it_had_worked(bool isProven)
    {
        await SignedInAsync();
        if (isProven)
        {
            await _engine.Kept.WorkedAsync(await _engine.DefinitionAsync(), await _engine.SentAsync());
        }

        SignInEntry another = SignInEntry.Read(new SecretText(_engine.InKeychain()!.Replace("access-1", "another", StringComparison.Ordinal))).ShouldNotBeNull();
        _engine.Keychain.Setting = (isStored, _) =>
        {
            // Cancelled as it was stored; what was there can't be put back.
            _engine.Keychain.Setting = isStored ? null : _engine.Keychain.Setting;
            _engine.Keychain.AnswerSet = isStored ? _ => (SecretStoreProblem.Failed, false) : null;
            return isStored ? throw new OperationCanceledException() : Task.CompletedTask;
        };
        await Should.ThrowAsync<OperationCanceledException>(() => _engine.Kept.KeepAsync(Notes, another, null, () => false, Token));
        ConnectionToken token = (await _engine.SentAsync()).ShouldNotBeNull();
        token.Value.Reveal().ShouldBe("access-1");

        (await RefusedAsync(token)).ShouldBe(isProven ? ConnectionCodes.AccessRenewed : ConnectionCodes.MustSignIn);
    }

    [Fact]
    public async Task A_request_the_keychain_answers_after_the_press_on_Sign_out_gets_nothing_though_its_turn_hasnt_come()
    {
        ConnectionRef site = await _engine.AddProjectAsync();
        await SignedInAsync();
        await _engine.BeginAsync();
        (TaskCompletionSource on, Task asks) = await AskAboutAnotherAsync(site);
        Task<SecretStoreProblem>? goes = null;
        _engine.Keychain.AfterRead = () =>
        {
            _engine.Keychain.AfterRead = null;
            goes = _engine.Kept.SignOutAsync(Notes, Token);
            return Task.CompletedTask;
        };

        (await _engine.SentAsync()).ShouldBeNull();

        goes.ShouldNotBeNull().IsCompleted.ShouldBeFalse();
        on.SetResult();
        await asks;
        (await goes).ShouldBe(SecretStoreProblem.None);
    }

    [Fact]
    public async Task A_refusal_after_the_press_on_Sign_out_has_nothing_renewed_though_its_turn_hasnt_come()
    {
        ConnectionRef site = await _engine.AddProjectAsync();
        ConnectionToken token = await ProvenAsync();
        (TaskCompletionSource on, Task asks) = await AskAboutAnotherAsync(site);
        Task<SecretStoreProblem> goes = _engine.Kept.SignOutAsync(Notes, Token);

        try
        {
            (await RefusedAsync(token).WaitAsync(Engine.Testing.Patience.Limit, Token)).ShouldBe(ConnectionCodes.MustSignIn);
            _engine.Web.Steps.ShouldNotContain("renew");
        }
        finally
        {
            on.SetResult();
        }

        await asks;
        (await goes).ShouldBe(SecretStoreProblem.None);
    }

    /// <summary>The renewal is kept, as the Sign out may yet be given up; whoever waited for it gets nothing.</summary>
    [Fact]
    public async Task A_renewal_that_ends_after_the_press_on_Sign_out_gives_nothing_though_its_turn_hasnt_come()
    {
        ConnectionRef site = await _engine.AddProjectAsync();
        await ProvenAsync();
        SignInEntry another = SignInEntry.Read(new SecretText(_engine.InKeychain()!)).ShouldNotBeNull();
        _engine.Time.Advance(TimeSpan.FromHours(2));
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<SecretStoreProblem>? asks = null;
        Task<SecretStoreProblem>? goes = null;
        _engine.Keychain.AfterSet = () =>
        {
            // Both wait for the renewal's turn to end, in this order, and the first then waits for the user.
            _engine.Keychain.AfterSet = null;
            _engine.Keychain.Setting = (_, _) => on.Task;
            asks = _engine.Kept.KeepAsync(site, another, null, () => true, Token);
            goes = _engine.Kept.SignOutAsync(Notes, Token);
        };

        (await _engine.SentAsync()).ShouldBeNull();

        _engine.Web.Steps.ShouldContain("renew");
        goes.ShouldNotBeNull().IsCompleted.ShouldBeFalse();
        on.SetResult();
        await asks.ShouldNotBeNull();
        (await goes).ShouldBe(SecretStoreProblem.None);
        _engine.InKeychain().ShouldBeNull();
    }

    /// <summary>The access to the address of before is to go, and the user signs in at the new one meanwhile: that one stays, and is withheld from nobody.</summary>
    [Fact]
    public async Task What_takes_the_place_of_an_access_to_another_address_isnt_withheld_with_it()
    {
        const string Other = "https://other.test/mcp";
        await SignedInAsync();
        await _engine.BeginAsync();
        await _engine.WriteAsync(SignInFixture.FileOf(Other));
        ConnectionDefinition now = await _engine.DefinitionAsync();
        (TaskCompletionSource on, Task asks) = await AskAboutAnotherAsync(Notes, Other);
        TaskCompletionSource isToGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Kept.Changed += () =>
        {
            if (_engine.Kept.StandingOf(now).Kept is { Owed: true })
            {
                isToGo.TrySetResult();
            }
        };
        Task goes = _engine.Kept.ReviewAsync(Notes, Token);
        bool? isUsable = null;
        _engine.Kept.Changed += () =>
        {
            if (isUsable is null && _engine.Kept.All.Single() is { Address: Other, Needed: false })
            {
                isUsable = _engine.Kept.StandingOf(now).IsUsable;
            }
        };

        try
        {
            // Whoever looks at the page once it is to go doesn't wait for it too.
            await isToGo.Task.WaitAsync(Engine.Testing.Patience.Limit, Token);
            await _engine.Kept.ReviewAsync(Notes, Token).WaitAsync(Engine.Testing.Patience.Limit, Token);
        }
        finally
        {
            on.SetResult();
        }

        await asks;
        await goes;

        isUsable.ShouldBe(true);
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("another");
    }

    /// <summary>The same for a request that waited for a renewal, or for the keychain, while another took its place.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_request_that_waited_isnt_given_an_access_to_another_address(bool isRenewal)
    {
        ConnectionToken token = await ProvenAsync();
        SignInEntry elsewhere = SignInEntry.Read(new SecretText(_engine.InKeychain()!.Replace(SignInFixture.Address, "https://other.test/mcp", StringComparison.Ordinal))).ShouldNotBeNull();
        Task<ConnectionToken?> asks;
        if (isRenewal)
        {
            (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
            Task<string> refused = RefusedAsync(token);
            await there.Task.WaitAsync(Token);
            asks = _engine.SentAsync();
            await KeepElsewhereAsync();
            on.SetResult();
            await refused;
        }
        else
        {
            await _engine.BeginAsync();
            _engine.Keychain.AfterRead = () =>
            {
                _engine.Keychain.AfterRead = null;
                return KeepElsewhereAsync();
            };
            asks = _engine.SentAsync();
        }

        (await asks).ShouldBeNull();

        async Task KeepElsewhereAsync()
        {
            _engine.Store.FailWrite = _ => true;
            (await _engine.Kept.KeepAsync(Notes, elsewhere, null, () => true, Token)).ShouldBe(SecretStoreProblem.None);
        }
    }

    /// <summary>With a client id of the user's, taking back what came could take back what the user signed in to since.</summary>
    [Fact]
    public async Task What_a_late_renewal_gave_the_users_own_client_id_isnt_withdrawn_beside_another()
    {
        ConnectionToken token = await ProvenAsync();
        string mine = _engine.InKeychain()!.Replace("\"client_is_own\":true", "\"client_is_own\":false", StringComparison.Ordinal);
        mine.ShouldNotBe(_engine.InKeychain());
        await _engine.Kept.KeepAsync(Notes, SignInEntry.Read(new SecretText(mine)).ShouldNotBeNull(), null, () => true, Token);
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.Clear();
        ConnectionToken sent = (await _engine.SentAsync()).ShouldNotBeNull();
        await _engine.Kept.WorkedAsync(await _engine.DefinitionAsync(), sent);
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
        Task<string> refused = RefusedAsync(sent);
        await there.Task.WaitAsync(Token);
        await _engine.Kept.KeepAsync(Notes, SignInEntry.Read(new SecretText(mine.Replace("access-1", "another", StringComparison.Ordinal))).ShouldNotBeNull(), null, () => true, Token);
        on.SetResult();

        await refused;

        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBeEmpty();
        (await _engine.RowAsync()).MayCountAt.ShouldBe(new ConnectionSite("accounts.example.org"));
        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("another");
        token.Address.ShouldBe(SignInFixture.Address);
    }

    /// <summary>The database is asked first and may refuse: the access goes from the keychain all the same, and nothing uses it meanwhile.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Signing_out_with_a_database_that_takes_nothing_deletes_the_access(bool deletes)
    {
        await SignedInAsync();
        _engine.Store.BeforeWrite = _ => throw new Saffron.Core.Storage.StoreWriteException("The test's database takes nothing.");
        _engine.Keychain.Problem = deletes ? SecretStoreProblem.None : SecretStoreProblem.Locked;

        ConnectionChange change = await _engine.Page.SignIn.SignOutAsync(Notes, Token);

        change.Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved, "with neither, nobody can say that nothing is sent it after a restart");
        _engine.Keychain.Problem = SecretStoreProblem.None;
        (_engine.InKeychain() is null).ShouldBe(deletes);
        (await _engine.SentAsync()).ShouldBeNull();
        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        _engine.Store.BeforeWrite = null;
        await _engine.BeginAsync();
        (await _engine.SentAsync() is null).ShouldBe(deletes);
    }

    /// <summary>Infosec L-1: the row still says the address of before, as the database refused the new one. What is in memory says its own.</summary>
    [Fact]
    public async Task An_access_in_memory_goes_to_its_own_address_whatever_the_row_says()
    {
        await SignedInAsync();
        SignInEntry elsewhere = SignInEntry.Read(new SecretText(_engine.InKeychain()!.Replace(SignInFixture.Address, "https://other.test/mcp", StringComparison.Ordinal))).ShouldNotBeNull();
        _engine.Store.FailWrite = _ => true;
        await _engine.Kept.KeepAsync(Notes, elsewhere, null, () => true, Token);

        (await _engine.SentAsync()).ShouldBeNull();
        _engine.Kept.Here(await _engine.DefinitionAsync()).ShouldBeNull();
        (await _engine.RowAsync()).State.ShouldNotBe(ConnectionSignInState.SignedIn);
    }

    [Fact]
    public async Task What_the_keychain_doesnt_take_is_used_until_Saffron_closes()
    {
        ConnectionToken token = await ProvenAsync();
        _engine.Keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);

        (await RefusedAsync(token)).ShouldBe(ConnectionCodes.AccessRenewed);

        (await _engine.SentAsync()).ShouldNotBeNull().Value.Reveal().ShouldBe("access-2");
        ConnectionSignInRow row = await _engine.RowAsync();
        (row.State, row.IsOnlyUntilClosed).ShouldBe((ConnectionSignInState.SignedIn, true));
        await _engine.BeginAsync();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
        (await _engine.SentAsync()).ShouldBeNull();
    }

    [Theory]
    [InlineData(true, ConnectionCodes.WantsMoreAccess)]
    [InlineData(false, ConnectionCodes.AccessRefused)]
    public async Task A_403_renews_nothing_and_says_when_the_server_wants_more(bool wantsMore, string code)
    {
        ConnectionToken token = await ProvenAsync();

        (await RefusedAsync(token, isForbidden: true, challenge: SignInFixture.Asks with { WantsMore = wantsMore, Scopes = ["notes.write"] })).ShouldBe(code);

        ConnectionSignInRow row = await _engine.RowAsync();
        (row.State, row.WantsMore, row.CanStart).ShouldBe((ConnectionSignInState.SignedIn, wantsMore, wantsMore));
        _engine.Web.Steps.ShouldNotContain("renew");
    }

    [Fact]
    public async Task Sign_out_deletes_the_entry_and_tells_the_service_and_no_turn_contacts_the_server()
    {
        await SignedInAsync();

        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);

        await _engine.Kept.SettledAsync();
        _engine.InKeychain().ShouldBeNull();
        _engine.Web.Revoked.ShouldBe(["access-1"]);
        ConnectionSignInRow row = await _engine.RowAsync();
        (row.State, row.CanStart, row.Service, row.MayCountAt).ShouldBe((ConnectionSignInState.Needed, true, null, null));
        (await _engine.Kept.ReadAsync(await _engine.DefinitionAsync(), SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.MustSignIn);
        (await _engine.QuestionAsync()).LastService.ShouldBeNull("it is the same service");
    }

    /// <summary>AC-21: what the server was given goes with the access, and nothing says that something failed.</summary>
    [Fact]
    public async Task Signing_out_ends_the_server()
    {
        await SignedInAsync();
        _engine.Servers.Stand(new ConnectionServerStatus(await _engine.DefinitionAsync(), ConnectionServerStage.Running, 0));

        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);

        _engine.Servers.Done[^1].ShouldBe("end notes");
        ConnectionServerStatus status = _engine.Servers.Statuses.ShouldHaveSingleItem();
        (status.Stage, status.Problem).ShouldBe((ConnectionServerStage.Gone, null));
    }

    /// <summary>Sign out had read what is there as a renewal put another in its place: that one is withdrawn.</summary>
    [Fact]
    public async Task One_that_was_renewed_as_the_user_was_about_to_sign_out_is_withdrawn_as_renewed()
    {
        ConnectionToken token = await ProvenAsync();
        Task<SecretStoreProblem>? goes = null;
        _engine.Keychain.AfterSet = () => goes = _engine.Kept.SignOutAsync(Notes, Token);

        await RefusedAsync(token);
        (await goes.ShouldNotBeNull()).ShouldBe(SecretStoreProblem.None);

        await _engine.Kept.SettledAsync();
        _engine.Web.Revoked.ShouldBe(["access-2"]);
        _engine.InKeychain().ShouldBeNull();
    }

    /// <summary>AC-18: the service may take the old refresh token once only, so Saffron doesn't go before the new one is kept.</summary>
    [Fact]
    public async Task Saffron_closes_only_once_a_renewal_is_kept_or_its_time_is_up()
    {
        ConnectionToken token = await ProvenAsync();
        (TaskCompletionSource there, TaskCompletionSource on) = Hold("renew");
        Task<string> refused = RefusedAsync(token);
        await there.Task.WaitAsync(Token);

        Task late = _engine.Kept.EndAsync();
        bool waits = !late.IsCompleted;
        _engine.Time.Advance(ConnectionLimits.Quit);
        await late.WaitAsync(Engine.Testing.Patience.Limit, Token);
        Task ends = _engine.Kept.EndAsync();
        waits &= !ends.IsCompleted;
        on.SetResult();
        waits.ShouldBeTrue();
        await ends;

        _engine.InKeychain().ShouldNotBeNull().ShouldContain("access-2");
        (await refused).ShouldBe(ConnectionCodes.AccessRenewed);
    }

    /// <summary>AC-22: the server knows who asks, so the access is a good one. A 401 later is its age.</summary>
    [Fact]
    public async Task An_access_that_got_a_403_has_worked_and_is_renewed_after_a_later_401()
    {
        await SignedInAsync();
        ConnectionToken token = (await _engine.SentAsync()).ShouldNotBeNull();

        await RefusedAsync(token, isForbidden: true);

        (await RefusedAsync(token)).ShouldBe(ConnectionCodes.AccessRenewed);
    }

    [Fact]
    public async Task That_the_server_wants_more_is_said_until_the_user_signs_in_again()
    {
        ConnectionToken token = await ProvenAsync();
        await RefusedAsync(token, isForbidden: true, challenge: SignInFixture.Asks with { WantsMore = true, Scopes = ["notes.write"] });

        (await RefusedAsync(token)).ShouldBe(ConnectionCodes.AccessRenewed);

        (await _engine.RowAsync()).WantsMore.ShouldBeTrue("a 401 since says nothing of it");
        (await _engine.QuestionAsync()).Scopes.Select(scope => scope.Shown).ShouldContain("notes.write");
        await _engine.Page.SignIn.CancelAsync(Notes, Token);
        await _engine.SignInAsync();
        (await _engine.RowAsync()).WantsMore.ShouldBeFalse();
    }

    /// <summary>AC-16: the keychain may have its entry, which nobody can say anything of. It is used for nothing, and is there to be deleted.</summary>
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task A_row_that_cant_be_read_is_one_to_delete(string json)
    {
        string? key = null;
        _engine.Store.BeforeWrite = write => key = write.Ops.OfType<Saffron.Core.Storage.SetSetting>().FirstOrDefault(set => set.Key.StartsWith(SignIns.SettingPrefix, StringComparison.Ordinal))?.Key ?? key;
        await SignedInAsync();
        await _engine.Store.WriteAsync(new Saffron.Core.Storage.WriteCommand([new Saffron.Core.Storage.SetSetting(key.ShouldNotBeNull(), json, _engine.Time.GetUtcNow())], Flush: true), Token);

        await _engine.BeginAsync();

        (await _engine.SentAsync()).ShouldBeNull();
        ConnectionSignInLeft left = (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem();
        (left.Connection, left.IsKept).ShouldBe((Notes, true));
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);
        _engine.InKeychain().ShouldBeNull();
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
    }

    /// <summary>AC-16: the keychain has it and the database doesn't say so, so the next run won't use it. The page says that.</summary>
    [Fact]
    public async Task One_the_database_doesnt_know_of_is_used_until_Saffron_closes()
    {
        await _engine.AskedAsync();
        _engine.Store.FailWrite = write => write.Ops.OfType<Saffron.Core.Storage.SetSetting>().Any(set => set.ValueJson?.Contains("\"has_entry\":true,\"owed\":false,\"needed\":false", StringComparison.Ordinal) == true);

        ConnectionSignInRow row = await _engine.SignInAsync();

        _engine.Store.FailWrite.ShouldBeNull("the write was refused");
        (row.State, row.IsOnlyUntilClosed).ShouldBe((ConnectionSignInState.SignedIn, true));
        (await _engine.SentAsync()).ShouldNotBeNull();
        await _engine.BeginAsync();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.Again);
        (await _engine.SentAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task What_the_service_doesnt_confirm_is_said()
    {
        await SignedInAsync();
        _engine.Web.Revokes = false;

        await _engine.Page.SignIn.SignOutAsync(Notes, Token);
        await _engine.Kept.SettledAsync();

        (await _engine.RowAsync()).MayCountAt.ShouldBe(new ConnectionSite("accounts.example.org"));
        await _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), Notes, Token);
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty("there was nothing to withdraw any more");
    }

    [Fact]
    public async Task One_the_keychain_doesnt_let_go_is_used_for_nothing_and_stays_on_the_list_until_it_does()
    {
        await SignedInAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;

        (await _engine.Page.Settings.RemoveAsync(await _engine.VersionAsync(), Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);

        await _engine.Kept.SettledAsync();
        await _engine.BeginAsync();
        ConnectionSignInLeft left = (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem();
        (left.Connection, left.IsKept).ShouldBe((Notes, true));

        _engine.Keychain.Problem = SecretStoreProblem.None;
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);
        _engine.InKeychain().ShouldBeNull();
        (await _engine.StateAsync()).SignInsLeft.ShouldBeEmpty();
        await _engine.BeginAsync();
        _engine.Kept.All.ShouldBeEmpty();
    }

    /// <summary>AC-20: a turn knows that the user signed out, whether or not the keychain let the access go. The user can sign in again all the same.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_Sign_out_the_keychain_refused_no_turn_contacts_the_server_until_the_user_signs_in_again(bool takes)
    {
        await SignedInAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);
        ConnectionDefinition connection = await _engine.DefinitionAsync();

        for (int turn = 0; turn < 3; turn++)
        {
            (await _engine.Kept.ReadAsync(connection, SecretPrompt.Never, Token)).ShouldBe(new ConnectionTokenRead(null, ConnectionCodes.MustSignIn));
        }

        ConnectionSignInRow row = await _engine.RowAsync();
        (row.State, row.CanStart).ShouldBe((ConnectionSignInState.Needed, true));
        _engine.Keychain.Problem = SecretStoreProblem.None;
        _engine.Keychain.AnswerSet = takes ? null : _ => (SecretStoreProblem.Locked, false);
        (await _engine.SignInAsync()).State.ShouldBe(takes ? ConnectionSignInState.SignedIn : ConnectionSignInState.Needed);
        ((await _engine.SentAsync())?.Value.Reveal()).ShouldBe(takes ? "access-2" : null);
        (await _engine.StateAsync()).SignInsLeft.Count.ShouldBe(takes ? 0 : 1, "what the user signed out of is still there");
    }

    [Fact]
    public async Task Signed_out_with_a_keychain_that_refuses_it_isnt_used_when_the_keychain_is_back()
    {
        await SignedInAsync();
        _engine.Keychain.Problem = SecretStoreProblem.Locked;
        (await _engine.Page.SignIn.SignOutAsync(Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);
        _engine.Keychain.Problem = SecretStoreProblem.None;

        (await _engine.SentAsync()).ShouldBeNull();
        await _engine.BeginAsync();
        (await _engine.SentAsync()).ShouldBeNull();
        (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Another_address_in_the_users_own_file_deletes_the_access_whoever_wrote_it()
    {
        await SignedInAsync();

        await _engine.WriteAsync(SignInFixture.FileOf("https://other.test/mcp"));

        ConnectionSignInRow row = await _engine.WhenAsync(row => row.WasDeletedForAddress);
        row.State.ShouldBe(ConnectionSignInState.NotAskedFor);
        await _engine.Kept.SettledAsync();
        _engine.InKeychain().ShouldBeNull();
        await _engine.WriteAsync(SignInFixture.FileOf());
        (await _engine.SentAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task A_file_with_a_mistake_deletes_nothing()
    {
        await SignedInAsync();
        ConnectionDefinition notes = await _engine.DefinitionAsync();

        await _engine.WriteAsync("connections: [");
        await _engine.StateAsync();
        await _engine.Kept.ReviewAsync(Notes, Token);

        _engine.InKeychain().ShouldNotBeNull();
        (await _engine.Kept.ReadAsync(notes, SecretPrompt.Never, Token)).Token.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("https://other.test/mcp", false)]
    [InlineData(SignInFixture.Address, true)]
    public async Task Accepting_a_projects_file_deletes_the_access_to_another_address(string address, bool isKept)
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        await SignedInAsync(theirs);
        await _engine.WriteProjectAsync(SignInFixture.FileOf(address, "    # another file\n"));
        await _engine.StateAsync();
        _engine.InKeychain(theirs).ShouldNotBeNull("only an answer of the user's deletes it");

        await _engine.AcceptAsync();

        await _engine.Kept.SettledAsync();
        (_engine.InKeychain(theirs) is not null).ShouldBe(isKept);
    }

    [Fact]
    public async Task Accepting_a_file_without_the_connection_or_no_longer_using_it_deletes_the_access_also_when_the_values_stay()
    {
        ConnectionRef theirs = await _engine.AddProjectAsync();
        await SignedInAsync(theirs);
        await _engine.WriteProjectAsync("connections:\n  other:\n    url: https://other.test/mcp\n");
        await _engine.AcceptAsync();
        _engine.InKeychain(theirs).ShouldBeNull();

        await _engine.WriteProjectAsync(SignInFixture.FileOf());
        await _engine.AcceptAsync();
        await SignedInAsync(theirs);
        (await _engine.Page.Answers.StopUsingAsync(_engine.Project, deleteValues: false, Token)).ShouldBe(ConnectionChange.Done);
        _engine.InKeychain(theirs).ShouldBeNull();
        _engine.Kept.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_connection_of_the_same_name_later_has_nothing_of_it()
    {
        await SignedInAsync();
        await _engine.WriteAsync("connections: {}\n");
        (await _engine.StateAsync()).SignInsLeft.ShouldHaveSingleItem().IsKept.ShouldBeTrue();

        (await _engine.Page.Settings.AddWebAsync(await _engine.VersionAsync(), "notes", SignInFixture.Address, [], Token)).IsDone.ShouldBeTrue();

        (await _engine.SentAsync()).ShouldBeNull();
        (await _engine.RowAsync()).State.ShouldBe(ConnectionSignInState.NotAskedFor);
    }
}
