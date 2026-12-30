using System.Security.Cryptography;
using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commits;
using Saffron.Core.Connections;
using Saffron.Core.Git;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0047, round D, D-S1, D-S2 and D-S4 to D-S9 (PIA 0010): Settings, Projects reads and changes a project's commands in Saffron's own store. Against a real SQLite
/// file, the fake provider, a fake detector and the stand-in sandbox.
/// </summary>
public sealed class ProjectCommandSettingsTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly EngineFixture _fixture;
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private InterceptingStore? _store;
    private string _projectId = string.Empty;

    public ProjectCommandSettingsTests()
    {
        _fixture = new EngineFixture { WrapStore = inner => _store = new InterceptingStore(inner) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(Project);
        File.WriteAllText(Path.Combine(Project, "README.md"), "a file of the project\n");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
            """);
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "make"), ("check", "make check"));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project { get; }

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string CommandsFile => Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml");

    private IProjectSettings Settings => _fixture.Engine.ProjectSettings;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- D-S1 and D-S2

    [Fact]
    public async Task No_change_in_settings_writes_a_byte_into_the_project()
    {
        WorkflowFiles.Write(CommandsFile, "lint: \"make lint\"\n");
        await StartAndAddAsync();
        string before = Tree();

        await Settings.ReadAsync(_projectId, Token);
        await Settings.SetCommandAsync(_projectId, "", "test", "make test", Token);
        Tree().ShouldBe(before);
        await Settings.SetCommandAsync(_projectId, "", "test", "make tests", Token);
        Tree().ShouldBe(before);
        await Settings.ClearCommandAsync(_projectId, "", "test", Token);
        Tree().ShouldBe(before);
        await Settings.DetectAgainAsync(_projectId, Token);
        Tree().ShouldBe(before);
        await Settings.WithdrawAcceptanceAsync(_projectId, Token);
        await Settings.SetNewThreadsInAsync(_projectId, WorkspaceKind.Checkout, Token);
        Tree().ShouldBe(before);
    }

    [Fact]
    public async Task Opening_a_project_accepts_nothing_detects_nothing_and_runs_no_agent()
    {
        WorkflowFiles.Write(CommandsFile, "lint: \"make lint\"\n");
        await StartAndAddAsync();
        await WriteAsync(new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("test", "make test")]));
        int detections = _fixture.CommandDetector.Detections;
        StoredProjectCommands before = await StoredAsync();

        ProjectSettings shown = (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull();

        shown.Commands.ShouldBe(
        [
            new ProjectCommandRow("lint", "make lint", ProjectCommandOrigin.Repository, IsAccepted: false),
            new ProjectCommandRow("build", "make", ProjectCommandOrigin.Detected, IsAccepted: true),
            new ProjectCommandRow("check", "make check", ProjectCommandOrigin.Detected, IsAccepted: true),
            new ProjectCommandRow("test", "make test", ProjectCommandOrigin.Agent, IsAccepted: false),
        ], ignoreOrder: true);
        (shown.HasAcceptance, shown.FileProblem, shown.NewThreadsIn).ShouldBe((false, null, WorkspaceKind.Worktree));
        StoredProjectCommands after = await StoredAsync();
        after.State.ShouldBe(before.State);
        after.Commands.ShouldBe(before.Commands);
        _fixture.CommandDetector.Detections.ShouldBe(detections);
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    // --- D-S4

    [Theory]
    [InlineData("   ", ProjectSettingsService.Empty)]
    [InlineData("make\nrm -rf x", ProjectSettingsService.OneLine)]
    [InlineData("make\u202Etset", ProjectSettingsService.Hidden)]
    [InlineData("make\u200B test", ProjectSettingsService.Hidden)]
    [InlineData("make\ttest", ProjectSettingsService.Hidden)]
    public async Task A_line_that_cannot_be_the_users_own_is_refused_with_its_reason_and_changes_nothing(string line, string reason)
    {
        await StartAndAddAsync();

        ProjectSettings shown = (await Settings.SetCommandAsync(_projectId, "", "build", line, Token)).ShouldNotBeNull();

        shown.Problem.ShouldBe(reason);
        shown.Commands.Single(command => command.Name == "build").Origin.ShouldBe(ProjectCommandOrigin.Detected);
        (await StoredAsync()).Commands.ShouldNotContain(command => command.Source == ProjectCommandSource.User);
    }

    [Fact]
    public async Task A_line_over_the_longest_and_a_name_that_is_none_are_refused()
    {
        await StartAndAddAsync();

        (await Settings.SetCommandAsync(_projectId, "", "build", new string('x', 4097), Token))!.Problem.ShouldBe("A command can have 4,096 characters at most.");
        (await Settings.SetCommandAsync(_projectId, "", "bad name", "make", Token))!.Problem.ShouldBe(ProjectSettingsService.NotAName);
        (await StoredAsync()).Commands.ShouldNotContain(command => command.Source == ProjectCommandSource.User);
    }

    [Fact]
    public async Task The_users_own_line_is_asked_about_as_any_other()
    {
        await StartAndAddAsync();
        await Settings.SetCommandAsync(_projectId, "", "check", "exit 0", Token);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.Approval is not null);

        view.Approval!.Source.ShouldNotBeNull().Origin.ShouldBe(ProjectCommandOrigin.User);
    }

    // --- D-S5

    [Fact]
    public async Task Clear_brings_the_next_source_back_not_accepted_when_it_is_not()
    {
        WorkflowFiles.Write(CommandsFile, "build: \"make from the file\"\n");
        await StartAndAddAsync();
        ProjectSettings own = (await Settings.SetCommandAsync(_projectId, "", "build", " make mine ", Token)).ShouldNotBeNull();
        own.Commands.Single(command => command.Name == "build").ShouldBe(new ProjectCommandRow("build", "make mine", ProjectCommandOrigin.User, IsAccepted: true));

        ProjectSettings cleared = (await Settings.ClearCommandAsync(_projectId, "", "build", Token)).ShouldNotBeNull();

        cleared.Commands.Single(command => command.Name == "build").ShouldBe(new ProjectCommandRow("build", "make from the file", ProjectCommandOrigin.Repository, IsAccepted: false));
    }

    // --- D-S6

    [Fact]
    public async Task Detect_again_replaces_only_what_saffron_detected()
    {
        await StartAndAddAsync();
        await WriteAsync(
            new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("lint", "make lint")]), new SetUserProjectCommand(_projectId, "test", "mine"),
            new AcceptProjectCommandsFile(_projectId, "file-hash"), new AcceptAgentProjectCommands(_projectId, "agent-hash"));
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "cargo build"));

        ProjectSettings shown = (await Settings.DetectAgainAsync(_projectId, Token)).ShouldNotBeNull();

        shown.Problem.ShouldBeNull();
        StoredProjectCommands stored = await StoredAsync();
        stored.Commands.OrderBy(command => command.Name).ShouldBe(
            [new StoredProjectCommand("build", "cargo build", ProjectCommandSource.Detected), new StoredProjectCommand("lint", "make lint", ProjectCommandSource.Agent),
             new StoredProjectCommand("test", "mine", ProjectCommandSource.User)]);
        (stored.State.AcceptedFileSha256, stored.State.AcceptedAgentSha256).ShouldBe(("file-hash", "agent-hash"));
    }

    [Fact]
    public async Task Detect_again_that_fails_says_so_and_keeps_what_there_was()
    {
        await StartAndAddAsync();
        _fixture.CommandDetector.DetectFails = new IOException("secretcanary");

        ProjectSettings shown = (await Settings.DetectAgainAsync(_projectId, Token)).ShouldNotBeNull();

        shown.Problem.ShouldBe(ProjectSettingsService.CouldNotDetect);
        shown.Commands.Select(command => command.Line).ShouldBe(["make", "make check"]);
    }

    // --- D-S7

    [Fact]
    public async Task A_thread_that_has_started_keeps_its_copy_after_every_change()
    {
        await StartAndAddAsync();
        await Settings.SetCommandAsync(_projectId, "", "check", "exit 0", Token);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.Approval is not null);
        IReadOnlyList<ProjectCommand> copy = (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldNotBeNull();

        await Settings.SetCommandAsync(_projectId, "", "check", "exit 3", Token);
        await Settings.ClearCommandAsync(_projectId, "", "check", Token);
        _fixture.CommandDetector.Set(Project, "fp-2", ("check", "exit 4"));
        await Settings.DetectAgainAsync(_projectId, Token);
        await Settings.WithdrawAcceptanceAsync(_projectId, Token);

        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBe(copy);
        int asked = 0;
        while (view.Approval is ApprovalCard card)
        {
            // The starting check, then the workflow's own step: each the line the thread began with, which passes.
            asked++;
            (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(shown => shown.Approval is { } next ? next.RequestSeq != card.RequestSeq : shown.Header?.State == ThreadState.Done);
        }

        asked.ShouldBe(2);
    }

    // --- D-S8

    [Fact]
    public async Task Names_and_lines_are_shown_with_hidden_characters_replaced()
    {
        WorkflowFiles.Write(CommandsFile, "lint: \"make \\u202Etnil\"\n");
        await StartAndAddAsync();

        ProjectSettings shown = (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull();

        shown.Commands.Single(command => command.Name == "lint").Line.ShouldBe("make \uFFFDtnil");
    }

    [Fact]
    public async Task A_bad_file_shows_its_problem_and_the_other_commands_stay()
    {
        WorkflowFiles.Write(CommandsFile, "lint: [1, 2]\n");
        await StartAndAddAsync();

        ProjectSettings shown = (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull();

        shown.FileProblem.ShouldNotBeNullOrWhiteSpace();
        shown.Commands.Select(command => command.Name).ShouldBe(["build", "check"]);
    }

    // --- D-S9

    [Fact]
    public async Task Nothing_of_a_command_is_logged()
    {
        await StartAndAddAsync();
        _fixture.CommandDetector.Set(Project, "fp-2", ("namecanary", "linecanary found"));

        await Settings.SetCommandAsync(_projectId, "", "namecanary", "linecanary mine", Token);
        await Settings.SetCommandAsync(_projectId, "", "namecanary", "linecanary\u200B", Token);
        await Settings.DetectAgainAsync(_projectId, Token);
        await Settings.ClearCommandAsync(_projectId, "", "namecanary", Token);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "linecanary").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "namecanary").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_change_that_cannot_be_written_is_a_failure_and_the_value_stays()
    {
        await StartAndAddAsync();
        _store!.FailWrite = command => command.Ops.Any(op => op is SetUserProjectCommand);

        await Should.ThrowAsync<StoreWriteException>(() => Settings.SetCommandAsync(_projectId, "", "build", "mine", Token));

        (await Settings.ReadAsync(_projectId, Token))!.Commands.Single(command => command.Name == "build").Line.ShouldBe("make");
    }

    // --- Withdraw acceptance (ADR 0074; infosec, "Decided on record")

    [Fact]
    public async Task Withdraw_acceptance_forgets_the_file_and_the_agents_set_and_the_next_thread_asks_again()
    {
        const string file = "lint: \"make lint\"\n";
        WorkflowFiles.Write(CommandsFile, file);
        await StartAndAddAsync();
        ProjectCommandLine[] named = [new("test", "make test")];
        await WriteAsync(
            new SetAgentProjectCommands(_projectId, named), new AcceptProjectCommandsFile(_projectId, Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file)))),
            new AcceptAgentProjectCommands(_projectId, ProjectCommandSets.AgentSetSha256(named)), new SetUserProjectCommand(_projectId, "build", "mine"));
        ProjectSettings accepted = (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull();
        (accepted.HasAcceptance, accepted.Commands.All(command => command.IsAccepted)).ShouldBe((true, true));

        ProjectSettings withdrawn = (await Settings.WithdrawAcceptanceAsync(_projectId, Token)).ShouldNotBeNull();

        withdrawn.HasAcceptance.ShouldBeFalse();
        withdrawn.Commands.Where(command => !command.IsAccepted).Select(command => command.Name).ShouldBe(["lint", "test"], ignoreOrder: true);
        withdrawn.Commands.Single(command => command.Name == "build").ShouldBe(new ProjectCommandRow("build", "mine", ProjectCommandOrigin.User, IsAccepted: true));
        StartThreadResult next = await Threads.StartAsync(new ProjectSource(_projectId), "Go", new Placement(WorkspaceKind.Checkout, null), Token);
        await using ThreadView view = _fixture.Observe(next.ShouldBeOfType<ThreadStarted>().Id);
        await view.WaitForAsync(shown => shown.Gate is { Kind: GateCardKind.ProjectCommands });
    }

    /// <summary>Infosec, C-3.</summary>
    [Fact]
    public async Task Withdraw_acceptance_leaves_another_projects()
    {
        await StartAndAddAsync();
        string folder = Path.Combine(_fixture.Root, "projects", "other");
        Directory.CreateDirectory(folder);
        string other = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        foreach (string project in new[] { _projectId, other })
        {
            await WriteAsync(new AcceptProjectCommandsFile(project, "file-hash"), new AcceptAgentProjectCommands(project, "agent-hash"));
        }

        await Settings.WithdrawAcceptanceAsync(_projectId, Token);

        StoredProjectCommands withdrawn = await StoredAsync();
        StoredProjectCommands kept = await _fixture.Store.ReadProjectCommandsAsync(other, Token);
        (withdrawn.State.AcceptedFileSha256, withdrawn.State.AcceptedAgentSha256).ShouldBe((null, null));
        (kept.State.AcceptedFileSha256, kept.State.AcceptedAgentSha256).ShouldBe(("file-hash", "agent-hash"));
    }

    // --- New threads in

    [Fact]
    public async Task A_project_that_is_gone_has_no_settings()
    {
        await StartAndAddAsync();
        await Settings.SetNewThreadsInAsync(_projectId, WorkspaceKind.Checkout, Token);
        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.Removed);

        (await Settings.ReadAsync(_projectId, Token)).ShouldBeNull();
        (await Settings.SetCommandAsync(_projectId, "", "build", "mine", Token)).ShouldBeNull();
        (await _fixture.Store.ReadSettingAsync("workspace.my_checkout." + _projectId, Token)).ShouldBeNull();
    }

    // --- DQ-502 and DQ-503

    [Theory]
    [InlineData(WorktreeUnavailable.NotARepository, false)]
    [InlineData(WorktreeUnavailable.NoCommits, true)]
    [InlineData(WorktreeUnavailable.GitMissing, true)]
    public async Task Only_a_folder_git_says_is_no_repository_is_shown_as_none(WorktreeUnavailable reason, bool repository)
    {
        await StartAndAddAsync();
        _fixture.Git.NotUsable[Project] = new NotUsable(reason, "code");

        (await Settings.ReadAsync(_projectId, Token)).ShouldNotBeNull().IsRepository.ShouldBe(repository);
    }

    [Fact]
    public async Task What_goes_with_a_project_is_shown_and_is_gone_once_it_is_removed()
    {
        await StartAndAddAsync();
        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, false, false, false, Draft: false));

        await _fixture.Engine.ReviewRules.SetAsync(_projectId, [new ReviewRequirement("reviewer", "ok == true")], Token);
        string[] prefixes = [ReviewRuleService.SettingPrefix, HooksAnswers.SettingPrefix, PushSwitches.SettingPrefix, PushSwitches.PullRequestPrefix, PushSwitches.DraftPrefix];
        foreach (string prefix in prefixes[1..])
        {
            await WriteAsync(new SetSetting(prefix + _projectId, "true", DateTimeOffset.UnixEpoch));
        }

        string[] kept = [.. prefixes, PushSwitches.MyCheckoutPrefix];
        foreach (string prefix in kept)
        {
            await WriteAsync(new SetSetting(prefix + "another", "true", DateTimeOffset.UnixEpoch));
        }

        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, ReviewRule: true, false, false, Choices: true, Draft: false));

        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.Removed);

        foreach (string prefix in prefixes)
        {
            (await _fixture.Store.ReadSettingAsync(prefix + _projectId, Token)).ShouldBeNull(prefix);
        }

        // Another project's stay as they were.
        foreach (string prefix in kept)
        {
            (await _fixture.Store.ReadSettingAsync(prefix + "another", Token)).ShouldBe("true", prefix);
        }
    }

    [Fact]
    public async Task Refusing_a_suggestion_is_no_rule_and_an_unreadable_rule_is_one()
    {
        await StartAndAddAsync();
        await WriteAsync(new SetSetting(ReviewRuleService.SettingPrefix + _projectId, """{"answered":"x"}""", DateTimeOffset.UnixEpoch));
        (await BelongingsAsync()).ReviewRule.ShouldBeFalse();

        await WriteAsync(new SetSetting(ReviewRuleService.SettingPrefix + _projectId, "{", DateTimeOffset.UnixEpoch));
        (await BelongingsAsync()).ReviewRule.ShouldBeTrue();
    }

    [Fact]
    public async Task An_accepted_connections_file_is_something_you_accepted()
    {
        await StartAndAddAsync();
        await WriteAsync(new AcceptProjectConnections(new AcceptedConnectionsFile(_projectId, "digest", new byte[] { 1 }), [], DateTimeOffset.UnixEpoch));

        (await BelongingsAsync()).Accepted.ShouldBeTrue();
    }

    /// <summary>Infosec, M-1: each by itself, also one that was set back.</summary>
    [Theory]
    [InlineData("workspace.my_checkout.", "true")]
    [InlineData("workspace.my_checkout.", "false")]
    [InlineData("commit.hooks.", "\"skip\"")]
    [InlineData("commit.push.", "true")]
    [InlineData("commit.pull_request.", "true")]
    [InlineData("commit.draft.", "true")]
    public async Task Any_one_choice_kept_for_a_project_is_said_to_go(string prefix, string json)
    {
        await StartAndAddAsync();
        await WriteAsync(new SetSetting(prefix + "another", json, DateTimeOffset.UnixEpoch));
        (await BelongingsAsync()).Choices.ShouldBeFalse();

        await WriteAsync(new SetSetting(prefix + _projectId, json, DateTimeOffset.UnixEpoch));

        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, false, false, Choices: true, Draft: false));
    }

    [Fact]
    public async Task Own_commands_and_accepted_ones_are_said_to_go_and_detected_ones_are_not()
    {
        await StartAndAddAsync();
        await Settings.SetCommandAsync(_projectId, "", "build", "mine", Token);
        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(OwnCommands: true, LeftOut: false, false, false, false, false, Draft: false));

        await Settings.ClearCommandAsync(_projectId, "", "build", Token);
        await WriteAsync(new AcceptAgentProjectCommands(_projectId, "agent-hash"));

        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, Accepted: true, false, false, Draft: false));
    }

    /// <summary>Feature 0051: also one that isn't among the project's folders any more, which Settings has no row for, and a line of the user's for it. All of it goes with the project.</summary>
    [Fact]
    public async Task A_folder_left_out_of_the_check_is_said_to_go_and_goes_also_once_the_folder_is_gone()
    {
        await StartAndAddAsync();
        ReplaceDetectedProjectCommands found = new(_projectId, [new ProjectCommandLine("check", "npm test") { Folder = "web" }], "fp-1", DateTimeOffset.UnixEpoch) { Parts = [new ProjectPart("web", PartKinds.Node)], Look = ProjectPartsLook.Whole };
        await WriteAsync(found);
        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, false, false, false, Draft: false), "what Saffron found is no choice");

        await WriteAsync(new SetProjectPartLeftOut(_projectId, "web", LeftOut: true));
        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: true, false, false, false, false, Draft: false));

        await WriteAsync(new SetUserProjectCommand(_projectId, "lint", "mine") { Folder = "web" });
        await WriteAsync(found with { Commands = [], Parts = [], Fingerprint = "fp-2" });
        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(OwnCommands: true, LeftOut: true, false, false, false, false, Draft: false));

        await WriteAsync(new SetProjectPartLeftOut(_projectId, "web", LeftOut: false));
        (await BelongingsAsync()).LeftOut.ShouldBeFalse();

        await WriteAsync(found with { Fingerprint = "fp-3" });
        await WriteAsync(new SetProjectPartLeftOut(_projectId, "web", LeftOut: true));
        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.Removed);
        _fixture.Column("SELECT count(*) FROM project_part").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM project_command").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM project_commands_state").ShouldBe(["0"]);
    }

    /// <summary>Infosec's L-3: only whether there is one. It is read as last typed, also just after it was.</summary>
    [Fact]
    public async Task A_message_not_sent_is_said_to_go_and_goes()
    {
        await StartAndAddAsync();
        ProjectSource source = new(_projectId);
        await _fixture.Engine.Workspace.SaveDraftAsync(new ScratchpadSource(), "elsewhere", Token);
        (await BelongingsAsync()).Draft.ShouldBeFalse();

        await _fixture.Engine.Workspace.SaveDraftAsync(source, "half a thought", Token);
        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, false, false, false, Draft: true));

        await _fixture.Engine.Workspace.SaveDraftAsync(source, string.Empty, Token);
        (await BelongingsAsync()).Draft.ShouldBeFalse();

        await _fixture.Engine.Workspace.SaveDraftAsync(source, "half a thought", Token);
        await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token);
        (await _fixture.Store.ReadDraftAsync("project:" + _projectId, Token)).ShouldBeNullOrEmpty();
        (await _fixture.Store.ReadDraftAsync("scratchpad", Token)).ShouldBe("elsewhere");
    }

    /// <summary>Infosec, M-1: only the list that Saffron keeps is read. The keychain isn't asked, so nothing can prompt for one.</summary>
    [Theory]
    [InlineData(ConnectionValues.SettingPrefix, "/TOKEN")]
    [InlineData(SignIns.SettingPrefix, "")]
    public async Task A_value_or_a_sign_in_kept_for_its_connection_is_said_to_go(string prefix, string name)
    {
        await StartAndAddAsync();
        await WriteAsync(new SetSetting(prefix + SignIns.KeyOf(new ConnectionRef("another", "notes")).Id + name, "{", DateTimeOffset.UnixEpoch));
        await WriteAsync(new SetSetting(prefix + SignIns.KeyOf(ConnectionRef.User("notes")).Id + name, "{", DateTimeOffset.UnixEpoch));
        await _fixture.RestartAsync();
        (await BelongingsAsync()).ConnectionValues.ShouldBeFalse();

        await WriteAsync(new SetSetting(prefix + SignIns.KeyOf(new ConnectionRef(_projectId, "notes")).Id + name, "{", DateTimeOffset.UnixEpoch));
        await _fixture.RestartAsync();

        (await BelongingsAsync()).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, false, ConnectionValues: true, false, Draft: false));
    }

    /// <summary>The id the user typed for a service goes too; that a server once asked for a sign-in is nothing the user gave.</summary>
    [Theory]
    [InlineData("my-id", true)]
    [InlineData(null, false)]
    public async Task A_sign_in_that_is_not_there_counts_by_the_id_the_user_gave(string? clientId, bool counts)
    {
        await StartAndAddAsync();
        SignIns.Row row = new("https://a.example/mcp", HasEntry: false, Owed: false, Needed: true, null, null, null, clientId, clientId is null ? null : "https://a.example/mcp", clientId is null ? null : "https://b.example", null);
        await WriteAsync(new SetSetting(SignIns.SettingPrefix + SignIns.KeyOf(new ConnectionRef(_projectId, "notes")).Id, JsonSerializer.Serialize(row, SignInRowJson.Default.Row), DateTimeOffset.UnixEpoch));
        await _fixture.RestartAsync();

        (await BelongingsAsync()).ConnectionValues.ShouldBe(counts);
    }

    private Task<ProjectBelongings> BelongingsAsync() => _fixture.Engine.Workspace.ReadBelongingsAsync(_projectId, Token);

    private IThreadService Threads => _fixture.Engine.Threads;

    private async Task StartAndAddAsync()
    {
        await _fixture.StartAsync();
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);
    }

    private async Task<ThreadId> StartWorkflowAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Go", new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task WriteAsync(params WriteOp[] changes) => await _fixture.Store.WriteAsync(new WriteCommand(changes, Flush: true), Token);

    private Task<StoredProjectCommands> StoredAsync() => _fixture.Store.ReadProjectCommandsAsync(_projectId, Token);

    /// <summary>Every entry of the project's folder, with each file's bytes.</summary>
    private string Tree() => string.Join('\n', Directory.EnumerateFileSystemEntries(Project, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(entry => entry + (File.Exists(entry) ? " " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry))) : "/")));
}
