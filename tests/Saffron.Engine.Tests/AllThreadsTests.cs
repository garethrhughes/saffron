using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0037, AC-10 and AC-11 (ADR 0077 points 11 and 12): what the window opens on, and what All threads is told.</summary>
public sealed class AllThreadsTests : IAsyncDisposable
{
    private const string LeftoverSelection = "SELECT count(*) FROM setting WHERE key = 'workspace.selection'";

    private readonly QueueWorld _world = new();

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // --- AC-10

    [Fact]
    public async Task Saffron_opens_on_all_threads_whatever_was_open_and_remembers_nothing()
    {
        await _world.StartAsync();
        (await SelectionAsync()).ShouldBe(new NewThreadSelected(new ScratchpadSource()));
        ThreadId thread = await Fixture.RunThreadAsync("One");
        (await SelectionAsync()).ShouldBe(new ThreadSelected(thread));
        await Fixture.Engine.Workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), Token);
        await Fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);

        await Fixture.RestartAsync();

        (await SelectionAsync()).ShouldBe(new AllThreadsSelected());
        Fixture.Column(LeftoverSelection).ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_selection_an_older_build_left_is_not_read_and_is_deleted()
    {
        await _world.StartAsync();
        ThreadId thread = await Fixture.RunThreadAsync("One");
        await Fixture.Store.WriteAsync(
            new WriteCommand([new SetSetting("workspace.selection", $$"""{"kind":"thread","threadId":"{{thread.Value}}"}""", DateTimeOffset.UnixEpoch)], Flush: true), Token);
        Fixture.Column(LeftoverSelection).ShouldBe(["1"]);

        await Fixture.RestartAsync();

        (await SelectionAsync()).ShouldBe(new AllThreadsSelected());
        Fixture.Column(LeftoverSelection).ShouldBe(["0"]);
    }

    [Fact]
    public async Task All_threads_can_be_selected_and_deleting_the_open_thread_shows_it()
    {
        await _world.StartAsync();
        await Fixture.RunThreadAsync("Kept");
        ThreadId open = await Fixture.RunThreadAsync("Open");
        await Threads.DeleteAsync(open, Token);
        (await SelectionAsync()).ShouldBe(new AllThreadsSelected());

        await Fixture.Engine.Workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), Token);
        await Fixture.Engine.Workspace.SelectAsync(new AllThreadsSelected(), Token);
        (await SelectionAsync()).ShouldBe(new AllThreadsSelected());
    }

    // --- What a title and a project's name draw

    [Fact]
    public async Task A_hidden_character_in_a_title_or_a_projects_name_is_drawn_wherever_a_row_is_built()
    {
        // Infosec over the merged slice, L-4. The project's name is its folder's, which anyone may have made.
        await _world.StartAsync();
        string folder = Path.Combine(Fixture.Root, "projects", "pay\u202Ecod\u0007e");
        Directory.CreateDirectory(folder);
        (await Fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ShouldBeOfType<ProjectAdded>();
        ThreadId thread = await Fixture.RunThreadAsync("Fix\tthe \u202Elog\u0007in");
        Fixture.Column($"SELECT title FROM thread WHERE id = '{thread.Value}'").ShouldBe(["Fix the \uFFFDlog\uFFFDin"]);

        // One an older build stored as it was typed.
        await Fixture.Store.WriteAsync(new WriteCommand([new SetThreadTitle(thread.Value, "Old\u202Eti\u0007tle")], Flush: true), Token);
        await Fixture.RestartAsync();

        const string Drawn = "Old\uFFFDti\uFFFDtle";
        await using Screen screen = await OpenAsync();
        screen.Rows[thread].Title.ShouldBe(Drawn);
        WorkspaceSnapshot workspace = await WorkspaceTests.SnapshotAsync(Fixture);
        workspace.Scratchpad.Single().Title.ShouldBe(Drawn);
        workspace.Projects.Single().Name.ShouldBe("pay\uFFFDcod\uFFFDe");
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Header!.Title.ShouldBe(Drawn);
    }

    [Theory]
    [InlineData("a repository")]
    [InlineData("not a repository")]
    [InlineData("gone")]
    public async Task A_hidden_character_in_a_projects_folder_is_drawn_in_the_new_thread_form_and_in_a_threads_header(string kind)
    {
        // Infosec's re-review: these two had the name, and the form the path too, as the folder has them.
        await _world.StartAsync();
        string folder = Path.Combine(Fixture.Root, "projects", "pay\u202Ecod\u0007e");
        Directory.CreateDirectory(folder);
        if (kind == "a repository")
        {
            string common = Path.Combine(folder, ".git");
            Fixture.Git.AddRepository(folder, new RepositoryFacts(folder, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        }

        string project = ((ProjectAdded)await Fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Checkout, null));
        if (kind == "gone")
        {
            Directory.Move(folder, Path.Combine(Fixture.Root, "elsewhere"));
        }

        const string Name = "pay\uFFFDcod\uFFFDe";
        NewThreadState form = await TurnTests.FirstAsync(Fixture.Engine.Workspace.ObserveNewThreadAsync(new ProjectSource(project), Token));
        (form.Location.Label, form.Location.DisplayPath).ShouldBe((Name, Path.Combine(Fixture.Root, "projects", Name)));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        (view.Header!.Location.Label, view.Header.Location.DisplayPath).ShouldBe((Name, Path.Combine(Fixture.Root, "projects", Name)));
    }

    // --- AC-11

    [Fact]
    public async Task The_first_batch_is_every_thread_and_the_cap()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId done = await Fixture.RunThreadAsync("Done");
        Fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.ProviderError));
        ThreadId failed = await Fixture.RunThreadAsync("Failed", ThreadState.Failed);
        await _world.WorkingAsync("One");
        ThreadId working = await _world.WorkingAsync("Two");
        ThreadId queued = await _world.StartAsync(new ProjectSource(project), "Queued", new Placement(WorkspaceKind.Checkout, null));

        await using Screen screen = await OpenAsync();

        screen.RunningCap.ShouldBe(2);
        screen.Rows.Count.ShouldBe(5);
        Facts(screen.Rows[done]).ShouldBe(("Done", null, ThreadState.Done, null, false));
        Facts(screen.Rows[failed]).ShouldBe(("Failed", null, ThreadState.Failed, RunErrorKind.ProviderError, true));
        Facts(screen.Rows[working]).ShouldBe(("Two", null, ThreadState.Working, null, false));
        Facts(screen.Rows[queued]).ShouldBe(("Queued", project, ThreadState.Queued, null, false));
        screen.Rows.Values.ShouldAllBe(row => row.Step == null && row.QueueBlock == SendBlock.None);
    }

    [Fact]
    public async Task A_thread_that_is_new_changes_is_named_or_goes_is_told()
    {
        await _world.StartAsync();
        await using Screen screen = await OpenAsync();
        Fixture.Provider.Titles = (_, _, _) => Task.FromResult<TitleReply?>(new TitleReply("A short name"));
        TurnGate gate = _world.HoldNextTurn();

        ThreadId thread = await Fixture.StartThreadAsync("The task");
        await screen.UntilAsync(rows => rows.TryGetValue(thread, out AllThreadsRow? row) && row is { State: ThreadState.Working, Title: "A short name" });
        DateTimeOffset began = screen.Rows[thread].LatestActivity;
        gate.Release();
        await screen.UntilAsync(rows => rows[thread].State == ThreadState.Done);
        screen.Rows[thread].LatestActivity.ShouldBeGreaterThan(began);
        await Threads.DeleteAsync(thread, Token);

        await screen.UntilAsync(rows => rows.Count == 0);
    }

    [Fact]
    public async Task A_workflow_says_which_step_it_is_at_as_the_strip_counts_and_names_it()
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(_world.HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), """
            name: Flow
            steps:
              - agent: developer
              - if: developer.summary == "never"
                steps:
                  - id: skipped
                    agent: developer
              - agent: reviewer
              - id: ok
                gate:
                  show: [reviewer.summary]
            """);
        await _world.StartAsync();
        await using Screen screen = await OpenAsync();
        TurnGate first = new();
        TurnGate second = new();
        Fixture.Provider.Enqueue(Held(first, """{"summary":"Made it."}"""));
        Fixture.Provider.Enqueue(Held(second, """{"summary":"Read it."}"""));

        ThreadId thread = await _world.StartAsync(new ScratchpadSource(), "The task", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");
        await screen.UntilAsync(rows => rows.TryGetValue(thread, out AllThreadsRow? row) && row.Step == new AllThreadsStep(1, "developer"));
        first.Release();

        // The handoff changes no state, so it has to be told of its own.
        await screen.UntilAsync(rows => rows[thread] is { State: ThreadState.Working } row && row.Step == new AllThreadsStep(3, "reviewer"));
        second.Release();
        await screen.UntilAsync(rows => rows[thread] is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.Gate } row && row.Step == new AllThreadsStep(4, "ok"));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token);
        await screen.UntilAsync(rows => rows[thread] is { State: ThreadState.Done, Step: null });
    }

    [Theory]
    [InlineData(ToolEffect.Runs, WaitingFor.Command)]
    [InlineData(ToolEffect.Writes, WaitingFor.Edit)]
    [InlineData(ToolEffect.Reads, WaitingFor.OtherTool)]
    [InlineData(ToolEffect.Network, WaitingFor.OtherTool)]
    [InlineData(ToolEffect.Other, WaitingFor.OtherTool)]
    public void What_a_waiting_call_does_says_what_the_thread_asks_for(ToolEffect effect, WaitingFor asks) => Core.Threads.ThreadEngine.AsksOf(effect).ShouldBe(asks);

    [Fact]
    public async Task A_thread_that_waits_for_a_command_says_so_until_it_is_answered()
    {
        await _world.StartAsync();
        await using Screen screen = await OpenAsync();
        using FakeAsk ask = FakeAsk.Command("c1", "touch made.txt");
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Wait(gate).Emit(new TurnCompleted()));

        ThreadId thread = await Fixture.StartThreadAsync("The task");
        await screen.UntilAsync(rows => rows.TryGetValue(thread, out AllThreadsRow? row) && row is { State: ThreadState.NeedsYou, Asks: WaitingFor.Command });
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, null, Token);

        await screen.UntilAsync(rows => rows[thread] is { State: ThreadState.Working, Asks: WaitingFor.None });
        gate.Release();
        await screen.UntilAsync(rows => rows[thread].State == ThreadState.Done);
    }

    [Fact]
    public async Task A_thread_that_asks_about_its_projects_commands_says_so_and_is_at_no_step()
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), """
            name: Flow
            steps:
              - id: checked
                run: project.commands.check
              - agent: developer
            """);
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, Contracts.Hosting.AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        await using Screen screen = await OpenAsync();

        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Checkout, null), "workflow:flow");
        await screen.UntilAsync(rows => rows.TryGetValue(thread, out AllThreadsRow? row) && row.State == ThreadState.NeedsYou);
        AllThreadsRow asking = screen.Rows[thread];
        (asking.Reason, asking.Asks, asking.Step).ShouldBe((ThreadStateReason.Gate, WaitingFor.ProjectCommands, null));

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token)).ShouldBe(SendBlock.None);

        // Answered, the thread is at its first step, a command, which is asked about in its turn.
        await screen.UntilAsync(rows => rows[thread] is { Reason: ThreadStateReason.Approval, Asks: WaitingFor.Command } row && row.Step == new AllThreadsStep(1, "checked"));
    }

    [Fact]
    public async Task An_open_queued_thread_is_told_what_holds_it_as_its_row_is()
    {
        await _world.StartAsync();
        ThreadId first = await _world.WorkingAsync("One");
        ThreadId second = await _world.WorkingAsync("Two");
        ThreadId older = await _world.QueuedAsync("Older");
        await using ThreadView view = Fixture.Observe(older);
        await view.WaitForAsync(seen => seen.Composer is { Block: SendBlock.Queued, QueueBlock: SendBlock.None });

        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.Locked;
        await _world.EndAsync(first);
        await view.WaitForAsync(seen => seen.Composer is { Block: SendBlock.Queued, QueueBlock: SendBlock.SecretStoreLocked });
        await using ThreadView other = Fixture.Observe(second);
        await other.WaitForAsync(seen => seen.Composer is { QueueBlock: SendBlock.None });

        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.None;
        _world.HoldNextTurn();
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
        await view.WaitForAsync(seen => seen is { Header.State: ThreadState.Working, Composer.QueueBlock: SendBlock.None });
    }

    [Fact]
    public async Task What_holds_the_queue_is_told_and_goes_with_it()
    {
        await _world.StartAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId older = await _world.QueuedAsync("Older");
        await using Screen screen = await OpenAsync();
        AllThreadsRow placed = screen.Rows[older];
        Fixture.Column($"SELECT created_at FROM thread WHERE id = '{older.Value}'").Single().ShouldBe(placed.LatestActivity.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture));

        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.Locked;
        await _world.EndAsync(first);
        await screen.UntilAsync(rows => rows[older].QueueBlock == SendBlock.SecretStoreLocked);
        screen.Rows[older].LatestActivity.ShouldBe(placed.LatestActivity);

        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.None;
        _world.HoldNextTurn();
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
        await screen.UntilAsync(rows => rows[older] is { State: ThreadState.Working, QueueBlock: SendBlock.None });
    }

    [Fact]
    public async Task What_a_check_in_a_worktree_holds_is_told_too()
    {
        // This block is not on the provider's card: only the pass knows it.
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Worktree, "main"));
        Fixture.Provider.PreflightResult = new PreflightResult(Passed: true, Code: null, WorktreeIsolationChecked: false);
        await Fixture.Engine.Providers.ResolveRuntimeAsync(Fixture.Provider.Id, Token);
        await using Screen screen = await OpenAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Composer is not null);
        screen.Rows[thread].QueueBlock.ShouldBe(SendBlock.None);

        await _world.EndAsync(first);

        await screen.UntilAsync(rows => rows[thread].QueueBlock == SendBlock.IsolationNotChecked);
        await view.WaitForAsync(seen => seen.Composer!.QueueBlock == SendBlock.IsolationNotChecked);
    }

    [Fact]
    public async Task A_changed_cap_is_told()
    {
        await _world.StartAsync();
        await using Screen screen = await OpenAsync();

        await Fixture.Engine.RunSettings.SetRunningCapAsync(5, Token);

        await screen.UntilAsync(_ => screen.RunningCap == 5);
    }

    [Fact]
    public async Task No_message_command_path_or_tool_input_is_told()
    {
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        await using Screen screen = await OpenAsync();
        using FakeAsk ask = FakeAsk.Command("c1", "rm canary-command.txt");
        Fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("canary-reply")).Emit(new MessageCompleted("canary-reply")).Ask(ask).Emit(new TurnCompleted()));

        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "Title line\ncanary-message", new Placement(WorkspaceKind.Checkout, null));
        await screen.UntilAsync(rows => rows.TryGetValue(thread, out AllThreadsRow? row) && row is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.Approval });

        string told = screen.Told.ToString();
        told.ShouldContain("Title line");
        told.ShouldNotContain("canary");
        told.ShouldNotContain(folder);
    }

    [Fact]
    public async Task A_closed_screen_is_told_nothing_and_a_quit_ends_an_open_one()
    {
        await _world.StartAsync();
        await using (await OpenAsync())
        {
        }

        await using Screen open = await OpenAsync();
        await Fixture.CloseAsync();

        await open.EndedAsync();
    }

    private static FakeTurn Held(TurnGate gate, string json) => new FakeTurn().Session().Wait(gate).Emit(new OutputReturned(json)).Emit(new TurnCompleted());

    private static (string Title, string? Project, ThreadState State, RunErrorKind? Failure, bool CanRetry) Facts(AllThreadsRow row) =>
        (row.Title, row.ProjectId, row.State, row.Failure, row.CanRetry);

    private async Task<WorkspaceSelection> SelectionAsync() => (await WorkspaceTests.SnapshotAsync(Fixture)).Selection;

    private async Task<Screen> OpenAsync()
    {
        CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Screen screen = new(Fixture.Engine.Workspace.ObserveAllThreadsAsync(Token).GetAsyncEnumerator(closed.Token), closed);
        await screen.NextAsync();
        return screen;
    }

    /// <summary>What the screen would hold: the reset, then each change applied.</summary>
    private sealed class Screen(IAsyncEnumerator<AllThreadsDeltaBatch> batches, CancellationTokenSource closed) : IAsyncDisposable
    {
        private Task _next = Task.CompletedTask;

        public Dictionary<ThreadId, AllThreadsRow> Rows { get; } = [];

        public int RunningCap { get; private set; }

        public StringBuilder Told { get; } = new();

        /// <summary>Closed as the window closes it: a wait for the next change is given up, so a failed test says what failed.</summary>
        public async ValueTask DisposeAsync()
        {
            await closed.CancelAsync();
            await _next.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await batches.DisposeAsync();
            closed.Dispose();
        }

        public async Task UntilAsync(Func<Dictionary<ThreadId, AllThreadsRow>, bool> met)
        {
            while (!met(Rows))
            {
                (await NextAsync()).ShouldBeTrue();
            }
        }

        public async Task EndedAsync()
        {
            while (await NextAsync())
            {
            }
        }

        public async Task<bool> NextAsync()
        {
            Task<bool> next = batches.MoveNextAsync().AsTask();
            _next = next;
            await QueueWorld.WithinAsync(next, "the next change for All threads; it has " + Told);
            if (!await next)
            {
                return false;
            }

            foreach (AllThreadsDelta delta in batches.Current.Deltas)
            {
                switch (delta)
                {
                    case AllThreadsReset reset:
                        Rows.ShouldBeEmpty();
                        RunningCap = reset.RunningCap;
                        foreach (AllThreadsRow row in reset.Rows)
                        {
                            Rows.Add(row.Id, row);
                            Told.AppendLine(row.ToString());
                        }

                        break;
                    case AllThreadsRowChanged changed:
                        Rows[changed.Row.Id] = changed.Row;
                        Told.AppendLine(changed.Row.ToString());
                        break;
                    case AllThreadsRowRemoved removed:
                        Rows.Remove(removed.Id);
                        break;
                    case RunningCapChanged cap:
                        RunningCap = cap.RunningCap;
                        break;
                    default:
                        throw new InvalidOperationException(delta.GetType().Name);
                }
            }

            return true;
        }
    }
}
