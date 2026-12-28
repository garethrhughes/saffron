using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;
using ThreadRowView = Saffron.UI.Workspace.AllThreadsRowTemplate.ThreadRowView;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0037, AC-18: All threads when Saffron opens with threads that were queued when it closed. They say they are paused, and the
/// Queued heading has Resume, a link that moves no row (DQ-269). In the collection that runs alone, as the keyboard's focus is one for the process.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class AllThreadsPausedTests : IDisposable
{
    private const string Paused = "Paused when Saffron closed";
    private const string WaitsForASlot = "Starts when a running thread finishes";

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.AllThreadsPaused)!);
    private readonly AllThreadsViewModel _all;
    private readonly AllThreadsView _view;
    private readonly VirtualList _list;

    public AllThreadsPausedTests()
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

    [Fact]
    public async Task Paused_threads_say_so_keep_start_now_and_their_heading_has_resume()
    {
        await ShowAsync();

        Queued().ShouldBe([("Sort the export menu by last use", Paused, "Start now"), ("Infosec sweep of the provider layer", Paused, "Start now"), ("Plan the autumn issue", WaitsForASlot, "Start now")]);
        _harness.Ui.Run(() => _all.Rows.Rows.OfType<AllThreadsHeading>().Where(heading => heading.IsPaused).Select(heading => heading.Group)).ShouldBe([AllThreadsGroup.Queued]);
        ContentButton resume = Resume();
        (resume.IsVisible, SemanticProperties.GetDescription(resume)).ShouldBe((true, "Resume queued threads"));
        ((IVisualTreeElement)resume).GetVisualTreeDescendants().OfType<Label>().Single().Text.ShouldBe("Resume");
        Resumes().Count(button => button.IsVisible).ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resume_lets_them_go_once_by_a_press_or_a_key_and_goes(bool key)
    {
        await ShowAsync();
        _harness.Time.Advance(CardPointerGuard.Length);
        ContentButton resume = Resume();
        _harness.TakesPress(resume.AcceptsPointerPress!).ShouldBe((true, false));

        _harness.Ui.Post(key ? resume.ActivateFromKeyboard : resume.Activate);
        await _harness.Ui.Until(() => !Heading().IsPaused);

        _harness.World.Threads.Resumes.ShouldBe(1);
        Queued().Select(row => row.Sentence).ShouldAllBe(sentence => sentence == WaitsForASlot);
        resume.IsVisible.ShouldBeFalse();
        _harness.Ui.Run(() => Heading().Height).ShouldBe(Metrics.AllThreads.GroupGap + Metrics.AllThreads.HeadingHeight);
    }

    [Fact]
    public async Task A_pointer_press_just_after_the_button_came_or_moved_is_not_taken()
    {
        await ShowAsync();
        ContentButton resume = Resume();
        _harness.Ui.Post(resume.Activate);
        _harness.Ui.Run(() => Heading().ResumeCommand.ExecutionTask).ShouldBeNull();

        // Another thread above it: the heading moves down.
        _harness.Time.Advance(CardPointerGuard.Length);
        resume.AcceptsPointerPress!().ShouldBeTrue();
        AllThreadsRow working = _harness.World.Workspace.AllThreads.Single(row => row.Id == Fixtures.WorkflowFileThread);
        Apply(new AllThreadsRowChanged(working with { Id = new ThreadId("another"), Title = "Another" }));

        Resume().AcceptsPointerPress!().ShouldBeFalse();
    }

    [Fact]
    public async Task With_no_paused_thread_left_resume_goes_and_a_row_that_moves_up_is_guarded()
    {
        await ShowAsync();
        AllThreadsRow paused = Row(Fixtures.PausedThread);
        Apply(new AllThreadsRowRemoved(paused.Id));
        _harness.Ui.Run(() => Heading().IsPaused).ShouldBeTrue();
        _harness.Time.Advance(CardPointerGuard.Length);

        // The last paused one was deleted; the thread that waits stands higher, under the pointer.
        Apply(new AllThreadsRowRemoved(Fixtures.QueuedThread));

        _harness.Ui.Run(() => Heading().IsPaused).ShouldBeFalse();
        RowOf(Fixtures.WaitingThread).ActionButton.AcceptsPointerPress!().ShouldBeFalse();
    }

    [Fact]
    public async Task The_pause_going_moves_no_row_below_it()
    {
        await ShowAsync();
        _harness.Time.Advance(CardPointerGuard.Length);
        RowOf(Fixtures.QueuedThread).ActionButton.AcceptsPointerPress!().ShouldBeTrue();
        _harness.Ui.Post(() => LaidOut.Attach(_view));
        _harness.Ui.Post(() => ((IView)_list).Arrange(new Rect(0, 0, 1136, 900)));
        double top = RowOf(Fixtures.QueuedThread).Frame.Y;
        top.ShouldBeGreaterThan(0);

        Apply([.. _harness.World.Workspace.AllThreads.Where(row => row.QueueBlock != SendBlock.None).Select(row => new AllThreadsRowChanged(row with { QueueBlock = SendBlock.None }))]);

        // Feature 0047, DQ-269: the heading is as high without Resume, so what was under the pointer still is.
        RowOf(Fixtures.QueuedThread).ActionButton.AcceptsPointerPress!().ShouldBeTrue();
        _harness.Ui.Post(() => ((IView)_list).Arrange(new Rect(0, 0, 1136, 900)));
        RowOf(Fixtures.QueuedThread).Frame.Y.ShouldBe(top);
    }

    [Fact]
    public async Task Resume_coming_back_where_it_was_takes_no_pointer_press_at_first()
    {
        // Start now took the only paused thread, and a store that would not hold it put it back, paused as before.
        await ShowAsync();
        Apply(new AllThreadsRowRemoved(Fixtures.PausedThread), new AllThreadsRowChanged(Row(Fixtures.QueuedThread) with { QueueBlock = SendBlock.None }));
        _harness.Time.Advance(CardPointerGuard.Length);

        Apply(new AllThreadsRowChanged(Row(Fixtures.QueuedThread) with { QueueBlock = SendBlock.PausedSinceReopened }));

        Resume().IsVisible.ShouldBeTrue();
        Resume().AcceptsPointerPress!().ShouldBeFalse();
    }

    [Fact]
    public async Task Focus_on_resume_goes_to_the_first_queued_row_when_it_goes_and_starts_nothing()
    {
        await ShowAsync();
        List<VisualElement> focused = [];
        LaidOut.Attach(_view, focused.Add);
        ContentButton resume = Resume();
        resume.SetKeyboardFocus(true);

        _harness.Ui.Post(resume.ActivateFromKeyboard);
        await _harness.Ui.Until(() => !Heading().IsPaused);
        ManualDispatch.Pump();

        focused.ShouldBe([RowOf(Fixtures.PausedThread).OpenButton]);
    }

    [Fact]
    public async Task Focus_on_resume_stays_there_while_the_heading_moves()
    {
        await ShowAsync();
        List<VisualElement> focused = [];
        LaidOut.Attach(_view, focused.Add);
        Resume().SetKeyboardFocus(true);
        AllThreadsRow working = Row(Fixtures.WorkflowFileThread);

        Apply(new AllThreadsRowChanged(working with { Id = new ThreadId("another"), Title = "Another" }));
        ManualDispatch.Pump();

        (focused is [] || ReferenceEquals(focused[^1], Resume())).ShouldBeTrue();
        ContentButton.KeyboardFocused.ShouldBe(Resume());
    }

    [Fact]
    public async Task Resume_stands_at_the_right_of_the_headings_line_as_a_link_with_the_text_beside_its_middle()
    {
        await ShowAsync();
        LaidOut.Attach(_view);
        View heading = (View)_harness.Ui.Run(() => _list.RealisedViewAt(_all.Rows.LastIndexOf(line => line is AllThreadsHeading { Group: AllThreadsGroup.Queued })))!;
        double height = _harness.Ui.Run(() => Heading().Height);
        height.ShouldBe(Metrics.AllThreads.GroupGap + Metrics.AllThreads.HeadingHeight);

        ((IView)heading).Measure(1064, height);
        ((IView)heading).Arrange(new Rect(0, 0, 1064, height));

        ContentButton resume = Resume();
        resume.Variant.ShouldBe(ButtonVariant.Link);
        Label words = ((IVisualTreeElement)resume).GetVisualTreeDescendants().OfType<Label>().Single();
        words.TextDecorations.ShouldBe(TextDecorations.Underline);
        resume.Frame.Right.ShouldBe(1064 - 12 - 12, 1e-6);
        resume.Frame.Y.ShouldBe(Math.Round(resume.Frame.Y));
        resume.Frame.Y.ShouldBeGreaterThanOrEqualTo(Metrics.AllThreads.GroupGap - 4);
        resume.Frame.Bottom.ShouldBeLessThanOrEqualTo(height);
        View text = (View)((IVisualTreeElement)heading).GetVisualTreeDescendants().OfType<Label>().First(label => label.Text == "QUEUED").Parent;
        text.Frame.Center.Y.ShouldBe(resume.Frame.Center.Y, 1.5);
        text.Frame.Right.ShouldBeLessThanOrEqualTo(resume.Frame.Left);
    }

    private async Task ShowAsync()
    {
        _harness.Ui.Post(() =>
        {
            _all.Activate();
            ((IView)_list).Arrange(new Rect(0, 0, 1136, 900));
        });
        await _harness.Ui.Until(() => _all.HasCap);
    }

    private void Apply(params AllThreadsDelta[] deltas) => _harness.Ui.Post(() => _all.Apply(new AllThreadsDeltaBatch(deltas)));

    private AllThreadsRow Row(ThreadId id) => _harness.World.Workspace.AllThreads.Single(row => row.Id == id);

    private AllThreadsHeading Heading() => _all.Rows.Rows.OfType<AllThreadsHeading>().Single(heading => heading.Group == AllThreadsGroup.Queued);

    private List<(string Title, string Sentence, string Action)> Queued() => _harness.Ui.Run(() =>
        _all.Rows.Rows.OfType<AllThreadsThread>().Where(row => row.Row!.State == ThreadState.Queued).Select(row => (row.Title, row.Sentence, row.ActionText)).ToList());

    private ThreadRowView RowOf(ThreadId id) => _harness.Ui.Run(() =>
        (ThreadRowView)_list.RealisedViewAt(_all.Rows.LastIndexOf(line => line is AllThreadsThread thread && thread.Id == id))!);

    private ContentButton[] Resumes() => _harness.Ui.Run(() =>
        ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<ContentButton>().Where(button => button.BindingContext is AllThreadsHeading).ToArray());

    private ContentButton Resume() => Resumes().Single(button => ((AllThreadsHeading)button.BindingContext).Group == AllThreadsGroup.Queued);
}
