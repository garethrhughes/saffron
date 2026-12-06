using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>DQ-75: the divider at the end of a turn whose changes weren't recorded (ChangesPanel, "When a turn's changes couldn't be recorded").</summary>
public sealed class NotRecordedRowTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly ThreadHeader Done = new(Id, "Change", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);
    private static readonly DateTimeOffset At = new(2026, 12, 7, 14, 32, 0, TimeSpan.Zero);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private ThreadViewModel Shown(ChangesPanelState panel, params ThreadItem[] items)
    {
        _harness.World.Threads.AddThread(Done, items, Free);
        ThreadViewModel thread = new(_harness.Services, Id, panel);
        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Done, items, items[0].Seq, HasOlder: false, Free))]));
        return thread;
    }

    [Fact]
    public void The_turns_end_is_a_divider_with_the_sentence_why_and_the_time()
    {
        ThreadViewModel thread = Shown(new ChangesPanelState(), new UserMessageItem(1, "Change it"), new ChangesNotRecordedItem(5, At));

        ChangesNotRecordedRow row = thread.Rows[^1].ShouldBeOfType<ChangesNotRecordedRow>();
        (row.Text, row.WhyLabel, row.Time).ShouldBe(("Changes from this turn couldn't be recorded.", "Why", RunSentences.ClockTime(At, _harness.Services.Time.LocalTimeZone)));
    }

    [Fact]
    public void Why_opens_the_panel_on_its_changes_view()
    {
        ChangesPanelState panel = new() { View = ThreadPanelView.Events };
        ThreadViewModel thread = Shown(panel, new UserMessageItem(1, "Change it"), new ChangesNotRecordedItem(5, At));

        thread.Rows[^1].ShouldBeOfType<ChangesNotRecordedRow>().WhyCommand.Execute(null);

        (panel.IsOpen, panel.View).ShouldBe((true, ThreadPanelView.Changes));
    }

    [Fact]
    public void A_row_that_arrives_live_goes_at_the_end()
    {
        ThreadViewModel thread = Shown(new ChangesPanelState(), new UserMessageItem(1, "Change it"));

        thread.Apply(new ThreadDeltaBatch([new ItemsAppended([new ChangesNotRecordedItem(5, At)])]));

        thread.Rows[^1].ShouldBeOfType<ChangesNotRecordedRow>();
    }

    [Fact]
    public void The_view_draws_the_sentence_why_and_the_time_and_is_read_as_one()
    {
        ChangesNotRecordedRow row = new(5, "14:32", new CommunityToolkit.Mvvm.Input.RelayCommand(() => { }));
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;

        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Select(label => label.Text)
            .ShouldBe(["Changes from this turn couldn't be recorded.", "Why", "14:32"]);
        SemanticProperties.GetDescription(view).ShouldBe("Changes from this turn couldn't be recorded. 14:32");
    }
}
