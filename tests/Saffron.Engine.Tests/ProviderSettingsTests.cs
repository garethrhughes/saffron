using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The Providers card, the composer's block and the keychain (feature brief 0001, AC-11, AC-18 and AC-19, sections 4.4 and 5.3).</summary>
public sealed class ProviderSettingsTests : IAsyncDisposable
{
    private static readonly ProviderId Fake = new("fake");

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_card_shows_a_connected_provider_with_its_runtime_and_models()
    {
        await _fixture.StartAsync();

        ProviderCard card = await CardAsync();

        card.Id.ShouldBe(Fake);
        card.Name.ShouldBe("Fake Provider");
        card.ModelFamily.ShouldBe("Fake Provider", "DQ-17: an adapter that names no model family is named by its provider");
        card.AccountName.ShouldBe("Fake Account");
        card.IsDefault.ShouldBeTrue();
        card.Connection.ShouldBe(ProviderConnection.Connected);
        card.StoreProblem.ShouldBe(SecretStoreProblem.None);
        card.Credential.ShouldBe(new CredentialCard("fake-token", "Fake token", "Paste the fake token", IsStored: true, SetupCommand: "fake setup"));
        card.Runtime.ShouldBe(new RuntimeCard(
            "Fake Runtime", RuntimeState.Found, "1.0.0", IsTestedVersion: true,
            "~/.local/bin/fake", "~/.local/share/fake/versions/1.0.0", RuntimeTrust.Trusted, ProblemCode: null, CanAllowUntested: false,
            TestedVersion: "1.0.0", ProjectFiles: FakeProvider.ProjectFilesWords));
        card.Models.ShouldBe([new ModelChip("fake-large", IsDefault: false), new ModelChip("fake-default", IsDefault: true)]);
    }

