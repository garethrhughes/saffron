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
/// The Changes panel as a thread carries it (feature 0005, section 10.3): the Changes button, the primary modifier with D,
/// the window's one open flag (O-12), and what the button says when the last snapshot failed (AC-7).
/// </summary>
public sealed class ChangesInThreadTests
{
    private static readonly KeyChord ChangesChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "D");

    private static ThreadViewModel Shown(Harness harness, ThreadId? id = null, ChangesPanelState? panel = null)
    {
        ThreadViewModel thread = new(harness.Services, id ?? Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        return thread;
    }

    [Fact]
    public async Task The_panel_is_closed_at_start_and_nothing_is_asked_for_until_it_opens()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        harness.Ui.Post(() => thread.IsChangesOpen.ShouldBeFalse());
        harness.World.Changes.Observed.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_diff_button_opens_the_panel_which_lists_the_threads_changes_and_closes_it_again()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.IsLoaded && !thread.Changes.IsFileLoading);

        harness.Ui.Post(() => thread.IsChangesOpen.ShouldBeTrue());
        harness.Ui.Post(() => thread.Changes.Files.Count.ShouldBe(3));
        harness.World.Changes.Observed.ShouldBe([new ObserveChangesCall(Fixtures.MainThread, ChangesScope.ThisRound)]);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.IsChangesOpen.ShouldBeFalse());
        harness.Ui.Post(() => (thread.Changes.IsLoaded, thread.Changes.Files.Count).ShouldBe((false, 0)));
    }

    [Fact]
    public async Task The_primary_modifier_with_d_toggles_the_panel_while_a_thread_is_shown_and_not_after()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Keyboard.Listening(ChangesChord).ShouldBe(0);

        harness.Ui.Post(() => thread.Activate());
        harness.Ui.Run(() => harness.Keyboard.Press(ChangesChord)).ShouldBeTrue();
        await harness.Ui.Until(() => thread.Changes.IsLoaded);
        harness.Ui.Post(() => thread.IsChangesOpen.ShouldBeTrue());

        harness.Ui.Run(() => harness.Keyboard.Press(ChangesChord)).ShouldBeTrue();
        harness.Ui.Post(() => thread.IsChangesOpen.ShouldBeFalse());

        harness.Ui.Post(() => thread.Dispose());
        harness.Keyboard.Listening(ChangesChord).ShouldBe(0);
        harness.Ui.Run(() => harness.Keyboard.Press(ChangesChord)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_open_flag_is_the_windows_so_the_next_thread_opens_with_the_panel_as_it_was_left()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Activate());
        await harness.Ui.Until(() => workspace.OpenThread?.Id == Fixtures.MainThread);
        ThreadViewModel first = harness.Ui.Run(() => workspace.OpenThread!);
        harness.Ui.Post(() => first.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => first.Changes.IsLoaded);

        await harness.World.Workspace.SelectAsync(new ThreadSelected(Fixtures.EmbeddingThread), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.OpenThread?.Id == Fixtures.EmbeddingThread);
        ThreadViewModel second = harness.Ui.Run(() => workspace.OpenThread!);
        await harness.Ui.Until(() => second.Changes.IsLoaded);

        harness.Ui.Post(() => second.IsChangesOpen.ShouldBeTrue());
        harness.World.Changes.Observed[^1].ShouldBe(new ObserveChangesCall(Fixtures.EmbeddingThread, ChangesScope.ThisRound));

        // The thread that was left let go of its panel and of the chord.
        harness.Ui.Post(() => first.Changes.IsLoaded.ShouldBeFalse());
        harness.Keyboard.Listening(ChangesChord).ShouldBe(1);
    }

    [Fact]
    public async Task A_thread_that_is_no_longer_shown_does_not_follow_the_flag()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ChangesPanelState panel = new();
        ThreadViewModel gone = harness.Ui.Run(() => Shown(harness, panel: panel));
        harness.Ui.Post(() => gone.Dispose());
        using ThreadViewModel shown = Shown(harness, Fixtures.EmbeddingThread, panel);
        List<string?> heardByGone = [];
        harness.Ui.Post(() => gone.PropertyChanged += (_, args) => heardByGone.Add(args.PropertyName));

        harness.Ui.Post(() => panel.IsOpen = true);
        await harness.Ui.Until(() => shown.Changes.IsLoaded);

        // The thread that was left hears nothing of the flag, so it cannot ask for its list.
        heardByGone.ShouldBeEmpty();
        harness.World.Changes.Observed.ShouldContain(new ObserveChangesCall(Fixtures.EmbeddingThread, ChangesScope.ThisRound));
    }

    [Fact]
    public async Task A_failed_recording_is_said_in_the_panel_and_on_the_changes_button()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesNotRecorded)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.ChangesNotRecorded);

        // With the panel closed the button's name carries it (O-11).
        harness.Ui.Post(() => thread.IsChangesOpen.ShouldBeFalse());
        harness.Ui.Post(() => thread.ChangesButtonName.ShouldBe("Changes, some changes weren't recorded"));

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.IsLoaded);
        harness.Ui.Post(() => (thread.Changes.StatusText, thread.Changes.StatusIsDanger).ShouldBe(("Changes from the last turn couldn't be recorded.", true)));
    }

    [Fact]
    public async Task The_changes_buttons_name_follows_the_recording_as_it_fails_and_recovers()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);
        harness.Ui.Post(() => thread.ChangesButtonName.ShouldBe("Changes"));

        harness.World.Threads.Publish(Fixtures.MainThread, new ChangesRecordingChanged(NotRecorded: true));
        await harness.Ui.Until(() => thread.ChangesNotRecorded);
        harness.Ui.Post(() => thread.ChangesButtonName.ShouldBe("Changes, some changes weren't recorded"));

        harness.World.Threads.Publish(Fixtures.MainThread, new ChangesRecordingChanged(NotRecorded: false));
        await harness.Ui.Until(() => !thread.ChangesNotRecorded);
        harness.Ui.Post(() => thread.ChangesButtonName.ShouldBe("Changes"));
    }

    [Fact]
    public async Task A_scratchpad_thread_has_the_button_and_its_panel_says_why_it_is_empty()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesScratchpad)!);
        using ThreadViewModel thread = Shown(harness, Fixtures.OutlineThread);

        harness.Ui.Post(() => thread.ToggleChangesCommand.CanExecute(null).ShouldBeTrue());
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.IsLoaded);

        harness.Ui.Post(() => thread.Changes.EmptyText.ShouldBe("The Scratchpad has no repository, so changes aren't recorded here."));
    }

    [Fact]
    public async Task A_state_sentence_is_passed_on_for_the_screen_reader()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesNoChanges)!);
        using ThreadViewModel thread = Shown(harness);
        List<string> announced = [];
        harness.Ui.Post(() => thread.Announced += announced.Add);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.IsLoaded);

        announced.ShouldBe(["No changes in this round."]);
    }
}
