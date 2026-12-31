using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Slice 2c's side panel: Open folder, project rows, a missing project (feature 0004, sections 2.2, 2.5, 9.1).</summary>
public sealed class SidePanelProjectTests
{
    private const string PickedFolder = "/home/someone/code/orchard";

    private static WorkspaceViewModel Create(Harness harness) => new(harness.World.Workspace, harness.Services, harness.Folders);

    private static WorkspaceDeltaBatch Reset(Harness harness) => new([new WorkspaceReset(harness.World.Workspace.Snapshot)]);

    [Fact]
    public async Task Open_folder_passes_the_picked_path_to_the_service()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;

        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());

        harness.World.Workspace.AddedFolders.ShouldBe([PickedFolder]);
        harness.Ui.Run(() => workspace.HasRefusal).ShouldBeFalse();
    }

    [Fact]
    public async Task Cancelling_the_folder_chooser_adds_nothing()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = null;

        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());

        harness.Folders.Opened.ShouldBe(1);
        harness.World.Workspace.AddedFolders.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_folder_already_open_selects_its_project()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(ProjectRefusal.AlreadyOpen, "fragile");

        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());

        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ProjectSource("fragile"))]);
    }

    [Fact]
    public async Task The_primary_modifier_with_o_opens_the_folder_chooser_from_anywhere()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());
        await harness.Ui.Until(() => workspace.Entries.Count > 0);

        harness.Ui.Run(() => harness.Keyboard.Press(WorkspaceViewModel.OpenFolderChord)).ShouldBeTrue();

        harness.Folders.Opened.ShouldBe(1);
        harness.Ui.Run(() => workspace.OpenFolderKeyCap).ShouldBe("Primary O");
        harness.Ui.Post(() => workspace.Dispose());
        harness.Keyboard.Listening(WorkspaceViewModel.OpenFolderChord).ShouldBe(0);
    }

    [Fact]
    public async Task An_added_project_is_listed_and_its_new_thread_is_selected()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());
        await harness.Ui.Until(() => workspace.Entries.Count > 0);
        harness.Folders.Answer = PickedFolder;

        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());
        await harness.Ui.Until(() => workspace.Entries.Any(entry => entry.Text == "orchard"));

        harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Text == "orchard").IsEmphasised).ShouldBeTrue();
        harness.Ui.Run(() => workspace.NewThread).ShouldNotBeNull().Source.ShouldBeOfType<ProjectSource>();
    }

    [Fact]
    public async Task Clicking_a_project_row_opens_a_new_thread_in_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());
        await harness.Ui.Until(() => workspace.Entries.Count > 0);

        SidePanelEntry row = harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Text == "squirrel-notes"));
        row.SelectCommand.ShouldNotBeNull().Execute(row);
        await harness.Ui.Until(() => workspace.NewThread?.Source is ProjectSource { ProjectId: "squirrel-notes" });

        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ProjectSource("squirrel-notes"))]);
    }

    [Fact]
    public void A_missing_project_is_drawn_missing_and_named_so()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(Reset(harness)));

        SidePanelEntry row = harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Text == "fragile"));
        (row.IsMissing, row.AccessibleName).ShouldBe((true, "fragile, folder missing"));
        harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Text == "squirrel-notes").AccessibleName).ShouldBe("squirrel-notes");
    }

    [Fact]
    public void A_changed_project_is_put_at_its_index_and_a_removed_one_goes()
    {
        WorkspaceSnapshot snapshot = new([], [new ProjectRow("a", "a", []), new ProjectRow("b", "b", [])], new NewThreadSelected(new ScratchpadSource()), [], null);

        WorkspaceSnapshot moved = WorkspaceViewModel.Reduce(snapshot, new ProjectChanged(new ProjectRow("b", "b", [], ProjectAvailability.Missing), 0));
        WorkspaceSnapshot added = WorkspaceViewModel.Reduce(moved, new ProjectChanged(new ProjectRow("c", "c", []), 2));
        WorkspaceSnapshot removed = WorkspaceViewModel.Reduce(added, new ProjectRemoved("b"));

        moved.Projects.Select(project => project.Id).ShouldBe(["b", "a"]);
        moved.Projects[0].Availability.ShouldBe(ProjectAvailability.Missing);
        added.Projects.Select(project => project.Id).ShouldBe(["b", "a", "c"]);
        removed.Projects.Select(project => project.Id).ShouldBe(["a", "c"]);
    }
}