    [Fact]
    public async Task With_no_token_the_composer_is_blocked_and_no_thread_record_is_created()
    {
        _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _fixture.StartAsync();

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", TestContext.Current.CancellationToken);

        result.ShouldBe(new ThreadRefused(SendBlock.CredentialMissing));
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.NotConnected);
        (await TurnTests.FirstAsync(_fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken))).Composer.Block.ShouldBe(SendBlock.CredentialMissing);
        await NothingWasCreatedAsync();
    }

    [Theory]
    [InlineData("runtime_missing", RuntimeState.Missing, SendBlock.RuntimeMissing, ProviderConnection.RuntimeMissing, RuntimeTrust.NotChecked)]
    [InlineData("refused_no_version", RuntimeState.Unusable, SendBlock.RuntimeNotTrusted, ProviderConnection.RuntimeNotTrusted, RuntimeTrust.NoVersion)]
    [InlineData("refused_script", RuntimeState.Unusable, SendBlock.RuntimeNotTrusted, ProviderConnection.RuntimeNotTrusted, RuntimeTrust.Script)]
    [InlineData("refused_owner", RuntimeState.Unusable, SendBlock.RuntimeNotTrusted, ProviderConnection.RuntimeNotTrusted, RuntimeTrust.Unsafe)]
    [InlineData("refused_mode", RuntimeState.Unusable, SendBlock.RuntimeNotTrusted, ProviderConnection.RuntimeNotTrusted, RuntimeTrust.Unsafe)]
    [InlineData("refused_unsupported_platform", RuntimeState.Unusable, SendBlock.RuntimeNotTrusted, ProviderConnection.RuntimeNotTrusted, RuntimeTrust.UnsupportedPlatform)]
    public async Task With_the_runtime_missing_or_refused_the_composer_is_blocked_and_no_thread_record_is_created(
        string code, RuntimeState state, SendBlock block, ProviderConnection connection, RuntimeTrust trust)
    {
        _fixture.Provider.Resolution = FakeProvider.Refused(code);
        await _fixture.StartAsync();

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", TestContext.Current.CancellationToken);

        result.ShouldBe(new ThreadRefused(block));
        ProviderCard card = await CardAsync();
        card.Connection.ShouldBe(connection);
        card.Runtime!.State.ShouldBe(state);
        card.Runtime.Trust.ShouldBe(trust);
        card.Runtime.ProblemCode.ShouldBe(code);
        _fixture.Provider.Preflights.ShouldBeEmpty();
        await NothingWasCreatedAsync();
    }

    [Fact]
    public async Task A_rejected_token_blocks_the_composer_until_another_is_saved()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.CredentialRejected, retryable: false, code: "api_status_401"));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Composer?.Block == SendBlock.CredentialRejected);

        (await CardAsync()).Connection.ShouldBe(ProviderConnection.CredentialRejected);
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Another", TestContext.Current.CancellationToken)).ShouldBe(new ThreadRefused(SendBlock.CredentialRejected));
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.CredentialRejected);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["1"]);
        (await WorkspaceTests.SnapshotAsync(_fixture)).Footer!.Connection.ShouldBe(ProviderConnection.CredentialRejected);

        await _fixture.RestartAsync();
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.CredentialRejected);

        CredentialSaveResult saved = await _fixture.Engine.Providers.SaveCredentialAsync(Fake, "fake-token", new SecretText("a-new-token"), TestContext.Current.CancellationToken);
        saved.ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.Saved));
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.Connected);
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);
    }

    /// <summary>
    /// CI run 47769003849: the card and composers said Rejected before the rejection was handed to the store, so a quit
    /// in that gap (the turn's tail is not waited for at quit) lost it, and the next start said Connected. What is shown
    /// must be what the next start shows: here the store write is held, the app quits, and then it is let go.
    /// </summary>
    [Fact]
    public async Task A_rejection_is_shown_only_once_it_is_on_its_way_to_the_store_so_a_quit_cannot_lose_a_shown_rejection()
    {
        InterceptingStore? intercepting = null;
        await using EngineFixture fixture = new() { WrapStore = inner => intercepting = new InterceptingStore(inner) };
        await fixture.StartAsync();
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        intercepting!.HoldWrite = command =>
        {
            if (!command.Ops.Any(op => op is SetSetting { Key: "provider.fake.auth" }))
            {
                return null;
            }

            reached.TrySetResult();
            return release.Task;
        };
        fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.CredentialRejected, retryable: false, code: "api_status_401"));
        await fixture.StartThreadAsync();
        await reached.Task.WaitAsync(TestContext.Current.CancellationToken);
        ProviderConnection shown = (await CardAsync(fixture)).Connection;

        await fixture.Engine.StopAsync(TestContext.Current.CancellationToken);
        release.SetResult();
        await fixture.StartAsync();

        (await CardAsync(fixture)).Connection.ShouldBe(shown);
    }

    /// <summary>
    /// Review of 4a16e1f, item 1: the engine hands the service the credential the turn was approved with. A token is saved
    /// first, so the stored credential is no longer the first one; a turn's result handed over with any other credential
    /// is about a replaced one and changes nothing, and the composer would never say Rejected. The thread is a worktree
    /// thread whose after-turn snapshot fails, so the end of the turn's tail is shown (<see cref="TailOverWithout"/>).
    /// </summary>
    [Fact]
    public async Task A_rejected_turn_marks_the_credential_it_was_approved_with()
    {
        SnapshotWorld world = new(_fixture);
        await world.StartAsync();
        await SaveAsync("a-new-token");

        await RejectedTurnIsShownAsync(world, "Hello");
    }

    /// <summary>
    /// The accepted twin of the test above. A save clears a rejection itself, so the rejection must come after the save
    /// and before the completed turn ends: turn A, approved with the saved token, waits at a gate; turn B, approved with
    /// the same token, is rejected; then A completes. Its "ok" clears the rejection only when handed over with that token.
    /// Both are worktree threads whose after-turn snapshots fail, so the end of each tail is shown (<see cref="TailOverWithout"/>).
    /// </summary>
    [Fact]
    public async Task A_completed_turn_clears_a_rejection_of_the_credential_it_was_approved_with()
    {
        SnapshotWorld world = new(_fixture);
        await world.StartAsync();
        await SaveAsync("a-new-token");
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Hi")).Emit(new MessageCompleted("Hi")).Wait(gate).Emit(new TurnCompleted()));
        ThreadId completing = await world.BeginAsync(SnapshotWorld.Worktree);
        await gate.Reached.WaitAsync(TestContext.Current.CancellationToken);
        await RejectedTurnIsShownAsync(world, "Another");
        await using ThreadView view = _fixture.Observe(completing);
        _fixture.Git.FailNextCapture(SnapshotCodes.GitFailed);
        Task cleared = view.WaitForAsync(seen => seen.Header?.State == ThreadState.Done && seen.Composer?.Block == SendBlock.None, refuted: TailOverWithout(SendBlock.None));

        gate.Release();

        await cleared;
    }

    /// <summary>
    /// Starts a worktree thread whose turn is rejected and waits until its composer says so. The turn waits at a gate until
    /// its baseline is taken; its after-turn snapshot is then made to fail (a git failure is not tried again, so one queued
    /// failure is that snapshot's), so a wait that cannot succeed is refuted at once.
    /// </summary>
    private async Task RejectedTurnIsShownAsync(SnapshotWorld world, string text)
    {
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnFailed(RunErrorKind.CredentialRejected, false, null, "api_status_401")));
        ThreadId thread = await world.BeginAsync(SnapshotWorld.Worktree, text);
        await using ThreadView view = _fixture.Observe(thread);
        await gate.Reached.WaitAsync(TestContext.Current.CancellationToken);
        _fixture.Git.FailNextCapture(SnapshotCodes.GitFailed);
        Task shown = view.WaitForAsync(seen => seen.Composer?.Block == SendBlock.CredentialRejected, refuted: TailOverWithout(SendBlock.CredentialRejected));

        gate.Release();

        await shown;
    }

    /// <summary>
    /// Re-review of 1b0a3ac, item 6: a wait on the composer after a turn must not run to the patience limit when the block
    /// never comes. The engine hands the turn's result to the provider settings, which post the composer, before it starts
    /// the turn's after-turn snapshot; a snapshot that fails shows a "changes not recorded" row. Once that row is shown with
    /// another block, the block waited for cannot come.
    /// </summary>
    private static Func<ThreadView, string?> TailOverWithout(SendBlock expected) => view =>
        view.Items.OfType<ChangesNotRecordedItem>().Any() && view.Composer?.Block != expected
            ? $"The turn's tail is over (its changes-not-recorded row is shown) and the composer says {view.Composer?.Block}, not {expected}."
            : null;

    [Theory]
    [InlineData(SecretStoreProblem.NoSessionBus, SendBlock.SecretStoreUnavailable, ProviderConnection.SecretStoreUnavailable)]
    [InlineData(SecretStoreProblem.NoProvider, SendBlock.SecretStoreUnavailable, ProviderConnection.SecretStoreUnavailable)]
    [InlineData(SecretStoreProblem.NotSupportedOnThisPlatform, SendBlock.SecretStoreUnavailable, ProviderConnection.SecretStoreUnavailable)]
    [InlineData(SecretStoreProblem.Locked, SendBlock.SecretStoreLocked, ProviderConnection.SecretStoreLocked)]
    public async Task With_the_keychain_unavailable_no_thread_starts_and_the_card_says_why(SecretStoreProblem problem, SendBlock block, ProviderConnection connection)
    {
        _fixture.Secrets.Problem = problem;
        await _fixture.StartAsync();

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", TestContext.Current.CancellationToken);
        CredentialSaveResult save = await _fixture.Engine.Providers.SaveCredentialAsync(Fake, "fake-token", new SecretText("typed-while-unavailable-55aa"), TestContext.Current.CancellationToken);

        result.ShouldBe(new ThreadRefused(block));
        save.ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.StoreUnavailable, problem));
        ProviderCard card = await CardAsync();
        card.Connection.ShouldBe(connection);
        card.StoreProblem.ShouldBe(problem);
        card.Credential.IsStored.ShouldBeFalse();
        await NothingWasCreatedAsync();
        await _fixture.CloseAsync();
        EngineFixture.FilesContaining(_fixture.Root, "typed-while-unavailable-55aa").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.Root, EngineFixture.SeededToken).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_locked_keychain_is_unlocked_only_by_a_refresh_that_may_prompt()
    {
        _fixture.Secrets.Problem = SecretStoreProblem.Locked;
        _fixture.Secrets.UnlocksWhenPrompted = true;
        await _fixture.StartAsync();
        IProviderSettings providers = _fixture.Engine.Providers;

        await providers.RefreshAsync(Fake, mayPrompt: false, TestContext.Current.CancellationToken);
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.SecretStoreLocked);
        _fixture.Secrets.Prompts.ShouldAllBe(prompt => prompt == SecretPrompt.Never);

        await providers.RefreshAsync(Fake, mayPrompt: true, TestContext.Current.CancellationToken);
        ProviderCard card = await CardAsync();
        card.Connection.ShouldBe(ProviderConnection.Connected);
        card.Credential.IsStored.ShouldBeTrue();
    }

    /// <summary>The value is read once per turn, by the adapter, and by nothing that only needs to know whether a token is there.</summary>
    [Fact]
    public async Task Knowing_whether_a_token_is_stored_never_reads_its_value()
    {
        await _fixture.StartAsync();
        IProviderSettings providers = _fixture.Engine.Providers;

        (await CardAsync()).Credential.IsStored.ShouldBeTrue();
        await providers.RefreshAsync(Fake, mayPrompt: false, TestContext.Current.CancellationToken);
        await providers.RefreshAsync(Fake, mayPrompt: true, TestContext.Current.CancellationToken);
        await providers.SaveCredentialAsync(Fake, "fake-token", new SecretText("another-token"), TestContext.Current.CancellationToken);
        (await TurnTests.FirstAsync(_fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken))).Composer.CanSend.ShouldBeTrue();
        _fixture.Secrets.Reads.ShouldBe(0);

        await _fixture.RunThreadAsync();

        _fixture.Secrets.Reads.ShouldBe(1);
        await providers.DisconnectAsync(Fake, TestContext.Current.CancellationToken);
        (await CardAsync()).Credential.IsStored.ShouldBeFalse();
        _fixture.Secrets.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task A_turn_reads_the_token_without_ever_prompting()
    {
        await _fixture.StartAsync();

        await _fixture.RunThreadAsync();

        _fixture.Secrets.Prompts.ShouldAllBe(prompt => prompt == SecretPrompt.Never);
    }

    [Fact]
    public async Task Saving_a_token_stores_it_in_the_keychain_only_and_disconnect_deletes_it()
    {
        const string Typed = "typed-token-91c7e0aa42";
        _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _fixture.StartAsync();
        IProviderSettings providers = _fixture.Engine.Providers;

        CredentialSaveResult saved = await providers.SaveCredentialAsync(Fake, "fake-token", new SecretText("  " + Typed + "\n"), TestContext.Current.CancellationToken);

        saved.ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.Saved));
        _fixture.Secrets.Peek(_fixture.Provider.CredentialKind.Key).ShouldBe(Typed);
        (await CardAsync()).ShouldSatisfyAllConditions(card => card.Connection.ShouldBe(ProviderConnection.Connected), card => card.Credential.IsStored.ShouldBeTrue());
        await _fixture.RunThreadAsync();

        (await providers.DisconnectAsync(Fake, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);

        _fixture.Secrets.Count.ShouldBe(0);
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.NotConnected);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["1"]);
        await _fixture.CloseAsync();
        EngineFixture.FilesContaining(_fixture.Root, Typed).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", CredentialSaveOutcome.Empty)]
    [InlineData("   ", CredentialSaveOutcome.Empty)]
    [InlineData("two words", CredentialSaveOutcome.Malformed)]
    public async Task A_token_of_the_wrong_shape_is_not_stored(string typed, CredentialSaveOutcome outcome)
    {
        _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _fixture.StartAsync();

        (await _fixture.Engine.Providers.SaveCredentialAsync(Fake, "fake-token", new SecretText(typed), TestContext.Current.CancellationToken)).ShouldBe(new CredentialSaveResult(outcome));

        _fixture.Secrets.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Observers_are_told_when_the_card_changes()
    {
        await _fixture.StartAsync();
        await using IAsyncEnumerator<IReadOnlyList<ProviderCard>> cards = _fixture.Engine.Providers.ObserveAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await cards.MoveNextAsync()).ShouldBeTrue();
        await using IAsyncEnumerator<WorkspaceDeltaBatch> workspace = _fixture.Engine.Workspace.ObserveAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await workspace.MoveNextAsync()).ShouldBeTrue();

        await _fixture.Engine.Providers.DisconnectAsync(Fake, TestContext.Current.CancellationToken);

        (await cards.MoveNextAsync()).ShouldBeTrue();
        cards.Current.ShouldHaveSingleItem().Connection.ShouldBe(ProviderConnection.NotConnected);
        (await workspace.MoveNextAsync()).ShouldBeTrue();
        workspace.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ProviderFooterChanged>().Footer!.Connection.ShouldBe(ProviderConnection.NotConnected);
    }

    private async Task SaveAsync(string token) =>
        (await _fixture.Engine.Providers.SaveCredentialAsync(Fake, "fake-token", new SecretText(token), TestContext.Current.CancellationToken))
            .ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.Saved));

    private Task<ProviderCard> CardAsync() => CardAsync(_fixture);

    private static async Task<ProviderCard> CardAsync(EngineFixture fixture) =>
        (await TurnTests.FirstAsync(fixture.Engine.Providers.ObserveAsync(CancellationToken.None))).ShouldHaveSingleItem();

    private async Task NothingWasCreatedAsync()
    {
        await _fixture.Store.FlushAsync(CancellationToken.None);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM event").ShouldBe(["0"]);
        Directory.EnumerateFileSystemEntries(_fixture.Paths.ScratchRoot).ShouldBeEmpty();
        Directory.EnumerateFileSystemEntries(_fixture.Paths.ProviderRoot).ShouldBeEmpty();
        _fixture.Provider.Requests.ShouldBeEmpty();
    }
}
