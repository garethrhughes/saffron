using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0044: what a command's tab needs of the engine, live and from the record alike: the whole command, where it has got to, who ran it, and its
/// output as styled lines that keep their numbers. Against a real SQLite file, the fake provider and a stand-in sandbox that runs a plain child process.
/// </summary>
public sealed class CommandTabTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    /// <summary>A pipe a command waits on until the test writes to it.</summary>
    private string Hold()
    {
        string pipe = Path.Combine(_fixture.Root, "hold");
        NamedPipe.Make(pipe);
        return pipe;
    }

    private static FakeTurn Running(string command, bool ends = true, ToolOutcome outcome = ToolOutcome.Succeeded)
    {
        PermissionRequest request = FakeAsk.Command("c1", command).Request;
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)))
            .Host(async (_, cancellationToken) => await reply.Task.WaitAsync(cancellationToken));
        return ends
            ? turn.Emit(new ToolResult("c1", outcome, "as the model saw it", OmittedBlocks: 0)).Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted())
            : turn;
    }

    private async Task<(ThreadId Thread, ThreadView View)> StartAsync(FakeTurn turn)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Run it");
        return (thread, _fixture.Observe(thread));
    }

    private async Task AnswerAsync(ThreadId thread, ThreadView view, ApprovalAnswer answer = ApprovalAnswer.AllowOnce)
    {
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);
    }

    private static CommandRun RunOf(ThreadView view) => view.ToolCalls.ShouldHaveSingleItem().Run.ShouldNotBeNull();

    private static List<CommandState> StatesOf(ThreadView view) =>
        [.. view.Batches.SelectMany(batch => batch.Deltas).OfType<ItemReplaced>().Select(replaced => (replaced.Item as ToolCallItem)?.Run?.State).OfType<CommandState>()];

    [Fact]
    public async Task A_commands_row_says_the_whole_command_who_ran_it_and_how_it_went_live_and_from_the_record()
    {
        // AC-5, AC-7 and AC-8. Longer than a row's target, with a line end and a hidden character.
        string pipe = Hold();
        string command = $"echo one; cat '{pipe}'; exit 3 # {new string('x', 300)}\n# \u200bend";
        (ThreadId thread, ThreadView view) = await StartAsync(Running(command));
        CommandRun ended;
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            CommandRun asked = RunOf(view);
            (asked.State, asked.ExitCode, asked.Actor, asked.ActorName).ShouldBe((CommandState.NotStarted, null, CommandActor.Assistant, null));
            asked.Text.ShouldBe(command.Replace("\u200b", "\\u{200B}", StringComparison.Ordinal));

            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq) is "one\n" && seen.ToolCalls[0].Run!.State == CommandState.Running);
            await NamedPipe.WriteAsync(pipe, "done\n", Token);
            await view.WaitForStateAsync(ThreadState.Done);

            ended = RunOf(view);
            ended.ShouldBe(asked with { State = CommandState.Exited, ExitCode = 3 });
            StatesOf(view).Distinct().ShouldBe([CommandState.NotStarted, CommandState.Running, CommandState.Exited]);
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        RunOf(again).ShouldBe(ended);
        (await Threads.ReadOlderAsync(thread, long.MaxValue, 50, Token)).Items.OfType<ToolCallItem>().Single().Run.ShouldBe(ended);
        EngineFixture.FilesContaining(_fixture.LogDirectory, new string('x', 50)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_command_too_long_for_its_event_is_read_whole_from_its_blob()
    {
        string command = "true # " + new string('y', BlobStore.InlineLimitBytes);
        (ThreadId thread, ThreadView view) = await StartAsync(Running(command));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            RunOf(view).Text.ShouldBe(command);
        }

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        RunOf(again).Text.ShouldBe(command);
    }

    [Fact]
    public async Task A_denied_command_never_started()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("echo no", outcome: ToolOutcome.Denied));
        await using (view)
        {
            await AnswerAsync(thread, view, ApprovalAnswer.Deny);
            await view.WaitForStateAsync(ThreadState.Done);
            StatesOf(view).Distinct().ShouldBe([CommandState.NotStarted]);
        }

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        RunOf(again).State.ShouldBe(CommandState.NotStarted);
    }

    [Fact]
    public async Task A_command_whose_sandbox_did_not_start_never_started()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("echo no", outcome: ToolOutcome.Failed));
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            _fixture.CommandSandbox.FailNextStart = Saffron.Core.Commands.SandboxReasons.StartFailed;
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            StatesOf(view).Distinct().ShouldBe([CommandState.NotStarted]);
        }
    }

    [Fact]
    public async Task Live_and_kept_output_have_the_same_lines_colours_and_numbers()
    {
        // AC-9 and AC-10: more is printed than is held live, so lines are let go at the start.
        string pipe = Hold();
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"for i in $(seq 0 19999); do printf '\\033[31mline\\033[0m %s\\n' $i; done; cat '{pipe}'"));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.ToolCalls is [{ } call] && seen.LiveLinesOf(call.Seq) is { Lines: [.., { Text: "line 19999" }] });
            ToolOutputChanged live = view.LiveLinesOf(view.ToolCalls[0].Seq)!;
            live.FirstLine.ShouldBeGreaterThan(0);
            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await view.WaitForStateAsync(ThreadState.Done);

            ToolOutput kept = (await Threads.ReadToolOutputAsync(thread, live.Seq, Token)).ShouldNotBeNull();
            IReadOnlyList<StyledLine> styled = kept.Styled.ShouldNotBeNull();
            styled.Count.ShouldBe(20_000);
            styled.Select(line => line.Text).ShouldBe(kept.Lines);
            for (int index = 0; index < live.Lines.Count; index++)
            {
                StyledLine same = styled[(int)live.FirstLine + index];
                same.Text.ShouldBe(live.Lines[index].Text);
                same.Runs.ShouldBe(live.Lines[index].Runs);
                same.Runs.ShouldBe([new StyledRun(0, 4, OutputColor.Red, Bold: false)]);
            }
        }
    }

    [Fact]
    public async Task A_view_opened_while_a_command_runs_is_given_its_output_with_the_thread()
    {
        // AC-17: in the reset's own batch, before anything more is printed.
        string pipe = Hold();
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"echo one; cat '{pipe}'"));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq) is "one\n");

            await using ThreadView second = _fixture.Observe(thread);
            await second.WaitForAsync(seen => seen.Header is not null);
            IReadOnlyList<ThreadDelta> first = second.Batches[0].Deltas;
            first[0].ShouldBeOfType<ThreadReset>().Snapshot.Items.OfType<ToolCallItem>().Single().Run!.State.ShouldBe(CommandState.Running);
            ToolOutputChanged given = first[1].ShouldBeOfType<ToolOutputChanged>();
            (given.Seq, given.Text, given.Lines.Single().Text, given.FirstLine).ShouldBe((view.ToolCalls[0].Seq, "one\n", "one", 0));

            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await second.WaitForStateAsync(ThreadState.Done);
        }
    }

    [Theory]
    [InlineData("echo live-42")]
    [InlineData("seq 1 3000; echo live-42")]
    public async Task A_stopped_command_keeps_what_it_had_printed(string prints)
    {
        // AC-9 (the coordinator's point 1): inline, and in its blob.
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"{prints}; cat '{Hold()}'", ends: false));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq)?.EndsWith("live-42\n", StringComparison.Ordinal) == true);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);

            ToolCallItem row = view.ToolCalls.Single();
            (row.Status, row.Run!.State, row.Run.ExitCode).ShouldBe((ToolCallStatus.Interrupted, CommandState.Stopped, null));
            row.Tail.ShouldNotBeNull().ShouldEndWith("live-42");
            ToolOutput kept = (await Threads.ReadToolOutputAsync(thread, row.Seq, Token)).ShouldNotBeNull();
            kept.Lines[^1].ShouldBe("live-42");
            kept.Truncated.ShouldBeFalse();
        }

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        RunOf(again).State.ShouldBe(CommandState.Stopped);
        EngineFixture.FilesContaining(_fixture.LogDirectory, "live-42").ShouldBeEmpty();

        // The next turn says nothing of it to the agent, as before: its session has what it was told.
        _fixture.Provider.Enqueue(FakeTurn.Reply("Fine."));
        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await again.WaitForStateAsync(ThreadState.Done);
        _fixture.Provider.Requests[^1].UserMessage.ShouldNotContain("live-42");
    }

    [Fact]
    public async Task A_stopped_commands_output_that_cannot_be_written_does_not_keep_the_turn_from_ending()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"seq 1 3000; echo live-42; cat '{Hold()}'", ends: false));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq)?.EndsWith("live-42\n", StringComparison.Ordinal) == true);

            // A file where the thread's folder of blobs should be made.
            Directory.CreateDirectory(_fixture.Paths.BlobRoot);
            await File.WriteAllTextAsync(_fixture.Paths.BlobDirectory(thread.Value), string.Empty, Token);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);

            RunOf(view).State.ShouldBe(CommandState.Stopped);
            ToolOutput kept = (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token)).ShouldNotBeNull();
            (kept.Lines.Count, kept.Truncated).ShouldBe((0, true));
        }
    }

    [Fact]
    public async Task A_stopped_command_whose_runtime_still_reports_a_result_keeps_what_it_had_printed()
    {
        FakeTurn turn = Running($"echo live-42; cat '{Hold()}'", ends: false).EmitEvenIfStopped(new ToolResult("c1", ToolOutcome.Failed, "The call was cancelled.", OmittedBlocks: 0));
        (ThreadId thread, ThreadView view) = await StartAsync(turn);
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq) is "live-42\n");
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);

            RunOf(view).State.ShouldBe(CommandState.Stopped);
            (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token))!.Lines.ShouldBe(["live-42"]);
        }
    }

    [Fact]
    public async Task A_stopped_run_step_says_so_and_keeps_what_it_had_printed()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string root = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        string pipe = Hold();
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(root, "workflows", "flow.yml"), $"name: Flow\nsteps:\n  - id: tests\n    run: \"echo live-42; cat '{pipe}'\"\n  - agent: developer\n");
        await _fixture.StartAsync();
        StartThreadResult started = await Threads.StartAsync(new ScratchpadSource(), "Build it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerAsync(thread, view);
        await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq) is "live-42\n");
        RunOf(view).State.ShouldBe(CommandState.Running);
        await Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);

        RunOf(view).ShouldBe(new CommandRun($"echo live-42; cat '{pipe}'", CommandState.Stopped, ExitCode: null, CommandActor.RunStep, "tests"));
        (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token))!.Lines.ShouldBe(["live-42"]);

        // A Retry runs it again, whole, and is given nothing of the first.
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerAsync(thread, view);
        await view.WaitForAsync(seen => seen.ToolCalls.Count == 2 && seen.LiveOutputOf(seen.ToolCalls[1].Seq) is "live-42\n");
        await NamedPipe.WriteAsync(pipe, "end\n", Token);
        await view.WaitForStateAsync(ThreadState.Done);
        view.ToolCalls.Select(call => call.Run!.State).ShouldBe([CommandState.Stopped, CommandState.Exited]);
        (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[1].Seq, Token))!.Lines.ShouldBe(["live-42", "end"]);
    }

    [Fact]
    public async Task A_command_waiting_for_the_user_when_the_thread_is_stopped_never_started()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("echo no", outcome: ToolOutcome.Denied));
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
            RunOf(view).State.ShouldBe(CommandState.NotStarted);
        }
    }

    [Theory]
    [InlineData(true, CommandState.Stopped)]
    [InlineData(false, CommandState.NotStarted)]
    public async Task After_a_kill_a_command_that_was_let_through_was_stopped_and_one_that_waited_never_started(bool allowed, CommandState state)
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"echo one; cat '{Hold()}'", ends: false));
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            if (allowed)
            {
                await AnswerAsync(thread, view);
                await view.WaitForAsync(seen => seen.LiveOutputOf(seen.ToolCalls[0].Seq) is "one\n");
            }
        }

        await _fixture.StartAfterAKillAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        RunOf(again).State.ShouldBe(state);
    }

    [Fact]
    public async Task A_run_steps_command_names_its_step_and_an_agents_its_agent()
    {
        // AC-7, live and from the record.
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string root = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n", tools: "[Read, Bash]");
        WorkflowFiles.Write(Path.Combine(root, "workflows", "flow.yml"), "name: Flow\nsteps:\n  - agent: developer\n  - id: tests\n    run: exit 0\n");
        await _fixture.StartAsync();
        PermissionRequest request = FakeAsk.Command("c1", "echo hi").Request;
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new ToolCallStarted("c1", request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Emit(new ToolResult("c1", ToolOutcome.Failed, "no", OmittedBlocks: 0))
            .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        StartThreadResult started = await Threads.StartAsync(new ScratchpadSource(), "Build it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        (CommandActor, string?)[] expected = [(CommandActor.Agent, "developer"), (CommandActor.RunStep, "tests")];
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.Select(call => (call.Run!.Actor, call.Run.ActorName)).ShouldBe(expected);
            view.ToolCalls[1].Run!.ShouldSatisfyAllConditions(run => run.Text.ShouldBe("exit 0"), run => run.ExitCode.ShouldBe(0));
        }

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 2);
        again.ToolCalls.Select(call => (call.Run!.Actor, call.Run.ActorName)).ShouldBe(expected);

        // A page that begins after the step did still names it.
        IReadOnlyList<ThreadItem> last = (await Threads.ReadOlderAsync(thread, again.ToolCalls[1].Seq + 1, 1, Token)).Items;
        last.OfType<ToolCallItem>().Single().Run!.ActorName.ShouldBe("tests");
    }
}
