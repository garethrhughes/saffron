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

        await workspace.OpenFolderAsync();

        harness.World.Workspace.AddedFolders.ShouldBe([PickedFolder]);
        workspace.HasRefusal.ShouldBeFalse();
    }

    [Fact]
    public async Task Cancelling_the_folder_chooser_adds_nothing()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = null;

        await workspace.OpenFolderAsync();

        harness.Folders.Opened.ShouldBe(1);
        harness.World.Workspace.AddedFolders.ShouldBeEmpty();
    }

    public static TheoryData<ProjectRefusal, string> Refusals => new()
    {
        { ProjectRefusal.NotAFolder, "Saffron can't open that as a folder." },
        { ProjectRefusal.NotYours, "That folder belongs to another user, so Saffron won't open it." },
        { ProjectRefusal.TooBroad, "That folder is too broad to be a project. Choose a project folder inside it." },
        { ProjectRefusal.SaffronData, "That folder holds Saffron's own data, so it can't be a project." },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refused_folder_is_said_under_open_folder(ProjectRefusal refusal, string sentence)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(refusal, null);

        await workspace.OpenFolderAsync();
        await harness.Ui.Until(() => workspace.HasRefusal);

        workspace.RefusalText.ShouldBe(sentence);
        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_folder_already_open_selects_its_project()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(ProjectRefusal.AlreadyOpen, "fragile");

        await workspace.OpenFolderAsync();

        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ProjectSource("fragile"))]);
    }

    [Fact]
    public async Task The_primary_modifier_with_o_opens_the_folder_chooser_from_anywhere()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        workspace.Activate();
        await harness.Ui.Until(() => workspace.Entries.Count > 0);

        harness.Keyboard.Press(WorkspaceViewModel.OpenFolderChord).ShouldBeTrue();

        harness.Folders.Opened.ShouldBe(1);
        workspace.OpenFolderKeyCap.ShouldBe("Primary O");
        workspace.Dispose();
        harness.Keyboard.Listening(WorkspaceViewModel.OpenFolderChord).ShouldBe(0);
    }

    [Fact]
    public async Task An_added_project_is_listed_and_its_new_thread_is_selected()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        workspace.Activate();
        await harness.Ui.Until(() => workspace.Entries.Count > 0);
        harness.Folders.Answer = PickedFolder;

        await workspace.OpenFolderAsync();
        await harness.Ui.Until(() => workspace.Entries.Any(entry => entry.Text == "orchard"));

        workspace.Entries.Single(entry => entry.Text == "orchard").IsEmphasised.ShouldBeTrue();
        workspace.NewThread.ShouldNotBeNull().Source.ShouldBeOfType<ProjectSource>();
    }

    [Fact]
    public async Task Clicking_a_project_row_opens_a_new_thread_in_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        workspace.Activate();
        await harness.Ui.Until(() => workspace.Entries.Count > 0);

        SidePanelEntry row = workspace.Entries.Single(entry => entry.Text == "squirrel-notes");
        row.SelectCommand.ShouldNotBeNull().Execute(row);
        await harness.Ui.Until(() => workspace.NewThread?.Source is ProjectSource { ProjectId: "squirrel-notes" });

        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ProjectSource("squirrel-notes"))]);
    }

    [Fact]
    public void A_missing_project_is_drawn_missing_and_named_so()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        using WorkspaceViewModel workspace = Create(harness);

        workspace.Apply(Reset(harness));

        SidePanelEntry row = workspace.Entries.Single(entry => entry.Text == "fragile");
        (row.IsMissing, row.AccessibleName).ShouldBe((true, "fragile, folder missing"));
        workspace.Entries.Single(entry => entry.Text == "squirrel-notes").AccessibleName.ShouldBe("squirrel-notes");
    }

    [Fact]
    public void A_changed_project_is_put_at_its_index_and_a_removed_one_goes()
    {
        WorkspaceSnapshot snapshot = new([], [new ProjectRow("a", "a", []), new ProjectRow("b", "b", [])], new NewThreadSelected(new ScratchpadSource()), 0, null);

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
        form.Apply(_harness.World.Workspace.NewThreadOf(source));
        form.SetProjects(_harness.World.Workspace.Snapshot.Projects);
        return form;
    }

    private static NewThreadState NotARepository(ThreadSource source) => new(
        source, new ThreadLocation(ThreadLocationKind.Project, "squirrel-notes", WorkspaceKind.Checkout), string.Empty, new ComposerState(SendBlock.None, []), 0,
        new WorkspaceOptions([WorkspaceKind.Checkout], WorkspaceKind.Checkout, [], DefaultBase: null, WorktreeUnavailable.NotARepository));

    [Fact]
    public void A_project_offers_a_new_worktree_from_main_as_the_frame_draws_it()
    {
        using NewThreadViewModel form = Form(Saffron);

        (form.LocationLabel, form.ShowsLocation, form.LocationChipLabel, form.LocationHasMenu).ShouldBe(("saffron", true, "New worktree", true));
        (form.ShowsBase, form.BaseChipLabel).ShouldBe((true, "main"));
        form.UnderRowText.ShouldBe("Runs now. One other thread is working.");
    }

    [Fact]
    public async Task Starting_sends_the_place_and_base_chosen_on_the_chips()
    {
        using NewThreadViewModel form = Form(Saffron);
        form.ChooseBase(new BaseBranch("origin/main", IsRemote: true));
        form.Composer.Text = "Add a line to README.md";

        await form.Composer.SubmitAsync();

        // Review C: whether the base is the remote-tracking branch goes with its name.
        _harness.World.Threads.Placements.ShouldBe([new Placement(WorkspaceKind.Worktree, "origin/main", BaseIsRemote: true)]);
    }

    [Fact]
    public async Task My_checkout_hides_the_base_and_starts_with_none()
    {
        using NewThreadViewModel form = Form(Saffron);

        form.ChooseLocation(WorkspaceKind.Checkout);
        form.Composer.Text = "Add a line to README.md";
        await form.Composer.SubmitAsync();

        (form.LocationChipLabel, form.ShowsBase).ShouldBe(("My checkout", false));
        _harness.World.Threads.Placements.ShouldBe([new Placement(WorkspaceKind.Checkout, null)]);
    }

    [Fact]
    public void A_folder_that_is_not_a_repository_offers_my_checkout_only_and_says_why()
    {
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Notes);
        form.Apply(NotARepository(Notes));

        form.ChooseLocation(WorkspaceKind.Worktree);

        (form.Location, form.LocationHasMenu, form.ShowsBase).ShouldBe((WorkspaceKind.Checkout, false, false));
        form.ToggleLocationMenuCommand.CanExecute(null).ShouldBeFalse();
        form.UnderRowText.ShouldBe("This folder isn't a git repository, so it runs in My checkout.");
        form.ChosenPlacement.ShouldBe(new Placement(WorkspaceKind.Checkout, null));
    }

    [Fact]
    public async Task The_scratchpad_hides_the_location_and_base_and_starts_without_a_placement()
    {
        ScratchpadSource scratchpad = new();
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, scratchpad);
        form.Apply(new NewThreadState(scratchpad, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty, new ComposerState(SendBlock.None, []), 0));
        form.Composer.Text = "Outline for the agents talk";

        await form.Composer.SubmitAsync();

        (form.ShowsLocation, form.ShowsBase).ShouldBe((false, false));
        _harness.World.Threads.Starts.ShouldBe([new StartCall(scratchpad, "Outline for the agents talk")]);
        _harness.World.Threads.Placements.ShouldBeEmpty();
    }

    [Fact]
    public async Task While_a_worktree_is_made_it_says_so_and_the_chips_cannot_change()
    {
        TaskCompletionSource made = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.PlacedStartsWaitFor = made.Task;
        using NewThreadViewModel form = Form(Saffron);
        form.Composer.Text = "Add a line to README.md";

        Task starting = form.Composer.SubmitAsync();

        form.UnderRowText.ShouldBe("Making a worktree…");
        form.CanChangePlacement.ShouldBeFalse();
        form.ToggleBaseMenuCommand.CanExecute(null).ShouldBeFalse();
        form.ChooseLocation(WorkspaceKind.Checkout);
        form.Location.ShouldBe(WorkspaceKind.Worktree);
        made.SetResult();
        await starting;
    }

    [Fact]
    public async Task Once_the_thread_has_started_the_chips_cannot_change()
    {
        using NewThreadViewModel form = Form(Saffron);
        form.Composer.Text = "Add a line to README.md";

        await form.Composer.SubmitAsync();
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);
        form.ChooseLocation(WorkspaceKind.Checkout);
        form.ChooseBase("origin/main");

        form.CanChangePlacement.ShouldBeFalse();
        form.ToggleLocationMenuCommand.CanExecute(null).ShouldBeFalse();
        (form.Location, form.BaseChipLabel).ShouldBe((WorkspaceKind.Worktree, "main"));
    }

    [Fact]
    public void The_location_list_warns_that_my_checkout_edits_your_files_and_runs_no_commands()
    {
        using NewThreadViewModel form = Form(Saffron);

        form.ToggleLocationMenuCommand.Execute(null);

        form.OpenMenu.ShouldBe(ChipMenu.Location);
        form.MenuItems.Select(item => (item.Label, item.IsCurrent)).ShouldBe([("New worktree", true), ("My checkout", false)]);
        form.MenuItems[0].HasDetail.ShouldBeFalse();
        form.MenuItems[1].Detail.ShouldBe("The agent edits your files directly. Nothing is kept to undo it yet. Commands don't run here with this version of Claude Code.");
    }

    [Fact]
    public void Choosing_from_a_list_closes_it_and_shows_the_choice()
    {
        using NewThreadViewModel form = Form(Saffron);
        form.ToggleBaseMenuCommand.Execute(null);
        form.MenuItems.Select(item => (item.Label, item.IsLiteral)).ShouldBe([("main", true), ("feat/provider-interface", true), ("origin/main", true)]);

        form.MenuItems[1].ChooseCommand.Execute(null);

        (form.IsMenuOpen, form.BaseChipLabel).ShouldBe((false, "feat/provider-interface"));
    }

    [Fact]
    public void Escape_closes_an_open_list_and_says_focus_goes_back_to_the_chip()
    {
        using NewThreadViewModel form = Form(Saffron);
        List<(ChipMenu, bool)> closed = [];
        form.MenuClosed += (menu, byKeyboard) => closed.Add((menu, byKeyboard));
        form.ToggleLocationMenuCommand.Execute(null);

        _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape)).ShouldBeTrue();

        form.IsMenuOpen.ShouldBeFalse();
        closed.ShouldBe([(ChipMenu.Location, true)]);
        _harness.Keyboard.Listening(new KeyChord(KeyModifiers.None, KeyNames.Escape)).ShouldBe(0);
    }

    [Fact]
    public async Task The_project_list_offers_the_scratchpad_then_each_project_and_choosing_one_selects_its_form()
    {
        using WorkspaceViewModel workspace = new(_harness.World.Workspace, _harness.Services, _harness.Folders);
        workspace.Activate();
        await _harness.Ui.Until(() => workspace.NewThread?.Source == Saffron);
        NewThreadViewModel form = workspace.NewThread!;
        form.ToggleProjectMenuCommand.Execute(null);

        form.MenuItems.Select(item => (item.Label, item.IsCurrent)).ShouldBe([("Scratchpad", false), ("saffron", true), ("squirrel-notes", false), ("fragile", false)]);
        form.MenuItems[2].ChooseCommand.Execute(null);
        await _harness.Ui.Until(() => workspace.NewThread?.Source == Notes);

        _harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(Notes)]);
    }

    [Fact]
    public void A_base_that_is_no_longer_listed_falls_back_to_the_default_and_a_kept_choice_stays()
    {
        using NewThreadViewModel form = Form(Saffron);
        form.ChooseBase("origin/main");
        NewThreadState state = _harness.World.Workspace.NewThreadOf(Saffron);

        form.Apply(state);
        form.BaseChipLabel.ShouldBe("origin/main");
        form.Apply(state with { Workspace = state.Workspace! with { Bases = [new BaseBranch("main", IsRemote: false)] } });

        form.BaseChipLabel.ShouldBe("main");
    }

    [Fact]
    public async Task Remove_from_list_is_offered_for_a_project_with_no_threads_and_goes_back_to_the_scratchpad()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        ProjectSource fragile = new("fragile");
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, fragile);
        form.SetProjects(harness.World.Workspace.Snapshot.Projects);

        form.CanRemoveProject.ShouldBeTrue();
        await form.RemoveProjectCommand.ExecuteAsync(null);

        harness.World.Workspace.RemovedProjects.ShouldBe(["fragile"]);
        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ScratchpadSource())]);
    }

    [Fact]
    public void A_project_with_threads_offers_no_remove_from_list()
    {
        using NewThreadViewModel form = Form(Saffron);

        form.CanRemoveProject.ShouldBeFalse();
        form.RemoveProjectCommand.CanExecute(null).ShouldBeFalse();
    }

    public static TheoryData<SendBlock, string, bool> Blocks => new()
    {
        { SendBlock.ProjectMissing, "This project's folder was moved or deleted.", false },
        { SendBlock.WorktreeFailed, "Saffron couldn't make a worktree for this thread. Your text is kept: send it again, or choose My checkout.", false },
        { SendBlock.BaseBranchGone, "That base branch no longer exists. Choose another one.", false },
        { SendBlock.IsolationNotChecked, "Saffron hasn't yet checked that Claude Code ignores a project's own settings. See Providers in Settings.", true },
    };

    [Theory]
    [MemberData(nameof(Blocks))]
    public void A_start_refused_for_its_place_is_said_above_the_composer(SendBlock block, string sentence, bool offersProviders)
    {
        using NewThreadViewModel form = Form(Saffron);

        form.Composer.Apply(new ComposerState(block, []));

        (form.Composer.BlockSentence, form.Composer.OffersProviders, form.Composer.CanSubmit).ShouldBe((sentence, offersProviders, false));
    }
}

