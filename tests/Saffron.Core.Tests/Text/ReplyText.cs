using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Tests.Text;

/// <summary>Writes parsed blocks as one line each, so that a test states a whole reply and two parses compare by value.</summary>
/// <remarks>That words are quiet isn't written: a copy doesn't say it, and <see cref="ReplyInlineTests"/> has tests of its own for it.</remarks>
internal static class ReplyText
{
    public static string[] Lines(string message) => [.. BlockParser.ParseMessage(message).Select(Line)];

    /// <summary>For example <c>QI ListItem • [x]: text &lt;bold:B&gt; &lt;name:→https://example.test/&gt;</c>.</summary>
    public static string Line(TextBlock block)
    {
        string within = string.Concat(block.Within.Select(container => container == TextContainer.Quote ? 'Q' : 'I'));
        string text = block.Table is { } table
            ? $"{string.Join(',', table.Columns)} " + string.Join(" / ", table.Rows.Prepend(table.Header).Select(row => string.Join(" | ", row.Select(cell => Spans(cell.Spans)))))
            : Spans(block.Spans);
        return (within.Length > 0 ? within + " " : string.Empty) + block.Kind + (block.Level > 0 ? $"{block.Level}" : string.Empty)
            + (block.Marker is null ? string.Empty : " " + block.Marker) + (block.IsDone is { } done ? done ? " [x]" : " [ ]" : string.Empty) + ": " + text;
    }

    public static string Spans(string text) => Spans(BlockParser.ParseMessage(text).Single().Spans);

    private static string Spans(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(span =>
    {
        string style = (span.Style.HasFlag(SpanStyle.Strong) ? "B" : string.Empty) + (span.Style.HasFlag(SpanStyle.Emphasis) ? "I" : string.Empty)
            + (span.Style.HasFlag(SpanStyle.Strikethrough) ? "S" : string.Empty) + (span.Style.HasFlag(SpanStyle.Code) ? "C" : string.Empty)
            + (span.Link is { } link ? $"→{link.Address}{(link.Title is null ? string.Empty : $" '{link.Title}'")}" : string.Empty);
        return style.Length == 0 ? span.Text : $"<{span.Text}:{style}>";
    }));
}
