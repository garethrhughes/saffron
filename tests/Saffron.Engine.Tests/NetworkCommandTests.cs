using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0024, AC-3, AC-6 and AC-7: a command that asks for the network comes to the user with its own card; "Allow with
/// network" runs that one run with the network, after a self-test of its own; "Run without network" runs it as any allowed
/// command, and the agent is told; nothing is remembered; the row and the record keep whether it had the network.
/// </summary>
public sealed class NetworkCommandTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PermissionRequest Networked(string callId, string command) =>
        FakeAsk.Command(callId, command, reason: "Install the packages", flags: PermissionFlags.Network).Request;

    private async Task<(ThreadId Thread, ThreadView View, TaskCompletionSource<CommandReply> Reply)> AskAsync(PermissionRequest request)
    {
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session();
        turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult(request.CallId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Install");
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        return (thread, view, reply);
    }

    [Fact]
    public async Task The_card_for_a_network_call_offers_the_network_with_the_agents_reason_and_its_sentence()
    {
        (_, ThreadView view, _) = await AskAsync(Networked("c1", "npm ci"));
        await using (view)
        {
            ApprovalCard card = view.Approval!;

            (card.Offer, card.Reason, card.RuleSentence, card.ReachesAbstractSockets).ShouldBe((ApprovalOfferKind.Network, "Install the packages", string.Empty, false));
        }
    }

    [Fact]
    public async Task Allow_with_network_runs_that_command_with_the_network()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "echo fetched"));
        await using (view)
        {
            (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            (await reply.Task.WaitAsync(Token)).ShouldBe(new CommandReply("fetched", IsError: false, Allowed: true));
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.Started[^1].Network.ShouldBeTrue();
    }

    [Fact]
    public async Task A_network_run_has_a_self_test_of_its_own_after_the_ordinary_one()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "true"));
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.Started.Take(_fixture.CommandSandbox.SelfTests).Select(policy => policy.Network).ShouldBe([false, true]);
    }

    [Fact]
    public async Task A_network_self_test_that_fails_refuses_the_run()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "true"));
        await using (view)
        {
            _fixture.CommandSandbox.FailNextSelfTest = SandboxReasons.SelfTestFailed;
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);

            (await reply.Task.WaitAsync(Token)).ShouldBe(new CommandReply(SandboxMessages.For(SandboxReasons.SelfTestFailed), IsError: true, Allowed: true));
            await view.WaitForStateAsync(ThreadState.Done);
        }
    }

    [Fact]
    public async Task A_run_the_network_self_test_refused_is_not_recorded_as_having_the_network()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "true"));
        await using (view)
        {
            _fixture.CommandSandbox.FailNextSelfTest = SandboxReasons.SelfTestFailed;
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.network'), 'absent') FROM event WHERE kind = 'tool_result'").ShouldBe(["absent"]);
    }

    [Fact]
    public async Task Run_without_network_runs_it_as_any_allowed_command_and_the_agent_is_told()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "echo local"));
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);

            (await reply.Task.WaitAsync(Token)).ShouldBe(new CommandReply(CommandRunner.RanWithoutNetworkNote + "\nlocal", IsError: false, Allowed: true));
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.Started.ShouldAllBe(policy => !policy.Network);
    }

    [Fact]
    public async Task Always_allow_on_a_network_card_keeps_no_rule_and_runs_without_the_network()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "echo local"));
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        (_fixture.Column("SELECT count(*) FROM permission_rule").Single(), _fixture.CommandSandbox.Started[^1].Network).ShouldBe(("0", false));
    }

    [Fact]
    public async Task The_row_and_the_record_keep_that_the_run_had_the_network()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "true"));
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            view.Items.OfType<ToolCallItem>().Single().Network.ShouldBeTrue();
        }
    }

    [Fact]
    public async Task The_record_keeps_the_ask_and_whether_the_user_granted_it()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "true"));
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            view.Items.OfType<ToolCallItem>().Single().Network.ShouldBeFalse();
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.offer') || '/' || (SELECT json_extract(d.payload_json, '$.network') FROM event d WHERE d.kind = 'decision') FROM event WHERE kind = 'request'")
            .ShouldBe(["network/0"]);
    }

    [Fact]
    public async Task A_finished_network_run_reads_back_with_its_label()
    {
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(Networked("c1", "true"));
        await using (view)
        {
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.network') FROM event WHERE kind = 'tool_result'").ShouldBe(["1"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_agents_reason_reaches_every_command_card_cleaned(bool network)
    {
        // Infosec round 1, M-1: drawn as the command is, on one line; Saffron's own words are the card's, not the agent's.
        (_, ThreadView view, _) = await AskAsync(FakeAsk.Command("c1", "npm ci", reason: "Install\n\nthe \u202Epackages\u200B", flags: network ? PermissionFlags.Network : PermissionFlags.None).Request);
        await using (view)
        {
            view.Approval!.Reason.ShouldBe("Install the \\u{202E}packages\\u{200B}");
        }
    }

    /// <summary>Feature 0048, AC-14: what a card gives to be copied has no character that hides or turns the text around, and says whether a code in the command is one.</summary>
    [Theory]
    [InlineData("rm \u202Eb\u200B\U000E0041", @"rm \u{202E}b\u{200B}\u{E0041}", true)]
    [InlineData(@"echo \u{202E} é", @"echo \u{202E} é", false)]
    public async Task A_cards_command_says_whether_its_codes_are_Saffrons(string command, string shown, bool mayHoldCodes)
    {
        (_, ThreadView view, _) = await AskAsync(FakeAsk.Command("c1", command).Request);
        await using (view)
        {
            (view.Approval!.Input, view.Approval.InputMayHoldCodes).ShouldBe((shown, mayHoldCodes));
        }
    }

    [Fact]
    public async Task Where_abstract_sockets_cannot_be_scoped_the_card_is_told_so_as_a_fact_of_its_own()
    {
        // ADR 0068, point 10: on a kernel without Landlock's scope the run goes on, and the card says so (feature 0047, D-S22).
        _fixture.CommandSandbox.NetworkRunsScopeAbstractSockets = false;
        (_, ThreadView view, _) = await AskAsync(Networked("c1", "npm ci"));
        await using (view)
        {
            (view.Approval!.ReachesAbstractSockets, view.Approval.RuleSentence).ShouldBe((true, string.Empty));
        }
    }

    [Fact]
    public async Task An_ordinary_card_never_says_what_the_network_reaches()
    {
        _fixture.CommandSandbox.NetworkRunsScopeAbstractSockets = false;
        (_, ThreadView view, _) = await AskAsync(FakeAsk.Command("c1", "npm ci", reason: "Install").Request);
        await using (view)
        {
            view.Approval!.ReachesAbstractSockets.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Allow_with_network_on_an_ordinary_card_runs_without_the_network_and_records_none()
    {
        // Review round 1, Major: the engine grants the network only on a card that offered it, whatever the caller sends.
        (ThreadId thread, ThreadView view, TaskCompletionSource<CommandReply> reply) = await AskAsync(FakeAsk.Command("c1", "echo plain", reason: "Say it").Request);
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.Network);
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            (_fixture.CommandSandbox.Started[^1].Network, view.Items.OfType<ToolCallItem>().Single().Network).ShouldBe((false, false));
        }

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.network'), 'absent') FROM event WHERE kind IN ('decision', 'tool_result') ORDER BY seq")
            .ShouldBe(["absent", "absent"]);
    }

    [Fact]
    public async Task Allow_with_network_on_a_workflow_run_steps_card_runs_without_the_network_and_records_none()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string home = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: echo step
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));
        StartThreadResult started = await _fixture.Engine.Threads.StartAsync(
            new ScratchpadSource(), "Make it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            view.Approval!.Offer.ShouldBe(ApprovalOfferKind.None);
            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AllowWithNetwork, note: null, Token);
            await view.WaitForStateAsync(ThreadState.Done);

            (_fixture.CommandSandbox.Started[^1].Network, view.Items.OfType<ToolCallItem>().Single().Network).ShouldBe((false, false));
        }

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.network'), 'absent') FROM event WHERE kind IN ('decision', 'tool_result') ORDER BY seq")
            .ShouldBe(["absent", "absent"]);
    }

    [Theory]
    [InlineData("""{"call_id":"c1","outcome":"succeeded","output_chars":0,"output_truncated":false,"omitted_blocks":0,"network":true}""", true)]
    [InlineData("""{"call_id":"c1","outcome":"succeeded","output_chars":0,"output_truncated":false,"omitted_blocks":0}""", false)]
    public void A_reloaded_rows_label_comes_from_its_result(string payload, bool network)
    {
        ToolCallItem call = new(5, "Bash", ToolKind.Command, "npm ci", ToolCallStatus.Running, Tail: null);

        Core.Threads.EventProjection.WithResult(call, new Core.Storage.StoredEvent("t", 6, null, "tool_result", DateTimeOffset.UnixEpoch, payload, RefSeq: 5)).Network.ShouldBe(network);
    }
}
