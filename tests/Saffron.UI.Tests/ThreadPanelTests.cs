using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-16: the right-hand panel has two views, Changes and Events, switched at its top; the header's Changes button, the
/// Events chord and the ⋯ menu's Events each open it on their view; the event log has a filter field and a count.
/// </summary>
public sealed class ThreadPanelTests
{
    private static readonly KeyChord EventsChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "E");

    private static ThreadViewModel Shown(Harness harness, ChangesPanelState? panel = null)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        return thread;
    }

    private static EventLogRow Row(long seq, string kind, params EventLogField[] fields) =>
        new(seq, new DateTimeOffset(2026, 12, 1, 14, 31, 2, TimeSpan.Zero), kind, null, fields);

    [Fact]
    public void The_events_button_opens_the_panel_on_the_events_view_and_closes_it_again()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);

        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsPanelOpen, thread.IsEventsOpen, thread.IsChangesOpen)).ShouldBe((true, true, false));
        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsPanelOpen, thread.IsEventsOpen)).ShouldBe((false, false));
    }

    [Fact]
    public void A_header_button_for_the_other_view_switches_the_open_panel_to_it_without_closing_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsPanelOpen, thread.IsEventsOpen, thread.IsChangesOpen)).ShouldBe((true, true, false));

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsPanelOpen, thread.IsEventsOpen, thread.IsChangesOpen)).ShouldBe((true, false, true));
    }

    [Fact]
    public void The_segmented_control_switches_the_view_and_never_closes_the_panel()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.ShowEventsViewCommand.Execute(null));
        harness.Ui.Post(() => thread.ShowEventsViewCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsPanelOpen, thread.IsEventsOpen)).ShouldBe((true, true));

        harness.Ui.Post(() => thread.ShowChangesViewCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsPanelOpen, thread.IsChangesOpen)).ShouldBe((true, true));
    }

    [Fact]
    public void Escape_inside_the_panel_over_the_thread_closes_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.LeavePanel());

        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();
    }

    [Fact]
    public void Closing_the_panel_the_changes_button_opened_sends_focus_back_to_the_changes_button()
    {
        // DQ-114: focus goes back to the control that opened the panel.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        List<PanelFocusReturn> returns = [];
        harness.Ui.Post(() => thread.PanelFocusReturns += returns.Add);
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.ClosePanelCommand.Execute(null));

        harness.Ui.Run(() => returns.ToList()).ShouldBe([PanelFocusReturn.ChangesButton]);
    }

    [Fact]
    public void Closing_the_panel_the_more_menus_events_opened_sends_focus_back_to_the_more_button()
    {
        // DQ-114: Events is in the ⋯ menu at every width, so the control that opened it is ⋯.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        List<PanelFocusReturn> returns = [];
        harness.Ui.Post(() => thread.PanelFocusReturns += returns.Add);
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));
        harness.Ui.Post(() => thread.MoreMenu[0].Command.Execute(null));

        harness.Ui.Post(() => thread.LeavePanel());

        harness.Ui.Run(() => returns.ToList()).ShouldBe([PanelFocusReturn.MoreButton]);
    }

    [Fact]
    public void Closing_the_panel_its_shortcut_opened_sends_focus_back_where_it_was()
    {
        // DQ-114: opened by its shortcut from somewhere else, focus goes back there.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ThreadViewModel thread = harness.Ui.Run(() => Shown(harness));
        List<PanelFocusReturn> returns = [];
        harness.Ui.Post(() => thread.PanelFocusReturns += returns.Add);
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Run(() => harness.Keyboard.Press(EventsChord)).ShouldBeTrue();

        harness.Ui.Post(() => thread.ClosePanelCommand.Execute(null));

        harness.Ui.Run(() => returns.ToList()).ShouldBe([PanelFocusReturn.WhereItWas]);
        harness.Ui.Post(() => thread.Dispose());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Focus_is_sent_back_while_the_panel_is_still_open_so_closing_it_moves_focus_once(bool byEscape)
    {
        // Stream B review, finding 5: the view moves focus out first; when the panel then closes, focus is no longer inside
        // it, so the view's close-from-inside path (the chord's) finds nothing to move.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        List<bool> openWhenSent = [];
        harness.Ui.Post(() => thread.PanelFocusReturns += _ => openWhenSent.Add(thread.IsPanelOpen));
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() =>
        {
            if (byEscape)
            {
                thread.LeavePanel();
            }
            else
            {
                thread.ClosePanelCommand.Execute(null);
            }
        });

        harness.Ui.Run(() => (openWhenSent.ToList(), thread.IsPanelOpen)).ShouldSatisfyAllConditions(
            result => result.Item1.ShouldBe([true]),
            result => result.Item2.ShouldBeFalse());
    }

    [Fact]
    public void Escape_inside_the_docked_panel_sends_no_focus_back_as_it_stays_open()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        List<PanelFocusReturn> returns = [];
        harness.Ui.Post(() => thread.PanelFocusReturns += returns.Add);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.LeavePanel());

        harness.Ui.Run(() => (returns.Count, thread.IsChangesOpen)).ShouldBe((0, true));
    }

    [Fact]
    public void Escape_inside_the_docked_panel_leaves_it_open()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));

        harness.Ui.Post(() => thread.LeavePanel());

        harness.Ui.Run(() => thread.IsEventsOpen).ShouldBeTrue();
    }

    [Fact]
    public void The_panels_close_button_closes_it_from_either_view()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));

        harness.Ui.Post(() => thread.ClosePanelCommand.Execute(null));

        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();
    }

    [Fact]
    public async Task The_changes_view_asks_for_nothing_while_the_events_view_is_shown()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));

        harness.World.Changes.Observed.ShouldBeEmpty();
        harness.Ui.Run(() => thread.Changes.IsLoaded).ShouldBeFalse();
    }

    [Fact]
    public async Task Opening_the_events_view_follows_the_threads_event_log()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = Shown(harness);

        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));

        await harness.Ui.Until(() => thread.EventLog.Rows.Count > 0);
    }

    [Fact]
    public void The_primary_modifier_with_shift_where_ctrl_and_e_toggles_the_events_view_while_the_thread_is_shown()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ThreadViewModel thread = harness.Ui.Run(() => Shown(harness));

        harness.Ui.Run(() => harness.Keyboard.Press(EventsChord)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsEventsOpen).ShouldBeTrue();
        harness.Ui.Run(() => harness.Keyboard.Press(EventsChord)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();

        harness.Ui.Post(() => thread.Dispose());
        harness.Keyboard.Listening(EventsChord).ShouldBe(0);
    }

    [Fact]
    public void The_view_is_the_windows_so_the_next_thread_opens_on_the_view_left_open()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ChangesPanelState panel = new();
        using (ThreadViewModel first = Shown(harness, panel))
        {
            harness.Ui.Post(() => first.ToggleEventsCommand.Execute(null));
        }

        using ThreadViewModel next = Shown(harness, panel);

        harness.Ui.Run(() => next.IsEventsOpen).ShouldBeTrue();
    }

    [Fact]
    public void The_filter_keeps_the_rows_whose_kind_holds_the_text_and_clearing_it_brings_all_back()
    {
        using Harness harness = new();
        using EventLogViewModel log = new(harness.World.Threads, harness.Ui, Fixtures.MainThread);
        harness.Ui.Post(() => log.Apply(new EventLogBatch(true, [Row(41, "message"), Row(42, "state_changed"), Row(43, "message")], HasOlder: false)));

        harness.Ui.Post(() => log.FilterText = "STATE");
        harness.Ui.Run(() => log.Rows.Rows.Select(row => row.Seq).ToList()).ShouldBe([42L]);

        harness.Ui.Post(() => log.Apply(new EventLogBatch(false, [Row(44, "state_changed"), Row(45, "retry")], HasOlder: false)));
        harness.Ui.Run(() => log.Rows.Rows.Select(row => row.Seq).ToList()).ShouldBe([42L, 44L]);

        harness.Ui.Post(() => log.FilterText = string.Empty);
        harness.Ui.Run(() => log.Rows.Rows.Select(row => row.Seq).ToList()).ShouldBe([41L, 42L, 43L, 44L, 45L]);
    }

    [Fact]
    public void The_count_is_of_every_event_whatever_the_filter_shows()
    {
        using Harness harness = new();
        using EventLogViewModel log = new(harness.World.Threads, harness.Ui, Fixtures.MainThread);
        harness.Ui.Post(() => log.Apply(new EventLogBatch(true, [Row(1, "message")], HasOlder: false)));
        harness.Ui.Run(() => log.CountText).ShouldBe("1 event");

        harness.Ui.Post(() => log.Apply(new EventLogBatch(false, [Row(2, "message"), Row(3, "retry")], HasOlder: false)));
        harness.Ui.Post(() => log.FilterText = "retry");

        harness.Ui.Run(() => log.CountText).ShouldBe("3 events");
    }

    [Fact]
    public async Task A_page_of_older_events_cancelled_as_saffron_closes_is_not_an_error()
    {
        using Harness harness = new();
        using EventLogViewModel log = new(harness.World.Threads, harness.Ui, Fixtures.MainThread);
        harness.Ui.Post(() => log.Apply(new EventLogBatch(true, [Row(255, "message")], HasOlder: true)));
        harness.World.Threads.IsClosing = true;

        await harness.Ui.RunAsync(() => log.LoadOlderAsync());

        harness.Ui.Run(() => (log.Rows.Count, log.HasOlder)).ShouldBe((1, true));
    }

    [Fact]
    public void With_older_events_not_read_yet_the_count_is_the_newest_events_number()
    {
        using Harness harness = new();
        using EventLogViewModel log = new(harness.World.Threads, harness.Ui, Fixtures.MainThread);

        harness.Ui.Post(() => log.Apply(new EventLogBatch(true, [Row(255, "message"), Row(256, "retry")], HasOlder: true)));

        harness.Ui.Run(() => log.CountText).ShouldBe("256 events");
    }

    [Fact]
    public void A_row_shows_seq_and_time_in_mono_and_the_fields_joined_by_a_dot()
    {
        EventLogRowViewModel row = new(Row(44, "state_changed", new EventLogField("from", "working"), new EventLogField("to", "stopped")));

        (row.SeqText, row.TimeText, row.Kind, row.FieldsText).ShouldBe(("44", "14:31:02", "state_changed", "from working · to stopped"));
    }
}

