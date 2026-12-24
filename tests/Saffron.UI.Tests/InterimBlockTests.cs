using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0041: until stream B draws the new forms, a block row says each of them in text, and leaves nothing out.</summary>
public sealed class InterimBlockTests
{
    private static readonly TextLink Link = new("https://example.test/a", "example.test", Title: "T");

    private static readonly TextContainer[] QuotedItem = [TextContainer.Quote, TextContainer.ListItem];

    public static TheoryData<TextBlock, string> Blocks => new()
    {
        { new TextBlock(TextBlockKind.Table, [new TextSpan("| a |\n|---|")]) { Table = new TextTable([ColumnAlignment.None], [], []) }, "| a |\n|---|" },
        { new TextBlock(TextBlockKind.Rule, [new TextSpan("---")]), "---" },
        { new TextBlock(TextBlockKind.Paragraph, [new TextSpan("q")]) { Within = [TextContainer.Quote, TextContainer.Quote] }, "> > q" },
        { new TextBlock(TextBlockKind.ListItem, [new TextSpan("done")], Marker: "•") { Within = QuotedItem, IsDone = true }, "> [x] done" },
        { new TextBlock(TextBlockKind.ListItem, [new TextSpan("to do")], Marker: "•") { Within = [TextContainer.ListItem], IsDone = false }, "[ ] to do" },
        { new TextBlock(TextBlockKind.Paragraph, [new TextSpan("a", SpanStyle.Strikethrough), new TextSpan("b")]), "~~a~~b" },
        { new TextBlock(TextBlockKind.Paragraph, [new TextSpan("the ", Link: Link), new TextSpan("plan", SpanStyle.Strong, Link), new TextSpan(".")]), "the plan (https://example.test/a \"T\")." },
        { new TextBlock(TextBlockKind.Paragraph, [new TextSpan("https://example.test/a", Link: Link with { Title = null })]), "https://example.test/a" },
    };

    [Theory]
    [MemberData(nameof(Blocks))]
    public void A_new_form_is_shown_as_text(TextBlock block, string text)
    {
        AgentBlockRow row = new(2, 0, block);
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;

        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Select(Shown).ShouldContain(text);

        static string Shown(Label label) => label.FormattedText is { } formatted ? string.Concat(formatted.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;
    }

    [Fact]
    public void A_nested_block_is_indented_and_a_pooled_view_forgets_it()
    {
        AgentBlockRow nested = new(2, 0, new TextBlock(TextBlockKind.ListItem, [new TextSpan("a")], Marker: "•") { Within = [TextContainer.ListItem, TextContainer.ListItem] });
        ContentView view = (ContentView)TranscriptRowTemplate.Instance.Create(TextBlockKind.ListItem);

        view.BindingContext = nested;
        view.Padding.Left.ShouldBe(Metrics.Transcript.ListItemPadding.Left + Metrics.Transcript.ListIndent);
        view.BindingContext = new AgentBlockRow(2, 1, TextBlockKind.ListItem);
        view.Padding.ShouldBe(Metrics.Transcript.ListItemPadding);
        view.BindingContext = new AgentBlockRow(2, 2, new TextBlock(TextBlockKind.ListItem, [new TextSpan("a")], Marker: "•") { Within = [TextContainer.ListItem] });
        view.Padding.ShouldBe(Metrics.Transcript.ListItemPadding);
        view.BindingContext = new AgentBlockRow(2, 3, new TextBlock(TextBlockKind.ListItem, [new TextSpan("a")], Marker: "•"));
        view.Padding.ShouldBe(Metrics.Transcript.ListItemPadding, "never to the left of its column");
    }
}