/// <summary>The row under the new-thread composer: the project, location and base chips (feature 0004, sections 4 and 9.2).</summary>
public sealed class PlacementChipTests : IDisposable
{
    private static readonly ProjectSource Saffron = new("saffron");
    private static readonly ProjectSource Notes = new("squirrel-notes");

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.NewThreadProject)!);

    public void Dispose() => _harness.Dispose();

    private NewThreadViewModel Form(ThreadSource source)
    {
        NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, source);
        _harness.Ui.Post(() => form.Apply(_harness.World.Workspace.NewThreadOf(source)));
        _harness.Ui.Post(() => form.SetProjects(_harness.World.Workspace.Snapshot.Projects));
        return form;
    }

    private static NewThreadState NotARepository(ThreadSource source) => new(
        source, new ThreadLocation(ThreadLocationKind.Project, "squirrel-notes", WorkspaceKind.Checkout), string.Empty, new ComposerState(SendBlock.None, []), 0,
        new WorkspaceOptions([WorkspaceKind.Checkout], WorkspaceKind.Checkout, [], DefaultBase: null, WorktreeUnavailable.NotARepository));

    [Fact]
    public void A_project_offers_a_new_worktree_from_main_as_the_frame_draws_it()
    {
        using NewThreadViewModel form = Form(Saffron);

        _harness.Ui.Run(() => (form.LocationLabel, form.ShowsLocation, form.LocationChipLabel, form.LocationHasMenu)).ShouldBe(("saffron", true, "New worktree", true));
        _harness.Ui.Run(() => (form.ShowsBase, form.BaseChipLabel)).ShouldBe((true, "main"));
        _harness.Ui.Run(() => form.UnderRowText).ShouldBe("Runs now. One other thread is working.");
    }

    [Fact]
    public async Task Starting_sends_the_place_and_base_chosen_on_the_chips()
    {
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.ChooseBase(new BaseBranch("origin/main", IsRemote: true)));
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());

        // Review C: whether the base is the remote-tracking branch goes with its name.
        _harness.World.Threads.Placements.ShouldBe([new Placement(WorkspaceKind.Worktree, "origin/main", BaseIsRemote: true)]);
    }

    [Fact]
    public async Task My_checkout_hides_the_base_and_starts_with_none()
    {
        using NewThreadViewModel form = Form(Saffron);

        _harness.Ui.Post(() => form.ChooseLocation(WorkspaceKind.Checkout));
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");
        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());

        _harness.Ui.Run(() => (form.LocationChipLabel, form.ShowsBase)).ShouldBe(("My checkout", false));
        _harness.World.Threads.Placements.ShouldBe([new Placement(WorkspaceKind.Checkout, null)]);
    }

    [Fact]
    public void A_folder_that_is_not_a_repository_offers_my_checkout_only_and_says_why()
    {
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Notes);
        _harness.Ui.Post(() => form.Apply(NotARepository(Notes)));

        _harness.Ui.Post(() => form.ChooseLocation(WorkspaceKind.Worktree));

        _harness.Ui.Run(() => (form.Location, form.LocationHasMenu, form.ShowsBase)).ShouldBe((WorkspaceKind.Checkout, false, false));
        _harness.Ui.Run(() => form.ToggleLocationMenuCommand.CanExecute(null)).ShouldBeFalse();
        _harness.Ui.Run(() => form.ChosenPlacement).ShouldBe(new Placement(WorkspaceKind.Checkout, null));
    }

    [Theory]
    [InlineData(WorktreeUnavailable.NotARepository, "Not a git repository, so the agent works in this folder directly.")]
    [InlineData(WorktreeUnavailable.GitMissing, "Git wasn't found, so the agent works in this folder directly. Install git 2.35.2 or later.")]
    [InlineData(WorktreeUnavailable.GitRefused, "Saffron won't run the git it found. See Providers.")]
    [InlineData(WorktreeUnavailable.NoCommits, "This repository has no commits yet, so there's nothing to make a worktree from. Make a first commit, or work in this folder.")]
    [InlineData(WorktreeUnavailable.RepositoryUnsupported, "Saffron can't make worktrees in this kind of repository, so the agent works in this folder directly.")]
    public void With_one_place_the_location_chip_is_static_and_one_line_under_the_chips_says_why(WorktreeUnavailable reason, string sentence)
    {
        // DQ-53: "In this folder", no chevron, not a button, and no "in a" before it.
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Notes);
        NewThreadState state = NotARepository(Notes);
        _harness.Ui.Post(() => form.Apply(state with { Workspace = state.Workspace! with { Unavailable = reason } }));

        _harness.Ui.Run(() => (form.LocationIsStatic, form.LocationChipLabel, form.ShowsInA)).ShouldBe((true, "In this folder", false));
        _harness.Ui.Run(() => (form.StatusLine, form.StatusIsDanger, form.ShowsCancel)).ShouldBe((sentence, false, false));
        _harness.Ui.Run(() => form.UnderRowText).ShouldBe("Runs now.");
    }

    /// <summary>DQ-53's third reason (delta 2026-12-07): a missing project says DQ-51's sentence, with where its folder was.</summary>
    [Fact]
    public void A_missing_project_gives_dq_51s_sentence_as_its_reason()
    {
        PlaceSentences.ForUnavailable(WorktreeUnavailable.ProjectMissing, "~/code/old-site")
            .ShouldBe("This project's folder isn't at ~/code/old-site any more. Put it back, or remove the project.");
    }

    [Fact]
    public async Task The_scratchpad_hides_the_location_and_base_and_starts_without_a_placement()
    {
        ScratchpadSource scratchpad = new();
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, scratchpad);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(scratchpad, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty, new ComposerState(SendBlock.None, []), 0)));
        _harness.Ui.Post(() => form.Composer.Text = "Outline for the agents talk");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());

        _harness.Ui.Run(() => (form.ShowsLocation, form.ShowsBase)).ShouldBe((false, false));
        _harness.World.Threads.Starts.ShouldBe([new StartCall(scratchpad, "Outline for the agents talk")]);
        _harness.World.Threads.Placements.ShouldBeEmpty();
    }

    [Fact]
    public async Task While_a_worktree_is_made_it_says_so_and_the_chips_cannot_change()
    {
        TaskCompletionSource made = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.PlacedStartsWaitFor = made.Task;
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");

        Task starting = _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());

        _harness.Ui.Run(() => (form.StatusLine, form.ShowsCancel, form.Composer.IsInputLocked, form.Composer.ShowsSpinner)).ShouldBe(("Making a worktree…", true, true, true));
        _harness.Ui.Run(() => form.CanChangePlacement).ShouldBeFalse();
        _harness.Ui.Run(() => form.ToggleBaseMenuCommand.CanExecute(null)).ShouldBeFalse();
        _harness.Ui.Post(() => form.ChooseLocation(WorkspaceKind.Checkout));
        _harness.Ui.Run(() => form.Location).ShouldBe(WorkspaceKind.Worktree);
        made.SetResult();
        await starting;
    }

    [Fact]
    public async Task After_five_seconds_the_line_says_large_checkouts_take_a_minute()
    {
        TaskCompletionSource made = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.PlacedStartsWaitFor = made.Task;
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");
        Task starting = _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());

        _harness.Time.Advance(TimeSpan.FromSeconds(4));
        _harness.Ui.Run(() => form.StatusLine).ShouldBe("Making a worktree…");
        _harness.Time.Advance(TimeSpan.FromSeconds(1));
        await _harness.Ui.Until(() => form.StatusLine.Length > "Making a worktree…".Length);

        _harness.Ui.Run(() => form.StatusLine).ShouldBe("Making a worktree… Large checkouts can take a minute.");
        made.SetResult();
        await starting;
    }

    [Fact]
    public async Task A_form_closed_after_its_worktree_start_returned_but_before_its_end_ran_does_not_throw()
    {
        // Found by the slice 3 live check: the engine selected the new thread, the Workspace disposed this form, and the
        // form cancelled the start's source, which the start had already disposed: the app ended.
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");

        using (_harness.Ui.Hold())
        {
            await form.Composer.SubmitAsync();
            form.IsMakingWorktree.ShouldBeTrue();

            Should.NotThrow(form.Dispose);
        }
    }

    [Fact]
    public async Task Cancel_stops_the_start_and_gives_back_the_text_and_the_chips()
    {
        // DQ-54: the start's token is cancelled; the service makes nothing and the form is as before.
        TaskCompletionSource made = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.PlacedStartsWaitFor = made.Task;
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");
        Task starting = _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());

        _harness.Ui.Post(() => form.CancelStartCommand.Execute(null));
        await starting;

        _harness.Ui.Run(() => (form.Composer.Text, form.Composer.IsInputLocked, form.Composer.ShowsSpinner, form.Composer.CanSubmit)).ShouldBe(("Add a line to README.md", false, false, true));
        _harness.Ui.Run(() => (form.HasStatusLine, form.ShowsCancel, form.CanChangePlacement)).ShouldBe((false, false, true));
        _harness.World.Threads.Starts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SendBlock.WorktreeFailed, "Saffron couldn't make a worktree for this thread. Your text is kept: send it again, or choose My checkout.")]
    [InlineData(SendBlock.WorktreeFilters, "No worktree was made: an agent could change what git would run. Use a script outside the project instead (for python -m, add -P or -I). Or choose My checkout. Your text is kept.")]
    [InlineData(SendBlock.WorktreeProgramLeftOut, "No worktree was made: git couldn't find a program it runs. Install it outside the project, or give the full path of one that is outside in your git settings. Your text is kept.")]
    [InlineData(SendBlock.WorktreeHooks, "No worktree was made: a git hook could run something an agent can change. Set it in a git settings file of yours outside the project, and keep what it runs outside too. Or choose My checkout. Your text is kept.")]
    [InlineData(SendBlock.WorktreeSettings, "No worktree was made: an agent could change your git settings. Choose My checkout for this thread, or, if the file is outside the project, write its path in full. Your text is kept.")]
    [InlineData(SendBlock.BaseBranchGone, "That base branch no longer exists. Choose another one.")]
    public async Task A_worktree_that_could_not_be_made_gives_the_text_back_with_the_reason_in_danger_under_the_chips(SendBlock reason, string sentence)
    {
        _harness.World.Threads.StartBlock = reason;
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.StatusIsDanger);

        _harness.Ui.Run(() => (form.StatusLine, form.Composer.IsInputLocked, form.Composer.CanSubmit, form.Composer.HasBlockSentence)).ShouldBe((sentence, false, true, false));
        _harness.Ui.Run(() => form.StatusIsRefusal).ShouldBeFalse(); // DQ-54's look; the cross is a refused agent's or workflow's (WorkflowRows).
        _harness.Ui.Post(() => form.ChooseLocation(WorkspaceKind.Checkout));
        _harness.Ui.Run(() => form.HasStatusLine).ShouldBeFalse();
    }

    [Fact]
    public async Task Once_the_thread_has_started_the_chips_cannot_change()
    {
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);
        _harness.Ui.Post(() => form.ChooseLocation(WorkspaceKind.Checkout));
        _harness.Ui.Post(() => form.ChooseBase("origin/main"));

        _harness.Ui.Run(() => form.CanChangePlacement).ShouldBeFalse();
        _harness.Ui.Run(() => form.ToggleLocationMenuCommand.CanExecute(null)).ShouldBeFalse();
        _harness.Ui.Run(() => (form.Location, form.BaseChipLabel)).ShouldBe((WorkspaceKind.Worktree, "main"));
    }

    [Fact]
    public void The_location_list_warns_that_my_checkout_edits_your_files_and_runs_no_commands()
    {
        using NewThreadViewModel form = Form(Saffron);

        _harness.Ui.Post(() => form.ToggleLocationMenuCommand.Execute(null));

        _harness.Ui.Run(() => form.OpenMenu).ShouldBe(ChipMenu.Location);
        _harness.Ui.Run(() => form.Menu.Title).ShouldBe("Where it runs");
        _harness.Ui.Run(() => form.Menu.Shown.Select(item => (item.Label, item.IsCurrent, item.DetailIsWarning)).ToList()).ShouldBe([("New worktree", true, false), ("My checkout", false, true)]);
        _harness.Ui.Run(() => form.Menu.Shown[0].Detail).ShouldBe("Its own branch from the base. Your checkout isn't touched.");
        _harness.Ui.Run(() => form.Menu.Shown[1].Detail).ShouldBe("Edits your files directly, with nothing kept to undo them. Commands don't run here with this Claude Code version.");
    }

    [Fact]
    public void Choosing_from_a_list_closes_it_and_shows_the_choice()
    {
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.ToggleBaseMenuCommand.Execute(null));
        _harness.Ui.Run(() => form.Menu.Shown.Select(item => (item.Label, item.IsLiteral)).ToList()).ShouldBe([("Local", false), ("main", true), ("feat/provider-interface", true), ("Remote", false), ("origin/main", true)]);

        _harness.Ui.Post(() => form.Menu.Shown[2].Command!.Execute(null));

        _harness.Ui.Run(() => (form.IsMenuOpen, form.BaseChipLabel)).ShouldBe((false, "feat/provider-interface"));
    }

    [Fact]
    public void The_base_list_always_has_a_filter_and_each_branch_its_age()
    {
        // DQ-48: local first, then remote-tracking, each with its age, under section labels.
        using NewThreadViewModel form = Form(Saffron);
        DateTimeOffset now = _harness.Time.GetUtcNow();
        NewThreadState state = _harness.World.Workspace.NewThreadOf(Saffron);
        _harness.Ui.Post(() => form.Apply(state with
        {
            Workspace = state.Workspace! with { Bases = [new BaseBranch("main", false, now.AddHours(-2)), new BaseBranch("origin/spike", true, now.AddDays(-35))] },
        }));

        _harness.Ui.Post(() => form.ToggleBaseMenuCommand.Execute(null));

        _harness.Ui.Run(() => form.Menu.ShowsFilter).ShouldBeTrue();
        _harness.Ui.Run(() => form.Menu.Shown.Where(item => item.IsOption).Select(item => (item.Label, item.Trailing, item.IsCurrent)).ToList()).ShouldBe([("main", "2 h", true), ("origin/spike", "5 w", false)]);
    }

    [Fact]
    public void A_list_of_more_than_eight_projects_has_a_filter_and_open_folder_stays_while_filtering()
    {
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.SetProjects([.. Enumerable.Range(1, 9).Select(index => new ProjectRow($"p{index}", $"project-{index}", []))]));
        _harness.Ui.Post(() => form.ToggleProjectMenuCommand.Execute(null));

        _harness.Ui.Post(() => form.Menu.FilterText = "project-7");

        _harness.Ui.Run(() => form.Menu.ShowsFilter).ShouldBeTrue();
        _harness.Ui.Run(() => form.Menu.Shown.Where(item => item.IsOption).Select(item => item.Label).ToList()).ShouldBe(["project-7", "Open folder…"]);
    }

    [Fact]
    public void Open_folder_at_the_end_of_the_project_list_closes_it_and_opens_the_chooser()
    {
        using NewThreadViewModel form = Form(Saffron);
        int opened = 0;
        _harness.Ui.Post(() => form.OpenFolder = new CommunityToolkit.Mvvm.Input.RelayCommand(() => opened++));
        _harness.Ui.Post(() => form.ToggleProjectMenuCommand.Execute(null));

        PopoverItem open = _harness.Ui.Run(() => form.Menu.Shown[^1]);
        // The test keyboard writes a chord's modifiers by name; the platform writes "Ctrl O" or "⌘O".
        (open.Label, open.KeyCap, open.IsPinned).ShouldBe(("Open folder…", "Primary O", true));
        open.Command!.Execute(null);

        _harness.Ui.Run(() => (opened, form.IsMenuOpen)).ShouldBe((1, false));
    }

    [Fact]
    public void Escape_closes_an_open_list_and_says_focus_goes_back_to_the_chip()
    {
        using NewThreadViewModel form = Form(Saffron);
        List<(ChipMenu, bool)> closed = [];
        _harness.Ui.Post(() => form.MenuClosed += (menu, byKeyboard) => closed.Add((menu, byKeyboard)));
        _harness.Ui.Post(() => form.ToggleLocationMenuCommand.Execute(null));

        _harness.Ui.Run(() => _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape))).ShouldBeTrue();

        _harness.Ui.Run(() => form.IsMenuOpen).ShouldBeFalse();
        closed.ShouldBe([(ChipMenu.Location, true)]);
        _harness.Keyboard.Listening(new KeyChord(KeyModifiers.None, KeyNames.Escape)).ShouldBe(0);
    }

    [Fact]
    public async Task The_project_list_offers_the_scratchpad_then_each_project_and_choosing_one_selects_its_form()
    {
        using WorkspaceViewModel workspace = new(_harness.World.Workspace, _harness.Services, _harness.Folders);
        _harness.Ui.Post(() => workspace.Activate());
        await _harness.Ui.Until(() => workspace.NewThread?.Source == Saffron);
        NewThreadViewModel form = _harness.Ui.Run(() => workspace.NewThread!);
        _harness.Ui.Post(() => form.ToggleProjectMenuCommand.Execute(null));

        // Projects.dc.html: the projects under their label, a rule, the Scratchpad with its second line, a rule, Open folder….
        _harness.Ui.Run(() => form.Menu.Shown.Select(item => (item.Kind, item.Label, item.IsCurrent)).ToList()).ShouldBe([
            (PopoverItemKind.Section, "Projects", false), (PopoverItemKind.Option, "saffron", true), (PopoverItemKind.Option, "squirrel-notes", false),
            (PopoverItemKind.Option, "fragile", false), (PopoverItemKind.Separator, "", false), (PopoverItemKind.Option, "Scratchpad", false),
            (PopoverItemKind.Separator, "", false), (PopoverItemKind.Option, "Open folder…", false)]);
        _harness.Ui.Run(() => form.Menu.Shown[5].Detail).ShouldBe("A folder of its own, no git");
        _harness.Ui.Post(() => form.Menu.Shown[2].Command!.Execute(null));
        await _harness.Ui.Until(() => workspace.NewThread?.Source == Notes);

        _harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(Notes)]);
    }

    [Fact]
    public void A_base_that_is_no_longer_listed_falls_back_to_the_default_and_a_kept_choice_stays()
    {
        using NewThreadViewModel form = Form(Saffron);
        _harness.Ui.Post(() => form.ChooseBase("origin/main"));
        NewThreadState state = _harness.World.Workspace.NewThreadOf(Saffron);

        _harness.Ui.Post(() => form.Apply(state));
        _harness.Ui.Run(() => form.BaseChipLabel).ShouldBe("origin/main");
        _harness.Ui.Post(() => form.Apply(state with { Workspace = state.Workspace! with { Bases = [new BaseBranch("main", IsRemote: false)] } }));

        _harness.Ui.Run(() => form.BaseChipLabel).ShouldBe("main");
    }

    [Fact]
    public async Task Remove_from_list_is_offered_for_a_project_with_no_threads_and_goes_back_to_the_scratchpad()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        ProjectSource fragile = new("fragile");
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, fragile);
        harness.Ui.Post(() => form.SetProjects(harness.World.Workspace.Snapshot.Projects));

        harness.Ui.Run(() => form.CanRemoveProject).ShouldBeTrue();
        Task removing = harness.Ui.Run(() => form.RemoveProjectCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(1));
        await removing;

        harness.World.Workspace.RemovedProjects.ShouldBe(["fragile"]);
        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ScratchpadSource())]);
    }

    /// <summary>Infosec's L-1: Remove from list and the composer's Remove project ask as Settings does, and Cancel changes nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_from_the_form_asks_first_and_names_what_goes(bool fromComposer)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        harness.World.Workspace.Belongings["fragile"] = new ProjectBelongings(true, LeftOut: false, false, false, true, true, Draft: false);
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, new ProjectSource("fragile"));
        harness.Ui.Post(() => form.SetProjects(harness.World.Workspace.Snapshot.Projects));

        Task removing = harness.Ui.Run(() => ((IAsyncRelayCommand)(fromComposer ? form.Composer.RemoveProjectCommand! : form.RemoveProjectCommand)).ExecuteAsync(null));
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);

        DialogRequest asked = harness.Ui.Run(() => harness.Services.Dialogs.Current!);
        (asked.Title, asked.FocusedButton).ShouldBe(("Remove fragile from Saffron?", 0));
        asked.Points.ShouldBe(["Your own commands for it", "The values and sign-ins you gave its connections", "Its choices for new threads, git hooks, pushes and pull requests"]);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(0));
        await removing;
        harness.World.Workspace.RemovedProjects.ShouldBeEmpty();
        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    /// <summary>Infosec's L-3: a message typed just now is named though it isn't saved yet, whether or not the stored one was seen, and nothing of it is saved once the project is gone.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_from_the_form_names_the_message_in_it_and_leaves_none_behind(bool isSettled)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        NewThreadViewModel form = FormFor(harness, Fragile, isSettled ? string.Empty : null);

        harness.Ui.Post(() => form.Composer.Text = "half a thought");
        Task removing = harness.Ui.Run(() => form.RemoveProjectCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);
        harness.Ui.Run(() => harness.Services.Dialogs.Current!.Points).ShouldBe(["The message you haven't sent"]);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(1));
        await removing;
        harness.Ui.Post(form.Dispose);
        await harness.Ui.Run(() => form.DraftSave);

        harness.World.Workspace.RemovedProjects.ShouldBe(["fragile"]);
        harness.World.Workspace.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_is_saved_as_before_when_its_project_could_not_be_removed()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        harness.World.Workspace.OnRemoveProject = _ => throw new IOException("disk");
        NewThreadViewModel form = FormFor(harness, Fragile, string.Empty);
        harness.Ui.Post(() => form.Composer.Text = "half a thought");

        Task removing = harness.Ui.Run(() => form.RemoveProjectCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(1));
        await Should.ThrowAsync<IOException>(() => removing);
        harness.Ui.Post(form.Dispose);
        await harness.Ui.Run(() => form.DraftSave);

        harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Fragile, "half a thought")]);
    }

    /// <summary>
    /// The review of round I: the form was let go while its project was being removed, and the removal failed. A stored message the user saw is what they made of it, also when they
    /// emptied it; only one they had not seen is kept, before what was typed.
    /// </summary>
    [Theory]
    [InlineData(true, "half a thought", "half a thought")]
    [InlineData(true, "", "")]
    [InlineData(false, "another", "half\n\nanother")]
    public async Task A_form_let_go_during_a_removal_that_fails_leaves_the_message_as_the_user_had_it(bool isSeen, string typed, string kept)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        await harness.World.Workspace.SaveDraftAsync(Fragile, "half", TestContext.Current.CancellationToken);
        NewThreadViewModel form = FormFor(harness, Fragile, isSeen ? "half" : null);
        harness.World.Workspace.OnRemoveProject = _ =>
        {
            harness.Ui.Post(form.Dispose);
            throw new IOException("disk");
        };
        harness.Ui.Post(() => form.Composer.Text = typed);

        await Should.ThrowAsync<IOException>(await RemoveChosenAsync(harness, form));
        await harness.Ui.Run(() => form.DraftSave);

        harness.World.Workspace.NewThreadOf(Fragile).DraftText.ShouldBe(kept);
        harness.World.Workspace.Drafts.Count.ShouldBe(2);
    }

    /// <summary>The wait to save ended while the project was being removed, which saves nothing: once the project is known to stay, the message is saved.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_whose_save_came_due_during_a_removal_that_failed_or_was_refused_is_saved_after_it(bool isRefused)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        using NewThreadViewModel form = FormFor(harness, Fragile, string.Empty);
        harness.World.Workspace.OnRemoveProject = _ =>
        {
            harness.Time.Advance(NewThreadViewModel.DraftDebounce);
            if (!isRefused)
            {
                throw new IOException("disk");
            }
        };
        harness.Ui.Post(() => form.Composer.Text = "half a thought");
        if (isRefused)
        {
            // A thread was started in it meanwhile, which the form has not been told of.
            WorkspaceSnapshot now = harness.World.Workspace.Snapshot;
            ThreadRow thread = new(new ThreadId("0123456789abcdef0123456789abcdef"), "Meanwhile", ThreadState.Done, ThreadStateReason.None);
            harness.World.Workspace.Publish(new WorkspaceReset(now with { Projects = [.. now.Projects.Select(project => project.Id == Fragile.ProjectId ? project with { Threads = [thread] } : project)] }));
        }

        Task removing = (await RemoveChosenAsync(harness, form))();
        if (isRefused)
        {
            await removing;
        }
        else
        {
            await Should.ThrowAsync<IOException>(() => removing);
        }

        harness.World.Workspace.Drafts.ShouldBeEmpty();
        harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await harness.Ui.Run(() => form.DraftSave);

        harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Fragile, "half a thought")]);
    }

    /// <summary>A save on its way would put the message back after the project is gone. Another project, removed after this one was asked for, is gone: this one has had its chance to go early.</summary>
    [Fact]
    public async Task A_project_is_removed_only_once_the_save_of_its_message_has_ended()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        ProjectSource other = new("other");
        WorkspaceSnapshot now = harness.World.Workspace.Snapshot;
        harness.World.Workspace.Publish(new WorkspaceReset(now with { Projects = [.. now.Projects, new ProjectRow("other", "other", [], CanRemove: true)] }));
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.World.Workspace.SavingDraft = _ =>
        {
            saving.TrySetResult();
            return finish.Task;
        };
        using NewThreadViewModel form = FormFor(harness, Fragile, string.Empty);
        using NewThreadViewModel elsewhere = FormFor(harness, other, string.Empty);
        harness.Ui.Post(() => form.Composer.Text = "half a thought");
        harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await saving.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Task removing = (await RemoveChosenAsync(harness, form))();
        await (await RemoveChosenAsync(harness, elsewhere))();
        harness.World.Workspace.RemovedProjects.ShouldBe(["other"]);
        finish.SetResult();
        await removing;

        harness.World.Workspace.RemovedProjects.ShouldBe(["other", "fragile"]);
        harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Fragile, "half a thought")]);
    }

    private static readonly ProjectSource Fragile = new("fragile");

    /// <param name="stored">The stored draft the form was told of; null: it was told of none yet.</param>
    private static NewThreadViewModel FormFor(Harness harness, ProjectSource source, string? stored)
    {
        NewThreadViewModel form = new(harness.Services, harness.World.Workspace, source);
        harness.Ui.Post(() => form.SetProjects(harness.World.Workspace.Snapshot.Projects));
        if (stored is not null)
        {
            harness.Ui.Post(() => form.Apply(new NewThreadState(source, new ThreadLocation(ThreadLocationKind.Project, source.ProjectId), stored, new ComposerState(SendBlock.None, []), 0)));
        }

        return form;
    }

    /// <summary>Remove is pressed in the form, and chosen in the dialog. Gives back the removal, to wait for.</summary>
    private static async Task<Func<Task>> RemoveChosenAsync(Harness harness, NewThreadViewModel form)
    {
        Task removing = harness.Ui.Run(() => form.RemoveProjectCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(1));
        return () => removing;
    }

    /// <summary>Feature 0040, AC-23: the project is gone all the same, so the form goes too, and what is left is said.</summary>
    [Fact]
    public async Task A_removed_project_that_leaves_a_value_says_so()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        harness.World.Workspace.RemovalLeavesValues = true;
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, new ProjectSource("fragile"));
        harness.Ui.Post(() => form.SetProjects(harness.World.Workspace.Snapshot.Projects));

        Task removing = harness.Ui.Run(() => form.RemoveProjectCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(1));
        await removing;
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);

        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ScratchpadSource())]);
        DialogRequest said = harness.Ui.Run(() => harness.Services.Dialogs.Current!);
        said.Title.ShouldBe("The project was removed");
        said.Body.Single().Text.ShouldBe("Some of its connections' values are still in your keychain, given to nothing. You can delete them in Settings › Connections, under Left over.");
        said.Buttons.Select(button => button.Text).ShouldBe(["Close"]);
    }

    [Fact]
    public void A_project_with_threads_offers_no_remove_from_list()
    {
        using NewThreadViewModel form = Form(Saffron);

        _harness.Ui.Run(() => form.CanRemoveProject).ShouldBeFalse();
        _harness.Ui.Run(() => form.RemoveProjectCommand.CanExecute(null)).ShouldBeFalse();
    }

    public static TheoryData<SendBlock, string, bool> Blocks => new()
    {
        { SendBlock.WorktreeFailed, "Saffron couldn't make a worktree for this thread. Your text is kept: send it again, or choose My checkout.", false },
        { SendBlock.WorktreeFilters, "No worktree was made: an agent could change what git would run. Use a script outside the project instead (for python -m, add -P or -I). Or choose My checkout. Your text is kept.", false },
        { SendBlock.WorktreeProgramLeftOut, "No worktree was made: git couldn't find a program it runs. Install it outside the project, or give the full path of one that is outside in your git settings. Your text is kept.", false },
        { SendBlock.WorktreeHooks, "No worktree was made: a git hook could run something an agent can change. Set it in a git settings file of yours outside the project, and keep what it runs outside too. Or choose My checkout. Your text is kept.", false },
        { SendBlock.WorktreeSettings, "No worktree was made: an agent could change your git settings. Choose My checkout for this thread, or, if the file is outside the project, write its path in full. Your text is kept.", false },
        { SendBlock.BaseBranchGone, "That base branch no longer exists. Choose another one.", false },
        { SendBlock.IsolationNotChecked, "Saffron hasn't yet checked that Claude Code ignores a project's own settings. See Providers in Settings.", true },
    };

    [Theory]
    [MemberData(nameof(Blocks))]
    public void A_start_refused_for_its_place_is_said_above_the_composer(SendBlock block, string sentence, bool offersProviders)
    {
        using NewThreadViewModel form = Form(Saffron);

        _harness.Ui.Post(() => form.Composer.Apply(new ComposerState(block, [])));

        _harness.Ui.Run(() => (form.Composer.BlockSentence, form.Composer.OffersProviders, form.Composer.CanSubmit)).ShouldBe((sentence, offersProviders, false));
    }
}

