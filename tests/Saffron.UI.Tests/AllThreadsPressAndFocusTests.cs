using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;
using ThreadRowView = Saffron.UI.Workspace.AllThreadsRowTemplate.ThreadRowView;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0037, AC-12: All threads' whole view on its view model. What a press does when rows move under the pointer, where the
/// keyboard's focus goes when they do, and the names and selection of the header's filters. Which button has the focus is one
/// for the process, so these run in the collection that runs alone.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class AllThreadsPressAndFocusTests : IDisposable
{
    private static readonly ThreadId Second = new("second-failed");

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.WsAll)!);
    private readonly AllThreadsViewModel _all;
    private readonly AllThreadsView _view;
    private readonly VirtualList _list;

    public AllThreadsPressAndFocusTests()
    {
        PopoverHeightTests.Prepare();
        ManualDispatch.Begin();
        _all = new AllThreadsViewModel(_harness.World.Workspace, _harness.Services, _ => Task.CompletedTask, new RelayCommand(() => { }));
        _view = new AllThreadsView { BindingContext = _all };
        _list = (VirtualList)_view.FindByName("Threads");
    }

    public void Dispose()
    {
        ContentButton.KeyboardFocused?.SetKeyboardFocus(false);
        _all.Dispose();
        _harness.Dispose();
    }

    private async Task ShowAsync()
    {
        _harness.Ui.Post(() =>
        {
            _all.Activate();
            ((IView)_list).Arrange(new Rect(0, 0, 1136, 700));
        });
        await _harness.Ui.Until(() => _all.HasCap);
        AllThreadsRow failed = _harness.World.Workspace.AllThreads.Single(row => row.Id == Fixtures.StorageMeterThread);
        Apply(new AllThreadsRowChanged(failed with { Id = Second, Title = "Second", LatestActivity = DateTimeOffset.MinValue }));
    }

    private void Apply(params AllThreadsDelta[] deltas) => _harness.Ui.Post(() => _all.Apply(new AllThreadsDeltaBatch(deltas)));

    private ThreadRowView RowOf(ThreadId id) => _harness.Ui.Run(() =>
        (ThreadRowView)_list.RealisedViewAt(_all.Rows.LastIndexOf(line => line is AllThreadsThread thread && thread.Id == id))!);

    private void Work(ThreadId id) => Apply(new AllThreadsRowChanged(RowOf(id).Thread!.Row! with { State = ThreadState.Working, Failure = null, LatestActivity = DateTimeOffset.MaxValue }));

    [Fact]
    public async Task The_second_click_of_a_double_click_does_not_retry_the_thread_that_moved_into_place()
    {
        await ShowAsync();
        int place = _harness.Ui.Run(() => _all.Rows.LastIndexOf(line => line is AllThreadsThread { Id: var id } && id == Fixtures.StorageMeterThread));
        _harness.Time.Advance(CardPointerGuard.Length);

        Work(Fixtures.StorageMeterThread);
        ThreadRowView now = _harness.Ui.Run(() => (ThreadRowView)_list.RealisedViewAt(place)!);
        now.Thread!.Id.ShouldBe(Second);
        now.Thread.ActionText.ShouldBe("Retry");
        _harness.Ui.Post(now.ActionButton.Activate);
        now.Thread.ActCommand.IsRunning.ShouldBeFalse();
        (now.Thread.ActCommand.ExecutionTask is null).ShouldBeTrue();

        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.TakesPress(now.ActionButton.AcceptsPointerPress!).ShouldBe((true, false));
        _harness.Ui.Post(now.ActionButton.Activate);
        await now.Thread.ActCommand.ExecutionTask!;
        _harness.World.Threads.Retries.Select(retry => retry.Item1).ShouldBe([Second]);
    }

    [Fact]
    public async Task The_keyboard_and_a_press_that_only_opens_are_not_held_back()
    {
        await ShowAsync();
        ThreadRowView failed = RowOf(Second);
        ThreadRowView done = RowOf(Fixtures.PrintOrderThread);

        _harness.Ui.Post(failed.ActionButton.ActivateFromKeyboard);
        _harness.Ui.Post(done.ActionButton.Activate);

        (done.Thread!.ActCommand.ExecutionTask is null).ShouldBeFalse();
        await failed.Thread!.ActCommand.ExecutionTask!;
        _harness.World.Threads.Retries.Select(retry => retry.Item1).ShouldBe([Second]);
    }

    [Fact]
    public async Task A_button_that_becomes_retry_where_it_stands_takes_no_press_at_first()
    {
        await ShowAsync();
        _harness.Time.Advance(CardPointerGuard.Length);
        AllThreadsThread waiting = RowOf(Fixtures.MainThread).Thread!;
        waiting.ActionText.ShouldBe("Review");

        waiting.Show(waiting.Row! with { State = ThreadState.Failed, CanRetry = true }, "saffron", _harness.Services.Providers.Words);

        waiting.ActionText.ShouldBe("Retry");
        waiting.AcceptsPointerPress().ShouldBeFalse();
    }

    [Fact]
    public async Task Focus_follows_a_thread_that_moves_to_the_same_button_of_its_new_row()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        TakeFocus(RowOf(Fixtures.StorageMeterThread).ActionButton);

        Work(Fixtures.StorageMeterThread);
        ManualDispatch.Pump();

        focused.ShouldBe([RowOf(Fixtures.StorageMeterThread).ActionButton]);
    }

    [Fact]
    public async Task Focus_goes_to_the_row_now_in_place_of_a_thread_that_left_and_to_its_open_button()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        TakeFocus(RowOf(Fixtures.StorageMeterThread).ActionButton);

        Apply(new AllThreadsRowRemoved(Fixtures.StorageMeterThread));
        ManualDispatch.Pump();

        focused.ShouldBe([RowOf(Second).OpenButton]);
    }

    [Fact]
    public async Task Rows_that_move_again_before_the_focus_follows_never_give_it_to_another_threads_retry()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        AllThreadsRow failed = RowOf(Fixtures.StorageMeterThread).Thread!.Row!;
        TakeFocus(RowOf(Fixtures.StorageMeterThread).ActionButton);

        // The view that drew the thread in its new place goes back to the pool, and out again for Z.
        Work(Fixtures.StorageMeterThread);
        ThreadRowView view = RowOf(Fixtures.StorageMeterThread);
        ThreadId z = new("z");
        Apply(new AllThreadsRowRemoved(Fixtures.StorageMeterThread), new AllThreadsRowChanged(failed with { Id = z, Title = "Z" }));
        RowOf(z).ShouldBeSameAs(view);
        ManualDispatch.Pump();

        focused.ShouldHaveSingleItem().ShouldNotBe(view.ActionButton);
        ThreadRowView[] rows = [.. ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<ThreadRowView>()];
        rows.Select(row => row.OpenButton).ShouldContain((ContentButton)focused[0]);
    }

    [Fact]
    public async Task Focus_still_follows_when_rows_move_again_after_its_loss_was_said()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        ContentButton retry = RowOf(Fixtures.StorageMeterThread).ActionButton;
        TakeFocus(retry);

        Work(Fixtures.StorageMeterThread);
        retry.SetKeyboardFocus(false);
        Apply(new AllThreadsRowRemoved(Second));
        ManualDispatch.Pump();

        focused.ShouldBe([RowOf(Fixtures.StorageMeterThread).ActionButton]);
    }

    [Fact]
    public async Task Focus_the_user_moved_before_it_followed_is_left_there()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        TakeFocus(RowOf(Fixtures.StorageMeterThread).ActionButton);

        Work(Fixtures.StorageMeterThread);
        Filters()[0].SetKeyboardFocus(true);
        ManualDispatch.Pump();

        focused.ShouldBeEmpty();
    }

    [Fact]
    public async Task Focus_does_not_follow_into_a_screen_that_was_left()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        TakeFocus(RowOf(Fixtures.StorageMeterThread).ActionButton);

        Work(Fixtures.StorageMeterThread);
        _harness.Ui.Post(_all.Deactivate);
        ManualDispatch.Pump();

        focused.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_row_that_keeps_its_focus_is_not_asked_to_take_it_again()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();
        TakeFocus(RowOf(Second).ActionButton);

        Work(Fixtures.PrintOrderThread);
        ManualDispatch.Pump();

        ContentButton.KeyboardFocused.ShouldBe(RowOf(Second).ActionButton);
        focused.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_row_that_did_not_move_takes_a_press_while_others_change_places()
    {
        await ShowAsync();
        AllThreadsRow first = RowOf(Fixtures.WorkflowFileThread).Thread!.Row!;
        ThreadId other = new("other-working");
        Apply(new AllThreadsRowChanged(first with { Id = other, Title = "Other", LatestActivity = DateTimeOffset.MinValue }));
        _harness.Time.Advance(CardPointerGuard.Length);
        List<object> before = _harness.Ui.Run(() => _all.Rows.Rows.ToList<object>());

        Apply(new AllThreadsRowChanged(first with { Id = other, Title = "Other", LatestActivity = DateTimeOffset.MaxValue }));

        _harness.Ui.Run(() => _all.Rows.Rows.SequenceEqual(before)).ShouldBeFalse();
        ThreadRowView failed = RowOf(Second);
        _harness.Ui.Post(failed.ActionButton.Activate);
        await failed.Thread!.ActCommand.ExecutionTask!;
        _harness.World.Threads.Retries.Select(retry => retry.Item1).ShouldBe([Second]);
    }

    [Fact]
    public async Task Another_filters_rows_take_no_press_at_first_even_where_they_were()
    {
        await ShowAsync();
        _harness.Time.Advance(CardPointerGuard.Length);

        // The list may have been scrolled: it opens at its top, so a row in the same place among the lines has moved in the view.
        _harness.Ui.Post(Filters()[1].ActivateFromKeyboard);

        RowOf(Second).ActionButton.AcceptsPointerPress!().ShouldBeFalse();
    }

    [Fact]
    public async Task Rows_that_move_take_no_focus_that_was_elsewhere()
    {
        await ShowAsync();
        List<VisualElement> focused = WatchFocus();

        Work(Second);
        ManualDispatch.Pump();

        focused.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_view_let_go_no_longer_draws_or_acts_on_its_old_thread()
    {
        await ShowAsync();
        ThreadRowView view = RowOf(Second);
        AllThreadsThread old = view.Thread!;

        view.BindingContext = null;
        old.Show(old.Row! with { Title = "Renamed" }, "Scratchpad", _harness.Services.Providers.Words);

        view.Thread.ShouldBeNull();
        (view.OpenButton.Command, view.ActionButton.Command, view.ActionButton.AcceptsPointerPress).ShouldBe((null, null, null));
        SemanticProperties.GetDescription(view.ActionButton).ShouldBe("Retry Second");
    }

    [Fact]
    public async Task A_view_bound_to_another_thread_stops_following_its_old_one()
    {
        await ShowAsync();
        ThreadRowView view = RowOf(Second);
        AllThreadsThread old = view.Thread!;

        view.BindingContext = RowOf(Fixtures.PrintOrderThread).Thread;
        SemanticProperties.GetDescription(view.ActionButton).ShouldBe("Open Print order question");

        // A change the view still heard would draw it again, over this mark.
        SemanticProperties.SetDescription(view.ActionButton, "not drawn since");
        old.Show(old.Row! with { Title = "Renamed" }, "Scratchpad", _harness.Services.Providers.Words);

        SemanticProperties.GetDescription(view.ActionButton).ShouldBe("not drawn since");
    }

    [Fact]
    public async Task The_filters_say_which_is_selected_as_the_selection_moves()
    {
        await ShowAsync();
        ContentButton[] filters = Filters();
        filters.Select(SemanticProperties.GetDescription).ShouldBe(["All, selected", "Needs you", "Working", "Done"]);

        _harness.Ui.Post(filters[2].ActivateFromKeyboard);

        filters.Select(SemanticProperties.GetDescription).ShouldBe(["All", "Needs you", "Working, selected", "Done"]);
        SemanticProperties.GetDescription(_list).ShouldBe("All threads");
    }

    [Fact]
    public async Task The_list_is_shown_and_takes_the_paging_keys_only_with_the_screen()
    {
        await ShowAsync();
        (_list.IsVisible, _list.TakesPagingKeys).ShouldBe((true, true));

        _harness.Ui.Post(_all.Deactivate);

        _list.IsVisible.ShouldBeFalse();
    }

    [Fact]
    public async Task A_rows_button_stands_on_a_whole_pixel_and_not_above_its_rows_middle()
    {
        await ShowAsync();
        LaidOut.Attach(_view);
        ThreadRowView row = RowOf(Second);

        ((IView)row).Measure(1064, 48);
        ((IView)row).Arrange(new Rect(0, 0, 1064, 48));

        // GTK takes Tab by each button's middle, from the top: the row comes before its own button. A half pixel also leaves
        // a line of the focus ring behind when the focus goes.
        Rect button = ((IView)row.ActionButton).Frame;
        button.Height.ShouldBeGreaterThan(0);
        button.Y.ShouldBe(Math.Round(button.Y));
        button.Center.Y.ShouldBeGreaterThanOrEqualTo(((IView)row.OpenButton).Frame.Center.Y);
    }

    private ContentButton[] Filters() =>
        [.. ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<ContentButton>().Where(button => button.BindingContext is AllThreadsFilterItem)];

    // The keyboard's focus as the platform gives it: a view that is hidden loses it, and that is said a turn later, by when the view may
    // already be shown again for another row.
    private static void TakeFocus(ContentButton button)
    {
        View row = (View)button.Parent;
        while (row is not ThreadRowView)
        {
            row = (View)row.Parent;
        }

        row.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(View.IsVisible) && !row.IsVisible)
            {
                row.Dispatcher.Dispatch(() => button.SetKeyboardFocus(false));
            }
        };
        button.SetKeyboardFocus(true);
    }

    // What asked the platform for the focus, in order. The request goes to a handler, and a view here has only this one.
    private List<VisualElement> WatchFocus()
    {
        List<VisualElement> focused = [];
        LaidOut.Attach(_view, focused.Add);
        return focused;
    }
}