/// <summary>The thread header's chip and the delete prompt (feature 0004, sections 4.5, 9.3 and 9.4).</summary>
public sealed class ThreadPlaceTests
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private static async Task<ThreadViewModel> OpenAsync(Harness harness)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        thread.Activate();
        await harness.Ui.Until(() => thread.Title.Length > 0);
        return thread;
    }

    [Fact]
    public async Task The_header_chip_shows_the_branch_and_names_the_base()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadInWorktree)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        (thread.HeaderPath, thread.LocationChipText, thread.ShowsBranchIcon).ShouldBe(("~/Documents/saffron", "feat/provider-interface · worktree", true));
        thread.LocationChipName.ShouldBe("Worktree on branch feat/provider-interface from main");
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

        _ = thread.RequestDeleteAsync();
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        dialog.Title.ShouldBe("Delete this thread?");
        dialog.Body.ShouldBe([new DialogRun(thread.Title, DialogRunStyle.Strong), new DialogRun(" runs in its own worktree. Your project's folder isn't touched either way.")]);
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
        Task asked = thread.RequestDeleteAsync();
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Dialogs.Choose(1);
        await asked;

        harness.World.Threads.Removals.ShouldBe([(Fixtures.MainThread, WorkspaceRemoval.Keep)]);
    }

    [Fact]
    public async Task Delete_thread_and_worktree_removes_both()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.DeleteWorktreeThread)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        Task asked = thread.RequestDeleteAsync();
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Dialogs.Choose(2);
        await asked;

        harness.World.Threads.Removals.ShouldBe([(Fixtures.MainThread, WorkspaceRemoval.Remove)]);
    }

    [Fact]
    public async Task Escape_is_cancel_and_deletes_nothing()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.DeleteWorktreeThread)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        Task asked = thread.RequestDeleteAsync();
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Keyboard.Press(Escape).ShouldBeTrue();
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
        Task asked = thread.RequestDeleteAsync();
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        dialog.Body.ShouldBe([new DialogRun(thread.Title, DialogRunStyle.Strong), new DialogRun(". Its messages and the files Saffron kept for it go. This can't be undone.")]);
        dialog.Warnings.ShouldBeEmpty();
        dialog.Buttons.ShouldBe([new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Delete", DialogButtonKind.Danger)]);
        (dialog.FocusedButton, dialog.CancelButton, dialog.Width).ShouldBe((0, 0, DialogWidth.Standard));
        harness.Dialogs.Choose(1);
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

    [Fact]
    public void A_worktree_saffron_did_not_check_says_its_changes_are_unknown()
    {
        // Review F3 (X2c-I10): git was not run in the worktree.
        DeletionPrompt prompt = new(HasWorktree: true, "saffron/readme-1a2b3c", UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, "main", ChangesUnknown: true);

        PlaceSentences.DeleteWarnings(prompt).Select(Words).ShouldBe(["Saffron couldn't check this worktree for changes; removing it may lose some."]);
    }

    /// <summary>A warning's text, a literal in brackets.</summary>
    private static string Words(IReadOnlyList<DialogRun> runs) =>
        string.Concat(runs.Select(run => run.Style == DialogRunStyle.Mono ? $"[{run.Text}]" : run.Text));
}
