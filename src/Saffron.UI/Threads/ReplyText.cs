using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// Puts a block's or a cell's spans on a label (feature 0041). A link that can be pressed is its words, underlined, which nothing else is; where links can't be opened
/// it is its words with its address after them, and looks like the text it is.
/// </summary>
internal static class ReplyText
{
    public static string Plain(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(span => span.Text));

    /// <param name="canPress">Whether its links can be pressed.</param>
    /// <param name="codeSize">The size of code among the words.</param>
    public static void Show(Label label, IReadOnlyList<TextSpan> spans, bool canPress, double codeSize = Metrics.Transcript.InlineCodeSize)
    {
        IReadOnlyList<TextSpan> shown = Shown(spans, canPress);
        if (shown.All(span => span.Style == SpanStyle.None && (span.Link is null || !canPress)))
        {
            label.FormattedText = null;
            label.Text = Plain(shown);
            return;
        }

        FormattedString formatted = new();
        foreach (TextSpan span in shown)
        {
            formatted.Spans.Add(Run(span, canPress && span.Link is not null, codeSize));
        }

        label.FormattedText = formatted;
    }

    /// <summary>What <see cref="Show"/> puts on a label: with its links' addresses where they can't be pressed.</summary>
    public static IReadOnlyList<TextSpan> Shown(IReadOnlyList<TextSpan> spans, bool canPress) => canPress ? spans : WithAddresses(spans);

    /// <summary>The box of a task in a list.</summary>
    public static string Box(bool isDone) => isDone ? "☑" : "☐";

    /// <summary>Nothing of a reply is kept in a label that shows none of it.</summary>
    public static void Clear(Label label)
    {
        label.FormattedText = null;
        label.Text = string.Empty;
        SemanticProperties.SetDescription(label, null);
    }

    /// <summary>The links of <paramref name="spans"/>, each once, by the characters they have in what <see cref="Show"/> puts on a label where they can be pressed.</summary>
    public static IReadOnlyList<ReplyLink> LinksIn(IReadOnlyList<TextSpan> spans)
    {
        List<ReplyLink> links = [];
        int at = 0;
        for (int index = 0; index < spans.Count; index++)
        {
            if (spans[index].Link is { } link)
            {
                bool goesOn = index > 0 && ReferenceEquals(spans[index - 1].Link, link);
                string text = goesOn ? links[^1].Text + spans[index].Text : spans[index].Text;
                ReplyLink whole = new(link, text, new TextPart(goesOn ? links[^1].Part.Start : at, text.Length));
                if (goesOn)
                {
                    links[^1] = whole;
                }
                else
                {
                    links.Add(whole);
                }
            }

            at += spans[index].Text.Length;
        }

        return links;
    }

    private static Span Run(TextSpan span, bool isLink, double codeSize)
    {
        Span run = new() { Text = span.Text };
        if (span.Style.HasFlag(SpanStyle.Code))
        {
            run.FontFamily = span.Style.HasFlag(SpanStyle.Strong) ? Fonts.GeistMono600 : Fonts.GeistMono400;
            run.FontSize = span.Style.HasFlag(SpanStyle.Quiet) ? Metrics.Transcript.ImageAddressSize : codeSize;
            run.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
        }
        else if (span.Style.HasFlag(SpanStyle.Strong))
        {
            run.FontFamily = Fonts.Geist600;
        }

        if (span.Style.HasFlag(SpanStyle.Emphasis))
        {
            run.FontAttributes = FontAttributes.Italic;
        }

        if (span.Style.HasFlag(SpanStyle.Strikethrough))
        {
            run.TextDecorations = Microsoft.Maui.TextDecorations.Strikethrough;
        }

        if (span.Style.HasFlag(SpanStyle.Quiet))
        {
            run.SetDynamicResource(Span.TextColorProperty, "Color.TextSecondary");
        }

        if (isLink)
        {
            // Infosec: code is in a colour of its own too, so it is the line that says what can be pressed.
            run.TextDecorations |= Microsoft.Maui.TextDecorations.Underline;
            run.SetDynamicResource(Span.TextColorProperty, "Color.Link");
        }

        return run;
    }

    /// <summary>Each link's address and title after its text, unless the text is the address.</summary>
    private static IReadOnlyList<TextSpan> WithAddresses(IReadOnlyList<TextSpan> spans)
    {
        if (spans.All(span => span.Link is null))
        {
            return spans;
        }

        List<TextSpan> shown = [];
        string text = string.Empty;
        for (int index = 0; index < spans.Count; index++)
        {
            shown.Add(spans[index]);
            if (spans[index].Link is not { } link)
            {
                continue;
            }

            text += spans[index].Text;
            if (index + 1 < spans.Count && ReferenceEquals(spans[index + 1].Link, link))
            {
                continue;
            }

            // An image's is after it already (DQ-515).
            bool hasAddress = text == link.Address
                || (index + 1 < spans.Count && spans[index + 1] is { Link: null } next && next.Style.HasFlag(SpanStyle.Quiet) && next.Text.StartsWith($" ({link.Address})", StringComparison.Ordinal));
            string[] beside = [.. hasAddress ? Array.Empty<string>() : [link.Address], .. link.Title is { } title ? [$"\"{title}\""] : Array.Empty<string>()];
            if (beside.Length > 0)
            {
                shown.Add(new TextSpan($" ({string.Join(' ', beside)})", SpanStyle.Quiet));
            }

            text = string.Empty;
        }

        return shown;
    }
}
