using System.Diagnostics;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Saffron runs every agent command (feature 0006, section 3.3; proposal 0002, section 2; AC-1, AC-4, AC-6): the engine's
/// part, against a real SQLite file and the fake provider, with a stand-in sandbox that runs a plain child process.
/// </summary>
public sealed class CommandTests : IAsyncDisposable
{
    /// <summary>Issue #31: the host socket a refusal is for, which only the user's row names.</summary>
    // Ten digits: a short number stands in a time or an id of the log by chance.
    private static readonly HostSocketAtFault HeldSocket = new("/opt/thing/s.sock") { Holder = new SocketHolder("python3", 1_987_654_321, SocketHolderKind.Program) };

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PermissionRequest Command(string callId, string command) =>
        FakeAsk.Command(callId, command).Request;

    /// <summary>A turn that reports the call, runs it through the host, reports its result as the adapter would, and ends.</summary>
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

    /// <summary>Each call's result as the adapter passes it on (the bridge's answer, as the CLI hands it back), then a reply.</summary>
    private static FakeTurn Ending(FakeTurn turn, params (string CallId, Task<CommandReply> Reply)[] results)
    {
        foreach ((string callId, Task<CommandReply> reply) in results)
        {
            turn.Host(async (_, _) => await reply);
            turn.Emit(new ToolResult(callId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        return turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
    }

    private async Task<(ThreadId Thread, ThreadView View)> StartAsync(FakeTurn turn, string text = "Run it")
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync(text);
        ThreadView view = _fixture.Observe(thread);
        return (thread, view);
    }

    private async Task AllowAsync(ThreadId thread, ThreadView view)
    {
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
    }

    [Fact]
    public async Task An_allowed_command_runs_in_the_sandbox_in_the_threads_folder_and_its_output_is_recorded_whole()
    {
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PermissionRequest request = Command("c1", "pwd; seq 1 50000 | tail -1; echo err >&2");
        FakeTurn turn = Running((request, reply));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult("c1", ToolOutcome.Succeeded, "the model's copy", OmittedBlocks: 0));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn));
        await using (view)
        {
            await AllowAsync(thread, view);
            CommandReply answered = await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            string folder = _fixture.Paths.ScratchDirectory(thread.Value);
            answered.ShouldBe(new CommandReply(folder + "\n50000\nerr", IsError: false, Allowed: true));
            SandboxPolicy policy = _fixture.CommandSandbox.Started[^1];
            policy.WorkingDirectory.ShouldBe(folder);
            policy.Hidden.ShouldBe([_fixture.HomeDirectory, _fixture.Paths.DataDirectory]);
            policy.Environment["GIT_DIR"].ShouldBe(Path.Combine(_fixture.Paths.DataDirectory, CommandPolicy.NoRepositoryFolder));
            _fixture.CommandSandbox.SelfTests.ShouldBe(1);
        }

