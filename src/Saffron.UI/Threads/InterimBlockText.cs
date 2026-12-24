using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>
/// PLACEHOLDER until feature 0041's stream B draws the new forms: says in text what the view can't draw yet, as the agent
/// wrote it, so that nothing of a reply is missing. A quote has its marks, a task its box, struck text its tildes, and a
/// link its address after it; nothing here can be pressed.
/// </summary>
internal static class InterimBlockText
{
    /// <summary>How many steps the block is indented by the list items it sits in, less its own.</summary>
    public static int Steps(TextBlock block) => Math.Max(0, block.ListDepth - (block.Kind == TextBlockKind.ListItem ? 1 : 0));

    public static IReadOnlyList<TextSpan> Spans(TextBlock block)
    {
        List<TextSpan> spans = [];
        string before = string.Concat(Enumerable.Repeat("> ", block.QuoteDepth))
            + (block.IsDone is { } isDone ? isDone ? "[x] " : "[ ] " : string.Empty);
        if (before.Length > 0)
        {
            spans.Add(new TextSpan(before));
        }

        string linkText = string.Empty;
        for (int index = 0; index < block.Spans.Count; index++)
        {
            TextSpan span = block.Spans[index];
            spans.Add(span.Style.HasFlag(SpanStyle.Strikethrough) ? span with { Text = $"~~{span.Text}~~" } : span);
            if (span.Link is not { } link)
            {
                continue;
            }

            linkText += span.Text;
            if (index + 1 < block.Spans.Count && ReferenceEquals(block.Spans[index + 1].Link, link))
            {
                continue;
            }

            string title = link.Title is null ? string.Empty : $" \"{link.Title}\"";
            if (title.Length > 0 || !linkText.Contains(link.Address, StringComparison.Ordinal))
            {
                spans.Add(new TextSpan($" ({link.Address}{title})"));
            }

            linkText = string.Empty;
        }

        return spans;
    }
}
