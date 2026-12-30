using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0051, AC-3, AC-5, AC-8 to AC-11 and AC-24: the parts of a project and their commands are stored, taken by a thread as it starts, and
/// what a lookup by name alone means. Against a real SQLite file, a fake detector and the stand-in sandbox.
/// </summary>
public sealed class ProjectPartsThreadTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly LimitClock _time = new();
    private readonly EngineFixture _fixture;
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string _projectId = string.Empty;

    public ProjectPartsThreadTests()
    {
        _fixture = new EngineFixture(_time);
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(Project);
        string home = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), "name: Checked\nsteps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n    optional: true\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project { get; }

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Every_parts_commands_are_stored_with_its_folder_and_a_thread_takes_them_with_the_parts()
    {
        Found("fp-1", ("", "check", "exit 0"), ("backend", "check", "exit 0"), ("backend", "test", "npm test"), ("web", "check", "exit 0"));
        await StartAndAddAsync();

        ThreadId thread = await RunAgentThreadAsync();

        StoredProjectCommands stored = await StoredAsync();
        stored.Commands.Select(command => (command.Folder, command.Name)).ShouldBe([("", "check"), ("backend", "check"), ("backend", "test"), ("web", "check")], ignoreOrder: true);
        stored.Parts.Select(part => part.Folder).ShouldBe(["", "backend", "web"]);
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!.Select(command => (command.Folder, command.Name)).ShouldBe([("", "check"), ("backend", "check"), ("backend", "test"), ("web", "check")]);
        ThreadProjectParts taken = await _fixture.Store.ReadThreadProjectPartsAsync(thread.Value, Token);
        taken.Parts.Select(part => part.Folder).ShouldBe(["", "backend", "web"]);
        taken.Look!.State.ShouldBe(PartsLookState.Whole);
    }

    [Fact]
    public async Task A_thread_keeps_the_parts_it_took_when_the_projects_change()
    {
        Found("fp-1", ("", "check", "exit 0"), ("backend", "check", "exit 0"));
        await StartAndAddAsync();
        ThreadId first = await RunAgentThreadAsync();
        Found("fp-2", ("", "check", "exit 0"), ("web", "check", "exit 0"));

        ThreadId second = await RunAgentThreadAsync();

        (await _fixture.Store.ReadThreadProjectPartsAsync(first.Value, Token)).Parts.Select(part => part.Folder).ShouldBe(["", "backend"]);
        (await _fixture.Store.ReadThreadProjectPartsAsync(second.Value, Token)).Parts.Select(part => part.Folder).ShouldBe(["", "web"]);
    }

    [Fact]
    public async Task The_same_markers_with_another_look_store_the_look_and_detect_nothing_again()
    {
        Found("fp-1", ("", "check", "exit 0"));
        await StartAndAddAsync();
        _fixture.CommandDetector.Set(Project, Detection("fp-1", [("", "check", "exit 0")]) with { Look = new ProjectPartsLook(PartsLookState.Whole, Skipped: 3) });

        ThreadId thread = await RunAgentThreadAsync();

        _fixture.CommandDetector.Detections.ShouldBe(1);
        (await StoredAsync()).State.Look!.Skipped.ShouldBe(3);
        (await _fixture.Store.ReadThreadProjectPartsAsync(thread.Value, Token)).Look!.Skipped.ShouldBe(3);
    }

    [Fact]
    public async Task A_look_that_outlasts_a_threads_start_leaves_the_parts_it_had_and_that_is_kept()
    {
        Found("fp-1", ("", "check", "exit 0"), ("backend", "check", "exit 0"));
        await StartAndAddAsync();
        TaskCompletionSource stuck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.CommandDetector.FingerprintHeld = stuck.Task;
        try
        {
            _time.HoldsLimit = true;
            Task<ThreadId> run = RunAgentThreadAsync();
            (await _time.Armed.Task.WaitAsync(Token))();
            ThreadId thread = await run.WaitAsync(Token);

            ThreadProjectParts taken = await _fixture.Store.ReadThreadProjectPartsAsync(thread.Value, Token);
            taken.Parts.Select(part => part.Folder).ShouldBe(["", "backend"]);
            taken.Look!.KeptFromBefore.ShouldBeTrue();
        }
        finally
        {
            stuck.SetResult();
        }

        // The next look that ends in time says it no more.
        _fixture.CommandDetector.FingerprintHeld = null;
        await RunAgentThreadAsync();
        (await StoredAsync()).State.Look!.KeptFromBefore.ShouldBeFalse();
    }

    /// <summary>Infosec M-1: what was found before is what the thread takes, and that is said, whatever ended the look.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_look_that_fails_as_a_thread_starts_leaves_the_parts_it_had_and_that_is_kept(bool detecting)
    {
        Found("fp-1", ("", "check", "exit 0"), ("backend", "check", "exit 0"));
        await StartAndAddAsync();
        Found("fp-2", ("", "check", "exit 0"));
        (_fixture.CommandDetector.DetectFails, _fixture.CommandDetector.FingerprintFails) =
            detecting ? (new InvalidOperationException("x"), null) : ((Exception?)null, new InvalidOperationException("x"));

        ThreadId thread = await RunAgentThreadAsync();

        ThreadProjectParts taken = await _fixture.Store.ReadThreadProjectPartsAsync(thread.Value, Token);
        taken.Parts.Select(part => part.Folder).ShouldBe(["", "backend"]);
        taken.Look!.KeptFromBefore.ShouldBeTrue();
        (_fixture.CommandDetector.DetectFails, _fixture.CommandDetector.FingerprintFails) = (null, null);
        await RunAgentThreadAsync();
        (await StoredAsync()).State.Look!.KeptFromBefore.ShouldBeFalse();
    }

    [Fact]
    public async Task A_run_by_name_of_any_other_command_is_the_top_folders_and_never_another_parts()
    {
        // AC-11: only the check is every project's.
        WorkflowFiles.Write(Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName, "workflows", "flow.yml"), "name: Checked\nsteps:\n  - agent: developer\n  - id: tests\n    run: project.commands.test\n    optional: true\n");
        Found("fp-1", ("backend", "test", "exit 9"));
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunWorkflowAsync();

        // The step is optional and the top folder has none, so nothing ran for it.
        _fixture.CommandSandbox.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_check_is_not_run_when_every_folder_that_has_one_was_left_out()
    {
        Found("fp-1", ("", "check", "exit 0"), ("backend", "check", "exit 0"), ("web", "test", "exit 0"));
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetProjectPartLeftOut(_projectId, "", LeftOut: true), new SetProjectPartLeftOut(_projectId, "backend", LeftOut: true)], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunWorkflowAsync();

        _fixture.CommandSandbox.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task No_folder_of_a_project_reaches_the_log()
    {
        // AC-25, and AC-33 test 10.
        Found("fp-1", ("", "check", "exit 0"), ("foldercanary", "check", "linecanary"));
        await StartAndAddAsync();
        await RunAgentThreadAsync();
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "canary").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1142");
        log.ShouldContain("\"Parts\":2");
    }

    // --- Settings (AC-10, AC-24, AC-25)

    [Fact]
    public async Task Settings_shows_each_part_drawn_with_codes_and_its_commands_by_its_folder()
    {
        Found("fp-1", ("", "check", "exit 0"), ("a\tb\u202E", "check", "exit 0"));
        await StartAndAddAsync();

        ProjectSettings shown = (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull();

        shown.Parts.ShouldBe([new ProjectPartRow("", "", "Node", IsLeftOut: false), new ProjectPartRow("a\tb\u202E", "a\\u{0009}b\\u{202E}/", "Node", IsLeftOut: false)]);
        shown.Commands.Select(command => command.Folder).ShouldBe(["", "a\tb\u202E"]);
    }

    [Fact]
    public async Task A_line_of_the_users_own_is_its_folders_and_one_for_a_folder_that_is_no_part_is_refused()
    {
        Found("fp-1", ("", "test", "exit 0"), ("web", "test", "exit 0"));
        await StartAndAddAsync();

        ProjectSettings set = (await Settings.SetCommandAsync(_projectId, "web", "test", "npm run mine", Token)).ShouldNotBeNull();
        ProjectSettings refused = (await Settings.SetCommandAsync(_projectId, "gone", "test", "npm run mine", Token)).ShouldNotBeNull();
        ProjectSettings cleared = (await Settings.ClearCommandAsync(_projectId, "web", "test", Token)).ShouldNotBeNull();

        set.Commands.Select(command => (command.Folder, command.Line)).ShouldBe([("", "exit 0"), ("web", "npm run mine")]);
        refused.Problem.ShouldBe(ProjectSettingsService.NoSuchPart);
        cleared.Commands.Select(command => command.Line).ShouldBe(["exit 0", "exit 0"]);
        (await StoredAsync()).Commands.ShouldNotContain(command => command.Source == ProjectCommandSource.User);
    }

    [Fact]
    public async Task Leaving_a_part_out_counts_for_the_threads_that_start_after_and_outlasts_a_new_look()
    {
        Found("fp-1", ("", "check", "exit 0"), ("web", "check", "exit 0"));
        await StartAndAddAsync();
        ThreadId before = await RunAgentThreadAsync();

        (await Settings.SetPartLeftOutAsync(_projectId, "web", leftOut: true, Token))!.Parts.Select(part => part.IsLeftOut).ShouldBe([false, true]);
        Found("fp-2", ("", "check", "exit 0"), ("web", "check", "exit 1"));
        ThreadId after = await RunAgentThreadAsync();

        (await _fixture.Store.ReadThreadProjectPartsAsync(before.Value, Token)).Parts.Select(part => part.LeftOut).ShouldBe([false, false]);
        (await _fixture.Store.ReadThreadProjectPartsAsync(after.Value, Token)).Parts.Select(part => part.LeftOut).ShouldBe([false, true]);
        (await Settings.SetPartLeftOutAsync(_projectId, "web", leftOut: false, Token))!.Parts.Select(part => part.IsLeftOut).ShouldBe([false, false]);
    }

    /// <summary>Infosec L-5: a line or a choice kept for a folder that comes back would count again, so it can always be taken back.</summary>
    [Fact]
    public async Task What_was_set_for_a_folder_that_is_no_part_now_can_be_cleared()
    {
        Found("fp-1", ("", "check", "exit 0"), ("web", "test", "exit 0"));
        await StartAndAddAsync();
        await Settings.SetCommandAsync(_projectId, "web", "test", "npm run mine", Token);
        await Settings.SetPartLeftOutAsync(_projectId, "web", leftOut: true, Token);
        Found("fp-2", ("", "check", "exit 0"));
        await RunAgentThreadAsync();
        (await StoredAsync()).Parts.Select(part => part.Folder).ShouldBe([""]);

        ProjectSettings line = (await Settings.ClearCommandAsync(_projectId, "web", "test", Token)).ShouldNotBeNull();
        ProjectSettings taken = (await Settings.SetPartLeftOutAsync(_projectId, "web", leftOut: false, Token)).ShouldNotBeNull();
        ProjectSettings left = (await Settings.SetPartLeftOutAsync(_projectId, "web", leftOut: true, Token)).ShouldNotBeNull();

        (line.Problem, taken.Problem, left.Problem).ShouldBe((null, null, ProjectSettingsService.NoSuchPart));
        Found("fp-3", ("", "check", "exit 0"), ("web", "test", "exit 0"));
        await RunAgentThreadAsync();
        ProjectSettings back = (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull();
        back.Parts.Select(part => (part.Folder, part.IsLeftOut)).ShouldBe([("", false), ("web", false)]);
        back.Commands.Single(command => command.Folder == "web").Line.ShouldBe("exit 0");
    }

    [Fact]
    public async Task What_the_look_left_is_counted_in_settings()
    {
        _fixture.CommandDetector.Set(Project, Detection("fp-1", [("", "check", "exit 0")]) with
        {
            Look = new ProjectPartsLook(PartsLookState.Cut, Over: 1, TooDeep: 2, Skipped: 3, NotText: 4)
            {
                NotThere = 7,
                Unread = 8,
                Members = [new("p/a", ""), new("p/b", ""), new("p/c", ""), new("p/d", "")],
                MoreMembers = 5,
            },
        });
        await StartAndAddAsync();

        ProjectPartsNotes notes = (await Settings.ReadAsync(_projectId, Token))!.Notes;

        (notes.NotLookedFor, notes.PastCap, notes.TooDeep, notes.Skipped, notes.NotText, notes.NotThere, notes.Unread).ShouldBe((PartsNotLookedFor.TooManyFiles, 1, 2, 3, 4, 7, 8));
        NotKnownCovered known = notes.NotKnown.ShouldHaveSingleItem();
        (string.Join(' ', known.Folders), known.More, known.Of).ShouldBe(("p/a/ p/b/ p/c/", 6, ""));
    }

    /// <summary>Infosec M-2, in Settings: no name reads as a list, as the top folder or as another's.</summary>
    [Fact]
    public async Task A_folder_a_note_names_is_quoted_as_a_check_names_it()
    {
        _fixture.CommandDetector.Set(Project, Detection("fp-1", [("", "check", "exit 0")]) with
        {
            Look = new ProjectPartsLook(PartsLookState.Whole, Over: 0, TooDeep: 0, Skipped: 0, NotText: 0)
            {
                Members = [new("p/a, p/b", "the top folder"), new("a\u202Eb", "the top folder"), new("p/c", "the top folder")],
            },
        });
        await StartAndAddAsync();

        NotKnownCovered known = (await Settings.ReadAsync(_projectId, Token))!.Notes.NotKnown.ShouldHaveSingleItem();

        (string.Join(' ', known.Folders), known.Of).ShouldBe(("\"p/a, p/b/\" \"a\\u{202E}b/\" p/c/", "\"the top folder/\""));
    }

    private IProjectSettings Settings => _fixture.Engine.ProjectSettings;

    private static ProjectCommandDetection Detection(string fingerprint, (string Folder, string Name, string Line)[] commands) =>
        new([.. commands.Select(command => new ProjectCommandLine(command.Name, command.Line) { Folder = command.Folder })], fingerprint, "fake")
        {
            Parts = [.. commands.Select(command => command.Folder).Distinct().Select(folder => new ProjectPart(folder, PartKinds.Node))],
        };

    private void Found(string fingerprint, params (string Folder, string Name, string Line)[] commands) => _fixture.CommandDetector.Set(Project, Detection(fingerprint, commands));

    private Task<StoredProjectCommands> StoredAsync() => _fixture.Store.ReadProjectCommandsAsync(_projectId, Token);

    private async Task StartAndAddAsync()
    {
        await _fixture.StartAsync();
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);
    }

    private async Task<ThreadId> RunAgentThreadAsync()
    {
        StartThreadResult started = await Threads.StartAsync(new ProjectSource(_projectId), "Look around", new Placement(WorkspaceKind.Checkout, null), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private async Task RunWorkflowAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Make it", new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        await using ThreadView view = _fixture.Observe(result.ShouldBeOfType<ThreadStarted>().Id);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    /// <summary>The system's clock, but for the look's own limit at a thread's start, which the test lets run out.</summary>
    private sealed class LimitClock : TimeProvider
    {
        public bool HoldsLimit { get; set; }

        /// <summary>Completed once the limit is armed, with what makes it run out.</summary>
        public TaskCompletionSource<Action> Armed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (!HoldsLimit || dueTime != ProjectService.StartLimit)
            {
                return base.CreateTimer(callback, state, dueTime, period);
            }

            HoldsLimit = false;
            Armed.TrySetResult(() => callback(state));
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }
}
