using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0031, AC-3 to AC-9 (ADR 0072): a thread allowance given on a command's card, the commands it then runs without a
/// card, its events, its withdrawal, and that it is the thread's own and kept across a restart.
/// </summary>
public sealed class ThreadAllowanceTests : IAsyncDisposable
{
    private const string Reading = "grep -rn Canaryneedle src | head -20";
    private const string Build = "dotnet build path 2>&1 | tail -5";

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ToolCallStarted Started(FakeAsk ask) =>
        new(ask.Request.CallId, ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict);

    private static FakeTurn Asking(FakeAsk ask) => new FakeTurn().Session()
        .Emit(Started(ask))
        .Ask(ask)
        .Emit(new ToolResult(ask.Request.CallId, ToolOutcome.Succeeded, "ok", OmittedBlocks: 0))
        .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());

    private async Task<(ThreadId Thread, ThreadView View)> WaitingAsync(FakeAsk ask)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Asking(ask));
        ThreadId thread = await _fixture.StartThreadAsync("Look around");
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        return (thread, view);
    }

    /// <summary>Gives the thread <paramref name="command"/>'s allowance from its card and waits for the turn to end.</summary>
    private async Task<(ThreadId Thread, ThreadView View)> GivenAsync(string command)
    {
        FakeAsk first = FakeAsk.Command("c1", command);
        (ThreadId thread, ThreadView view) = await WaitingAsync(first);
        (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        (await first.Decided.WaitAsync(Token)).ShouldBeOfType<PermissionAllowed>();
        await view.WaitForStateAsync(ThreadState.Done);
        return (thread, view);
    }

    /// <summary>Sends a turn that runs <paramref name="ask"/>.</summary>
    private async Task SendAsync(ThreadId thread, FakeAsk ask)
    {
        _fixture.Provider.Enqueue(Asking(ask));
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
    }

    // AC-3

    [Fact]
    public async Task A_reading_command_that_is_not_plain_offers_reading_in_place_of_always_allow()
    {
        (_, ThreadView view) = await WaitingAsync(FakeAsk.Command("c1", Reading));
        await using (view)
        {
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.None, (ThreadAllowance?)ThreadAllowance.Reading));
        }
    }

    [Fact]
    public async Task A_plain_reading_command_offers_always_allow_and_reading()
    {
        (_, ThreadView view) = await WaitingAsync(FakeAsk.Command("c1", "ls -la"));
        await using (view)
        {
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.Exact, (ThreadAllowance?)ThreadAllowance.Reading));
        }
    }

    [Fact]
    public async Task A_build_offers_builds_and_tests()
    {
        (_, ThreadView view) = await WaitingAsync(FakeAsk.Command("c1", Build));
        await using (view)
        {
            view.Approval!.Allowance.ShouldBe(ThreadAllowance.BuildsAndTests);
        }
    }

    [Fact]
    public async Task A_command_no_allowance_covers_offers_none()
    {
        (_, ThreadView view) = await WaitingAsync(FakeAsk.Command("c1", "npm install --save-dev msw"));
        await using (view)
        {
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.Exact, (ThreadAllowance?)null));
        }

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.allowance'), 'none') FROM event WHERE kind = 'request'").ShouldBe(["none"]);
    }

    [Fact]
    public async Task The_request_names_the_offered_allowance()
    {
        (_, ThreadView view) = await WaitingAsync(FakeAsk.Command("c1", Build));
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
            FakeAsk later = FakeAsk.Command("c2", "sed -n '10,40p' file.cs | head");
            await SendAsync(thread, later);
            (await later.Decided.WaitAsync(Token)).ShouldBeOfType<PermissionAllowed>();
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
            FakeAsk later = FakeAsk.Command("c2", "ls dir/*.cs");
            await SendAsync(thread, later);
            (await later.Decided.WaitAsync(Token)).ShouldBeOfType<PermissionAllowed>();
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
            await SendAsync(thread, FakeAsk.Command("c2", Build));
            await view.WaitForAsync(seen => seen.Approval is not null);
            view.Approval!.Allowance.ShouldBe(ThreadAllowance.BuildsAndTests);
        }
    }

    [Fact]
    public async Task A_command_in_another_thread_still_asks()
    {
        (_, ThreadView view) = await GivenAsync(Reading);
        await view.DisposeAsync();

        FakeAsk other = FakeAsk.Command("c2", Reading);
        _fixture.Provider.Enqueue(Asking(other));
        ThreadId second = await _fixture.StartThreadAsync("Another");
        await using ThreadView otherView = _fixture.Observe(second);
        await otherView.WaitForAsync(seen => seen.Approval is not null);
        other.Decided.IsCompleted.ShouldBeFalse();
        otherView.Composer!.Allowances.ShouldBeEmpty();
    }

    [Fact]
    public async Task Allow_for_this_thread_on_a_card_that_offers_none_allows_once_and_gives_nothing()
    {
        FakeAsk ask = FakeAsk.Command("c1", "npm install --save-dev msw");
        (ThreadId thread, ThreadView view) = await WaitingAsync(ask);
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token);
            (await ask.Decided.WaitAsync(Token)).ShouldBeOfType<PermissionAllowed>();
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
            FakeAsk networked = FakeAsk.Command("c2", "dotnet restore", flags: PermissionFlags.Network);
            await SendAsync(thread, networked);
            await view.WaitForAsync(seen => seen.Approval is not null);
            (view.Approval!.Offer, view.Approval.Allowance).ShouldBe((ApprovalOfferKind.Network, (ThreadAllowance?)null));
            networked.Decided.IsCompleted.ShouldBeFalse();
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

            FakeAsk later = FakeAsk.Command("c2", Reading);
            await SendAsync(thread, later);
            await view.WaitForAsync(seen => seen.Approval is not null);
            later.Decided.IsCompleted.ShouldBeFalse();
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
        FakeAsk later = FakeAsk.Command("c2", Build);
        await SendAsync(thread, later);
        (await later.Decided.WaitAsync(Token)).ShouldBeOfType<PermissionAllowed>();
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
            FakeAsk later = FakeAsk.Command("c2", Reading);
            await SendAsync(thread, later);
            await later.Decided.WaitAsync(Token);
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
}
