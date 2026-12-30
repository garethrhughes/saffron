using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0031, AC-3 to AC-9 (ADR 0072): a thread allowance given on a command's card, the commands it then runs without a
/// card, its events, its withdrawal, and that it is the thread's own and kept across a restart. Round 2 (infosec I-1): every
/// command goes through Saffron's own run tool, the only calls allowances are consulted for.
/// </summary>
public sealed class ThreadAllowanceTests : IAsyncDisposable
{
    private const string Reading = "grep -rn Canaryneedle src | head -20";
    private const string Build = "go vet ./nothing 2>&1 | tail -5";

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public ThreadAllowanceTests()
    {
        _fixture = new() { WrapStore = inner => _store = new InterceptingStore(inner) };
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>One call of the run tool and the reply the agent gets.</summary>
    private sealed class RunCall(string callId, string command, PermissionFlags flags = PermissionFlags.None)
    {
        public PermissionRequest Request { get; } = FakeAsk.Command(callId, command, flags: flags).Request;

        public TaskCompletionSource<CommandReply> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<CommandReply> Replied => Reply.Task;

        public async Task RunAsync(ITurnHost host, CancellationToken cancellationToken)
        {
            try
            {
                Reply.TrySetResult(await host.RunCommandAsync(Request, timeout: null, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                Reply.TrySetCanceled(cancellationToken);
            }
        }

        public ToolCallStarted Started => new(Request.CallId, Request.Tool, Request.Effect, Request.Target, Request.InputJson, Request.Verdict);

        public ToolResult Result => new(Request.CallId, ToolOutcome.Succeeded, "ok", OmittedBlocks: 0);
    }

    private static RunCall Run(string callId, string command, PermissionFlags flags = PermissionFlags.None) => new(callId, command, flags);

    /// <summary>A turn that runs <paramref name="calls"/> one after another through the run tool.</summary>
    private static FakeTurn Running(params RunCall[] calls)
    {
        FakeTurn turn = new FakeTurn().Session();
        foreach (RunCall call in calls)
        {
            turn.Emit(call.Started).Host(call.RunAsync).Emit(call.Result);
        }

        return turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
    }

    private async Task<(ThreadId Thread, ThreadView View)> WaitingAsync(RunCall call)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Running(call));
        ThreadId thread = await _fixture.StartThreadAsync("Look around");
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        return (thread, view);
    }

    /// <summary>Gives the thread <paramref name="command"/>'s allowance from its card and waits for the turn to end.</summary>
    private async Task<(ThreadId Thread, ThreadView View)> GivenAsync(string command)
    {
        RunCall first = Run("c1", command);
        (ThreadId thread, ThreadView view) = await WaitingAsync(first);
        (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        (await first.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
        await view.WaitForStateAsync(ThreadState.Done);
        return (thread, view);
    }

    /// <summary>Sends a turn that runs <paramref name="call"/>.</summary>
    private async Task SendAsync(ThreadId thread, RunCall call)
    {
        _fixture.Provider.Enqueue(Running(call));
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
    }

    // AC-3

    [Fact]
    public async Task A_reading_command_that_is_not_plain_offers_reading_in_place_of_always_allow()
    {
        (_, ThreadView view) = await WaitingAsync(Run("c1", Reading));
        await using (view)
        {
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.None, (ThreadAllowance?)ThreadAllowance.Reading));
        }
    }

    [Fact]
    public async Task A_plain_reading_command_offers_always_allow_and_reading()
    {
        (_, ThreadView view) = await WaitingAsync(Run("c1", "ls -la"));
        await using (view)
        {
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.Exact, (ThreadAllowance?)ThreadAllowance.Reading));
        }
    }

    [Fact]
    public async Task A_build_offers_builds_and_tests()
    {
        (_, ThreadView view) = await WaitingAsync(Run("c1", Build));
        await using (view)
        {
            view.Approval!.Allowance.ShouldBe(ThreadAllowance.BuildsAndTests);
        }
    }

    [Fact]
    public async Task A_command_no_allowance_covers_offers_none()
    {
        (_, ThreadView view) = await WaitingAsync(Run("c1", "npm install --save-dev msw"));
        await using (view)
        {
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.Exact, (ThreadAllowance?)null));
        }

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.allowance'), 'none') FROM event WHERE kind = 'request'").ShouldBe(["none"]);
    }

    [Fact]
    public async Task The_request_names_the_offered_allowance()
    {
        (_, ThreadView view) = await WaitingAsync(Run("c1", Build));
        await view.DisposeAsync();

        _fixture.Column("SELECT json_extract(payload_json, '$.allowance') FROM event WHERE kind = 'request'").ShouldBe(["builds_and_tests"]);
    }

    // AC-4 and AC-7

    [Fact]
    public async Task Allow_for_this_thread_runs_the_command_and_stores_the_allowance_with_the_thread()
    {
        (_, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            view.Composer!.Allowances.ShouldBe([ThreadAllowance.Reading]);
            view.ToolCalls.Single().Decision.ShouldBe(ToolCallDecision.AllowedByThreadAllowance);
        }

        _fixture.Column("SELECT allowance FROM thread_allowance").ShouldBe(["reading"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'allowance_given'").ShouldBe(["{\"allowance\":\"reading\"}"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.by') || '/' || json_extract(payload_json, '$.scope') || '/' || json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision'")
            .ShouldBe(["user/thread/allowance:reading"]);
        _fixture.Column("SELECT count(*) FROM permission_rule").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_later_covered_command_runs_with_no_card_by_the_allowances_rule()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            RunCall later = Run("c2", "sed -n '10,40p' file.cs | head");
            await SendAsync(thread, later);
            (await later.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
            await view.WaitForTurnAsync(2, ThreadState.Done);
            view.ToolCalls[^1].Decision.ShouldBe(ToolCallDecision.AllowedByThreadAllowance);
        }

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["1"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.by') || '/' || json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision' ORDER BY seq")
            .ShouldBe(["user/allowance:reading", "thread_allowance/allowance:reading"]);
    }

    [Fact]
    public async Task Builds_and_tests_covers_a_later_reading_command()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Build);
        await using (view)
        {
            RunCall later = Run("c2", "ls dir/*.cs");
            await SendAsync(thread, later);
            (await later.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
            await view.WaitForTurnAsync(2, ThreadState.Done);
        }

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task Reading_does_not_cover_a_later_build()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            await SendAsync(thread, Run("c2", Build));
            await view.WaitForAsync(seen => seen.Approval is not null);
            view.Approval!.Allowance.ShouldBe(ThreadAllowance.BuildsAndTests);
        }
    }

    [Fact]
    public async Task A_command_in_another_thread_still_asks()
    {
        (_, ThreadView view) = await GivenAsync(Reading);
        await view.DisposeAsync();

        RunCall other = Run("c2", Reading);
        _fixture.Provider.Enqueue(Running(other));
        ThreadId second = await _fixture.StartThreadAsync("Another");
        await using ThreadView otherView = _fixture.Observe(second);
        await otherView.WaitForAsync(seen => seen.Approval is not null);
        other.Replied.IsCompleted.ShouldBeFalse();
        otherView.Composer!.Allowances.ShouldBeEmpty();
    }

    [Fact]
    public async Task Allow_for_this_thread_on_a_card_that_offers_none_allows_once_and_gives_nothing()
    {
        RunCall ask = Run("c1", "touch made.txt");
        (ThreadId thread, ThreadView view) = await WaitingAsync(ask);
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token);
            (await ask.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
            await view.WaitForStateAsync(ThreadState.Done);
            view.Composer!.Allowances.ShouldBeEmpty();
        }

        _fixture.Column("SELECT count(*) FROM thread_allowance").ShouldBe(["0"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.scope') FROM event WHERE kind = 'decision'").ShouldBe(["once"]);
    }

    // AC-5

    [Fact]
    public async Task A_covered_command_that_asks_for_the_network_still_asks_for_the_network()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Build);
        await using (view)
        {
            RunCall networked = Run("c2", "dotnet restore", flags: PermissionFlags.Network);
            await SendAsync(thread, networked);
            await view.WaitForAsync(seen => seen.Approval is not null);
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.Network, (ThreadAllowance?)null));
            networked.Replied.IsCompleted.ShouldBeFalse();
        }
    }

    // AC-6 and AC-7

    [Fact]
    public async Task A_withdrawn_allowance_asks_again_for_the_next_command()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            (await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.Reading, Token)).ShouldBeTrue();
            await view.WaitForAsync(seen => seen.Composer!.Allowances.Count == 0);

            RunCall later = Run("c2", Reading);
            await SendAsync(thread, later);
            await view.WaitForAsync(seen => seen.Approval is not null);
            later.Replied.IsCompleted.ShouldBeFalse();
        }

        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'allowance_withdrawn'").ShouldBe(["{\"allowance\":\"reading\"}"]);
        _fixture.Column("SELECT count(*) FROM thread_allowance").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Withdrawing_an_allowance_the_thread_does_not_hold_changes_nothing()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await view.DisposeAsync();

        (await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.BuildsAndTests, Token)).ShouldBeFalse();
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'allowance_withdrawn'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_restart_keeps_the_threads_allowances()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Build);
        await view.DisposeAsync();

        await _fixture.RestartAsync();

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Composer is not null);
        again.Composer!.Allowances.ShouldBe([ThreadAllowance.BuildsAndTests]);
        RunCall later = Run("c2", Build);
        await SendAsync(thread, later);
        (await later.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task The_event_log_names_the_allowance_only()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await view.DisposeAsync();
        await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.Reading, Token);

        IReadOnlyList<EventLogRow> rows = (await _fixture.Engine.Threads.ReadOlderEventsAsync(thread, long.MaxValue, 200, Token)).Rows;
        rows.Where(row => row.Kind is "allowance_given" or "allowance_withdrawn")
            .Select(row => row.Kind + ":" + string.Join(",", row.Fields.Select(field => field.Name + "=" + field.Value)))
            .ShouldBe(["allowance_given:allowance=reading", "allowance_withdrawn:allowance=reading"]);
    }

    [Fact]
    public async Task No_command_text_reaches_the_apps_logs()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            RunCall later = Run("c2", Reading);
            await SendAsync(thread, later);
            await later.Replied.WaitAsync(Token);
            await view.WaitForTurnAsync(2, ThreadState.Done);
        }

        await _fixture.CloseAsync();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "Canaryneedle").ShouldBeEmpty();
    }

    // AC-8

    [Fact]
    public async Task A_new_thread_starts_with_no_allowance()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync("Hello");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Composer is not null);

        view.Composer!.Allowances.ShouldBeEmpty();
    }

    // Round 2 (reviewer suggestion R6): giving an allowance settles the thread's other waiting commands it now covers.
    [Fact]
    public async Task Giving_an_allowance_settles_the_other_waiting_commands_it_covers()
    {
        RunCall first = Run("c1", Reading);
        RunCall covered = Run("c2", "cat notes.txt | head");
        RunCall other = Run("c3", "touch made.txt");
        TaskCompletionSource firstShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session().Emit(first.Started).Emit(covered.Started).Emit(other.Started)
            .Host(async (host, cancellationToken) =>
            {
                Task running = first.RunAsync(host, cancellationToken);
                await firstShown.Task.WaitAsync(cancellationToken);
                await Task.WhenAll(running, covered.RunAsync(host, cancellationToken), other.RunAsync(host, cancellationToken));
            })
            .Emit(first.Result).Emit(covered.Result).Emit(other.Result)
            .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Look around");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        long firstRequest = view.Approval!.RequestSeq;
        firstShown.SetResult();
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 2 });

        await _fixture.Engine.Threads.AnswerAsync(thread, firstRequest, ApprovalAnswer.AllowForThread, note: null, Token);

        (await covered.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 0, Input: "touch made.txt" });
        other.Replied.IsCompleted.ShouldBeFalse();
        _fixture.Column("SELECT json_extract(payload_json, '$.call_id') || '/' || json_extract(payload_json, '$.by') || '/' || json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision' ORDER BY seq")
            .ShouldBe(["c1/user/allowance:reading", "c2/thread_allowance/allowance:reading"]);
    }

    // Feature 0037, AC-14: settled by the allowance, the last of them takes the notification away.
    [Fact]
    public async Task An_allowance_that_settles_every_waiting_command_takes_the_notification_away()
    {
        RunCall first = Run("c1", Reading);
        RunCall covered = Run("c2", "cat notes.txt | head");
        TaskCompletionSource bothSettled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int settled = 0;
        _fixture.Signals.NotificationSettled = () =>
        {
            if (Interlocked.Increment(ref settled) == 2)
            {
                bothSettled.SetResult();
            }
        };
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(first.Started).Emit(covered.Started)
            .Host((host, cancellationToken) => Task.WhenAll(first.RunAsync(host, cancellationToken), covered.RunAsync(host, cancellationToken)))
            .Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync("Look around");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 1 });
        await bothSettled.Task.WaitAsync(Patience.Limit, Token);
        _fixture.Notifier.Showing.Count.ShouldBe(1);

        await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token);

        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    // Round 3 (reviewer B5): giving Reading leaves a waiting build's card, which Reading does not cover.
    [Fact]
    public async Task Giving_reading_leaves_a_waiting_builds_card()
    {
        RunCall first = Run("c1", Reading);
        RunCall build = Run("c2", Build);
        TaskCompletionSource firstShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session().Emit(first.Started).Emit(build.Started)
            .Host(async (host, cancellationToken) =>
            {
                Task running = first.RunAsync(host, cancellationToken);
                await firstShown.Task.WaitAsync(cancellationToken);
                await Task.WhenAll(running, build.RunAsync(host, cancellationToken));
            })
            .Emit(first.Result).Emit(build.Result)
            .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Look around");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        long firstRequest = view.Approval!.RequestSeq;
        firstShown.SetResult();
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 1 });

        (await _fixture.Engine.Threads.AnswerAsync(thread, firstRequest, ApprovalAnswer.AllowForThread, note: null, Token)).ShouldBe(AnswerResult.Accepted);

        (await first.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 0, Input: Build });
        build.Replied.IsCompleted.ShouldBeFalse();
    }

    // Round 3 (reviewer B5): giving an allowance settles only its own thread's waiting commands.
    [Fact]
    public async Task Giving_an_allowance_leaves_a_covered_card_in_another_thread()
    {
        RunCall first = Run("c1", Reading);
        (ThreadId thread, ThreadView view) = await WaitingAsync(first);
        await using (view)
        {
            RunCall other = Run("c2", Reading);
            _fixture.Provider.Enqueue(Running(other));
            ThreadId second = await _fixture.StartThreadAsync("Another");
            await using ThreadView otherView = _fixture.Observe(second);
            await otherView.WaitForAsync(seen => seen.Approval is not null);

            (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token)).ShouldBe(AnswerResult.Accepted);

            (await first.Replied.WaitAsync(Token)).Allowed.ShouldBeTrue();
            other.Replied.IsCompleted.ShouldBeFalse();
            otherView.Approval.ShouldNotBeNull();
        }
    }

    // Round 3 (reviewer B6): the engine asks the fixture's fixed set of system programs, not the host's folders.
    [Fact]
    public async Task A_reading_program_the_system_folders_do_not_hold_is_offered_no_allowance()
    {
        _fixture.Programs = new SystemPrograms(() => [], FakeCommandSandbox.HostPlatform, path => path is "/usr/bin/head");

        (_, ThreadView view) = await WaitingAsync(Run("c1", "cat notes.txt | head"));
        await using (view)
        {
            view.Approval!.Allowance.ShouldBeNull();
        }
    }

    // Feature 0054, AC-4: the engine's own lookup has the sandbox's folders and the user's toolchain folders, which go ahead of them.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_reading_program_is_offered_an_allowance_unless_a_listed_toolchain_folder_has_its_own(bool shadowed)
    {
        _fixture.Programs = null;
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string toolchain = Directory.CreateDirectory(Path.Combine(_fixture.HomeDirectory, ".dotnet")).FullName;
        if (shadowed)
        {
            await File.WriteAllTextAsync(Path.Combine(toolchain, "cat"), string.Empty, Token);
        }

        // The host's /usr/bin/cat or /bin/cat is all that is looked at: what it has in /usr/local/bin is its own.
        _fixture.CommandSandbox.Platform = FakeCommandSandbox.HostPlatform with { AheadOfSystem = [] };

        (_, ThreadView view) = await WaitingAsync(Run("c1", "cat notes.txt"));
        await using (view)
        {
            (view.Approval!.Allowance is not null).ShouldBe(!shadowed);
        }
    }

    // Round 2 (infosec L-4): the card names the folder a command starts in when it is not the working folder.
    [Fact]
    public async Task A_card_names_the_folder_the_command_starts_in_when_it_is_not_the_working_folder()
    {
        RunCall moving = Run("c1", "mkdir -p sub && cd sub");
        RunCall after = Run("c2", "touch made.txt");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Running(moving, after));
        ThreadId thread = await _fixture.StartThreadAsync("Look around");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        view.Approval!.StartFolder.ShouldBeNull();

        await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        await moving.Replied.WaitAsync(Token);
        await view.WaitForAsync(seen => seen.Approval is { Input: "touch made.txt" });

        view.Approval!.StartFolder.ShouldBe("sub");
    }

    // Round 2 (infosec L-6): a withdrawal that cannot be saved stays withdrawn in memory, is shown, and is tried again.
    [Fact]
    public async Task A_withdrawal_whose_write_fails_once_is_tried_again_at_once()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            _store!.FailWrite = command => command.Ops.OfType<WithdrawThreadAllowance>().Any();

            (await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.Reading, Token)).ShouldBeTrue();
            view.Composer!.AllowancesNotSaved.ShouldBeEmpty();
        }

        _fixture.Column("SELECT count(*) FROM thread_allowance").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_withdrawal_that_cannot_be_saved_stays_withdrawn_and_is_shown()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            FailEveryWithdrawal();

            (await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.Reading, Token)).ShouldBeFalse();
            await view.WaitForAsync(seen => seen.Composer!.AllowancesNotSaved.Count == 1);
            view.Composer!.Allowances.ShouldBeEmpty();

            RunCall later = Run("c2", Reading);
            await SendAsync(thread, later);
            await view.WaitForAsync(seen => seen.Approval is not null);
            later.Replied.IsCompleted.ShouldBeFalse();
        }

        _fixture.Column("SELECT count(*) FROM thread_allowance").ShouldBe(["1"]);
    }

    [Fact]
    public async Task Trying_again_saves_a_withdrawal_that_was_not_saved()
    {
        (ThreadId thread, ThreadView view) = await GivenAsync(Reading);
        await using (view)
        {
            FailEveryWithdrawal();
            (await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.Reading, Token)).ShouldBeFalse();
            _store!.BeforeWrite = null;
            _store.FailWrite = null;

            (await _fixture.Engine.Threads.WithdrawAllowanceAsync(thread, ThreadAllowance.Reading, Token)).ShouldBeTrue();
            await view.WaitForAsync(seen => seen.Composer!.AllowancesNotSaved.Count == 0);
        }

        _fixture.Column("SELECT count(*) FROM thread_allowance").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'allowance_withdrawn'").ShouldBe(["1"]);
    }

    /// <summary>Every write that withdraws an allowance fails, as a database that refuses it would.</summary>
    private void FailEveryWithdrawal()
    {
        InterceptingStore store = _store!;
        store.BeforeWrite = command =>
        {
            if (command.Ops.OfType<WithdrawThreadAllowance>().Any())
            {
                store.FailWrite = _ => true;
            }
        };
    }
}