/// <summary>The thread header's chip and the delete prompt (feature 0004, sections 4.5, 9.3 and 9.4).</summary>
public sealed class ThreadPlaceTests
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private static async Task<ThreadViewModel> OpenAsync(Harness harness)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0);
        return thread;
    }

    [Fact]
    public async Task The_header_chip_shows_the_branch_and_names_the_base()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadInWorktree)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Run(() => (thread.HeaderPath, thread.LocationChipText, thread.ShowsBranchIcon, thread.ShowsFolderIcon)).ShouldBe(("~/Documents/saffron", "feat/provider-interface", true, false));
        harness.Ui.Run(() => thread.LocationChipName).ShouldBe("Worktree on branch feat/provider-interface from main");
    }

    [Fact]
    public async Task A_my_checkout_header_chip_has_the_folder_icon()
    {
        // DQ-63: as the worktree chip has the branch icon.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadInWorktree)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        ThreadLocation checkout = new(ThreadLocationKind.Project, "saffron", WorkspaceKind.Checkout, DisplayPath: "~/Documents/saffron");

        harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new HeaderChanged(new ThreadHeader(Fixtures.MainThread, "Fix", checkout, ThreadState.Done, ThreadStateReason.None, CanPause: false))])));

        harness.Ui.Run(() => (thread.LocationChipText, thread.ShowsBranchIcon, thread.ShowsFolderIcon)).ShouldBe(("my checkout", false, true));
    }

    [Fact]
    public void The_header_chip_says_my_checkout()
    {
        ThreadLocation checkout = new(ThreadLocationKind.Project, "saffron", WorkspaceKind.Checkout, DisplayPath: "~/Documents/saffron");

        (PlaceSentences.ChipText(checkout), PlaceSentences.ChipName(checkout)).ShouldBe(("my checkout", "My checkout: the agent works in saffron's own folder"));
        PlaceSentences.ChipText(new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad")).ShouldBe("Scratchpad");
    }

    [Fact]
    public async Task A_worktree_thread_asks_in_the_wide_dialog_with_three_answers_and_both_warnings()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.DeleteWorktreeThread)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Post(() => _ = thread.RequestDeleteAsync());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        harness.Ui.Run(() => dialog.Title).ShouldBe("Delete this thread?");
        harness.Ui.Run(() => dialog.Body.ToList()).ShouldBe([new DialogRun(thread.Title, DialogRunStyle.Strong), new DialogRun(" runs in its own worktree. Your project's folder isn't touched either way.")]);
        dialog.Warnings.Select(Words).ShouldBe(
        [
            "The worktree has 3 changes that aren't committed.",
            "Branch [feat/provider-interface] has 3 commits that aren't on any other branch.",
        ]);
        dialog.Buttons.ShouldBe(
        [
            new DialogButton("Cancel", DialogButtonKind.Ghost),
            new DialogButton("Delete thread, keep worktree", DialogButtonKind.Raised),
            new DialogButton("Delete thread and worktree", DialogButtonKind.Danger),
        ]);
        (dialog.FocusedButton, dialog.CancelButton, dialog.Width).ShouldBe((0, 0, DialogWidth.Wide));
        harness.World.Threads.Removals.ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_thread_keep_worktree_keeps_the_worktree_and_its_branch()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.DeleteWorktreeThread)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        Task asked = harness.Ui.Run(() => thread.RequestDeleteAsync());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Post(() => harness.Dialogs.Choose(1));
        await asked;

        harness.World.Threads.Removals.ShouldBe([(Fixtures.MainThread, WorkspaceRemoval.Keep)]);
    }

    [Fact]
    public async Task Delete_thread_and_worktree_removes_both()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.DeleteWorktreeThread)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        Task asked = harness.Ui.Run(() => thread.RequestDeleteAsync());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Post(() => harness.Dialogs.Choose(2));
        await asked;

        harness.World.Threads.Removals.ShouldBe([(Fixtures.MainThread, WorkspaceRemoval.Remove)]);
    }

    [Fact]
    public async Task Escape_is_cancel_and_deletes_nothing()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.DeleteWorktreeThread)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        Task asked = harness.Ui.Run(() => thread.RequestDeleteAsync());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        await asked;

        harness.Dialogs.Current.ShouldBeNull();
        harness.World.Threads.Removals.ShouldBeEmpty();
        harness.Keyboard.Listening(Escape).ShouldBe(0);
    }

    [Fact]
    public async Task A_thread_with_no_worktree_asks_in_the_plain_dialog_and_delete_deletes_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadInWorktree)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        Task asked = harness.Ui.Run(() => thread.RequestDeleteAsync());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        harness.Ui.Run(() => dialog.Body.ToList()).ShouldBe([new DialogRun(thread.Title, DialogRunStyle.Strong), new DialogRun(". Its messages and the files Saffron kept for it go. This can't be undone.")]);
        dialog.Warnings.ShouldBeEmpty();
        dialog.Buttons.ShouldBe([new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Delete", DialogButtonKind.Danger)]);
        (dialog.FocusedButton, dialog.CancelButton, dialog.Width).ShouldBe((0, 0, DialogWidth.Standard));
        harness.Ui.Post(() => harness.Dialogs.Choose(1));
        await asked;

        harness.World.Threads.Removals.ShouldBe([(Fixtures.MainThread, WorkspaceRemoval.Keep)]);
    }

    [Fact]
    public void A_worktree_with_no_warnings_shows_the_same_dialog_without_rows()
    {
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, "main");

        DialogRequest dialog = PlaceSentences.DeleteDialog("Notes", prompt);

        dialog.Warnings.ShouldBeEmpty();
        dialog.Buttons.Count.ShouldBe(3);
    }

    [Fact]
    public void A_repository_out_of_reach_is_said_first_and_one_change_is_singular()
    {
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 1, CommitsAhead: 1, RepositoryReachable: false, "main");

        PlaceSentences.DeleteWarnings(prompt).Select(Words).ShouldBe(
        [
            "The branch stays in the repository, which Saffron cannot reach.",
            "The worktree has 1 change that isn't committed.",
        ]);
        PlaceSentences.DeleteWarnings(prompt with { RepositoryReachable = true, UncommittedChanges = 0 }).Select(Words)
            .ShouldBe(["Branch [saffron/readme-1a2b3c] has 1 commit that isn't on any other branch."]);
    }

    [Theory]
    [InlineData(0, 1, "The worktree has 1 commit that isn't on any branch.")]
    [InlineData(0, 2, "The worktree has 2 commits that aren't on any branch.")]
    [InlineData(1, 2, "The worktree has 1 change that isn't committed, and 2 commits that aren't on any branch.")]
    [InlineData(3, 1, "The worktree has 3 changes that aren't committed, and 1 commit that isn't on any branch.")]
    public void Commits_on_no_branch_are_counted_with_what_a_removal_loses(int changes, int commits, string row)
    {
        // Feature 0057, AC-3. The branch's own row stays: at most two are shown.
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", changes, CommitsAhead: 1, RepositoryReachable: true, "main") { CommitsOnNoBranch = commits };

        PlaceSentences.DeleteWarnings(prompt).Select(Words).ShouldBe([row, "Branch [saffron/readme-1a2b3c] has 1 commit that isn't on any other branch."]);
    }

    [Fact]
    public void A_worktree_saffron_did_not_check_says_its_changes_are_unknown()
    {
        // Review F3 (X2c-I10): git was not run in the worktree.
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, "main", ChangesUnknown: true);

        PlaceSentences.DeleteWarnings(prompt).Select(Words).ShouldBe(["Saffron couldn't check this worktree for changes; removing it may lose some."]);
    }

    [Fact]
    public void A_branch_whose_commits_could_not_be_counted_says_so()
    {
        // Feature 0057, AC-3: not known, never none.
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, "main") { CommitsAheadUnknown = true };

        PlaceSentences.DeleteWarnings(prompt).Select(Words).ShouldBe(["Saffron couldn't count the commits on branch [saffron/readme-1a2b3c]; deleting it may lose some."]);
    }

    [Fact]
    public void A_worktree_a_hook_keeps_from_being_removed_says_what_to_change_and_offers_only_to_keep_it()
    {
        // Issue #48: whatever else there is to warn of, the worktree stays.
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 2, CommitsAhead: 1, RepositoryReachable: true, "main", RemovalRefused: true);

        DialogRequest dialog = PlaceSentences.DeleteDialog("Notes", prompt);

        dialog.Buttons.Select(button => button.Text).ShouldBe(["Cancel", "Delete thread, keep worktree"]);
        dialog.Warnings.Select(Words).ShouldBe(["Its worktree stays: a git hook could run something an agent can change. To remove it too, cancel and move that hook, and what it runs, outside the project first."]);
        (ThreadDeletion.RemovalFor(prompt, 0), ThreadDeletion.RemovalFor(prompt, 1), ThreadDeletion.RemovalFor(prompt, 2)).ShouldBe((null, WorkspaceRemoval.Keep, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_worktree_deleted_without_git_says_so_and_that_its_branch_stays_before_the_press(bool changesUnknown)
    {
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 0, CommitsAhead: 1, RepositoryReachable: true, "main", changesUnknown) { SettingsInProject = true };

        DialogRequest dialog = PlaceSentences.DeleteDialog("Notes", prompt);

        string[] said = ["Saffron deletes the worktree's folder without git, and its branch stays. Your git settings file, or a file it includes, is in this project, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/).", "Saffron couldn't check this worktree for changes; removing it may lose some."];
        dialog.Warnings.Select(Words).ShouldBe(said.Take(changesUnknown ? 2 : 1));
        dialog.Buttons.Select(button => button.Text).ShouldBe(["Cancel", "Delete thread, keep worktree", "Delete thread and worktree"]);
        ThreadDeletion.RemovalFor(prompt, 2).ShouldBe(WorkspaceRemoval.Remove);
    }

    /// <summary>A warning's text, a literal in brackets.</summary>
    private static string Words(IReadOnlyList<DialogRun> runs) =>
        string.Concat(runs.Select(run => run.Style == DialogRunStyle.Mono ? $"[{run.Text}]" : run.Text));
}
