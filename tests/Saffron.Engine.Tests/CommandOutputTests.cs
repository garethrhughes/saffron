using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0022: a running command's output on screen as it arrives, its whole kept output when its row is opened, and
/// commands that stay in the thread's folder. The engine's part, against a real SQLite file, the fake provider and a
/// stand-in sandbox that runs a plain child process.
/// </summary>
public sealed class CommandOutputTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PermissionRequest Command(string callId, string command) => FakeAsk.Command(callId, command).Request;

    private static FakeTurn Running(params (PermissionRequest Request, TaskCompletionSource<CommandReply> Reply)[] calls)
    {
        FakeTurn turn = new FakeTurn().Session();
        foreach ((PermissionRequest request, TaskCompletionSource<CommandReply> reply) in calls)
        {
            turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
            turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        }

        return turn;
    }

    private static FakeTurn Ending(FakeTurn turn, params (string CallId, Task<CommandReply> Reply)[] results)
    {
        foreach ((string callId, Task<CommandReply> reply) in results)
        {
            turn.Host(async (_, _) => await reply);
            turn.Emit(new ToolResult(callId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        return turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
    }

    private async Task<(ThreadId Thread, ThreadView View)> StartAsync(FakeTurn turn)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Run it");
        return (thread, _fixture.Observe(thread));
    }

    private async Task AllowAsync(ThreadId thread, ThreadView view, string startsWith)
    {
        await view.WaitForAsync(seen => seen.Approval is not null && seen.Approval.Input.StartsWith(startsWith, StringComparison.Ordinal));
        (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
    }

    [Fact]
    public async Task A_running_commands_output_reaches_its_row_as_it_arrives_and_is_never_stored_or_logged()
    {
        // AC-1, AC-2: the command prints, then waits on a pipe the test writes only once the row has shown the line.
        string pipe = Path.Combine(_fixture.Root, "hold");
        NamedPipe.Make(pipe);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", $"echo live-$((40+2)); printf '\\033[31mred\\033[0m\\n'; cat '{pipe}'"), reply));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", reply.Task)));
        await using (view)
        {
            await AllowAsync(thread, view, "echo");
            long call = view.ToolCalls.ShouldHaveSingleItem().Seq;
            await view.WaitForAsync(seen => seen.LiveOutputOf(call) is "live-42\nred\n");
            view.LiveTailOf(call).ShouldBe("live-42\nred");
            view.ToolCalls.Single().Status.ShouldBe(ToolCallStatus.Running);

            await NamedPipe.WriteAsync(pipe, "done\n", Token);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            // The finished row shows the same cleaned tail the live lines did.
            view.ToolCalls.Single().Tail.ShouldBe("red\ndone");
        }

        // No new event kind: what the record keeps is the tool result, as before.
        _fixture.Column("SELECT kind FROM event WHERE payload_json LIKE '%live-42%'").ShouldBe(["tool_result"]);
        EngineFixture.FilesContaining(_fixture.LogDirectory, "live-42").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_command_that_seems_not_to_have_started_has_a_note_for_the_user_that_the_agent_is_not_told()
    {
        // Feature 0051, AC-26: the program is the line's own; the code and what the agent is told are as they were.
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(Running((Command("c1", "saffron-no-such-tool --check"), reply)), ("c1", reply.Task)));
        await using (view)
        {
            await AllowAsync(thread, view, "saffron-no-such-tool");
            await view.WaitForStateAsync(ThreadState.Done);

            view.ToolCalls.Single().Note.ShouldBe("saffron-no-such-tool may not have started: its output says the command was not found.");
        }

        CommandReply told = await reply.Task;
        told.IsError.ShouldBeTrue();
        told.Text.ShouldContain("127");
        told.Text.ShouldNotContain("may not have started");
        EngineFixture.FilesContaining(_fixture.LogDirectory, "saffron-no-such-tool").ShouldBeEmpty();
    }

    [Fact]
    public async Task Stop_while_the_versions_are_looked_for_keeps_the_code_an_agents_command_ended_with()
    {
        // Feature 0051, infosec M-1 and L-7.
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource looking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim held = new();
        _fixture.Files.Looking = path =>
        {
            if (path.EndsWith(".tool-versions", StringComparison.Ordinal))
            {
                looking.TrySetResult();
                held.Wait(Token);
            }
        };
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(Running((Command("c1", "echo 'npm: command not found' && ./npm test"), reply)), ("c1", reply.Task)));
        try
        {
            await using (view)
            {
                await AllowAsync(thread, view, "echo");
                await looking.Task.WaitAsync(Token);

                // The turn is cancelled before the look goes on.
                Task stopping = _fixture.Engine.Threads.PauseAsync(thread, Token);
                held.Set();
                await stopping;
                await view.WaitForStateAsync(ThreadState.Stopped);

                CommandRun ran = view.ToolCalls.Single().Run!;
                (ran.State, ran.ExitCode).ShouldBe((CommandState.Exited, 127));
            }
        }
        finally
        {
            held.Set();
        }
    }

    [Fact]
    public async Task A_stopped_turn_that_ends_before_the_look_for_versions_does_keeps_the_code_an_agents_command_ended_with()
    {
        // The Stop's first callback is the test's: it holds the others, the look's among them, until the turn has ended. So only what was kept as the command ended can be there.
        PermissionRequest request = Command("c1", "echo 'npm: command not found' && ./npm test");
        TaskCompletionSource looking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource stopAsked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim held = new();
        _fixture.Files.Looking = path =>
        {
            if (path.EndsWith(".tool-versions", StringComparison.Ordinal))
            {
                looking.TrySetResult();
                held.Wait(Token);
            }
        };
        Task<CommandReply> ran = Task.FromException<CommandReply>(new InvalidOperationException("It never began."));
        FakeTurn turn = new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host((host, stop) =>
            {
                ran = Task.Run(() => host.RunCommandAsync(request, timeout: null, stop).AsTask(), CancellationToken.None);
                return Task.CompletedTask;
            })
            .Host(async (_, stop) =>
            {
                await looking.Task.WaitAsync(Token);
                stop.Register(() =>
                {
                    stopAsked.SetResult();
                    held.Wait(Token);
                });
                listening.SetResult();
                await stopAsked.Task.WaitAsync(Token);
                throw new OperationCanceledException(stop);
            });
        (ThreadId thread, ThreadView view) = await StartAsync(turn);
        try
        {
            await using (view)
            {
                await AllowAsync(thread, view, "echo");
                // A Stop that came before the turn listens for it would run its callback in the turn itself, which would then never end.
                await listening.Task.WaitAsync(Token);

                Task stopping = Task.Run(() => _fixture.Engine.Threads.PauseAsync(thread, Token), Token);
                await view.WaitForStateAsync(ThreadState.Stopped);
                CommandRun kept = view.ToolCalls.Single().Run!;
                ran.IsCompleted.ShouldBeFalse("the look is still held");
                held.Set();
                await stopping;
                await ran;

                (kept.State, kept.ExitCode).ShouldBe((CommandState.Exited, 127));
            }
        }
        finally
        {
            held.Set();
        }
    }

    [Fact]
    public async Task An_opened_finished_command_reads_its_whole_kept_output_cleaned_as_lines()
    {
        // AC-3: past the event's inline size, the output is in its blob.
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // It ends inside a title sequence: finished, that is drawn as the marker (re-check of 476eff0, infosec N-1).
        FakeTurn turn = Running((Command("c1", "seq 1 3000; printf 'a\\rb\\n\\033]0;t'"), reply));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", reply.Task)));
        await using (view)
        {
            await AllowAsync(thread, view, "seq");
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            ToolOutput? output = await _fixture.Engine.Threads.ReadToolOutputAsync(thread, view.ToolCalls.Single().Seq, Token);

            output.ShouldNotBeNull();
            output.Truncated.ShouldBeFalse();
            output.Lines.Count.ShouldBe(3002);
            output.Lines[0].ShouldBe("1");
            output.Lines.Skip(output.Lines.Count - 2).ShouldBe(["b", Saffron.Core.Commands.OutputText.UnfinishedMarker]);
            view.ToolCalls.Single().Tail.ShouldBe("b\n" + Saffron.Core.Commands.OutputText.UnfinishedMarker);
        }
    }

    [Fact]
    public async Task Only_a_command_calls_output_can_be_read()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("Hi.")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Hello");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        (await _fixture.Engine.Threads.ReadToolOutputAsync(thread, view.Items[0].Seq, Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_command_that_climbs_out_of_the_folder_is_refused_and_never_asked_about_or_run()
    {
        // AC-9, AC-10.
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "cd ../../../../ && ls"), reply));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult("c1", ToolOutcome.Denied, PermissionMessages.LeavesWorkingFolder, OmittedBlocks: 0));
        (_, ThreadView view) = await StartAsync(turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        await using (view)
        {
            CommandReply answered = await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            answered.ShouldBe(new CommandReply(PermissionMessages.LeavesWorkingFolder, IsError: true, Allowed: false));
            view.Approval.ShouldBeNull();
            view.ToolCalls.ShouldHaveSingleItem().Status.ShouldBe(ToolCallStatus.Refused);
        }

        // One start: the sandbox's own self-test before the first command. The refused command never reached the sandbox.
        _fixture.CommandSandbox.Started.Count.ShouldBe(1);
        _fixture.Column("SELECT json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision'").ShouldBe([PermissionRules.LeavesWorkingFolder]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task After_a_command_ends_outside_the_folder_the_next_starts_in_it_and_is_told_so()
    {
        // AC-11: the text check cannot see a cd in a file the command sources; the remembered folder does not follow it out.
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandReply> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "printf 'cd /\\n' > go.sh && . ./go.sh"), first), (Command("c2", "pwd"), second));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task), ("c2", second.Task)));
        await using (view)
        {
            await AllowAsync(thread, view, "printf");
            await first.Task.WaitAsync(Token);
            await AllowAsync(thread, view, "pwd");

            (await second.Task.WaitAsync(Token)).Text.ShouldBe(
                "Started in the project folder; the last command ended outside it.\n" + _fixture.Paths.ScratchDirectory(thread.Value));
            await view.WaitForStateAsync(ThreadState.Done);
        }
    }
}
