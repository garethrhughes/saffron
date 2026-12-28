using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Shells;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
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

    /// <summary>More than the record keeps (4 MiB), and how many characters that is.</summary>
    private const string PrintsTooMuch = "yes 0123456789 | head -c 4400000";
    private const int TooMuch = 4_400_000;

    private readonly EngineFixture _fixture;
    private readonly CancellationTokenSource _left = new();
    private readonly List<Task> _leftRunning = [];
    private InterceptingStore? _store;

    public CommandTabTests() => _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };

    public async ValueTask DisposeAsync()
    {
        await _left.CancelAsync();
        await Task.WhenAll(_leftRunning).ContinueWith(_ => { }, TaskScheduler.Default);
        await _fixture.DisposeAsync();
        _left.Dispose();
    }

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

    /// <summary>A turn whose command goes on while the runtime does not wait for it: past <paramref name="gate"/> comes what the test adds.</summary>
    private FakeTurn LeavesRunning(string command, TurnGate gate)
    {
        PermissionRequest request = FakeAsk.Command("c1", command).Request;
        return new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host((host, _) =>
            {
                _leftRunning.Add(host.RunCommandAsync(request, timeout: null, _left.Token).AsTask());
                return Task.CompletedTask;
            })
            .Wait(gate);
    }

    /// <summary>A turn that is stopped while its command runs, and whose runtime still reports a result for it, as one that read its last line already does.</summary>
    /// <param name="reading">What the runtime waits for before it reads on; null for nothing.</param>
    /// <param name="reports">False for one that reads no result after all.</param>
    private static FakeTurn ReportsAfterAStop(string command, Task? reading = null, bool reports = true)
    {
        PermissionRequest request = FakeAsk.Command("c1", command).Request;
        FakeTurn turn = new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) =>
            {
                try
                {
                    await host.RunCommandAsync(request, timeout: null, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    // The stop: the runtime reads on.
                    await (reading ?? Task.CompletedTask);
                }
            });
        return (reports ? turn.EmitEvenIfStopped(new ToolResult("c1", ToolOutcome.Failed, "The call was cancelled.", OmittedBlocks: 0)) : turn).Emit(new MessageStarted());
    }

    /// <summary>What the record's result says: how it ended, its exit code, how much was written, and whether that was cut.</summary>
    private string Recorded() => _fixture.Column(
        "SELECT json_extract(payload_json, '$.outcome') || ' ' || json_extract(payload_json, '$.ended') || ' ' || coalesce(json_extract(payload_json, '$.exit_code'), '-') || ' '"
        + " || json_extract(payload_json, '$.output_chars') || ' ' || json_extract(payload_json, '$.output_truncated') FROM event WHERE kind = 'tool_result' ORDER BY seq").ShouldHaveSingleItem();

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

    /// <summary>Allows the command, and waits until it has printed all it does before it waits.</summary>
    private async Task PrintedAsync(ThreadId thread, ThreadView view, ApprovalAnswer answer = ApprovalAnswer.AllowOnce)
    {
        await AnswerAsync(thread, view, answer);
        await view.WaitForAsync(seen => seen.ToolCalls is [{ } call] && seen.LiveOutputOf(call.Seq)?.EndsWith("live-42\n", StringComparison.Ordinal) == true);
    }

    private static CommandRun RunOf(ThreadView view) => view.ToolCalls.ShouldHaveSingleItem().Run.ShouldNotBeNull();

    private static List<CommandState> StatesOf(ThreadView view) =>
        [.. view.Batches.SelectMany(batch => batch.Deltas).SelectMany(RowsOf).OfType<ToolCallItem>().Select(row => row.Run?.State).OfType<CommandState>()];

    /// <summary>The rows a change shows: a view that opened late has the first of them in its snapshot.</summary>
    private static IEnumerable<ThreadItem> RowsOf(ThreadDelta delta) => delta switch
    {
        ThreadReset reset => reset.Snapshot.Items,
        ItemReplaced replaced => [replaced.Item],
        _ => [],
    };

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
            (asked.IsWhole, asked.HoldsCodes, asked.CanBeCopied).ShouldBe((true, true, false));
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

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce, ToolCallStatus.Running, ToolCallDecision.AllowedOnce)]
    [InlineData(ApprovalAnswer.Deny, ToolCallStatus.Denied, ToolCallDecision.DeniedByYou)]
    public async Task A_view_opened_after_the_answer_shows_an_open_calls_row_as_the_first_one_does(ApprovalAnswer answer, ToolCallStatus status, ToolCallDecision decision)
    {
        // Neither has its result yet: the allowed command waits, and the runtime has not said that the other was denied.
        TurnGate answered = new();
        PermissionRequest request = FakeAsk.Command("c1", $"cat '{Hold()}'").Request;
        (ThreadId thread, ThreadView first) = await StartAsync(new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) => await host.RunCommandAsync(request, timeout: null, cancellationToken)).Wait(answered));
        await using (first)
        {
            await AnswerAsync(thread, first, answer);
            await first.WaitForAsync(seen => seen.ToolCalls[0].Status == status && (status == ToolCallStatus.Denied || seen.ToolCalls[0].Run!.State == CommandState.Running));

            await using ThreadView second = _fixture.Observe(thread);
            await second.WaitForAsync(seen => seen.Header is not null);

            ToolCallItem row = second.ToolCalls.ShouldHaveSingleItem();
            (row.Status, row.Decision).ShouldBe((status, decision));
            row.ShouldBe(first.ToolCalls.Single());
            (await Threads.ReadOlderAsync(thread, long.MaxValue, 50, Token)).Items.OfType<ToolCallItem>().Single().ShouldBe(row);
        }
    }

    /// <summary>Feature 0045, AC-15 and AC-15a: what of a call "Run again" is offered on, and what it gets.</summary>
    private Task<RanCommand?> RanAsync(ThreadId thread, ThreadView view) => _fixture.Engine.ShellThreads.ReadRanCommandAsync(thread, view.ToolCalls.Single().Seq, Token);

    [Fact]
    public async Task A_command_that_ran_can_run_again_as_the_agent_gave_it_live_and_from_the_record()
    {
        string pipe = Hold();
        string command = $"cat '{pipe}'; exit 3 # \u200bend";
        (ThreadId thread, ThreadView view) = await StartAsync(Running(command));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.ToolCalls[0].Run!.State == CommandState.Running);
            (view.ToolCalls[0].CanRunAgain, await RanAsync(thread, view)).ShouldBe((false, null));
            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls[0].CanRunAgain.ShouldBeTrue();
        }

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        again.ToolCalls[0].CanRunAgain.ShouldBeTrue();
        (await RanAsync(thread, again)).ShouldBe(new RanCommand(command, string.Empty));
        (await _fixture.Engine.ShellThreads.ReadRanCommandAsync(thread, again.ToolCalls[0].Seq + 1, Token)).ShouldBeNull();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "exit 3").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_long_command_runs_again_whole_from_its_blob_and_one_past_the_blob_isnt_offered_a_part()
    {
        string command = "true # " + new string('y', BlobStore.InlineLimitBytes);
        (ThreadId thread, ThreadView view) = await StartAsync(Running(command));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            (await RanAsync(thread, view)).ShouldBe(new RanCommand(command, string.Empty));
        }

        await _fixture.Store.WriteAsync(new WriteCommand([new AppendEvent(Truncated(thread))], Flush: true), Token);
        await _fixture.Store.WriteAsync(new WriteCommand([new AppendEvent(Ended(thread))], Flush: true), Token);
        (await _fixture.Engine.ShellThreads.ReadRanCommandAsync(thread, 9_000, Token)).ShouldBe(new RanCommand(null, "web"));

        StoredEvent Truncated(ThreadId of) => new(
            of.Value, 9_000, StepOf(of), EventKinds.ToolCall, _fixture.Time.GetUtcNow(),
            """{"call_id":"c9","tool":"Bash","effect":"runs","target":"true","verdict":"allowed","input_chars":9,"input":"{\"command\":\"tr","input_truncated":true}""", null, null);
        StoredEvent Ended(ThreadId of) => new(
            of.Value, 9_001, StepOf(of), EventKinds.ToolResult, _fixture.Time.GetUtcNow(),
            """{"call_id":"c9","outcome":"succeeded","output_chars":0,"output":"","output_truncated":false,"omitted_blocks":0,"exit_code":0,"ended":"exited","folder":"web"}""", null, 9_000);
        string StepOf(ThreadId of) => _fixture.Column($"SELECT step_execution_id FROM event WHERE thread_id = '{of.Value}' AND kind = 'tool_call'").First();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_that_was_denied_or_whose_sandbox_refused_it_cant_run_again(bool isDenied)
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("echo no", outcome: isDenied ? ToolOutcome.Denied : ToolOutcome.Failed));
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            _fixture.CommandSandbox.FailNextStart = isDenied ? null : Saffron.Core.Commands.SandboxReasons.StartFailed;
            await AnswerAsync(thread, view, isDenied ? ApprovalAnswer.Deny : ApprovalAnswer.AllowOnce);
            await view.WaitForStateAsync(ThreadState.Done);
            (view.ToolCalls[0].CanRunAgain, await RanAsync(thread, view)).ShouldBe((false, null));
        }
    }

    [Fact]
    public async Task A_stopped_command_can_run_again()
    {
        string pipe = Hold();
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"echo live-42; cat '{pipe}'", ends: false));
        await using (view)
        {
            await PrintedAsync(thread, view);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
            RunOf(view).State.ShouldBe(CommandState.Stopped);
            view.ToolCalls[0].CanRunAgain.ShouldBeTrue();
            (await RanAsync(thread, view))!.Below.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task A_command_remembers_the_folder_below_the_threads_that_it_started_in()
    {
        PermissionRequest first = FakeAsk.Command("c1", "mkdir -p a/web && cd a/web").Request;
        PermissionRequest second = FakeAsk.Command("c2", "pwd").Request;
        FakeTurn turn = new FakeTurn().Session();
        foreach (PermissionRequest request in new[] { first, second })
        {
            turn = turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
                .Host(async (host, cancellationToken) => await host.RunCommandAsync(request, timeout: null, cancellationToken))
                .Emit(new ToolResult(request.CallId, ToolOutcome.Succeeded, "x", OmittedBlocks: 0));
        }

        (ThreadId thread, ThreadView view) = await StartAsync(turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForAsync(seen => seen.ToolCalls.Count == 2 && seen.Approval is not null);
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            (await _fixture.Engine.ShellThreads.ReadRanCommandAsync(thread, view.ToolCalls[1].Seq, Token)).ShouldBe(new RanCommand("pwd", "a/web"));
        }
    }

    [Fact]
    public async Task A_result_from_before_the_folder_was_kept_offers_nothing()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("true"));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.Execute("UPDATE event SET payload_json = json_remove(payload_json, '$.folder') WHERE kind = 'tool_result'");
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        (again.ToolCalls[0].CanRunAgain, await RanAsync(thread, again)).ShouldBe((false, null));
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

    /// <summary>Feature 0048, AC-4a.1 to AC-4a.3: in a blob, over what is shown, with a hidden character, and one that only looks as if it had one.</summary>
    [Theory]
    [InlineData("y", BlobStore.InlineLimitBytes, true, false)]
    [InlineData("\u200bend", 1, true, true)]
    [InlineData("\\u{200B}end", 1, true, false)]
    [InlineData("y", 70_000, false, false)]
    public async Task Whether_a_commands_text_is_all_of_it_is_said_live_and_from_the_record(string end, int times, bool isWhole, bool holdsCodes)
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("true # " + string.Concat(Enumerable.Repeat(end, times))));
        CommandRun live;
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            RunOf(view).CanBeCopied.ShouldBeFalse();
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            live = RunOf(view);
            (live.IsWhole, live.HoldsCodes, live.CanBeCopied).ShouldBe((isWhole, holdsCodes, isWhole));
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        RunOf(again).ShouldBe(live);
    }

    [Theory]
    [InlineData("""json_set(payload_json, '$.input', '{"command":"tr', '$.input_truncated', json('true'))""")]
    [InlineData("""json_set(payload_json, '$.input_truncated', json('true'))""")]
    [InlineData("""json_set(payload_json, '$.input', '{"command":7}')""")]
    [InlineData("json_set(payload_json, '$.input', 'not json')")]
    [InlineData("json_remove(payload_json, '$.input')")]
    public async Task A_command_whose_input_was_cut_damaged_or_lost_isnt_said_to_be_whole(string damage)
    {
        // AC-4a.1: what the row shows stands in for it, or a part of it.
        (ThreadId thread, ThreadView view) = await StartAsync(Running("true"));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            RunOf(view).CanBeCopied.ShouldBeTrue();
        }

        _fixture.Execute($"UPDATE event SET payload_json = {damage} WHERE kind = 'tool_call'");
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        (RunOf(again).State, RunOf(again).IsWhole, RunOf(again).CanBeCopied).ShouldBe((CommandState.Exited, false, false));
    }

    [Fact]
    public async Task A_command_whose_blob_was_cut_or_is_gone_isnt_said_to_be_whole()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("true # " + new string('y', BlobStore.InlineLimitBytes)));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        await SaidAsync("json_set(payload_json, '$.input_truncated', json('true'))");
        await SaidAsync("json_set(payload_json, '$.input_truncated', json('false')), blob_ref = NULL");

        async Task SaidAsync(string change)
        {
            _fixture.Execute($"UPDATE event SET payload_json = {change} WHERE kind = 'tool_call'");
            await using ThreadView again = _fixture.Observe(thread);
            await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
            RunOf(again).IsWhole.ShouldBeFalse();
        }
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
            RunOf(view).CanBeCopied.ShouldBeFalse();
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
            RunOf(view).CanBeCopied.ShouldBeFalse();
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

    [Theory]
    [InlineData("true", 0)]
    [InlineData(PrintsTooMuch, TooMuch)]
    public async Task A_stopped_command_whose_runtime_still_reports_a_result_keeps_what_it_had_printed(string prints, int printed)
    {
        (ThreadId thread, ThreadView view) = await StartAsync(ReportsAfterAStop($"{prints}; echo live-42; cat '{Hold()}'"));
        await using (view)
        {
            await PrintedAsync(thread, view);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);

            // Failed is the runtime's own word: its result was taken, and not the call closed in its place.
            ToolCallItem row = view.ToolCalls.Single();
            (row.Status, row.Run!.State, row.Run.ExitCode).ShouldBe((ToolCallStatus.Failed, CommandState.Stopped, null));
            Recorded().ShouldBe($"failed stopped - {printed + 8} {(printed > 0 ? 1 : 0)}");
            (await Threads.ReadToolOutputAsync(thread, row.Seq, Token))!.Lines[0].ShouldBe(printed > 0 ? "0123456789" : "live-42");
        }
    }

    [Fact]
    public async Task A_stopped_command_that_wrote_more_than_is_kept_says_how_much_and_that_it_is_cut()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"{PrintsTooMuch}; echo live-42; cat '{Hold()}'", ends: false));
        await using (view)
        {
            await PrintedAsync(thread, view);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);

            Recorded().ShouldBe($"interrupted stopped - {TooMuch + 8} 1");
            ToolOutput kept = (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token)).ShouldNotBeNull();

            // Infosec, L-6: no more lines are opened than can be held.
            (kept.Truncated, kept.Lines.Count, kept.Styled!.Count).ShouldBe((true, 100_000, 100_000));
        }
    }

    [Fact]
    public async Task More_lines_than_are_opened_are_said_to_be_cut_though_all_were_kept()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("seq 1 100001"));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);

            ToolOutput kept = (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token)).ShouldNotBeNull();
            (kept.Truncated, kept.Lines.Count, kept.Lines[^1]).ShouldBe((true, 100_000, "100000"));
            Recorded().ShouldEndWith(" 0");
        }
    }

    [Fact]
    public async Task A_command_running_when_Saffron_quits_was_stopped_and_keeps_what_it_had_printed()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"echo live-42; cat '{Hold()}'", ends: false));
        await using (view)
        {
            await PrintedAsync(thread, view);
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);

        (again.ToolCalls[0].Status, RunOf(again).State).ShouldBe((ToolCallStatus.Interrupted, CommandState.Stopped));
        (await Threads.ReadToolOutputAsync(thread, again.ToolCalls[0].Seq, Token))!.Lines.ShouldBe(["live-42"]);
    }

    /// <summary>Nobody stopped it: the turn or the step ended without it, and Saffron can't tell how it went.</summary>
    [Theory]
    [InlineData("fails")]
    [InlineData("hands off")]
    [InlineData("asked again")]
    public async Task A_command_its_runtime_left_running_is_unknown_and_keeps_what_it_had_printed(string leaves)
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string root = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n", tools: "[Read, Bash]");
        WorkflowFiles.Agent(root, "closer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(root, "workflows", "flow.yml"), "name: Flow\nsteps:\n  - agent: developer\n" + (leaves == "hands off" ? "  - agent: closer\n" : string.Empty));
        await _fixture.StartAsync();
        TurnGate gate = new();
        FakeTurn turn = LeavesRunning($"echo live-42; cat '{Hold()}'", gate);
        _fixture.Provider.Enqueue(leaves == "fails"
            ? turn.Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test"))
            : turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(leaves == "asked again" ? """{"other":1}""" : Built)).Emit(new TurnCompleted()));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = (await Threads.StartAsync(new ScratchpadSource(), "Build it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await PrintedAsync(thread, view);

        gate.Release();
        await view.WaitForStateAsync(leaves == "fails" ? ThreadState.Failed : ThreadState.Done);

        ToolCallItem row = view.ToolCalls.ShouldHaveSingleItem();
        (row.Status, row.Run!.State, row.Tail).ShouldBe((ToolCallStatus.Interrupted, CommandState.Unknown, "live-42"));
        (await Threads.ReadToolOutputAsync(thread, row.Seq, Token))!.Lines.ShouldBe(["live-42"]);
        Recorded().ShouldBe("interrupted unknown - 8 0");
    }

    [Fact]
    public async Task A_command_that_ended_and_whose_result_never_came_keeps_its_exit_code()
    {
        PermissionRequest request = FakeAsk.Command("c1", "echo live-42; exit 3").Request;
        (ThreadId thread, ThreadView view) = await StartAsync(new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) => await host.RunCommandAsync(request, timeout: null, cancellationToken))
            .Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test")));
        await using (view)
        {
            await AnswerAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Failed);
            (view.ToolCalls[0].Status, RunOf(view).State, RunOf(view).ExitCode).ShouldBe((ToolCallStatus.Interrupted, CommandState.Exited, 3));
            (await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token))!.Lines.ShouldBe(["live-42"]);
        }

        Recorded().ShouldBe("interrupted exited 3 8 0");
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        (RunOf(again).State, RunOf(again).ExitCode).ShouldBe((CommandState.Exited, 3));
    }

    /// <summary>Infosec, L-3: only Saffron's own run of it can say that a command exited.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task A_success_the_runtime_reports_for_a_command_Saffron_did_not_run_is_not_an_exit(int? exitCode)
    {
        PermissionRequest request = FakeAsk.Command("c1", "echo hi").Request;
        (ThreadId thread, ThreadView view) = await StartAsync(new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Emit(new ToolResult("c1", ToolOutcome.Succeeded, "hi", OmittedBlocks: 0, exitCode))
            .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        await using (view)
        {
            await view.WaitForStateAsync(ThreadState.Done);
            (RunOf(view).State, RunOf(view).ExitCode).ShouldBe((CommandState.Unknown, null));
        }

        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        (RunOf(again).State, RunOf(again).ExitCode).ShouldBe((CommandState.Unknown, null));
    }

    /// <summary>Infosec, L-1 and L-2: what a deleted thread's command had printed is written nowhere on the way out, and the record it never keeps says so.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Deleting_a_thread_whose_command_runs_writes_none_of_its_output(bool runtimeReports, bool pausedFirst)
    {
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string command = $"seq 1 3000; echo live-42; cat '{Hold()}'";
        (ThreadId thread, ThreadView view) = await StartAsync(ReportsAfterAStop(command, reading.Task, runtimeReports));
        await using (view)
        {
            await PrintedAsync(thread, view);
            List<string> closed = [];
            int blobs = 0;
            _store!.BeforeWrite = written =>
            {
                foreach (AppendEvent result in written.Ops.OfType<AppendEvent>().Where(op => op.Event.Kind == EventKinds.ToolResult))
                {
                    closed.Add(result.Event.PayloadJson);
                    blobs += Directory.Exists(_fixture.Paths.BlobRoot) ? Directory.GetFiles(_fixture.Paths.BlobRoot, "*", SearchOption.AllDirectories).Length : 0;
                }
            };

            // Each of Pause and Delete has stopped the turn once it waits for its end; the turn ends after the last.
            using SemaphoreSlim waits = new(0);
            _fixture.Signals.TurnEndAwaited = () => waits.Release();
            Task paused = Task.CompletedTask;
            if (pausedFirst)
            {
                paused = Threads.PauseAsync(thread, Token);
                await waits.WaitAsync(Patience.Limit, Token);
            }

            Task deleted = Threads.DeleteAsync(thread, Token);
            await waits.WaitAsync(Patience.Limit, Token);
            reading.TrySetResult();
            await Task.WhenAll(paused, deleted);

            string payload = closed.ShouldHaveSingleItem();
            payload.ShouldNotContain("live-42");
            payload.ShouldContain("\"output\":\"\"");
            payload.ShouldContain("\"output_truncated\":true");
            payload.ShouldContain("\"ended\":\"stopped\"");
            blobs.ShouldBe(0);
        }
    }

    [Fact]
    public async Task An_older_page_shows_where_a_running_command_has_got_to()
    {
        string pipe = Hold();
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"echo live-42; cat '{pipe}'"));
        await using (view)
        {
            await PrintedAsync(thread, view);

            (await Threads.ReadOlderAsync(thread, long.MaxValue, 50, Token)).Items.OfType<ToolCallItem>().Single().Run!.State.ShouldBe(CommandState.Running);

            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }
    }

    [Fact]
    public async Task A_running_commands_row_keeps_how_it_was_allowed_and_that_it_has_the_network()
    {
        string pipe = Hold();
        PermissionRequest request = FakeAsk.Command("c1", $"echo live-42; cat '{pipe}'", "Fetch", PermissionFlags.Network).Request;
        (ThreadId thread, ThreadView view) = await StartAsync(new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) => await host.RunCommandAsync(request, timeout: null, cancellationToken))
            .Emit(new ToolResult("c1", ToolOutcome.Succeeded, string.Empty, OmittedBlocks: 0)).Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        await using (view)
        {
            await PrintedAsync(thread, view, ApprovalAnswer.AllowWithNetwork);

            ToolCallItem row = view.ToolCalls.Single();
            (row.Status, row.Run!.State, row.Decision, row.Network).ShouldBe((ToolCallStatus.Running, CommandState.Running, ToolCallDecision.AllowedOnce, true));

            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }
    }

    /// <summary>A runtime counts its calls from the start in each turn, so an earlier turn's command must not be taken for the call that has its name now.</summary>
    [Fact]
    public async Task A_command_that_begins_after_its_turn_ended_is_not_the_next_turns()
    {
        (ThreadId thread, ThreadView view) = await StartAsync(Running("pwd"));
        await using (view)
        {
            await AnswerAsync(thread, view, ApprovalAnswer.AllowForThread);
            await view.WaitForStateAsync(ThreadState.Done);
            string pipe = Path.Combine((await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token))!.Lines[0], "hold");
            NamedPipe.Make(pipe);

            // Let through by the thread's allowance, and held there while its turn fails.
            TaskCompletionSource decided = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource deciding = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _store!.HoldWrite = command =>
            {
                if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision))
                {
                    return null;
                }

                deciding.TrySetResult();
                return decided.Task;
            };
            TurnGate failing = new();
            _fixture.Provider.Enqueue(LeavesRunning("cat hold", failing).Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test")));
            (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
            await deciding.Task.WaitAsync(Patience.Limit, Token);
            failing.Release();
            await view.WaitForStateAsync(ThreadState.Failed);

            PermissionRequest request = FakeAsk.Command("c1", "echo another").Request;
            TurnGate ending = new();
            _fixture.Provider.Enqueue(new FakeTurn().Session()
                .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
                .Wait(ending).Emit(new TurnCompleted()));
            (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
            await view.WaitForAsync(seen => seen.ToolCalls.Count == 3);
            decided.TrySetResult();

            // The earlier turn's command has begun once it opens its pipe.
            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await Task.WhenAll(_leftRunning).WaitAsync(Patience.Limit, Token);
            ending.Release();
            await view.WaitForStateAsync(ThreadState.Done);

            view.ToolCalls[2].Run!.State.ShouldBe(CommandState.NotStarted);
        }
    }

    /// <summary>What an earlier turn's command left, ended or still running, is never the result of a later call that has its name.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_later_turns_call_never_gets_an_earlier_commands_output_or_code(bool leftRunning)
    {
        PermissionRequest first = FakeAsk.Command("c1", leftRunning ? $"echo live-42; cat '{Hold()}'" : "echo live-42; exit 3").Request;
        TurnGate failing = new();
        FakeTurn turn = leftRunning
            ? LeavesRunning(first.Command!, failing)
            : new FakeTurn().Session()
                .Emit(new ToolCallStarted(first.CallId, first.Tool, first.Effect, first.Target, first.InputJson, first.Verdict))
                .Host(async (host, cancellationToken) => await host.RunCommandAsync(first, timeout: null, cancellationToken))
                .Wait(failing);
        (ThreadId thread, ThreadView view) = await StartAsync(turn.Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test")));
        await using (view)
        {
            await PrintedAsync(thread, view);
            failing.Release();
            await view.WaitForStateAsync(ThreadState.Failed);

            _fixture.Provider.Enqueue(Running("echo another", outcome: ToolOutcome.Denied));
            (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
            await AnswerAsync(thread, view, ApprovalAnswer.Deny);
            await view.WaitForStateAsync(ThreadState.Done);

            ToolCallItem denied = view.ToolCalls[1];
            (denied.Status, denied.Run!.State, denied.Run.ExitCode).ShouldBe((ToolCallStatus.Denied, CommandState.NotStarted, null));
            _fixture.Column("SELECT payload_json FROM event WHERE kind = 'tool_result' ORDER BY seq")[1].ShouldNotContain("live-42");
        }
    }

    /// <summary>The row says the command ended before its result is committed: a tab that reads its output then waits for that, and isn't told there is none.</summary>
    [Fact]
    public async Task The_output_read_as_soon_as_the_row_ends_waits_for_its_result()
    {
        string pipe = Hold();
        (ThreadId thread, ThreadView view) = await StartAsync(Running($"echo live-42; cat '{pipe}'"));
        await using (view)
        {
            await PrintedAsync(thread, view);
            TaskCompletionSource commit = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _store!.HoldWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.ToolResult) ? commit.Task : null;
            await NamedPipe.WriteAsync(pipe, string.Empty, Token);
            await view.WaitForAsync(seen => RunOf(seen).State == CommandState.Exited);

            // The flush lets the held write go, and reaches the store once that is in it.
            _store.BeforeFlush = async () =>
            {
                commit.TrySetResult();
                await written.Task;
            };
            Task done = Task.Run(async () =>
            {
                await view.WaitForStateAsync(ThreadState.Done);
                written.TrySetResult();
            }, Token);

            ToolOutput? read = await Threads.ReadToolOutputAsync(thread, view.ToolCalls[0].Seq, Token);
            commit.TrySetResult();
            await done;
            read.ShouldNotBeNull().Lines.ShouldBe(["live-42"]);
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

        RunOf(view).ShouldBe(new CommandRun($"echo live-42; cat '{pipe}'", CommandState.Stopped, ExitCode: null, CommandActor.RunStep, "tests") { IsWhole = true });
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
    [InlineData(true, CommandState.Unknown)]
    [InlineData(false, CommandState.NotStarted)]
    public async Task After_a_kill_a_command_that_was_let_through_is_unknown_and_one_that_waited_never_started(bool allowed, CommandState state)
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
