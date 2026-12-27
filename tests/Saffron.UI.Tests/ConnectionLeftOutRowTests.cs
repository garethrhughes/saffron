using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0039, AC-6: the transcript's line for a connection a turn went without.</summary>
public sealed class ConnectionLeftOutRowTests : IDisposable
{
    private const string Sentence = "notes was left out: it wasn't ready in time for this turn.";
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
        labels.Where(IsShown).Select(label => label.Text).ShouldBe([Sentence, "14:32"]);
        labels[0].LineBreakMode.ShouldBe(LineBreakMode.CharacterWrap);
        SemanticProperties.GetDescription(view).ShouldBe(Sentence + " 14:32");
    }

    /// <summary>DQ-294 (review 0003, answer 4): the link goes by what is stored, and never by the sentence, which has a project's own name in it.</summary>
    [Theory]
    [InlineData("notes", null, null, false, "Open it")]
    [InlineData("notes", null, null, true, "Why")]
    [InlineData("mail", "p7", null, false, "Open it")]
    [InlineData(null, null, "p7", false, "Open it")]
    [InlineData(null, null, null, false, "Open it")]
    public void The_link_opens_the_page_at_what_was_stored(string? id, string? projectId, string? fileOf, bool someTools, string link)
    {
        List<(ConnectionRef?, string?)> opened = [];
        ConnectionRef? connection = id is null ? null : new ConnectionRef(projectId, id);
        ThreadItem[] items = [new ConnectionLeftOutItem(2, "other, from the project site, was left out.", At) { Connection = connection, FileOf = fileOf, IsSomeTools = someTools }];
        ThreadViewModel thread = new(_harness.Services with { OpenConnections = (at, project) => opened.Add((at, project)) }, Id, new ChangesPanelState());
        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Done, items, 1, HasOlder: false, Free))]));
        TranscriptRow row = thread.Rows[^1];
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;

        ContentButton button = ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Single();
        (button.IsVisible, ((LinkFace)button.Content!).Text, SemanticProperties.GetDescription(button)).ShouldBe((true, link, link + ": other, from the project site, was left out."));
        opened.ShouldBeEmpty();
        button.Activate();

        opened.ShouldBe([(connection, projectId ?? fileOf)]);
    }

    /// <summary>One line where there is room, with the rule before the time; where there is none the sentence wraps and nothing of it is cut.</summary>
    [Theory]
    [InlineData(900, 1)]
    [InlineData(400, 3)]
    public void A_sentence_too_long_for_the_line_wraps(double width, int lines)
    {
        PopoverHeightTests.Prepare();
        ConnectionLeftOutRow row = new(2, new string('a', 90), "14:32", isSomeTools: false, () => { });
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        LaidOut.Attach(view);

        Size size = ((IView)view).Measure(width, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, width, size.Height));

        Label sentence = ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().First();
        sentence.Height.ShouldBe(lines * LaidOut.LineHeight);
        LaidOut.RightIn(((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Last(), view).ShouldBeLessThanOrEqualTo(width);
    }

    private static bool IsShown(Label label)
    {
        for (Element? at = label; at is VisualElement element; at = at.Parent)
        {
            if (!element.IsVisible)
            {
                return false;
            }
        }

        return true;
    }
}