/// <summary>DQ-23, DQ-89: the thread header's ⋯ button and its menu, which holds Events and Delete thread….</summary>
public sealed class ThreadMoreMenuTests
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    [Fact]
    public void The_more_button_opens_a_menu_holding_events_and_delete_thread_and_escape_closes_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);

        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Run(() => thread.IsMoreMenuOpen).ShouldBeTrue();
        harness.Ui.Run(() => thread.MoreMenu.Select(item => (item.Text, item.IsDanger)).ToList()).ShouldBe([("Events", false), ("Delete thread…", true)]);
        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsMoreMenuOpen).ShouldBeFalse();
        harness.Keyboard.Listening(Escape).ShouldBe(0);
    }

    [Fact]
    public async Task Delete_thread_in_the_menu_closes_it_and_always_asks()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Post(() => thread.MoreMenu[^1].Command.Execute(null));

        harness.Ui.Run(() => thread.IsMoreMenuOpen).ShouldBeFalse();
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Ui.Run(() => harness.Dialogs.Current!.Title).ShouldBe("Delete this thread?");
        harness.World.Threads.Deletes.ShouldBeEmpty();
    }
}

/// <summary>DQ-23: a side-panel thread row deletes its thread from its context menu or the Delete key, after asking.</summary>
public sealed class SidePanelDeleteTests
{
    [Fact]
    public async Task A_thread_rows_delete_asks_about_that_thread_and_deletes_it_on_delete()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        using Saffron.UI.Workspace.WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new Saffron.Contracts.Workspace.WorkspaceDeltaBatch([new Saffron.Contracts.Workspace.WorkspaceReset(harness.World.Workspace.Snapshot)])));
        Saffron.UI.Workspace.SidePanelEntry row = harness.Ui.Run(() => workspace.Entries.First(entry => entry.Thread is not null && entry.Thread != Fixtures.MainThread));

        Task asked = row.DeleteCommand.ShouldBeAssignableTo<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>()!.ExecuteAsync(null);
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Dialogs.Current!.Body[0].ShouldBe(new Saffron.UI.Controls.DialogRun(row.Text, Saffron.UI.Controls.DialogRunStyle.Strong));
        harness.World.Threads.Deletes.ShouldBeEmpty();
        harness.Ui.Post(() => harness.Dialogs.Choose(1));
        await asked;

        harness.World.Threads.Deletes.ShouldBe([row.Thread!.Value]);
    }

    [Fact]
    public void Rows_that_are_not_a_started_thread_have_nothing_to_delete()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        using Saffron.UI.Workspace.WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new Saffron.Contracts.Workspace.WorkspaceDeltaBatch([new Saffron.Contracts.Workspace.WorkspaceReset(harness.World.Workspace.Snapshot)])));

        harness.Ui.Run(() => workspace.Entries.Where(entry => entry.Thread is null).ToList()).ShouldAllBe(entry => entry.DeleteCommand == null);
    }
}
