using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Text of an opened Stages row (feature 0048, part 3; AC-18, AC-19, AC-23): each tab has a selection of its own, for as long as it is shown.</summary>
public sealed class StagesSelectionTests : IAsyncLifetime
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
    private ThreadViewModel _thread = null!;
    private StagesPane _pane = null!;
    private ShownPlace _shown = null!;

    static StagesSelectionTests() => PopoverHeightTests.Prepare();

    public async ValueTask InitializeAsync()
    {
        _harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);
        StageDetail detail = Fixtures.ReviewerRoundOne with
        {
            Given = "## plan\nfirst line\n\n  last line",
            DiffLine = null,
            Conversation = [new UserMessageItem(1, "what it was asked"), new AgentMessageItem(2, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("what it answered")])], IsStreaming: false, WasInterrupted: false)],
        };
        _harness.World.Stages.PublishDetail(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, detail);
        _thread = new ThreadViewModel(_harness.Services, Fixtures.MainThread);
        _harness.Ui.Post(() => _thread.Activate());
        await _harness.Ui.Until(() => _thread.Title.Length > 0 && _thread.Strip.HasArrived);
        _harness.Ui.Run(() =>
        {
            _pane = new StagesPane { BindingContext = _thread.Stages };
            _thread.OpenStages(Fixtures.ReviewerRoundOneKey);
            return true;
        });
        await _harness.Ui.Until(() => _thread.Stages.Detail is not null);
        _shown = new ShownPlace(_harness, _pane, () => _pane.SurfaceOf(_thread.Stages.Tab), 1100, 700);
        _shown.Settle();
    }

    public ValueTask DisposeAsync()
    {
        _harness.Ui.Run(() =>
        {
            _thread.Dispose();
            return true;
        });
        _harness.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Show(StageTab tab)
    {
        _shown.Do(() => (tab switch
        {
            StageTab.Given => _thread.Stages.ShowGivenCommand,
            StageTab.ToolCalls => _thread.Stages.ShowToolCallsCommand,
            StageTab.Conversation => _thread.Stages.ShowConversationTabCommand,
            _ => _thread.Stages.ShowResultCommand,
        }).Execute(null));
        _shown.Settle();
    }

    private ThreadSelection SelectionOf(StageTab tab) => _harness.Ui.Run(() => _thread.Stages.Detail!.PlaceOf(tab)!.Selection);

    private bool IsSelected(StageTab tab) => _harness.Ui.Run(() => _thread.Stages.Detail!.PlaceOf(tab)!.Selection.Exists);

    /// <summary>AC-26: what the step returned and what it was given are code, the words around them aren't.</summary>
    [Fact]
    public async Task As_Markdown_what_came_from_the_agent_is_in_blocks_of_code()
    {
        _shown.Press(_shown.PointOf("changes_requested"));
        _shown.Release();
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        string[] result = (await _shown.MarkdownAsync(SelectionOf(StageTab.Result))).Split('|');

        result.ShouldContain("lines:" + _thread.Stages.Detail!.Json);
        result.ShouldContain(part => part.StartsWith("lines:", StringComparison.Ordinal) && part.Contains("changes_requested", StringComparison.Ordinal));
        result.ShouldContain(part => part.StartsWith("text:", StringComparison.Ordinal) && part.Contains("WHAT HAPPENED NEXT", StringComparison.Ordinal));

        Show(StageTab.Given);
        _shown.Press(_shown.PointOf("first line"));
        _shown.Release();
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        (await _shown.MarkdownAsync(SelectionOf(StageTab.Given))).ShouldEndWith("|lines:## plan\nfirst line\n\n  last line");
    }

    [Fact]
    public async Task All_of_the_result_is_copied_as_it_is_drawn_and_nothing_of_the_header_or_the_list()
    {
        _shown.Press(_shown.PointOf("changes_requested"));
        _shown.Release();

        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        string copied = await _shown.CopyAsync();

        string[] drawn = [.. _shown.Drawn.Where(static text => text.Length > 0)];
        drawn.Length.ShouldBeGreaterThan(8);
        int at = 0;
        foreach (string text in drawn)
        {
            // In the order they are read.
            int found = copied.IndexOf(text, at, StringComparison.Ordinal);
            found.ShouldBeGreaterThanOrEqualTo(at, text);
            at = found + text.Length;
        }

        copied.ShouldContain("WHAT HAPPENED NEXT\nuntil reviewer.verdict == \"approved\" false · The loop went round again: Developer, round 2.");
        copied.ShouldEndWith("\n" + _thread.Stages.Detail!.Json);
        copied.ShouldNotContain(_thread.Stages.Detail.StepText);
        copied.ShouldNotContain(_thread.Stages.ConversationText);
    }

    [Fact]
    public async Task What_it_was_given_is_copied_line_by_line()
    {
        Show(StageTab.Given);

        _shown.Drag(_shown.PointOf("first"), _shown.PointOf("last line", 4));

        (await _shown.CopyAsync()).ShouldBe("first line\n\n  last");
    }

    [Fact]
    public async Task All_of_what_it_was_given_begins_with_the_sentence_over_it()
    {
        Show(StageTab.Given);
        _shown.Press(_shown.PointOf("first"));
        _shown.Release();

        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();

        (await _shown.CopyAsync()).ShouldBe(_thread.Stages.Detail!.GivenNote + "\n\n## plan\nfirst line\n\n  last line");
    }

    [Fact]
    public async Task A_steps_conversation_is_selected_as_the_threads_is()
    {
        Show(StageTab.Conversation);

        _shown.Drag(_shown.PointOf("what it was asked", 5), _shown.PointOf("what it answered", 7));

        (await _shown.CopyAsync()).ShouldBe("it was asked\n\nwhat it");
    }

    [Fact]
    public void Another_tab_or_the_way_back_to_the_thread_lets_go_of_it()
    {
        _shown.Drag(_shown.PointOf("changes_requested"), _shown.PointOf("changes_requested", 7));
        IsSelected(StageTab.Result).ShouldBeTrue();

        Show(StageTab.Given);
        IsSelected(StageTab.Result).ShouldBeFalse();

        _shown.Drag(_shown.PointOf("first"), _shown.PointOf("first", 5));
        IsSelected(StageTab.Given).ShouldBeTrue();
        _shown.Do(() => _pane.IsVisible = false);
        IsSelected(StageTab.Given).ShouldBeFalse();
    }

    [Fact]
    public void The_tab_that_shows_has_the_keys_and_the_others_take_none()
    {
        _shown.Drag(_shown.PointOf("changes_requested"), _shown.PointOf("changes_requested", 7));
        Show(StageTab.Given);

        _shown.Key(KeyModifiers.Primary, "C").ShouldBeFalse();
        _harness.Copied.ShouldBeEmpty();
    }

    [Fact]
    public void A_given_line_says_nothing_of_its_text() => new GivenLine("s3cret", isDiffLine: false, 3).ToString().ShouldBe(nameof(GivenLine));
}
