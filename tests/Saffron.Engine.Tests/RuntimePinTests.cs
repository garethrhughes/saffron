using System.Text.Json;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The pinned runtime and its preflight, as Core keeps them (feature 0002, sections 2.1 to 2.6; AC-1, AC-3 to AC-6).</summary>
public sealed class RuntimePinTests : IAsyncDisposable
{
    private static readonly ProviderId Fake = new("fake");

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeProvider Provider => _fixture.Provider;

    [Fact]
    public async Task A_tested_version_is_sent_without_an_allowance()
    {
        await _fixture.StartAsync();

        await _fixture.RunThreadAsync();

        Provider.Requests.ShouldHaveSingleItem().RuntimeUntestedAllowed.ShouldBeFalse();
    }

    /// <summary>AC-1: the PATH search happens at the first start and on "Check again" only; a second binary found later is never started.</summary>
    [Fact]
    public async Task The_binary_is_found_once_and_not_again_until_the_user_asks()
    {
        RuntimePin first = FakeProvider.Pin();
        await _fixture.StartAsync();

        Provider.ResolveCalls.ShouldBe(1);
        RuntimeSetting stored = StoredSetting();
        stored.Pin.ShouldBe(first);
        stored.RefusedCode.ShouldBeNull();
        stored.Preflight.ShouldBe(PreflightOutcome.Passed);
        stored.ContractVersion.ShouldBe(Provider.RuntimeContractVersion);

        // Another "claude" appears earlier on PATH: nothing searches for it.
        RuntimePin earlierOnPath = FakeProvider.Pin(inode: 9999, foundPath: "/home/someone/bin/fake", targetPath: "/home/someone/bin/fake");
        Provider.Resolution = FakeProvider.Resolved(earlierOnPath);
        await _fixture.RestartAsync();
        await _fixture.RunThreadAsync();
        await _fixture.RunThreadAsync("Another");

        Provider.ResolveCalls.ShouldBe(1);
        Provider.CheckCalls.ShouldBe(1);
        Provider.Requests.ShouldAllBe(request => request.Runtime == first);
        (await CardAsync()).Runtime!.FoundPath.ShouldBe("~/.local/bin/fake");

        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);
        await _fixture.RunThreadAsync("After checking again");

