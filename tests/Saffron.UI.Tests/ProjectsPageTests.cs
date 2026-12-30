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

    /// <summary>DQ-500, infosec's words: said for a file's or an agent's line alone, as a detected one is filled in. The sentence on what a saved line is stays.</summary>
    [Theory]
    [InlineData("deploy", true)]
    [InlineData("test", true)]
    [InlineData("check", false)]
    [InlineData("build", false)]
    [InlineData("lint", false)]
    public async Task An_empty_field_for_a_line_that_is_not_yours_says_why_it_is_empty(string name, bool says)
    {
        await OpenAsync("saffron");
        ProjectsView view = Ui.Run(() =>
        {
            PopoverHeightTests.Prepare();
            return new ProjectsView { BindingContext = _page };
        });

        Ui.Post(() => Row(name).EditCommand.Execute(null));

        string[] shown = Ui.Run(() => Texts(view));
        shown.Contains("It starts empty, as that line isn't yours. What you save here counts as yours: no thread asks you to accept it first.").ShouldBe(says);
        shown.ShouldContain("One line, used in place of any other of this name from the next thread on. Agents are told it, and you can allow it for a thread.");
    }

    /// <summary>DQ-502: no list where there is nothing to choose.</summary>
    [Fact]
    public async Task A_folder_that_is_no_repository_says_my_checkout_as_text_and_has_no_list()
    {
        _settings.Put(new ProjectSettings("notes", [], WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: false) { IsRepository = false });
        ProjectsView view = Ui.Run(() =>
        {
            PopoverHeightTests.Prepare();
            return new ProjectsView { BindingContext = _page };
        });

        await Ui.RunAsync(_page.RefreshAsync);

        Ui.Run(() => _page.Projects.Select(project => (project.HasPlaces, project.ChoosePlaceCommand.CanExecute(null))).ToArray()).ShouldBe([(true, true), (true, false), (false, false)]);
        string[] shown = Ui.Run(() => Texts(view));
        shown.Count(text => text == "New worktree needs a git repository.").ShouldBe(1);
        shown.Count(text => text == "My checkout").ShouldBe(1);
        shown.Count(text => text == "New worktree").ShouldBe(2);
    }

    // What the page draws: each label whose own and whose parents' IsVisible hold.
    private static string[] Texts(ProjectsView view) => [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Where(Drawn).Select(label => label.Text)];

    private static bool Drawn(Element? element) => element is not VisualElement drawn || (drawn.IsVisible && Drawn(drawn.Parent));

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
        Task asked = await AskedToRemoveAsync();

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
        Task asked = await AskedToRemoveAsync();

        Ui.Run(() => (_harness.Dialogs.Current!.Title, _harness.Dialogs.Current.FocusedButton)).ShouldBe(("Remove notes from Saffron?", 0));
        Ui.Post(() => _harness.Dialogs.Choose(button));
        await asked;

        _harness.World.Workspace.RemovedProjects.ShouldBe(removed ? ["notes"] : []);
    }

    /// <summary>DQ-503, and infosec's M-1: what goes is named, all of it, and nothing that isn't there.</summary>
    [Theory]
    [InlineData(false, false, false, false, false, false, false)]
    [InlineData(true, false, false, false, false, false, false, "Your own commands for it")]
    [InlineData(false, true, false, false, false, false, false, "Which folders you left out of its check")]
    [InlineData(true, true, true, false, false, false, false, "Your own commands for it", "Which folders you left out of its check", "Its review rule")]
    [InlineData(false, false, true, false, false, false, false, "Its review rule")]
    [InlineData(false, false, false, true, false, false, false, "What you accepted for it")]
    [InlineData(false, false, false, false, true, false, false, "The values and sign-ins you gave its connections")]
    [InlineData(false, false, false, false, false, true, false, "Its choices for new threads, git hooks, pushes and pull requests")]
    [InlineData(false, false, false, false, false, false, true, "The message you haven't sent")]
    public async Task Remove_names_what_goes_and_leaves_out_what_is_not_there(bool own, bool leftOut, bool rule, bool accepted, bool values, bool choices, bool draft, params string[] points)
    {
        await Ui.RunAsync(_page.RefreshAsync);
        _harness.World.Workspace.Belongings["notes"] = new ProjectBelongings(own, leftOut, rule, accepted, values, choices, draft);

        Task asked = await AskedToRemoveAsync();

        DialogRequest dialog = Ui.Run(() => _harness.Dialogs.Current!);
        dialog.Points.ShouldBe(points);
        string.Concat(dialog.Body.Select(run => run.Text)).ShouldBe(points.Length == 0 ? "The folder and its files stay." : "The folder and its files stay. What goes:");
        dialog.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Remove", DialogButtonKind.Danger)]);
        dialog.FocusedButton.ShouldBe(0);
        Ui.Post(() => _harness.Dialogs.Choose(0));
        await asked;
    }

    /// <summary>The review of round I: nothing was there at the first look, then a rule and an acceptance were set, and the page couldn't be read again. The dialog never says the old answer.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Remove_never_goes_by_an_earlier_look(bool canBeRead)
    {
        await Ui.RunAsync(_page.RefreshAsync);
        _harness.World.Workspace.Belongings["notes"] = new ProjectBelongings(false, LeftOut: false, ReviewRule: true, Accepted: true, false, false, Draft: false);
        _harness.World.Workspace.BelongingsFail = !canBeRead;
        _settings.FailsCall = "read";
        await Ui.RunAsync(_page.RefreshAsync);
        Ui.Run(() => _page.Projects[2].Problem).ShouldBe("Couldn't read this project's settings.");

        Task asked = await AskedToRemoveAsync();

        string[] all =
        [
            "Your own commands for it", "Which folders you left out of its check", "Its review rule", "What you accepted for it", "The values and sign-ins you gave its connections",
            "Its choices for new threads, git hooks, pushes and pull requests", "The message you haven't sent",
        ];
        Ui.Run(() => _harness.Dialogs.Current!.Points).ShouldBe(canBeRead ? all[2..4] : all);
        Ui.Post(() => _harness.Dialogs.Choose(0));
        await asked;
    }

    [Fact]
    public async Task Remove_pressed_before_the_page_was_read_names_what_there_is()
    {
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldNext = hold;
        _harness.World.Workspace.Belongings["notes"] = new ProjectBelongings(false, LeftOut: false, ReviewRule: true, Accepted: true, false, false, Draft: false);
        Task refreshed = Ui.Run(_page.RefreshAsync);
        await _settings.Held.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Task asked = await AskedToRemoveAsync();

        Ui.Run(() => _harness.Dialogs.Current!.Points).ShouldBe(["Its review rule", "What you accepted for it"]);
        Ui.Post(() => _harness.Dialogs.Choose(0));
        await asked;
        hold.SetResult();
        await refreshed;
    }

    /// <summary>What couldn't be read is not said to be absent.</summary>
    [Fact]
    public async Task Remove_names_all_of_it_when_what_goes_could_not_be_read()
    {
        await Ui.RunAsync(_page.RefreshAsync);
        _harness.World.Workspace.BelongingsFail = true;

        Task asked = await AskedToRemoveAsync();

        Ui.Run(() => _harness.Dialogs.Current!.Points).ShouldBe(
        [
            "Your own commands for it", "Which folders you left out of its check", "Its review rule", "What you accepted for it", "The values and sign-ins you gave its connections",
            "Its choices for new threads, git hooks, pushes and pull requests", "The message you haven't sent",
        ]);
        Ui.Post(() => _harness.Dialogs.Choose(0));
        await asked;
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

    // --- Feature 0051: a project's folders

    [Fact]
    public async Task With_one_folder_there_is_no_heading_and_no_switch()
    {
        _settings.Put(With(Part("", ".NET")));

        await OpenAsync("notes");

        Ui.Run(() => _page.Opened!.Folders.Select(folder => (folder.IsHeaded, folder.HasSwitch, folder.Commands.Count)).ToArray()).ShouldBe([(false, false, 5)]);
        Ui.Run(() => _page.Opened!.HasFolderNotes).ShouldBeFalse();
    }

    [Fact]
    public async Task Each_folder_has_its_heading_its_kind_and_its_own_commands()
    {
        _settings.Put(With(Part("", ".NET"), Part("web", "Node")) with
        {
            Commands = [Row("test", "dotnet test", ProjectCommandOrigin.Detected, ""), Row("test", "npm test", ProjectCommandOrigin.User, "web"), Row("e2e", "npm run e2e", ProjectCommandOrigin.Detected, "web")],
        });

        await OpenAsync("notes");

        Ui.Run(() => _page.Opened!.Folders.Select(folder => (folder.HeadingName, folder.Kind, folder.IsHeaded, string.Join(',', folder.Commands.Where(row => row.HasLine).Select(row => row.Name + "=" + row.Line)))).ToArray())
            .ShouldBe([("Top folder", ".NET", true, "test=dotnet test"), ("web/", "Node", true, "test=npm test,e2e=npm run e2e")]);
        Ui.Run(() => _page.Opened!.Folders[1].Commands[1].EditName).ShouldBe("Change your own test command for web/");
        Ui.Run(() => _page.Opened!.FolderNotes).ShouldBe("No folder has a check. When a workflow needs one, Saffron may ask an agent to look for one first. " + AtMostTwenty);
    }

    [Fact]
    public async Task A_line_is_saved_for_its_own_folder()
    {
        _settings.Put(With(Part("", ".NET"), Part("web", "Node")));
        await OpenAsync("notes");
        ProjectCommandItem lint = Ui.Run(() => _page.Opened!.Folders[1].Commands.Single(row => row.Name == "lint"));

        await Ui.RunAsync(() =>
        {
            lint.EditCommand.Execute(null);
            lint.Text = "npm run lint";
            return lint.SaveCommand.ExecuteAsync(null);
        });

        _settings.Calls.ShouldContain("set web/lint notes");
        Ui.Run(() => (lint.Line, _page.Opened!.Commands.Single(row => row.Name == "lint").HasLine)).ShouldBe(("npm run lint", false));
    }

    /// <summary>Infosec M-3: which check runs, and nothing that isn't so.</summary>
    [Theory]
    [InlineData(ProjectCommandOrigin.User, false, false, Own)]
    [InlineData(ProjectCommandOrigin.Repository, true, false, Own)]
    [InlineData(ProjectCommandOrigin.Detected, false, false, Each)]
    [InlineData(ProjectCommandOrigin.Agent, true, false, Each)]
    [InlineData(ProjectCommandOrigin.Detected, false, true, Each)]
    [InlineData(null, false, false, Each)]
    [InlineData(null, false, true, "Only folders that are left out have a check, so no check runs.")]
    public void Under_more_than_one_folder_it_says_what_a_check_runs(ProjectCommandOrigin? topCheck, bool topLeftOut, bool webLeftOut, string says)
    {
        ProjectSettings settings = With(Part("", ".NET") with { IsLeftOut = topLeftOut }, Part("web", "Node") with { IsLeftOut = webLeftOut }) with
        {
            Commands = [.. topCheck is ProjectCommandOrigin origin ? [Row("check", "make all", origin, "")] : (ProjectCommandRow[])[Row("test", "make test", ProjectCommandOrigin.User, "")], Row("check", "npm test", ProjectCommandOrigin.User, "web")],
        };

        ProjectSentences.FolderNotes(settings).ShouldBe([says, AtMostTwenty]);
    }

    private const string Own = "A workflow's check runs this project's own check only.";
    private const string Each = "A workflow's check runs the check of each folder that has one and isn't left out.";

    /// <summary>With no check in any folder, command-finder may look for one, so "no check runs" isn't so.</summary>
    [Fact]
    public void Where_no_folder_has_a_check_it_says_that_an_agent_may_look_for_one() =>
        ProjectSentences.FolderNotes(With(Part("", ".NET"), Part("web", "Node")) with { Commands = [Row("test", "npm test", ProjectCommandOrigin.Detected, "web")] })
            .ShouldBe(["No folder has a check. When a workflow needs one, Saffron may ask an agent to look for one first.", AtMostTwenty]);

    /// <summary>AC-24: only the user's press turns it.</summary>
    [Fact]
    public async Task The_switch_leaves_a_folder_out_and_takes_it_back()
    {
        _settings.Put(With(Part("", ".NET"), Part("web", "Node")));
        await OpenAsync("notes");
        ProjectFolderItem web = Ui.Run(() => _page.Opened!.Folders[1]);
        Ui.Run(() => (web.HasSwitch, web.IsInCheck, web.SwitchName)).ShouldBe((true, true, "Leave web/ out of the check: no"));
        _settings.Calls.ShouldAllBe(call => call.StartsWith("read "));

        await Ui.RunAsync(() => web.ToggleCommand.ExecuteAsync(null));
        Ui.Run(() => (web.IsLeftOut, web.SwitchName)).ShouldBe((true, "Leave web/ out of the check: yes"));

        await Ui.RunAsync(() => web.ToggleCommand.ExecuteAsync(null));
        Ui.Run(() => web.IsInCheck).ShouldBeTrue();
        _settings.Calls.TakeLast(2).ShouldBe(["leave out 'web' notes", "take 'web' notes"]);
    }

    /// <summary>Code review of feature 0051: a check of the project's own runs though the top folder is left out, so only the detected one is.</summary>
    [Theory]
    [InlineData(ProjectCommandOrigin.User, false, "Only the detected check is left out", "Leave the top folder's detected check out: yes")]
    [InlineData(ProjectCommandOrigin.Repository, false, "Only the detected check is left out", "Leave the top folder's detected check out: yes")]
    [InlineData(ProjectCommandOrigin.Detected, false, "Left out of the check", "Leave the top folder out of the check: yes")]
    [InlineData(ProjectCommandOrigin.User, true, "Left out of the check", "Leave the top folder out of the check: yes")]
    public async Task What_the_top_folders_switch_leaves_out_is_said_as_it_is(ProjectCommandOrigin check, bool webLeftOut, string beside, string name)
    {
        _settings.Put(With(Part("", ".NET") with { IsLeftOut = true }, Part("web", "Node") with { IsLeftOut = webLeftOut }) with { Commands = [Row("check", "make all", check, "")] });

        await OpenAsync("notes");

        Ui.Run(() => (_page.Opened!.Folders[0].LeftOutText, _page.Opened!.Folders[0].SwitchName)).ShouldBe((beside, name));
        Ui.Run(() => _page.Opened!.Folders[1].LeftOutText).ShouldBe("Left out of the check");
    }

    [Fact]
    public async Task A_top_folder_with_no_project_files_has_its_heading_and_no_switch()
    {
        _settings.Put(With(Part("web", "Node")));

        await OpenAsync("notes");

        Ui.Run(() => _page.Opened!.Folders.Select(folder => (folder.HeadingName, folder.IsHeaded, folder.HasSwitch)).ToArray()).ShouldBe([("Top folder", true, false), ("web/", true, true)]);
    }

    /// <summary>AC-11.</summary>
    [Fact]
    public async Task A_check_of_the_top_folders_own_says_that_it_is_the_only_one_and_what_is_not_known()
    {
        _settings.Put(With(Part("", ".NET"), Part("web", "Node"), Part("api", "Go")) with { Commands = [Row("check", "make all", ProjectCommandOrigin.User, ""), Row("check", "npm test", ProjectCommandOrigin.User, "web")] });

        await OpenAsync("notes");

        ProjectCommandItem Check(int folder) => _page.Opened!.Folders[folder].Commands.Single(row => row.Name == "check");
        Ui.Run(() => (Check(0).IsOwnCheck, Check(0).OwnCheckNote, Check(1).HasOwnCheckNote)).ShouldBe((true, ProjectSentences.OwnCheck(3), false));
        ProjectSentences.OwnCheck(3).ShouldContain("Saffron found 3 projects here, and can't tell which of them it covers.");
    }

    [Fact]
    public void What_was_not_looked_at_is_said_with_its_count()
    {
        ProjectPartsNotes notes = new(PartsNotLookedFor.None, PastCap: 2, TooDeep: 1, Skipped: 3, NotText: 1, KeptFromBefore: true)
        {
            NotThere = 2,
            Unread = 2,
            NotKnown = [new NotKnownCovered(["packages/api/"], 0, ""), new NotKnownCovered(["web/a/", "web/b/", "web/c/"], 4, "web/"), new NotKnownCovered(["tools/x/"], 0, "") { IsBelowPytest = true }, new NotKnownCovered(["py/a/", "py/b/"], 0, "py/") { IsBelowPytest = true }],
        };

        ProjectSentences.FolderNotes(With(Part("", ".NET")) with { Notes = notes }).ShouldBe(
        [
            "Saffron couldn't look for projects when the last thread started, so it took the ones found before.",
            "2 more folders have project files. Saffron takes no more than it lists here, so they have no commands.",
            "1 folder with project files is too far down, and left out.",
            "3 folders with project files are in folders Saffron skips, such as examples and vendor.",
            "1 file name isn't valid text, and left out.",
            "2 folders had project files in the last commit that aren't there now, or that a link stands in for, and are left out.",
            "2 folders with project files couldn't be read, and are left out.",
            "Not known to be covered: packages/api/, a member of the top folder's workspace.",
            "Not known to be covered: web/a/, web/b/, web/c/ and 4 more, members of web/'s workspace.",
            "Not known to be covered: tools/x/, below a folder that runs pytest.",
            "Not known to be covered: py/a/, py/b/, below a folder that runs pytest.",
        ]);
        ProjectSentences.FolderNotes(With(Part("", ".NET")) with { Notes = ProjectPartsNotes.None with { NotThere = 1, Unread = 1 } }).ShouldBe(
        [
            "1 folder had project files in the last commit that aren't there now, or that a link stands in for, and is left out.",
            "1 folder with project files couldn't be read, and is left out.",
        ]);
        ProjectSentences.FolderNotes(With(Part("", ".NET") with { IsLeftOut = true }, Part("web", "Node") with { IsLeftOut = true })).ShouldBe(["Every folder is left out, so this project has no check.", AtMostTwenty]);
    }

    private const string AtMostTwenty = "Agents are told at most 20 of these commands, the top folder's first.";

    private static ProjectPartRow Part(string folder, string kind) => new(folder, folder.Length == 0 ? "" : folder + "/", kind, IsLeftOut: false);

    private static ProjectCommandRow Row(string name, string line, ProjectCommandOrigin origin, string folder) => new(name, line, origin, IsAccepted: true) { Folder = folder };

    private static ProjectSettings With(params ProjectPartRow[] parts) => new("notes", [], WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: false) { Parts = parts };

    /// <summary>Remove… was pressed on "notes" and the dialog is there.</summary>
    private async Task<Task> AskedToRemoveAsync()
    {
        Task asked = Ui.Run(() => _page.Projects[2].RemoveCommand.ExecuteAsync(null));
        await Ui.Until(() => _harness.Dialogs.Current is not null);
        return asked;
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
