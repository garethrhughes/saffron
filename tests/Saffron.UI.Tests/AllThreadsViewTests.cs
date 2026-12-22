using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-12: a row's columns, its two buttons and their names, and how many row views 500 threads make.</summary>
public sealed class AllThreadsViewTests : IDisposable
{
    private const double RowWidth = 1040;

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.WsAll)!);
    private readonly List<ThreadId> _opened = [];
    private readonly AllThreadsViewModel _all;

    public AllThreadsViewTests()
    {
        ManualDispatch.Install();
        _all = new AllThreadsViewModel(
            _harness.World.Workspace,
            _harness.Services,
            id =>
            {
                _opened.Add(id);
                return Task.CompletedTask;
            },
            new RelayCommand(() => { }));
    }

    public void Dispose()
    {
        _all.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void The_columns_share_the_frames_width_as_its_flex_row_does()
    {
        // WsAll's Review row: title x 351, project 724.8, sentence 927.7, button 1281.5, from the list's own left at 316.
        AllThreadsColumns columns = AllThreadsColumns.For(RowWidth, mark: 11, action: 62.5);

        (columns.TitleX, columns.ProjectX, columns.SentenceX, columns.ActionX).ShouldBe((35, 408.8, 611.7, 965.5), new Near());
    }

    [Fact]
    public void In_a_narrow_row_the_columns_give_way_in_proportion_and_the_button_stays_inside()
    {
        AllThreadsColumns columns = AllThreadsColumns.For(560, mark: 12, action: 77);

        (columns.TitleWidth / columns.ProjectWidth).ShouldBe(220d / 120, 1e-9);
        (columns.SentenceWidth / columns.ProjectWidth).ShouldBe(200d / 120, 1e-9);
        (columns.ActionX + 77 + 12).ShouldBe(560, 1e-9);
    }

    [Fact]
    public async Task A_row_is_one_button_that_opens_the_thread_with_its_action_beside_it_not_inside_it()
    {
        View row = await RowAsync(Fixtures.QueuedThread);
        ContentButton[] buttons = Buttons(row);

        buttons.Select(SemanticProperties.GetDescription).ShouldBe(
        [
            "Infosec sweep of the provider layer, Queued: Starts when a running thread finishes, saffron",
            "Start now Infosec sweep of the provider layer",
        ]);
        ((IVisualTreeElement)buttons[0]).GetVisualTreeDescendants().ShouldNotContain(buttons[1]);
    }

    [Fact]
    public async Task Enter_on_the_row_opens_its_thread_and_enter_on_its_button_only_does_the_buttons_one_thing()
    {
        ContentButton[] buttons = Buttons(await RowAsync(Fixtures.QueuedThread));

        _harness.Ui.Post(buttons[0].ActivateFromKeyboard);
        _harness.Ui.Run(() => _opened.ToList()).ShouldBe([Fixtures.QueuedThread]);

        _harness.Ui.Post(buttons[1].ActivateFromKeyboard);
        await _harness.Ui.Until(() => _all.Rows.Rows.OfType<AllThreadsThread>().Single(thread => thread.Id == Fixtures.QueuedThread).ActionText == "Open");
        _harness.World.Threads.NowStarts.ShouldBe([Fixtures.QueuedThread]);
        _opened.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_row_shown_again_for_another_thread_says_and_opens_that_one()
    {
        View row = await RowAsync(Fixtures.QueuedThread);
        AllThreadsThread other = _harness.Ui.Run(() => _all.Rows.Rows.OfType<AllThreadsThread>().Single(thread => thread.Id == Fixtures.PrintOrderThread));

        _harness.Ui.Post(() => row.BindingContext = other);

        ContentButton[] buttons = Buttons(row);
        SemanticProperties.GetDescription(buttons[1]).ShouldBe("Open Print order question");
        _harness.Ui.Post(buttons[0].ActivateFromKeyboard);
        _harness.Ui.Run(() => _opened.ToList()).ShouldBe([Fixtures.PrintOrderThread]);
    }

    [Fact]
    public async Task A_change_to_the_thread_redraws_its_row()
    {
        View row = await RowAsync(Fixtures.WorkflowFileThread);
        AllThreadsThread thread = (AllThreadsThread)row.BindingContext;

        _harness.Ui.Post(() => _all.Apply(new AllThreadsDeltaBatch([new AllThreadsRowChanged(thread.Row! with { State = ThreadState.Done })])));

        _harness.Ui.Run(() => SemanticProperties.GetDescription(Buttons(row)[0])).ShouldBe("Document the workflow file, Done: Finished, saffron");
    }

    [Fact]
    public async Task The_rows_parts_and_its_button_sit_where_the_columns_say()
    {
        View row = await RowAsync(Fixtures.WorkflowFileThread);
        LaidOut.Attach(row);

        ((IView)row).Measure(1136, 48);
        ((IView)row).Arrange(new Rect(0, 0, 1136, 48));

        ContentButton[] buttons = Buttons(row);
        buttons[0].Frame.ShouldBe(new Rect(12, 1, RowWidth, 47));
        buttons[1].Frame.Right.ShouldBe(12 + RowWidth - 12, 1e-6);
        Label title = ((IVisualTreeElement)buttons[0]).GetVisualTreeDescendants().OfType<Label>().First();
        AllThreadsColumns columns = AllThreadsColumns.For(RowWidth, 12, buttons[1].Frame.Width);
        (title.Frame.X, title.Frame.Width).ShouldBe((columns.TitleX, columns.TitleWidth));
    }

    [Fact]
    public async Task A_row_whose_button_says_something_else_gives_it_its_new_width_where_the_list_only_places_it()
    {
        View row = await RowAsync(Fixtures.QueuedThread);
        LaidOut.Attach(row);
        ((IView)row).Measure(1136, 48);
        ((IView)row).Arrange(new Rect(0, 0, 1136, 48));
        double startNow = Buttons(row)[1].Frame.Width;

        // The list knows its rows' heights, so a row drawn for another thread is arranged and never measured.
        AllThreadsThread other = _harness.Ui.Run(() => _all.Rows.Rows.OfType<AllThreadsThread>().Single(thread => thread.Id == Fixtures.PrintOrderThread));
        _harness.Ui.Post(() => row.BindingContext = other);
        ((IView)row).Arrange(new Rect(0, 0, 1136, 48));

        ContentButton action = Buttons(row)[1];
        action.Frame.Width.ShouldBeLessThan(startNow);
        action.Frame.Right.ShouldBe(12 + RowWidth - 12, 1e-6);
        Label title = ((IVisualTreeElement)Buttons(row)[0]).GetVisualTreeDescendants().OfType<Label>().First();
        title.Frame.Width.ShouldBe(AllThreadsColumns.For(RowWidth, 12, action.Frame.Width).TitleWidth);
    }

    [Fact]
    public async Task Five_hundred_threads_make_no_more_row_views_than_fit()
    {
        _harness.World.Workspace.PublishAllThreads(new AllThreadsReset(
            [.. Enumerable.Range(0, 500).Select(number => new AllThreadsRow(new ThreadId("t" + number), "Thread " + number, null, ThreadState.Done, ThreadStateReason.None, DateTimeOffset.UnixEpoch.AddMinutes(number)))], 2));
        VirtualList list = _harness.Ui.Run(() =>
        {
            VirtualList made = new();
            AllThreadsView.SetUp(made);
            made.Source = _all.Rows;
            return made;
        });
        _harness.Ui.Post(_all.Activate);
        await _harness.Ui.Until(() => _all.Rows.Count == 501);

        _harness.Ui.Post(() => ((IView)list).Arrange(new Rect(0, 0, 1136, 756)));

        int fits = (int)Math.Ceiling((756 + (2 * list.Overscan)) / Design.Metrics.AllThreads.RowHeight) + 2;
        _harness.Ui.Run(() => list.PooledViews).ShouldBeInRange(1, fits);
        _harness.Ui.Run(() => list.MeasureCount).ShouldBe(0);
        (list.TakesPagingKeys, _harness.Ui.Run(() => _all.IsShown)).ShouldBe((true, true));
    }

    private async Task<View> RowAsync(ThreadId id)
    {
        _harness.Ui.Post(() => _all.Update([Fixtures.MainThread], _harness.World.Workspace.Snapshot.Projects));
        _harness.Ui.Post(_all.Activate);
        await _harness.Ui.Until(() => _all.HasCap);
        return _harness.Ui.Run(() =>
        {
            AllThreadsThread thread = _all.Rows.Rows.OfType<AllThreadsThread>().Single(row => row.Id == id);
            View row = AllThreadsRowTemplate.Instance.Create(AllThreadsRowTemplate.Instance.KeyOf(thread));
            row.BindingContext = thread;
            return row;
        });
    }

    private static ContentButton[] Buttons(View row) => [.. ((IVisualTreeElement)row).GetVisualTreeDescendants().OfType<ContentButton>()];

    private sealed class Near : IEqualityComparer<(double, double, double, double)>
    {
        public bool Equals((double, double, double, double) x, (double, double, double, double) y) =>
            Math.Abs(x.Item1 - y.Item1) < 0.1 && Math.Abs(x.Item2 - y.Item2) < 0.1 && Math.Abs(x.Item3 - y.Item3) < 0.1 && Math.Abs(x.Item4 - y.Item4) < 0.1;

        public int GetHashCode((double, double, double, double) obj) => 0;
    }
}