        Provider.ResolveCalls.ShouldBe(2);
        Provider.Requests[^1].Runtime.ShouldBe(earlierOnPath);
        StoredSetting().Pin.ShouldBe(earlierOnPath);
        RuntimeCard card = (await CardAsync()).Runtime!;
        card.FoundPath.ShouldBe("~/bin/fake");
        card.ResolvedPath.ShouldBeNull();
    }

    /// <summary>AC-3, at start: a pinned file that changed blocks every turn, and Check again re-resolves.</summary>
    [Fact]
    public async Task A_changed_binary_blocks_until_checked_again()
    {
        await _fixture.StartAsync();
        Provider.CheckResult = "runtime_changed";
        await _fixture.RestartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        card.Trust.ShouldBe(RuntimeTrust.Changed);
        card.ProblemCode.ShouldBe("runtime_changed");
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.RuntimeNotTrusted);
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        (await TurnTests.FirstAsync(_fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), Token))).Composer.Block.ShouldBe(SendBlock.RuntimeNotTrusted);
        Provider.Requests.ShouldBeEmpty();

        // The user updates the program and presses Check again: the new file is pinned and preflighted.
        Provider.CheckResult = null;
        RuntimePin updated = FakeProvider.Pin(inode: 5151);
        Provider.Resolution = FakeProvider.Resolved(updated);
        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
        Provider.Preflights[^1].ShouldBe(updated);
        await _fixture.RunThreadAsync();
        Provider.Requests.ShouldHaveSingleItem().Runtime.ShouldBe(updated);
    }

    /// <summary>
    /// Review 0001 fixes, minor 3: the pinned file, checked again, is now a script or gives no version. The card says so
    /// in its own words (design answers M-2), not as Changed or Not safe for another reason, and every turn is blocked.
    /// </summary>
    [Theory]
    [InlineData("refused_script", RuntimeTrust.Script)]
    [InlineData("refused_no_version", RuntimeTrust.NoVersion)]
    public async Task A_pinned_binary_that_is_now_a_script_or_gives_no_version_says_so(string code, RuntimeTrust trust)
    {
        await _fixture.StartAsync();
        Provider.CheckResult = code;
        await _fixture.RestartAsync();

        ProviderCard card = await CardAsync();
        (card.Runtime!.Trust, card.Runtime.ProblemCode, card.Connection).ShouldBe((trust, code, ProviderConnection.RuntimeNotTrusted));
    }

    /// <summary>AC-3, at spawn: the adapter refuses a changed file; Core checks again and the card says Changed.</summary>
    [Fact]
    public async Task A_binary_changed_at_spawn_ends_the_turn_and_the_card_shows_changed()
    {
        await _fixture.StartAsync();
        Provider.Enqueue(FakeTurn.Fails(RunErrorKind.RuntimeNotTrusted, retryable: false, code: "runtime_changed"));
        Provider.CheckResult = "runtime_changed";
        using ManualResetEventSlim shown = new();
        Provider.CheckStarted = () => shown.Wait(Patience.Limit, CancellationToken.None);

        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);

        // The card changes after the thread's end is published (corrections log 35): held back here until the end has been seen, so it is waited for.
        Task<ProviderCard> changed = CardWhenAsync(found => found.Runtime?.Trust != RuntimeTrust.Trusted);
        shown.Set();
        RuntimeCard card = (await changed).Runtime!;
        card.Trust.ShouldBe(RuntimeTrust.Changed);
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.RuntimeNotTrusted);
        Provider.Requests.Count.ShouldBe(1);
    }

    /// <summary>
    /// The second review (pending the owner's review): settings the adapter found at spawn that it cannot check
    /// (infosec F11) leave the card saying the check failed, with that code, instead of Ready, and block the next
    /// send until "Check again" runs the preflight again.
    /// </summary>
    [Fact]
    public async Task Settings_refused_at_spawn_fail_the_cards_check_until_it_is_checked_again()
    {
        await _fixture.StartAsync();
        Provider.Enqueue(FakeTurn.Fails(RunErrorKind.RuntimeManaged, retryable: false, code: "managed_settings"));

        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);

        // The card changes after the thread's end is published (ThreadEngine), so it is waited for, not read once (corrections log 35).
        RuntimeCard card = (await CardWhenAsync(found => found.Runtime?.Trust != RuntimeTrust.Trusted)).Runtime!;
        (card.Trust, card.ProblemCode).ShouldBe((RuntimeTrust.PreflightFailed, "managed_settings"));
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.RuntimeNotTrusted);

        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
    }

    /// <summary>
    /// Feature 0017, D-24: a blocking refusal at spawn shows Blocked without naming the files stored from the preflight,
    /// which are another check's.
    /// </summary>
    [Fact]
    public async Task A_blocking_refusal_at_spawn_names_no_stored_file()
    {
        Provider.PreflightResult = new PreflightResult(
            Passed: false, FakeProvider.UnexpectedFileCode, WorktreeIsolationChecked: true, PreflightStrayFiles.Of(["repo/new-cache.json"]));
        await _fixture.StartAsync();
        await _fixture.Engine.Providers.AllowUnexpectedFileAsync(Fake, (await CardAsync()).Runtime!.UnexpectedFileSet!, Token);
        Provider.Enqueue(FakeTurn.Fails(RunErrorKind.RuntimeManaged, retryable: false, code: FakeProvider.BlockingPreflightCode));

        await _fixture.RunThreadAsync(state: ThreadState.Failed);

        RuntimeCard card = (await CardWhenAsync(found => found.Runtime?.Trust != RuntimeTrust.Trusted)).Runtime!;
        (card.Trust, card.ProblemCode, card.UnexpectedFile, card.UnexpectedFileMore)
            .ShouldBe((RuntimeTrust.Blocked, FakeProvider.BlockingPreflightCode, (string?)null, 0));
    }

    /// <summary>AC-4 and O-2 b: an untested version is blocked with only its version run started; "Use this version anyway" preflights it and unblocks that pin only.</summary>
    [Fact]
    public async Task An_untested_version_is_blocked()
    {
        RuntimePin untested = FakeProvider.Pin(version: "9.9.9");
        Provider.Resolution = FakeProvider.Resolved(untested);
        await _fixture.StartAsync();

        ProviderCard card = await CardAsync();
        card.Runtime!.Trust.ShouldBe(RuntimeTrust.Untested);
        card.Runtime.IsTestedVersion.ShouldBeFalse();
        card.Runtime.CanAllowUntested.ShouldBeTrue();
        card.Connection.ShouldBe(ProviderConnection.RuntimeNotTrusted);
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        Provider.Spawns.ShouldBe(1);
        Provider.Preflights.ShouldBeEmpty();

        await _fixture.Engine.Providers.AllowUntestedRuntimeAsync(Fake, Token);

        Provider.Preflights.ShouldBe([untested]);
        card = await CardAsync();
        card.Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
        card.Runtime.CanAllowUntested.ShouldBeFalse();
        StoredSetting().UntestedAllowed.ShouldBeTrue();
        await _fixture.RunThreadAsync();
        Provider.Requests.ShouldHaveSingleItem().Runtime.ShouldBe(untested);
        Provider.Requests[0].RuntimeUntestedAllowed.ShouldBeTrue();

        // Any resolution clears the allowance, even one that finds the same file.
        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Untested);
        StoredSetting().UntestedAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task An_untested_version_whose_preflight_fails_stays_blocked()
    {
        Provider.Resolution = FakeProvider.Resolved(FakeProvider.Pin(version: "9.9.9"));
        Provider.PreflightResult = new PreflightResult(Passed: false, "init_tools");
        await _fixture.StartAsync();

        await _fixture.Engine.Providers.AllowUntestedRuntimeAsync(Fake, Token);

        RuntimeCard card = (await CardAsync()).Runtime!;
        card.Trust.ShouldBe(RuntimeTrust.PreflightFailed);
        card.ProblemCode.ShouldBe("init_tools");
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Allowing_is_refused_for_a_tested_version()
    {
        await _fixture.StartAsync();

        await _fixture.Engine.Providers.AllowUntestedRuntimeAsync(Fake, Token);

        Provider.Preflights.Count.ShouldBe(1);
        StoredSetting().UntestedAllowed.ShouldBeFalse();
    }

    /// <summary>AC-5: one preflight per pin and contract version; a second turn does not run it; a new contract or a re-resolve does.</summary>
    [Fact]
    public async Task The_preflight_runs_once_per_pin_and_contract()
    {
        await _fixture.StartAsync();
        Provider.Spawns.ShouldBe(2); // the version run and the preflight, right after the first resolution

        await _fixture.RunThreadAsync();
        await _fixture.RunThreadAsync("Second");
        Provider.Spawns.ShouldBe(4);
        Provider.Preflights.Count.ShouldBe(1);

        await _fixture.RestartAsync();
        await _fixture.RunThreadAsync("After a restart");
        Provider.Preflights.Count.ShouldBe(1);

        // A new Saffron build with another spawn contract: the stored result no longer counts.
        Provider.RuntimeContractVersion = 3;
        await _fixture.RestartAsync();
        Provider.Preflights.Count.ShouldBe(1);
        (await CardAsync()).Connection.ShouldBe(ProviderConnection.Connected);
        await _fixture.RunThreadAsync("Under the new contract");
        await _fixture.RunThreadAsync("And again");
        Provider.Preflights.Count.ShouldBe(2);
        StoredSetting().ContractVersion.ShouldBe(3);

        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);
        Provider.Preflights.Count.ShouldBe(3);
        Provider.ResolveCalls.ShouldBe(2);
        Provider.Spawns.ShouldBe(2 + 3 + 3 + 2);
    }

    /// <summary>
    /// Issue #38 (spawn contract 12): Use this version anyway, given under the last contract, still stands after an update that raises
    /// it. The card does not ask again; the next send runs the check for the new contract by itself and goes on.
    /// </summary>
    [Fact]
    public async Task An_untested_version_already_allowed_stays_allowed_under_a_new_contract()
    {
        Provider.Resolution = FakeProvider.Resolved(FakeProvider.Pin(version: "9.9.9"));
        Provider.RuntimeContractVersion = 11;
        await _fixture.StartAsync();
        await _fixture.Engine.Providers.AllowUntestedRuntimeAsync(Fake, Token);
        int before = Provider.Preflights.Count;

        Provider.RuntimeContractVersion = 12;
        await _fixture.RestartAsync();

        ProviderCard updated = await CardAsync();
        updated.Connection.ShouldBe(ProviderConnection.Connected);
        updated.Runtime!.Trust.ShouldBe(RuntimeTrust.NotChecked);
        await _fixture.RunThreadAsync("After the update");
        Provider.Requests.ShouldHaveSingleItem().RuntimeUntestedAllowed.ShouldBeTrue();
        Provider.Preflights.Count.ShouldBe(before + 1);
        RuntimeSetting stored = StoredSetting();
        (stored.UntestedAllowed, stored.ContractVersion, stored.Preflight).ShouldBe((true, 12, PreflightOutcome.Passed));
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
    }

    [Fact]
    public async Task Two_turns_that_find_the_preflight_due_share_one_run()
    {
        await _fixture.StartAsync();
        Provider.RuntimeContractVersion = 3;
        await _fixture.RestartAsync();
        TurnGate preflight = new();
        Provider.PreflightGate = preflight;

        Task<StartThreadResult> first = _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "One", Token);
        await preflight.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);
        TaskCompletionSource shared = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.PreflightShared = () => shared.TrySetResult();
        Task<StartThreadResult> second = _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Two", Token);

        // The second start either shares the run that is held, as the engine says, or goes on without it: both definite.
        try
        {
            await Task.WhenAny(shared.Task, second).WaitAsync(Patience.Limit, Token);
        }
        catch (TimeoutException)
        {
            throw Patience.RanOut("the second start to share the preflight that was running", Patience.Limit);
        }

        second.IsCompleted.ShouldBeFalse();
        preflight.Release();

        (await first).ShouldBeOfType<ThreadStarted>();
        (await second).ShouldBeOfType<ThreadStarted>();
        Provider.Preflights.Count.ShouldBe(2); // one at the first start, one shared by the two turns
    }

    /// <summary>
    /// The second review: a send check that finds nothing blocking but no pin it may approve (here "Check again"
    /// replaced the pin while the turn's preflight ran, and the new pin's preflight has not run) refuses the send as
    /// not trusted. Before, it approved the send with no pin, and the adapter failed the turn instead.
    /// </summary>
    [Fact]
    public async Task A_send_with_nothing_blocking_but_no_approved_pin_is_refused_as_not_trusted()
    {
        await _fixture.StartAsync();
        Provider.RuntimeContractVersion = 3;
        await _fixture.RestartAsync();
        TurnGate firstPreflight = new();
        TurnGate secondPreflight = new();
        Provider.PreflightGate = firstPreflight;
        Task<StartThreadResult> started = _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "One", Token);
        await firstPreflight.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);

        RuntimePin replaced = FakeProvider.Pin(inode: 9999);
        Provider.PreflightGate = secondPreflight;
        Provider.Resolution = FakeProvider.Resolved(replaced);
        Task resolving = _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);
        await _fixture.CommittedAsync(() => StoredSetting().Pin == replaced, "the new pin stored");

        firstPreflight.Release();

        (await started.WaitAsync(TimeSpan.FromSeconds(20), Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        Provider.Requests.ShouldBeEmpty();
        secondPreflight.Release();
        await resolving.WaitAsync(TimeSpan.FromSeconds(20), Token);
    }

    /// <summary>AC-6: a preflight that fails hands no user message to any process.</summary>
    [Fact]
    public async Task A_failed_preflight_sends_no_message()
    {
        Provider.PreflightResult = new PreflightResult(Passed: false, "preflight_authenticated");
        await _fixture.StartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        card.Trust.ShouldBe(RuntimeTrust.PreflightFailed);
        card.ProblemCode.ShouldBe("preflight_authenticated");
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "A secret plan", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        Provider.Requests.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_preflight_due_at_a_turn_that_fails_refuses_the_turn_and_records_nothing()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        Provider.RuntimeContractVersion = 3;
        Provider.PreflightResult = new PreflightResult(Passed: false, "init_permission_mode");
        await _fixture.RestartAsync();
        string before = _fixture.Column("SELECT count(*) FROM event").Single();

        SendBlock block = await _fixture.Engine.Threads.SendAsync(thread, "A secret plan", Token);

        block.ShouldBe(SendBlock.RuntimeNotTrusted);
        Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT count(*) FROM event").ShouldBe([before]);
        (await CardAsync()).Runtime!.ProblemCode.ShouldBe("init_permission_mode");
    }

    /// <summary>Section 2.2: the keychain's "Try again" and "Unlock" no longer touch the runtime, and a turn's recheck starts nothing unless a preflight is due.</summary>
    [Fact]
    public async Task Try_again_and_unlock_start_nothing()
    {
        await _fixture.StartAsync();
        int spawns = Provider.Spawns;
        int checks = Provider.CheckCalls;

        await _fixture.Engine.Providers.RefreshAsync(Fake, mayPrompt: false, Token);
        await _fixture.Engine.Providers.RefreshAsync(Fake, mayPrompt: true, Token);
        await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token);
        await Provider.RequestedAsync(1);

        Provider.Spawns.ShouldBe(spawns + 1);
        Provider.CheckCalls.ShouldBe(checks);
    }

    /// <summary>Feature 0004, section 7.4 (D-29): whether the passed preflight ran the worktree canary is stored with it.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task Whether_the_preflight_checked_worktree_isolation_is_stored_with_its_result(bool passed, bool checkedWorktree, bool stored)
    {
        Provider.PreflightResult = new PreflightResult(passed, passed ? null : "preflight_isolation_hook", checkedWorktree);

        await _fixture.StartAsync();

        StoredSetting().WorktreeIsolationChecked.ShouldBe(stored);
    }

    /// <summary>DQ-56: a preflight the adapter says shows the program would load a project's own files is Blocked, not Check failed.</summary>
    [Fact]
    public async Task A_preflight_the_adapter_calls_blocking_shows_blocked_with_no_allowance()
    {
        Provider.PreflightResult = new PreflightResult(Passed: false, FakeProvider.BlockingPreflightCode);

        await _fixture.StartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.ProblemCode, card.CanAllowUntested).ShouldBe((RuntimeTrust.Blocked, FakeProvider.BlockingPreflightCode, false));
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
    }

    [Fact]
    public async Task Any_other_failed_preflight_is_check_failed()
    {
        Provider.PreflightResult = new PreflightResult(Passed: false, "init_tools");

        await _fixture.StartAsync();

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.PreflightFailed);
    }

    private RuntimeSetting StoredSetting() =>
        JsonSerializer.Deserialize(_fixture.Column("SELECT value_json FROM setting WHERE key = 'provider.fake.runtime'").Single(), EventJson.Default.RuntimeSetting)!;

    private async Task<ProviderCard> CardAsync() =>
        (await TurnTests.FirstAsync(_fixture.Engine.Providers.ObserveAsync(CancellationToken.None))).ShouldHaveSingleItem();

    /// <summary>The provider card once <paramref name="settled"/> holds for it; fails after ten seconds.</summary>
    private async Task<ProviderCard> CardWhenAsync(Func<ProviderCard, bool> settled)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        ProviderCard? last = null;
        try
        {
            await foreach (IReadOnlyList<ProviderCard> cards in _fixture.Engine.Providers.ObserveAsync(limit.Token))
            {
                last = cards.ShouldHaveSingleItem();
                if (settled(last))
                {
                    return last;
                }
            }
        }
        catch (OperationCanceledException) when (!Token.IsCancellationRequested)
        {
            // The limit: fall through to the failure below with the last card seen.
        }

        throw new ShouldAssertException($"The provider card did not settle within ten seconds; last seen: {last}");
    }
}