        // The record is what ran, whole, with its exit code: not the copy the adapter passed on.
        _fixture.Column("SELECT json_extract(payload_json, '$.output') || '/' || json_extract(payload_json, '$.exit_code') FROM event WHERE kind = 'tool_result'")
            .ShouldBe([_fixture.Paths.ScratchDirectory(thread.Value) + "\n50000\nerr\n/0"]);
    }

    [Fact]
    public async Task The_stubs_the_adapter_names_are_kept_out_of_the_commands_git_while_they_are_empty()
    {
        // Issue #2: the adapter names what its runtime made this turn; each command's git ignores those still empty.
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandReply> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session();
        turn.Host((host, _) =>
        {
            string folder = _fixture.Provider.Requests[^1].WorkingDirectory;
            File.WriteAllText(Path.Combine(folder, ".env"), string.Empty);
            File.WriteAllText(Path.Combine(folder, ".npmrc"), string.Empty);
            host.NoteRuntimeStubs([Path.Combine(folder, ".env"), Path.Combine(folder, ".npmrc")]);
            return Task.CompletedTask;
        });
        PermissionRequest one = Command("c1", "echo x > .npmrc");
        PermissionRequest two = Command("c2", "true");
        turn.Emit(new ToolCallStarted("c1", one.Tool, one.Effect, one.Target, one.InputJson, one.Verdict));
        turn.Host(async (host, cancellationToken) => first.TrySetResult(await host.RunCommandAsync(one, timeout: null, cancellationToken)));
        turn.Emit(new ToolCallStarted("c2", two.Tool, two.Effect, two.Target, two.InputJson, two.Verdict));
        turn.Host(async (host, cancellationToken) => second.TrySetResult(await host.RunCommandAsync(two, timeout: null, cancellationToken)));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task), ("c2", second.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            await first.Task.WaitAsync(Token);
            await view.WaitForAsync(seen => seen.Approval is not null && seen.Approval.Input.StartsWith("true", StringComparison.Ordinal));
            await AllowAsync(thread, view);
            await second.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.Started[^2].Files.ShouldBe([new SandboxFile(CommandPolicy.RuntimeStubsExcludeFile, "/.env\n/.npmrc\n")]);

        // The first command wrote to .npmrc: from then on it is the project's, and only .env is ignored.
        _fixture.CommandSandbox.Started[^1].Files.ShouldBe([new SandboxFile(CommandPolicy.RuntimeStubsExcludeFile, "/.env\n")]);
    }

    [Fact]
    public async Task A_worktree_threads_commands_see_the_main_repositorys_config_only_as_the_settings_git_needs()
    {
        // R-054 option (b).
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "saffron-project");
        string common = Path.Combine(project, ".git");
        Directory.CreateDirectory(common);
        await File.WriteAllTextAsync(Path.Combine(common, "config"), "[core]\n\trepositoryformatversion = 0\n[remote \"origin\"]\n\turl = https://t:SECRET@x/r\n", Token);
        _fixture.Git.MakesFolders = true;
        _fixture.Git.AddRepository(project, new Core.Git.RepositoryFacts(project, common, common, string.Empty, "main", null), [new Contracts.Workspace.BaseBranch("main", false)]);
        string projectId = ((Contracts.Workspace.ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running((Command("c1", "true"), reply)), ("c1", reply.Task)));

        StartThreadResult started = await _fixture.Engine.Threads.StartAsync(
            new ProjectSource(projectId), "Run it", new Placement(WorkspaceKind.Worktree, "main"), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await AllowAsync(thread, view);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.Started[^1].Files.ShouldBe([new SandboxFile(Path.Combine(common, "config"), "[core]\n\trepositoryformatversion = 0\n")]);
    }

    [Fact]
    public async Task A_command_where_the_sandbox_cannot_run_is_refused_by_a_fixed_rule_and_nothing_runs_or_asks()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.BwrapMissing;
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PermissionRequest request = Command("c1", "ls");
        FakeTurn turn = Running((request, reply));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult("c1", ToolOutcome.Denied, SandboxMessages.For(SandboxReasons.BwrapMissing), OmittedBlocks: 0));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn));
        await using (view)
        {
            CommandReply answered = await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            answered.ShouldBe(new CommandReply(SandboxMessages.For(SandboxReasons.BwrapMissing), IsError: true, Allowed: false));
            answered.Text.ShouldStartWith("Commands can't run on this machine: bubblewrap (bwrap) isn't installed.");
            view.Approval.ShouldBeNull();
            view.ToolCalls.ShouldHaveSingleItem().Status.ShouldBe(ToolCallStatus.Refused);
        }

        _fixture.CommandSandbox.Started.ShouldBeEmpty();
        _fixture.Column("SELECT json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision'").ShouldBe(["fixed:sandbox_unavailable"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_self_test_that_dies_after_its_first_line_never_passes_though_it_is_reported_to_have_exited_0()
    {
        // Issue #58, infosec F-A: the pass is kept for the session, so a wrong 0 here would let every command run unproven.
        _fixture.CommandSandbox.SelfTestDiesReportedAsZero = true;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "ls"), first));
        (_, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await view.WaitForAsync(seen => seen.Approval is not null || seen.Header?.State == ThreadState.Done);
            view.Approval.ShouldBeNull();
            (await first.Task.WaitAsync(Token)).ShouldBe(new CommandReply(SandboxMessages.For(SandboxReasons.SelfTestFailed), IsError: true, Allowed: false));
        }
    }

    [Fact]
    public async Task A_failed_self_test_refuses_every_command_of_the_session()
    {
        _fixture.CommandSandbox.SelfTestOutput = "FAIL:network";
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandReply> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "ls"), first), (Command("c2", "ls"), second));
        (_, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task), ("c2", second.Task)));
        await using (view)
        {
            (await first.Task.WaitAsync(Token)).Text.ShouldBe(SandboxMessages.For(SandboxReasons.SelfTestFailed));
            (await second.Task.WaitAsync(Token)).Allowed.ShouldBeFalse();
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.SelfTests.ShouldBe(1);
        _fixture.CommandSandbox.Started.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_self_test_refused_for_a_host_socket_names_the_program_to_the_user_and_never_to_the_agent()
    {
        // Infosec N-1 and the round-5 decision on record: the program's name is shown to the user, never sent to the provider.
        _fixture.CommandSandbox.FailNextSelfTest = SandboxReasons.HostSocketUnsafe;
        _fixture.CommandSandbox.FailNextSelfTestHeldBy = "python3";
        _fixture.CommandSandbox.FailNextSelfTestSocket = HeldSocket;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first));
        (_, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            CommandReply reply = await first.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            reply.Text.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
            reply.Text.ShouldNotContain("python3");
            reply.Text.ShouldNotContain(HeldSocket.Name);
            view.Items.OfType<ToolCallItem>().Single().Tail!.ShouldContain(HeldSocket.Name);
            view.Items.OfType<ToolCallItem>().Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail("python3", HeldSocket)));
        }
    }

    [Fact]
    public async Task A_command_whose_status_was_lost_is_an_error_to_the_agent_and_its_row_says_so()
    {
        _fixture.CommandSandbox.ReportsExit = 0;
        _fixture.CommandSandbox.Control = _ => Stream.Null;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            CommandReply reply = await first.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            reply.ShouldBe(new CommandReply(CommandRunner.StatusUnknownNote + "\none", IsError: true, Allowed: true));
            ToolCallItem row = view.Items.OfType<ToolCallItem>().Single();
            row.Tail.ShouldBe(CommandRunner.StatusUnknownNote);

            // Feature 0047, DQ-270: it did run, so its row says so and never that Saffron didn't run it.
            (row.Why, row.Run!.State).ShouldBe(
                (new WhyLines("Saffron couldn't read how this command ended.", "It doesn't count as passed. Run it again."), CommandState.Unknown));
        }
    }

    [Fact]
    public async Task A_command_refused_for_a_host_socket_names_the_program_to_the_user_and_never_to_the_agent()
    {
        _fixture.CommandSandbox.FailNextStart = SandboxReasons.HostSocketUnsafe;
        _fixture.CommandSandbox.FailNextStartHeldBy = "python3";
        _fixture.CommandSandbox.FailNextStartSocket = HeldSocket;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            CommandReply reply = await first.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            reply.Text.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
            reply.Text.ShouldNotContain("python3");
            reply.Text.ShouldNotContain(HeldSocket.Name);
            view.Items.OfType<ToolCallItem>().Single().Tail!.ShouldContain(HeldSocket.Name);
            view.Items.OfType<ToolCallItem>().Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail("python3", HeldSocket)));

            // DQ-534: what the agent was told, whole, and apart from it what only the user is told.
            WhyOpened opened = view.Items.OfType<ToolCallItem>().Single().Opened!;
            opened.Told.ShouldBe(reply.Text);
            opened.Apart!.ShouldContain(HeldSocket.Name);
            opened.Apart!.ShouldContain("python3");
            opened.ToString().ShouldBe(nameof(WhyOpened));
            await using ThreadView later = _fixture.Observe(thread);
            await later.WaitForAsync(seen => seen.Header is not null);
            later.ToolCalls.ShouldHaveSingleItem().Opened.ShouldBe(opened);
        }
    }

    [Fact]
    public async Task A_command_refused_for_a_git_folder_says_where_it_is_to_the_user_and_never_to_the_agent()
    {
        _fixture.CommandSandbox.FailNextStart = SandboxReasons.GitFolderUnsafe;
        _fixture.CommandSandbox.FailNextStartHeldBy = "deep/sub/.git";
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            CommandReply reply = await first.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);

            reply.Text.ShouldBe(SandboxMessages.For(SandboxReasons.GitFolderUnsafe));
            reply.Text.ShouldNotContain("deep/sub/.git");
            view.Items.OfType<ToolCallItem>().Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.GitFolderUnsafe, heldBy: "deep/sub/.git"));
            view.Items.OfType<ToolCallItem>().Single().Tail!.ShouldEndWith("'deep/sub/.git'");
            view.Items.OfType<ToolCallItem>().Single().Why.ShouldBe(new WhyLines("A .git in this thread's folder is in the way.", "Its path there: 'deep/sub/.git'"));
        }
    }

    [Fact]
    public async Task What_only_the_user_is_told_of_a_refusal_is_in_its_row_and_nowhere_that_leaves_saffron()
    {
        // Feature 0047, D-S24: the reply, the next turn's request, the thread's name, a notification and the log.
        _fixture.CommandSandbox.FailNextStart = SandboxReasons.HostSocketUnsafe;
        _fixture.CommandSandbox.FailNextStartHeldBy = "python3";
        _fixture.CommandSandbox.FailNextStartSocket = HeldSocket;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            CommandReply reply = await first.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
            _fixture.Provider.Enqueue(FakeTurn.Reply("Tried again."));
            (await _fixture.Engine.Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
            await _fixture.Provider.RequestedAsync(2).WaitAsync(Patience.Limit, Token);
            await view.WaitForStateAsync(ThreadState.Done);

            string process = HeldSocket.Holder!.Process.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string sent = string.Join('\n', _fixture.Provider.Requests.Select(request => request.UserMessage))
                + reply.Text + string.Join('\n', _fixture.Provider.TitleRequests.Select(title => title.Message)) + view.Header!.Title;
            foreach (string own in (string[])["python3", HeldSocket.Name, process, "is in the way"])
            {
                sent.ShouldNotContain(own);
                EngineFixture.FilesContaining(_fixture.LogDirectory, own).ShouldBeEmpty(own);
            }

            WhyLines why = view.Items.OfType<ToolCallItem>().Single().Why!;
            why.First.ShouldContain(process);
            why.ToString().ShouldBe(nameof(WhyLines));
        }
    }

    [Fact]
    public async Task A_refusal_read_back_from_the_record_has_the_same_lines()
    {
        _fixture.CommandSandbox.FailNextStart = SandboxReasons.TooManyGitFolders;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Header is not null);
        later.ToolCalls.ShouldHaveSingleItem().Why.ShouldBe(new WhyLines("This thread's folder holds too many git repositories to protect.", "Saffron can protect about 450. The file tools still work."));
        later.ToolCalls[0].Tail.ShouldBe(SandboxMessages.For(SandboxReasons.TooManyGitFolders));
    }

    [Fact]
    public async Task A_command_that_ran_never_has_lines_of_saffrons_whatever_it_prints()
    {
        // Feature 0047, D-S23.
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "printf 'Saffron makes commits and pushes itself. Agents can.\\n'; exit 1"), first));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.ShouldHaveSingleItem().Why.ShouldBeNull();
        }
    }

    [Fact]
    public async Task A_self_test_refused_for_a_host_socket_is_run_again_for_the_next_command()
    {
        // ADR 0067, point 2: the socket may be gone by the next command; the refusal is not kept for the session.
        _fixture.CommandSandbox.FailNextSelfTest = SandboxReasons.HostSocketUnsafe;
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandReply> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "echo one"), first), (Command("c2", "echo two"), second));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task), ("c2", second.Task)));
        await using (view)
        {
            (await first.Task.WaitAsync(Token)).Text.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
            await AllowAsync(thread, view);
            (await second.Task.WaitAsync(Token)).ShouldBe(new CommandReply("two", IsError: false, Allowed: true));
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.SelfTests.ShouldBe(1);
    }

    [Fact]
    public async Task A_folder_a_command_cds_into_carries_over_in_the_turn_and_a_variable_does_not_and_the_next_turn_starts_afresh()
    {
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandReply> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "mkdir -p sub && cd sub && export X=1"), first), (Command("c2", "pwd; echo ${X:-unset}"), second));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task), ("c2", second.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            await first.Task.WaitAsync(Token);
            await view.WaitForAsync(seen => seen.Approval is not null && seen.Approval.Input.StartsWith("pwd", StringComparison.Ordinal));
            await AllowAsync(thread, view);
            string folder = _fixture.Paths.ScratchDirectory(thread.Value);
            (await second.Task.WaitAsync(Token)).Text.ShouldBe(Path.Combine(folder, "sub") + "\nunset");
            await view.WaitForStateAsync(ThreadState.Done);

            TaskCompletionSource<CommandReply> next = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _fixture.Provider.Enqueue(Ending(Running((Command("c3", "pwd"), next)), ("c3", next.Task)));
            (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
            await AllowAsync(thread, view);
            (await next.Task.WaitAsync(Token)).Text.ShouldBe(folder);
        }
    }

    [Fact]
    public async Task A_forged_folder_line_outside_the_working_folder_does_not_carry_over()
    {
        // Infosec F-6, review m1: a command can forge the line; no command starts outside the working folder, and the next
        // one is told it started over (feature 0022, AC-11).
        TaskCompletionSource<CommandReply> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandReply> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running(
            (Command("c1", $"trap - EXIT; printf '\\n{CommandRunner.DirectoryMarker}/etc\\n' >&10"), first),
            (Command("c2", "pwd"), second));
        (ThreadId thread, ThreadView view) = await StartAsync(Ending(turn, ("c1", first.Task), ("c2", second.Task)));
        await using (view)
        {
            await AllowAsync(thread, view);
            await first.Task.WaitAsync(Token);
            await view.WaitForAsync(seen => seen.Approval is not null && seen.Approval.Input.StartsWith("pwd", StringComparison.Ordinal));
            await AllowAsync(thread, view);
            (await second.Task.WaitAsync(Token)).Text.ShouldBe(CommandRunner.StartedOverNote + "\n" + _fixture.Paths.ScratchDirectory(thread.Value));
            await view.WaitForStateAsync(ThreadState.Done);
        }
    }

    [Fact]
    public async Task With_no_known_home_folder_every_command_is_refused()
    {
        // Review M5: a home folder Saffron does not know cannot be hidden.
        _fixture.NoHomeDirectory = true;
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = Running((Command("c1", "ls"), reply));
        (_, ThreadView view) = await StartAsync(Ending(turn, ("c1", reply.Task)));
        await using (view)
        {
            CommandReply answered = await reply.Task.WaitAsync(Token);
            answered.ShouldBe(new CommandReply(SandboxMessages.For(SandboxReasons.HomeUnknown), IsError: true, Allowed: false));
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.CommandSandbox.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task Pausing_the_thread_mid_command_ends_the_command()
    {
        string tag = "saffronstop" + Guid.NewGuid().ToString("N")[..8];
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session();
        PermissionRequest request = Command("c1", $"exec -a {tag} sleep 300");
        turn.Emit(new ToolCallStarted("c1", request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) =>
        {
            try
            {
                reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                reply.TrySetCanceled(cancellationToken);
                throw;
            }
        });
        TaskCompletionSource<Task<int>> program = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.CommandSandbox.NextProgram = program;
        (ThreadId thread, ThreadView view) = await StartAsync(turn);
        await using (view)
        {
            await AllowAsync(thread, view);

            // The command's process is running (the sandbox has started it) and, a 300 s sleep, has not ended by itself.
            Task<int> exit = await program.Task.WaitAsync(Patience.Limit, Token);
            exit.IsCompleted.ShouldBeFalse();
            await _fixture.Engine.Threads.PauseAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
            await Should.ThrowAsync<OperationCanceledException>(reply.Task.WaitAsync(Patience.Limit, Token));

            // Killed, not ended: SIGKILL's 128 + 9. Reaped, so nothing of it or of what it forked is left under its tag.
            (await exit.WaitAsync(Patience.Limit, Token)).ShouldBe(137);
            Tagged(tag).ShouldBe(0);
        }
    }

    private static int Tagged(string tag) =>
        Directory.EnumerateDirectories("/proc").Count(folder =>
        {
            try
            {
                return int.TryParse(Path.GetFileName(folder), out _) && File.ReadAllText(Path.Combine(folder, "cmdline")).Contains(tag, StringComparison.Ordinal);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        });
}
