using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Delta 2026-12-01: a row keeps who decided its call (DQ-41), a fixed rule's no is Refused, not Denied (DQ-58), and a
/// thread closed while a request waited fails with its own kind (DQ-42). Live and as read back from the store.
/// </summary>
public sealed class DecisionWordsTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ToolCallStarted Started(FakeAsk ask) =>
        new(ask.Request.CallId, ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict);

    private static FakeTurn Turn(FakeAsk ask, ToolOutcome outcome, string output) =>
        new FakeTurn().Session().Emit(Started(ask)).Ask(ask).Emit(new ToolResult(ask.Request.CallId, outcome, output, 0)).Emit(new TurnCompleted());

    /// <summary>Answers the one request of a new thread, waits for Done, and returns the row live and as read back.</summary>
    private async Task<(ToolCallItem Live, ToolCallItem Stored)> AnsweredAsync(ApprovalAnswer answer, ToolOutcome outcome, string output)
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", "ls");
        _fixture.Provider.Enqueue(Turn(ask, outcome, output));
        ThreadId thread = await _fixture.StartThreadAsync("List");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, answer, null, Token);
        await view.WaitForStateAsync(ThreadState.Done);
        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Header is not null);
        return (view.ToolCalls.ShouldHaveSingleItem(), later.ToolCalls.ShouldHaveSingleItem());
    }

    [Fact]
    public async Task A_command_allowed_once_says_so_live_and_when_read_back()
    {
        (ToolCallItem live, ToolCallItem stored) = await AnsweredAsync(ApprovalAnswer.AllowOnce, ToolOutcome.Succeeded, "a.txt");

        (live.Status, live.Decision).ShouldBe((ToolCallStatus.Succeeded, ToolCallDecision.AllowedOnce));
        stored.ShouldBe(live);
    }

    [Fact]
    public async Task A_command_always_allowed_says_so_live_and_when_read_back()
    {
        (ToolCallItem live, ToolCallItem stored) = await AnsweredAsync(ApprovalAnswer.AlwaysAllow, ToolOutcome.Succeeded, "a.txt");

        (live.Status, live.Decision).ShouldBe((ToolCallStatus.Succeeded, ToolCallDecision.AlwaysAllowed));
        stored.ShouldBe(live);
    }

    [Fact]
    public async Task A_command_the_user_denied_is_denied_by_you_live_and_when_read_back()
    {
        (ToolCallItem live, ToolCallItem stored) = await AnsweredAsync(ApprovalAnswer.Deny, ToolOutcome.Denied, "The user denied this.");

        (live.Status, live.Decision).ShouldBe((ToolCallStatus.Denied, ToolCallDecision.DeniedByYou));
        stored.ShouldBe(live);
    }

    [Fact]
    public async Task A_command_a_thread_rule_allows_says_always_allowed()
    {
        await _fixture.StartAsync();
        FakeAsk first = FakeAsk.Command("c1", "ls");
        _fixture.Provider.Enqueue(Turn(first, ToolOutcome.Succeeded, "a.txt"));
        ThreadId thread = await _fixture.StartThreadAsync("List");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, null, Token);
        await view.WaitForStateAsync(ThreadState.Done);

        FakeAsk again = FakeAsk.Command("c2", "ls");
        _fixture.Provider.Enqueue(Turn(again, ToolOutcome.Succeeded, "a.txt"));
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(2, ThreadState.Done);

        view.ToolCalls.Select(call => call.Decision).ShouldBe([ToolCallDecision.AlwaysAllowed, ToolCallDecision.AlwaysAllowed]);
    }

    [Fact]
    public async Task A_git_commit_is_refused_not_denied_live_and_when_read_back()
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", "git commit -m wip");
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Ask(ask).Emit(new ToolResult("c1", ToolOutcome.Denied, "refused", 0)).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Commit it");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Header is not null);

        ToolCallItem live = view.ToolCalls.ShouldHaveSingleItem();
        (live.Status, live.Decision).ShouldBe((ToolCallStatus.Refused, ToolCallDecision.None));
        // Feature 0047, D-2: the row draws Saffron's own sentence, never what the agent is told; opened, it shows that.
        live.Why.ShouldBe(new WhyLines("Saffron makes commits and pushes itself. Agents can't."));
        live.Tail.ShouldBe(PermissionMessages.GitPublish);
        live.Opened.ShouldBe(new WhyOpened(PermissionMessages.GitPublish, "Saffron makes commits and pushes itself."));
        later.ToolCalls.ShouldHaveSingleItem().ShouldBe(live);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result'").ShouldBe(["refused"]);
    }

    [Fact]
    public async Task A_git_command_saffron_cannot_read_is_refused_with_saffrons_own_tail()
    {
        // Review 0001, design answers m-3: the row draws Saffron's sentence, not the agent's instruction to run git alone.
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", "git branch x");
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Ask(ask).Emit(new ToolResult("c1", ToolOutcome.Denied, "refused", 0)).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Branch it");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        ToolCallItem refused = view.ToolCalls.ShouldHaveSingleItem();
        refused.Status.ShouldBe(ToolCallStatus.Refused);
        refused.Why.ShouldBe(new WhyLines("Saffron can't tell that this use of git only reads, so it didn't run it."));
        refused.Tail.ShouldBe(PermissionMessages.GitForm);
        refused.Opened.ShouldBe(new WhyOpened(PermissionMessages.GitForm));
    }

    [Fact]
    public async Task Quitting_while_a_request_waits_fails_the_thread_as_closed_while_waiting()
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", "ls");
        _fixture.Provider.Enqueue(Turn(ask, ToolOutcome.Succeeded, "a.txt"));
        ThreadId thread = await _fixture.StartThreadAsync("List");
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
        }

        await _fixture.RestartAsync();

        _fixture.Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error'").ShouldBe(["closed_while_waiting"]);
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.Failure!.Kind.ShouldBe(RunErrorKind.ClosedWhileWaiting);
        after.Failure.CanRetry.ShouldBeTrue();
    }

    [Fact]
    public async Task A_kill_while_a_request_waits_is_recovered_as_closed_while_waiting()
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", "ls");
        _fixture.Provider.Enqueue(Turn(ask, ToolOutcome.Succeeded, "a.txt"));
        ThreadId thread = await _fixture.StartThreadAsync("List");
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
        }

        await _fixture.StartAfterAKillAsync();

        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.Failure!.Kind.ShouldBe(RunErrorKind.ClosedWhileWaiting);
        after.Failure.CanRetry.ShouldBeTrue();
    }
}
