using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>Puts a block's or a cell's spans on a label (feature 0041). A link is its text with its address after it: nothing here can be pressed.</summary>
internal static class ReplyText
{
    public static string Plain(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(span => span.Text));

    /// <param name="codeSize">The size of code among the words.</param>
    public static void Show(Label label, IReadOnlyList<TextSpan> spans, double codeSize = Metrics.Transcript.InlineCodeSize)
    {
        IReadOnlyList<TextSpan> shown = WithAddresses(spans);
        if (shown.All(span => span.Style == SpanStyle.None))
        {
            label.FormattedText = null;
            label.Text = Plain(shown);
            return;
        }

        FormattedString formatted = new();
        foreach (TextSpan span in shown)
        {
            formatted.Spans.Add(Run(span, codeSize));
        }

        label.FormattedText = formatted;
    }

    /// <summary>Nothing of a reply is kept in a label that shows none of it.</summary>
    public static void Clear(Label label)
    {
        label.FormattedText = null;
        label.Text = string.Empty;
        SemanticProperties.SetDescription(label, null);
    }

    private static Span Run(TextSpan span, double codeSize)
    {
        Span run = new() { Text = span.Text };
        if (span.Style.HasFlag(SpanStyle.Code))
        {
            run.FontFamily = span.Style.HasFlag(SpanStyle.Strong) ? Fonts.GeistMono600 : Fonts.GeistMono400;
            run.FontSize = codeSize;
            run.SetDynamicResource(Span.TextColorProperty, "Color.Accent");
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

            string title = link.Title is null ? string.Empty : $" \"{link.Title}\"";
            if (title.Length > 0 || text != link.Address)
            {
                shown.Add(new TextSpan($" ({link.Address}{title})"));
            }

            text = string.Empty;
        }

        return shown;
    }
}
