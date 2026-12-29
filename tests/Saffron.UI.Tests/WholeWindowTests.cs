using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0050, AC-6, AC-6a and AC-6b (DQ-541): the changes fill the window beside the rail, come back as they were, and a request that waits is a bar there.</summary>
public sealed class WholeWindowTests
{
    private static readonly KeyChord Whole = new(KeyModifiers.Primary | KeyModifiers.Shift, "F");
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ApprovalCard Card(long requestSeq = 5, string input = "npm install --save-dev msw") =>
        new(requestSeq, CallSeq: 4, "run", ToolKind.Command, input, null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);

    private static async Task<(Harness Harness, ThreadViewModel Thread, List<string> Told)> ShownAsync(ChangesPanelState? panel = null)
    {
        Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0);
        List<string> told = [];
        harness.Ui.Post(() => thread.Announced += told.Add);
        return (harness, thread, told);
    }

    [Fact]
    public async Task The_button_fills_the_window_and_the_same_again_brings_it_back_with_its_file()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.HasFiles);
        harness.Ui.Post(() => thread.Changes.MoveSelection(FileMove.Down));
        object? file = harness.Ui.Run(() => thread.Changes.Files.Rows.Single(row => row.IsSelected));

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.ShowsHeader, thread.ShowsThread, thread.WholeWindowName)).ShouldBe((true, true, false, false, "Back to the thread"));
        harness.Ui.Run(() => thread.Changes.Files.Rows.Single(row => row.IsSelected)).ShouldBe(file);

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.ShowsHeader, thread.ShowsThread, thread.WholeWindowName)).ShouldBe((false, true, true, true, "Whole window"));
        harness.Ui.Run(() => thread.Changes.Files.Rows.Single(row => row.IsSelected)).ShouldBe(file);
    }

    [Fact]
    public async Task Its_key_opens_it_from_a_closed_panel_and_held_is_one_press()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;

        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeTrue();

        harness.Keyboard.IsRepeat = true;
        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeTrue();

        harness.Keyboard.IsRepeat = false;
        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsChangesOpen)).ShouldBe((false, true));

        harness.Ui.Post(() => thread.Dispose());
        (harness.Keyboard.Listening(Whole), harness.Keyboard.Listening(Escape)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task Escape_brings_it_back_and_is_nobodys_afterwards()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        int before = harness.Keyboard.Listening(Escape);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsChangesOpen)).ShouldBe((false, true));
        harness.Keyboard.Listening(Escape).ShouldBe(before);
    }

    [Fact]
    public async Task Escape_goes_to_a_menu_first()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsMoreMenuOpen, thread.IsWholeWindow)).ShouldBe((false, true));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeFalse();
    }

    [Fact]
    public async Task Another_view_of_the_panel_a_closed_panel_and_another_thread_end_it()
    {
        ChangesPanelState panel = new();
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync(panel);
        using Harness open = harness;
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));
        harness.Ui.Run(() => (panel.IsWhole, thread.IsEventsOpen, thread.ShowsThread)).ShouldBe((false, true, true));

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        harness.Ui.Run(() => (panel.IsWhole, thread.IsPanelOpen, thread.ShowsThread)).ShouldBe((false, false, true));

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.Dispose());
        (panel.IsWhole, panel.IsOpen).ShouldBe((false, true));
    }

    [Fact]
    public async Task A_request_does_not_close_it_not_even_in_a_narrow_window_and_the_bar_follows_the_requests()
    {
        // AC-6b: over the thread, the panel would have closed.
        (Harness harness, ThreadViewModel thread, List<string> told) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsPanelClose, thread.WaitingRequest?.Line)).ShouldBe((true, false, "npm install --save-dev msw"));

        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(5) with { MoreWaiting = 1 }))));
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(7, "rm -rf dist")))));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.WaitingRequest?.Line)).ShouldBe((true, "rm -rf dist"));

        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(null))));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.HasWaitingRequest)).ShouldBe((true, false));

        // The title and the line, once for each request, and nothing else.
        harness.Ui.Run(() => told.ToList()).ShouldBe(["The agent wants to run a command: npm install --save-dev msw", "The agent wants to run a command: rm -rf dist"]);
    }

    [Fact]
    public async Task A_request_that_waited_already_is_said_as_the_window_is_filled_and_once()
    {
        (Harness harness, ThreadViewModel thread, List<string> told) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        harness.Ui.Post(told.Clear);

        for (int press = 0; press < 3; press++)
        {
            harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        }

        harness.Ui.Run(() => told.ToList()).ShouldBe(["The agent wants to run a command: npm install --save-dev msw"]);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Show_it_goes_to_the_thread_asks_for_the_card_and_answers_nothing(bool overlays, bool panelStays)
    {
        (Harness harness, ThreadViewModel thread, List<string> told) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.PanelOverlays = overlays);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        List<bool> asked = [];
        harness.Ui.Post(() => thread.Terminal.WaitingAsked += asked.Add);

        harness.Ui.Post(() => thread.ShowRequest(byKey: true));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsThread, thread.IsPanelOpen, thread.HasWaitingRequest)).ShouldBe((false, true, panelStays, true));
        harness.Ui.Run(() => asked.ToList()).ShouldBe([true]);
        harness.World.Threads.Answers.ShouldBeEmpty();
        harness.Ui.Run(() => told.Any(said => said.Contains("closed", StringComparison.Ordinal))).ShouldBeFalse();
    }

    [Fact]
    public async Task What_was_pressed_in_the_whole_window_is_no_press_on_the_card()
    {
        // The card was drawn, and its guard over, before the window was filled.
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        ApprovalCardRow card = harness.Ui.Run(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Single());
        harness.Ui.Post(card.Arm);
        harness.Time.Advance(CardPointerGuard.Length);
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ShowRequest());
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();

        harness.Time.Advance(CardPointerGuard.Length);
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();
    }

    [Fact]
    public async Task Stages_takes_its_place_and_the_key_takes_it_back()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WorkflowStrip)!);
        ChangesPanelState panel = new();
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Strip.IsShown);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsStrip)).ShouldBe((true, false));

        harness.Ui.Post(() => thread.OpenStages(null));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsStagesOpen, panel.IsWhole, thread.ShowsStrip)).ShouldBe((false, true, false, true));

        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsStagesOpen)).ShouldBe((true, false));
    }

    private static readonly KeyChord TerminalKey = ThreadViewModel.TerminalChord;

    private static Task<int> Ask(Harness harness) =>
        harness.Services.Dialogs.ShowAsync(new DialogRequest("Delete?", [], [], [new("Cancel", DialogButtonKind.Ghost), new("Delete", DialogButtonKind.Danger)], 0, 0));

    [Fact]
    public async Task While_a_dialog_is_open_its_key_does_nothing()
    {
        // Review of feature 0050, Major 2.
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        Task<int> asked = harness.Ui.Run(() => Ask(harness));

        harness.Ui.Run(() => harness.Keyboard.Press(Whole));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsChangesOpen)).ShouldBe((false, false));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        (await asked.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken)).ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Escape_is_the_dialogs_before_the_whole_windows_whichever_came_first(bool dialogFirst)
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        Task<int> asked = null!;
        if (dialogFirst)
        {
            asked = harness.Ui.Run(() => Ask(harness));
        }

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        if (!dialogFirst)
        {
            asked = harness.Ui.Run(() => Ask(harness));
        }

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        (await asked.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken)).ShouldBe(0);
        harness.Ui.Run(() => (harness.Dialogs.Current, thread.IsWholeWindow)).ShouldBe((null, true));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeFalse();
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("permissions")]
    public async Task Its_key_closes_a_menu_that_is_open_and_escape_then_is_the_whole_windows(string which)
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        Open(harness, thread, which);

        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsMoreMenuOpen, thread.Composer.IsAllowanceListOpen)).ShouldBe((true, false, false));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeFalse();
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("permissions")]
    public async Task Escape_closes_a_menu_that_opened_over_the_whole_window_first(string which)
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        Open(harness, thread, which);

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsMoreMenuOpen, thread.Composer.IsAllowanceListOpen)).ShouldBe((true, false, false));
    }

    private static void Open(Harness harness, ThreadViewModel thread, string which)
    {
        if (which == "menu")
        {
            harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));
            harness.Ui.Run(() => thread.IsMoreMenuOpen).ShouldBeTrue();
            return;
        }

        harness.Ui.Post(() => thread.Apply(Batch(new ComposerChanged(new ComposerState(SendBlock.None, []) { Allowances = [ThreadAllowance.Reading] }))));
        harness.Ui.Post(() => thread.Composer.ToggleAllowanceListCommand.Execute(null));
        harness.Ui.Run(() => thread.Composer.IsAllowanceListOpen).ShouldBeTrue();
    }

    [Fact]
    public async Task With_another_destination_shown_neither_of_its_keys_nor_the_terminals_does_anything()
    {
        // Review of feature 0050, 5: Escape on Settings closed the whole window behind it.
        using Harness harness = new(Fixtures.Create(Fixtures.ShellPage)!);
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(harness.World.Workspace.Snapshot)])));
        await harness.Ui.Until(() => workspace.OpenThread is { Title.Length: > 0 } open && open.Terminal.Shells.HasArrived);
        ThreadViewModel thread = harness.Ui.Run(() => workspace.OpenThread!);
        List<TerminalFocus> moves = [];
        harness.Ui.Post(() => thread.Terminal.FocusMoves += moves.Add);
        harness.Ui.Post(() => thread.Terminal.Close());
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Post(() => workspace.SetShown(false));
        foreach (KeyChord key in new[] { Escape, Whole, TerminalKey, ShellKey })
        {
            harness.Ui.Run(() => harness.Keyboard.Press(key)).ShouldBeFalse(key.ToString());
        }

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.Terminal.IsOpen, moves.Count, thread.Terminal.Shells.MayHaveKeys)).ShouldBe((true, false, 0, false));

        harness.Ui.Post(() => workspace.SetShown(true));
        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeFalse();
    }

    private static readonly KeyChord ShellKey = ThreadViewModel.ShellChord;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_terminals_key_goes_back_to_the_thread_with_the_drawer_open(bool wasOpen)
    {
        // Review of feature 0050, 4: the drawer opened unseen, or closed.
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        if (wasOpen)
        {
            harness.Ui.Post(thread.Terminal.Open);
        }

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => harness.Keyboard.Press(TerminalKey)).ShouldBeTrue();

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.Terminal.IsOpen, thread.ShowsTerminal)).ShouldBe((false, true, true));
    }

    [Fact]
    public async Task The_shells_key_goes_back_to_the_thread_before_the_keyboard_goes_to_a_shell()
    {
        // What is typed never reaches a shell that isn't shown.
        using Harness harness = new(Fixtures.Create(Fixtures.ShellPage)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Terminal.Shells.HasArrived);
        List<(TerminalFocus To, bool IsShown)> moves = [];
        harness.Ui.Post(() => thread.Terminal.FocusMoves += to => moves.Add((to, thread.ShowsTerminal && !thread.IsWholeWindow)));
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => thread.Terminal.Shells.MayHaveKeys).ShouldBeFalse();

        harness.Ui.Run(() => harness.Keyboard.Press(ShellKey)).ShouldBeTrue();

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsTerminal, thread.Terminal.Shells.MayHaveKeys)).ShouldBe((false, true, true));
        moves.ShouldNotBeEmpty();
        moves.ShouldAllBe(static move => move.IsShown);
    }

    [Fact]
    public async Task With_a_dialog_open_the_terminals_keys_do_nothing_under_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ShellPage)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Terminal.Shells.HasArrived);
        harness.Ui.Post(() => thread.Terminal.Close());
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        List<TerminalFocus> moves = [];
        harness.Ui.Post(() => thread.Terminal.FocusMoves += moves.Add);
        _ = harness.Ui.Run(() => Ask(harness));

        harness.Ui.Run(() => harness.Keyboard.Press(TerminalKey));
        harness.Ui.Run(() => harness.Keyboard.Press(ShellKey));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.Terminal.IsOpen, moves.Count)).ShouldBe((true, false, 0));
    }

    /// <summary>A Done thread that offers its commit, with the Commit panel open or closed, then in the whole window.</summary>
    private static async Task<(Harness Harness, ThreadViewModel Thread)> CommitShownAsync(bool panelOpen)
    {
        Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Commit.HasArrived && thread.Commit.IsOffered);
        if (panelOpen)
        {
            harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
            harness.Ui.Run(() => thread.ShowsCommit).ShouldBeTrue();
        }

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.OffersCommitInWhole)).ShouldBe((true, true, true));
        return (harness, thread);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Commit_in_the_whole_window_lands_on_the_commit_panel(bool panelOpen)
    {
        (Harness harness, ThreadViewModel thread) = await CommitShownAsync(panelOpen);
        using Harness open = harness;
        using ThreadViewModel shown = thread;

        harness.Ui.Post(() => thread.CommitFromWholeCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsPanelOpen, thread.ShowsCommit)).ShouldBe((false, true, true));
    }

    /// <summary>What it lay over is there again: the Commit panel, or the diff when that was shown.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Going_back_brings_the_commit_panel_that_it_covered(bool overCommit)
    {
        (Harness harness, ThreadViewModel thread) = await CommitShownAsync(panelOpen: overCommit);
        using Harness open = harness;
        using ThreadViewModel shown = thread;

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsCommit, thread.ShowsChangesList)).ShouldBe((false, overCommit, !overCommit));
    }

    /// <summary>The round ends while the user reads the whole window: the diff stays, and its header has Commit.</summary>
    [Fact]
    public async Task A_commit_that_is_offered_meanwhile_leaves_the_diff_there()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.State == ThreadState.Working);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => thread.OffersCommitInWhole).ShouldBeFalse();

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await harness.Ui.Until(() => thread.OffersCommitInWhole);

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.ShowsCommit)).ShouldBe((true, true, false));
    }

    /// <summary>AC-11: the strip's report is opened to be read, so it starts as it reads best.</summary>
    [Fact]
    public void The_strips_report_is_opened_to_read()
    {
        List<(string Path, FileViewReason Reason)> opened = [];
        WorkflowStripViewModel strip = new(_ => { }, () => { }, (path, reason) => opened.Add((path, reason)));
        strip.Apply(StagesView.None with { IsWorkflow = true, ReportPath = "/reports/r.md" });

        strip.OpenReportCommand.Execute(null);

        opened.ShouldBe([("/reports/r.md", FileViewReason.ToRead)]);
    }

    /// <summary>
    /// Feature 0049, AC-15, with AC-6: the thread's end reads its commit, and the panel opens on it. In the whole window the user reads a diff: that stays, at its file, and
    /// Commit is in its header.
    /// </summary>
    [Fact]
    public async Task The_end_of_a_thread_leaves_the_file_that_is_read_in_the_whole_window()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.State == ThreadState.Working);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.HasFiles);
        harness.Ui.Post(() => thread.Changes.Select(thread.Changes.Files[1]));
        object file = harness.Ui.Run(() => thread.Changes.Selected!);

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await harness.Ui.Until(() => thread.State == ThreadState.Done);
        await harness.Ui.Run(() => thread.CommitRead).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.ShowsCommit, thread.OffersCommitInWhole)).ShouldBe((true, true, false, true));
        harness.Ui.Run(() => thread.Changes.Selected).ShouldBeSameAs(file);

        // No word is drafted for a panel that isn't shown; Commit there goes to it.
        harness.Ui.Run(() => thread.Commit.IsDrafting).ShouldBeFalse();
        harness.Ui.Post(() => thread.CommitFromWholeCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsCommit)).ShouldBe((false, true));
    }

    /// <summary>Feature 0049, AC-6: the changes in the whole window are the thread's own, so a press there takes its reminder down as one beside the thread does.</summary>
    [Fact]
    public async Task A_press_in_the_whole_window_is_told_as_the_threads()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(harness.World.Workspace.Snapshot)])));
        await harness.Ui.Until(() => workspace.OpenThread is { Title.Length: > 0 });
        harness.Ui.Post(() => workspace.OpenThread!.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => workspace.OpenThread!.IsWholeWindow).ShouldBeTrue();
        harness.Ui.Post(() => harness.Presence.Told.Clear());

        harness.Ui.Post(() => workspace.UserActed());

        harness.Ui.Run(() => harness.Presence.Told.ToList()).ShouldBe([null, Fixtures.MainThread]);
    }
}
