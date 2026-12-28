using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0047, round D (SettingsProjectCommands; D-S2, D-S5, D-S8 to D-S10): what Settings, Projects shows and does.</summary>
public sealed class ProjectsPageTests : IDisposable
{
    private readonly Harness _harness = new();
    private readonly FakeProjectSettings _settings = new();
    private readonly WorkspaceViewModel _workspace;
    private readonly ProjectsSettingsViewModel _page;

    // Starts what it is given one after another, in order.
    private readonly TaskScheduler _work = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;

    public ProjectsPageTests()
    {
        _harness.World.Workspace.Publish(new WorkspaceReset(new WorkspaceSnapshot(
            [],
            [Project("saffron", threads: 3), Project("old-site", threads: 1, ProjectAvailability.Missing), Project("notes", threads: 0)],
            new NewThreadSelected(new ScratchpadSource()), [], null)));
        _settings.Put(new ProjectSettings(
            "saffron",
            [
                new ProjectCommandRow("deploy", "make deploy", ProjectCommandOrigin.Repository, IsAccepted: false),
                new ProjectCommandRow("test", "make test", ProjectCommandOrigin.Agent, IsAccepted: false),
                new ProjectCommandRow("build", "make mine", ProjectCommandOrigin.User, IsAccepted: true),
                new ProjectCommandRow("check", "make && make test", ProjectCommandOrigin.Detected, IsAccepted: true),
            ],
            WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: true));
        _workspace = new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders);
        _harness.Ui.Post(() => _workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(_harness.World.Workspace.Snapshot)])));
        _page = new ProjectsSettingsViewModel(new ProjectsServices(
            _settings, _harness.World.ReviewRules, _workspace, (_, _) => Task.FromResult<IReadOnlyList<AgentChoice>>([]), _harness.Dialogs, _harness.Ui)
        {
            Time = _harness.Time,
            Work = _work,
        });
    }

    private TestDispatcher Ui => _harness.Ui;

    private ProjectSettingsItem Saffron => _page.Projects.Single(project => project.Id == "saffron");

    public void Dispose()
    {
        _workspace.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public async Task Each_project_has_its_path_its_threads_and_where_new_ones_run()
    {
        await Ui.RunAsync(_page.RefreshAsync);

        Ui.Run(() => _page.Projects.Select(project => (project.Name, project.Path, project.ThreadsText, project.IsMissing, project.CanRemove, project.PlaceText)).ToArray()).ShouldBe(
        [
            ("saffron", "~/saffron", " · 3 threads", false, false, "New worktree"),
            ("old-site", "~/old-site", " · 1 thread", true, false, "New worktree"),
            ("notes", "~/notes", " · 0 threads", false, true, "New worktree"),
        ]);
        Ui.Run(() => _page.Projects.Select(project => (project.RemoveCommand.CanExecute(null), project.ChoosePlaceCommand.CanExecute(null))).ToArray())
            .ShouldBe([(false, true), (false, false), (true, true)]);
    }

    /// <summary>D-S2: opening a project reads it, and does nothing else.</summary>
    [Fact]
    public async Task Opening_a_project_only_reads_it_and_one_is_open_at_a_time()
    {
        await OpenAsync("saffron");
        await OpenAsync("notes");

        Ui.Run(() => _page.Projects.Select(project => project.IsOpen).ToArray()).ShouldBe([false, false, true]);
        _settings.Calls.ShouldAllBe(call => call.StartsWith("read "));
    }

    [Fact]
    public async Task The_five_names_are_always_there_then_the_projects_others_each_with_its_source()
    {
        await OpenAsync("saffron");

        Ui.Run(() => _page.Opened!.Commands.Select(row => (row.Name, row.Line, row.SourceText, row.WaitsForAcceptance, row.EditText, row.ShowsClear)).ToArray()).ShouldBe(
        [
            ("build", "make mine", "Yours, from Settings", false, "Change", true),
            ("test", "make test", "Named by an agent", true, "Use my own", false),
            ("lint", "", "Not set", false, "Set", false),
            ("install", "", "Not set", false, "Set", false),
            ("check", "make && make test", "Detected by Saffron", false, "Use my own", false),
            ("deploy", "make deploy", "From this project's .saffron/commands.yml", true, "Use my own", false),
        ]);
    }

    /// <summary>Infosec's words: a detected check never held the user's own commands, so it says so only when there are some.</summary>
    [Fact]
    public async Task The_detected_check_says_the_users_own_commands_are_not_in_it()
    {
        await OpenAsync("saffron");
        Row("check").ShowsCheckNote.ShouldBeTrue();

        await Ui.RunAsync(() => Row("build").ClearCommand.ExecuteAsync(null));

        Ui.Run(() => Row("check").ShowsCheckNote).ShouldBeFalse();
    }

    [Fact]
    public async Task Saving_stores_the_line_and_closes_the_field()
    {
        await OpenAsync("saffron");
        ProjectCommandItem lint = Row("lint");

        await Ui.RunAsync(() =>
        {
            lint.EditCommand.Execute(null);
            lint.Text = "make lint";
            return lint.SaveCommand.ExecuteAsync(null);
        });

        Ui.Run(() => (lint.IsEditing, lint.Line, lint.SourceText, lint.Text)).ShouldBe((false, "make lint", "Yours, from Settings", string.Empty));
        _settings.Calls.ShouldContain("set lint saffron");
    }

    /// <summary>A line the user has not accepted is not carried into their own by a press on Save.</summary>
    [Theory]
    [InlineData("build", "make mine")]
    [InlineData("check", "make && make test")]
    [InlineData("test", "")]
    [InlineData("deploy", "")]
    public async Task The_field_starts_with_the_users_own_line_or_the_detected_one_and_no_others(string name, string text)
    {
        await OpenAsync("saffron");

        Ui.Post(() => Row(name).EditCommand.Execute(null));

        Ui.Run(() => Row(name).Text).ShouldBe(text);
    }

    [Fact]
    public async Task A_refused_line_says_why_and_stays_in_the_field()
    {
        await OpenAsync("saffron");
        ProjectCommandItem lint = Row("lint");
        _settings.RefuseNext = "Type one line.";

        await Ui.RunAsync(() =>
        {
            lint.EditCommand.Execute(null);
            lint.Text = "bad";
            return lint.SaveCommand.ExecuteAsync(null);
        });

        Ui.Run(() => (lint.IsEditing, lint.Text, lint.Problem, lint.SourceText)).ShouldBe((true, "bad", "Type one line.", "Not set"));
    }

    /// <summary>D-S9.</summary>
    [Fact]
    public async Task A_change_that_could_not_be_saved_says_so_and_keeps_what_is_shown()
    {
        await OpenAsync("saffron");

        _settings.FailNext = new IOException("secretcanary");
        await Ui.RunAsync(() => Row("build").ClearCommand.ExecuteAsync(null));
        Ui.Run(() => (Saffron.Problem, Row("build").Line)).ShouldBe(("Couldn't save the change.", "make mine"));

        _settings.FailNext = new IOException("secretcanary");
        await ChoosePlaceAsync(PlaceSentences.MyCheckout);
        Ui.Run(() => (Saffron.Problem, Saffron.PlaceText)).ShouldBe(("Couldn't save the change.", "New worktree"));
    }

    [Fact]
    public async Task A_rule_that_could_not_be_read_says_so_when_the_project_opens()
    {
        _harness.World.ReviewRules.FailNextRead = new IOException("disk");

        await OpenAsync("saffron");

        Ui.Run(() => _page.Opened!.RuleProblem).ShouldBe("Couldn't read this project's settings.");
        Ui.Run(() => _page.Opened!.Commands.Count).ShouldBe(6);
    }

    /// <summary>Infosec N-1: a folder that never answers.</summary>
    [Fact]
    public async Task A_rule_whose_read_never_ends_is_given_up_after_the_limit()
    {
        _harness.World.ReviewRules.ReadHold = new TaskCompletionSource();
        await Ui.RunAsync(_page.RefreshAsync);
        Task opened = Ui.Run(() => Saffron.ToggleCommand.ExecuteAsync(null));
        await _harness.World.ReviewRules.ReadHeld.Task;

        _harness.Time.Advance(IProjectSettings.FolderLimit);
        await opened;

        Ui.Run(() => _page.Opened!.RuleProblem).ShouldBe("Couldn't read this project's settings.");
    }

    [Fact]
    public async Task Changing_a_rule_that_could_not_be_read_says_so_and_the_next_press_opens_it()
    {
        await OpenAsync("saffron");
        _harness.World.ReviewRules.FailNextRead = new IOException("disk");

        await ChangeRuleAsync();
        Ui.Run(() => (_page.Opened!.IsEditingRule, _page.Opened.RuleProblem)).ShouldBe((false, "Couldn't read this project's settings."));

        await ChangeRuleAsync();
        Ui.Run(() => (_page.Opened!.IsEditingRule, _page.Opened.RuleProblem)).ShouldBe((true, string.Empty));
    }

    [Fact]
    public async Task A_project_that_could_not_be_removed_says_so_and_stays()
    {
        await Ui.RunAsync(_page.RefreshAsync);
        _harness.World.Workspace.OnRemoveProject = _ => throw new IOException("disk");
        Task asked = Ui.Run(() => _page.Projects[2].RemoveCommand.ExecuteAsync(null));

        Ui.Post(() => _harness.Dialogs.Choose(1));
        await asked;

        Ui.Run(() => (_page.Projects.Count, _page.Projects[2].Problem)).ShouldBe((3, "Couldn't remove this project."));
    }

    /// <summary>A saved change is drawn also when the request after it fails.</summary>
    [Fact]
    public async Task One_projects_requests_run_in_their_order_and_each_is_shown()
    {
        await OpenAsync("saffron");
        _settings.FailsCall = "detect";
        TaskCompletionSource hold = _settings.HoldNext = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int before = _settings.Calls.Count;
        Task clear = Ui.Run(() => Row("build").ClearCommand.ExecuteAsync(null));
        await _settings.Held.Task;
        Task detect = Ui.Run(() => _page.Opened!.DetectAgainCommand.ExecuteAsync(null));

        // This is given to the scheduler after the press, so a request that didn't wait would have arrived before it runs.
        await Task.Factory.StartNew(() => { }, CancellationToken.None, TaskCreationOptions.None, _work);
        _settings.DetectArrived.Task.IsCompleted.ShouldBeFalse();

        hold.SetResult();
        await Task.WhenAll(clear, detect);

        _settings.Calls.Skip(before).ShouldBe(["clear build saffron", "detect saffron"]);
        Ui.Run(() => (Row("build").Line, Saffron.Problem)).ShouldBe((string.Empty, "Couldn't save the change."));
    }

    [Fact]
    public async Task The_place_of_new_threads_is_chosen_from_two()
    {
        await Ui.RunAsync(_page.RefreshAsync);
        Ui.Post(() => Saffron.ChoosePlaceCommand.Execute(null));
        Ui.Run(() => _page.PlaceMenu.Shown.Select(item => (item.Label, item.IsCurrent)).ToArray()).ShouldBe([("New worktree", true), ("My checkout", false)]);
        Ui.Post(() => _page.ClosePlaceMenuCommand.Execute(null));

        await ChoosePlaceAsync(PlaceSentences.MyCheckout);

        Ui.Run(() => (Saffron.PlaceText, _page.IsPlaceMenuOpen)).ShouldBe(("My checkout", false));
        _settings.Calls.ShouldContain("place Checkout saffron");
    }

    [Fact]
    public async Task Withdraw_acceptance_is_there_only_while_something_is_accepted()
    {
        await OpenAsync("saffron");
        Ui.Run(() => _page.Opened!.HasAcceptance).ShouldBeTrue();

        await Ui.RunAsync(() => _page.Opened!.WithdrawCommand.ExecuteAsync(null));

        Ui.Run(() => _page.Opened!.HasAcceptance).ShouldBeFalse();
    }

    /// <summary>D-S8.</summary>
    [Fact]
    public async Task A_bad_file_shows_its_problem()
    {
        _settings.Put(new ProjectSettings("notes", [], WorkspaceKind.Worktree, FileProblem: "Line 2 is not a command.", HasAcceptance: false));

        await OpenAsync("notes");

        Ui.Run(() => (_page.Opened!.HasFileProblem, _page.Opened.FileProblem)).ShouldBe((true, "Line 2 is not a command."));
    }

    /// <summary>D-S10.</summary>
    [Fact]
    public async Task A_reviewer_from_the_projects_own_files_is_marked()
    {
        _harness.World.ReviewRules.Set("saffron", [new ReviewRequirement("reviewer", "a == 1"), new ReviewRequirement("strict", "b == 1", FromProject: true)]);

        await OpenAsync("saffron");

        Ui.Run(() => _page.Opened!.RuleSummary).ShouldBe("reviewer, strict · project");
        await ChangeRuleAsync();
        Ui.Run(() => _page.Opened!.RuleEditor!.Rows.Select(row => (row.Agent, row.FromProject)).ToArray()).ShouldBe([("reviewer", false), ("strict", true)]);
    }

    [Fact]
    public async Task The_rule_is_saved_from_its_rows_and_a_refusal_keeps_them()
    {
        _harness.World.ReviewRules.Set("saffron", [new ReviewRequirement("reviewer", "a == 1"), new ReviewRequirement("infosec", "b == 1")]);
        await OpenAsync("saffron");
        await ChangeRuleAsync();
        Ui.Post(() => _page.Opened!.RuleEditor!.Rows[1].RemoveCommand.Execute(null));
        await Ui.Until(() => _page.Opened!.RuleEditor!.CanSave);

        _harness.World.ReviewRules.RefuseNextSet = "No.";
        await Ui.RunAsync(() => _page.Opened!.RuleEditor!.SaveCommand.ExecuteAsync(null));
        Ui.Run(() => (_page.Opened!.RuleEditor!.Problem, _page.Opened.RuleSummary)).ShouldBe(("No.", "reviewer, infosec"));

        await Ui.RunAsync(() => _page.Opened!.RuleEditor!.SaveCommand.ExecuteAsync(null));
        Ui.Run(() => (_page.Opened!.IsEditingRule, _page.Opened.RuleSummary)).ShouldBe((false, "reviewer"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task Remove_asks_once_and_cancel_has_the_focus(int button, bool removed)
    {
        await Ui.RunAsync(_page.RefreshAsync);
        Task asked = Ui.Run(() => _page.Projects[2].RemoveCommand.ExecuteAsync(null));

        Ui.Run(() => (_harness.Dialogs.Current!.Title, _harness.Dialogs.Current.FocusedButton)).ShouldBe(("Remove notes from Saffron?", 0));
        Ui.Post(() => _harness.Dialogs.Choose(button));
        await asked;

        _harness.World.Workspace.RemovedProjects.ShouldBe(removed ? ["notes"] : []);
    }

    [Fact]
    public async Task A_project_that_comes_or_goes_changes_the_list_and_what_is_typed_stays()
    {
        await OpenAsync("saffron");
        Ui.Post(() =>
        {
            Row("lint").EditCommand.Execute(null);
            Row("lint").Text = "half";
        });

        Ui.Post(() => _workspace.Apply(new WorkspaceDeltaBatch([new ProjectRemoved("old-site"), new ProjectChanged(Project("another", threads: 0), 0)])));

        Ui.Run(() => _page.Projects.Select(project => (project.Id, project.HasRule)).ToArray()).ShouldBe([("another", false), ("saffron", true), ("notes", true)]);
        Ui.Run(() => (Row("lint").IsEditing, Row("lint").Text)).ShouldBe((true, "half"));
    }

    [Fact]
    public async Task Leaving_the_page_keeps_nothing_open_or_typed()
    {
        await OpenAsync("saffron");
        Ui.Post(() => Row("lint").EditCommand.Execute(null));

        Ui.Post(_page.Leave);

        Ui.Run(() => (_page.Opened is null, Saffron.IsOpen)).ShouldBe((true, false));
    }

    /// <summary>D-S2: the drawn page, everything on it showing, has no control that accepts a file's or an agent's commands.</summary>
    [Fact]
    public async Task The_page_has_no_control_that_accepts()
    {
        await OpenAsync("saffron");
        ProjectsView view = Ui.Run(() =>
        {
            PopoverHeightTests.Prepare();
            return new ProjectsView { BindingContext = _page };
        });

        string[] names = Ui.Run(() => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<View>().Where(each => each is Button or ContentButton)
            .Select(each => SemanticProperties.GetDescription(each) ?? (each as Button)?.Text ?? string.Empty).ToArray());

        names.ShouldContain("Detect again");
        names.ShouldContain("Withdraw acceptance");
        names.ShouldContain("Use my own deploy command");
        names.ShouldAllBe(name => name.Length > 0);
        names.ShouldNotContain(name => name.StartsWith("Accept", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Allow", StringComparison.OrdinalIgnoreCase));
    }

    private static ProjectRow Project(string id, int threads, ProjectAvailability availability = ProjectAvailability.Available) => new(
        id, id, [.. Enumerable.Range(0, threads).Select(index => new ThreadRow(new ThreadId($"{id}-{index}"), "A thread", ThreadState.Done, ThreadStateReason.None))],
        availability, "~/" + id, CanRemove: threads == 0);

    private ProjectCommandItem Row(string name) => Ui.Run(() => _page.Opened!.Commands.Single(row => row.Name == name));

    private async Task OpenAsync(string id)
    {
        await Ui.RunAsync(_page.RefreshAsync);
        await Ui.RunAsync(() => _page.Projects.Single(project => project.Id == id).ToggleCommand.ExecuteAsync(null));
    }

    private Task ChangeRuleAsync() => Ui.RunAsync(() => _page.Opened!.ChangeRuleCommand.ExecuteAsync(null));

    private Task ChoosePlaceAsync(string place) => Ui.RunAsync(() =>
    {
        Saffron.ChoosePlaceCommand.Execute(null);
        return ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)_page.PlaceMenu.Shown.Single(item => item.Label == place).Command!).ExecuteAsync(null);
    });
}
