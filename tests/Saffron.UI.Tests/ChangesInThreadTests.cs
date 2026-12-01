using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Changes;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The Changes panel as a thread carries it (feature 0005, section 10.3): the Diff button, the primary modifier with D,
/// the window's one open flag (O-12), and what the button says when the last snapshot failed (AC-7).
/// </summary>
public sealed class ChangesInThreadTests
{
    private static readonly KeyChord DiffChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "D");

    private static ThreadViewModel Shown(Harness harness, ThreadId? id = null, ChangesPanelState? panel = null)
    {
        ThreadViewModel thread = new(harness.Services, id ?? Fixtures.MainThread, panel);
        thread.Activate();
        return thread;
    }

    [Fact]
    public async Task The_panel_is_closed_at_start_and_nothing_is_asked_for_until_it_opens()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        thread.IsChangesOpen.ShouldBeFalse();
        harness.World.Changes.Observed.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_diff_button_opens_the_panel_which_lists_the_threads_changes_and_closes_it_again()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);

        thread.ToggleChangesCommand.Execute(null);
        await harness.Ui.Until(() => thread.Changes.IsLoaded && !thread.Changes.IsFileLoading);

        thread.IsChangesOpen.ShouldBeTrue();
        thread.Changes.Files.Count.ShouldBe(3);
        harness.World.Changes.Observed.ShouldBe([new ObserveChangesCall(Fixtures.MainThread, ChangesScope.ThisRound)]);

        thread.ToggleChangesCommand.Execute(null);

        thread.IsChangesOpen.ShouldBeFalse();
        (thread.Changes.IsLoaded, thread.Changes.Files.Count).ShouldBe((false, 0));
    }

    [Fact]
    public async Task The_primary_modifier_with_d_toggles_the_panel_while_a_thread_is_shown_and_not_after()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Keyboard.Listening(DiffChord).ShouldBe(0);

        thread.Activate();
        harness.Keyboard.Press(DiffChord).ShouldBeTrue();
        await harness.Ui.Until(() => thread.Changes.IsLoaded);
        thread.IsChangesOpen.ShouldBeTrue();

        harness.Keyboard.Press(DiffChord).ShouldBeTrue();
        thread.IsChangesOpen.ShouldBeFalse();

        thread.Dispose();
        harness.Keyboard.Listening(DiffChord).ShouldBe(0);
        harness.Keyboard.Press(DiffChord).ShouldBeFalse();
    }

    [Fact]
    public void The_buttons_key_cap_is_written_as_the_platform_writes_the_chord()
    {
        using Harness harness = new();
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);

        thread.DiffKeyCap.ShouldBe(harness.Keyboard.Describe(DiffChord));
        thread.DiffKeyCap.ShouldBe("Primary, ShiftWhereCtrl D");
    }

    [Fact]
    public async Task The_open_flag_is_the_windows_so_the_next_thread_opens_with_the_panel_as_it_was_left()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        workspace.Activate();
        await harness.Ui.Until(() => workspace.OpenThread?.Id == Fixtures.MainThread);
        ThreadViewModel first = workspace.OpenThread!;
        first.ToggleChangesCommand.Execute(null);
        await harness.Ui.Until(() => first.Changes.IsLoaded);

        await harness.World.Workspace.SelectAsync(new ThreadSelected(Fixtures.EmbeddingThread), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.OpenThread?.Id == Fixtures.EmbeddingThread);
        ThreadViewModel second = workspace.OpenThread!;
        await harness.Ui.Until(() => second.Changes.IsLoaded);

        second.IsChangesOpen.ShouldBeTrue();
        harness.World.Changes.Observed[^1].ShouldBe(new ObserveChangesCall(Fixtures.EmbeddingThread, ChangesScope.ThisRound));

        // The thread that was left let go of its panel and of the chord.
        first.Changes.IsLoaded.ShouldBeFalse();
        harness.Keyboard.Listening(DiffChord).ShouldBe(1);
    }

    [Fact]
    public async Task A_thread_that_is_no_longer_shown_does_not_follow_the_flag()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ChangesPanelState panel = new();
        ThreadViewModel gone = Shown(harness, panel: panel);
        gone.Dispose();
        using ThreadViewModel shown = Shown(harness, Fixtures.EmbeddingThread, panel);
        List<string?> heardByGone = [];
        gone.PropertyChanged += (_, args) => heardByGone.Add(args.PropertyName);

        panel.IsOpen = true;
        await harness.Ui.Until(() => shown.Changes.IsLoaded);

        // The thread that was left hears nothing of the flag, so it cannot ask for its list.
        heardByGone.ShouldBeEmpty();
        harness.World.Changes.Observed.ShouldContain(new ObserveChangesCall(Fixtures.EmbeddingThread, ChangesScope.ThisRound));
    }

    [Fact]
    public async Task A_failed_recording_is_said_in_the_panel_and_on_the_diff_button()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesNotRecorded)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.ChangesNotRecorded);

        // With the panel closed the button's name carries it (O-11).
        thread.IsChangesOpen.ShouldBeFalse();
        thread.DiffButtonName.ShouldBe("Diff, changes could not be recorded");

        thread.ToggleChangesCommand.Execute(null);
        await harness.Ui.Until(() => thread.Changes.IsLoaded);
        (thread.Changes.StatusText, thread.Changes.StatusIsDanger).ShouldBe(("Changes from the last turn could not be recorded.", true));
    }

    [Fact]
    public async Task The_diff_buttons_name_follows_the_recording_as_it_fails_and_recovers()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);
        thread.DiffButtonName.ShouldBe("Diff");

        harness.World.Threads.Publish(Fixtures.MainThread, new ChangesRecordingChanged(NotRecorded: true));
        await harness.Ui.Until(() => thread.ChangesNotRecorded);
        thread.DiffButtonName.ShouldBe("Diff, changes could not be recorded");

        harness.World.Threads.Publish(Fixtures.MainThread, new ChangesRecordingChanged(NotRecorded: false));
        await harness.Ui.Until(() => !thread.ChangesNotRecorded);
        thread.DiffButtonName.ShouldBe("Diff");
    }

    [Fact]
    public async Task A_scratchpad_thread_has_the_button_and_its_panel_says_why_it_is_empty()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesScratchpad)!);
        using ThreadViewModel thread = Shown(harness, Fixtures.OutlineThread);

        thread.ToggleChangesCommand.CanExecute(null).ShouldBeTrue();
        thread.ToggleChangesCommand.Execute(null);
        await harness.Ui.Until(() => thread.Changes.IsLoaded);

        thread.Changes.EmptyText.ShouldBe("The Scratchpad has no repository, so Saffron keeps no record of changes here.");
    }

    [Fact]
    public async Task A_state_sentence_is_passed_on_for_the_screen_reader()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesNoChanges)!);
        using ThreadViewModel thread = Shown(harness);
        List<string> announced = [];
        thread.Announced += announced.Add;

        thread.ToggleChangesCommand.Execute(null);
        await harness.Ui.Until(() => thread.Changes.IsLoaded);

        announced.ShouldBe(["No changes in this round."]);
    }
}
