using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0039, AC-6: the transcript's line for a connection a turn went without.</summary>
public sealed class ConnectionLeftOutRowTests : IDisposable
{
    private const string Sentence = "Connection notes left out. It wasn't ready in time for this turn.";
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly ThreadHeader Done = new(Id, "Change", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);
    private static readonly DateTimeOffset At = new(2026, 12, 23, 14, 32, 0, TimeSpan.Zero);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void The_line_is_a_row_with_its_sentence_and_the_time()
    {
        ThreadItem[] items = [new UserMessageItem(1, "Find it"), new ConnectionLeftOutItem(2, Sentence, At)];
        _harness.World.Threads.AddThread(Done, items, Free);
        ThreadViewModel thread = new(_harness.Services, Id, new ChangesPanelState());

        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Done, items, 1, HasOlder: false, Free))]));

        ConnectionLeftOutRow row = thread.Rows[^1].ShouldBeOfType<ConnectionLeftOutRow>();
        (row.Text, row.Time).ShouldBe((Sentence, RunSentences.ClockTime(At, _harness.Services.Time.LocalTimeZone)));
    }

    [Fact]
    public void The_view_draws_the_whole_sentence_and_the_time_and_is_read_as_one()
    {
        ConnectionLeftOutRow row = new(2, Sentence, "14:32");
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;

        Label[] labels = [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>()];
        labels.Select(label => label.Text).ShouldBe([Sentence, "14:32"]);
        labels[0].LineBreakMode.ShouldBe(LineBreakMode.WordWrap);
        SemanticProperties.GetDescription(view).ShouldBe(Sentence + " 14:32");
    }
}
