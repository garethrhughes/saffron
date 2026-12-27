using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>Puts a sentence's runs in a label: plain ones in the label's own look, a literal in Geist Mono. A screen reader gets the sentence whole.</summary>
internal static class RunsText
{
    public static void Show(Label label, IReadOnlyList<DialogRun> runs, double literalSize, string literalInk)
    {
        string whole = string.Concat(runs.Select(run => run.Text));
        SemanticProperties.SetDescription(label, whole);
        if (runs.All(run => run.Style == DialogRunStyle.Plain))
        {
            label.FormattedText = null;
            label.Text = whole;
            return;
        }

        FormattedString words = new();
        foreach (DialogRun run in runs)
        {
            Span span = new() { Text = run.Text };
            if (run.Style == DialogRunStyle.Strong)
            {
                span.FontFamily = Fonts.Geist600;
            }
            else if (run.Style == DialogRunStyle.Warn)
            {
                span.SetDynamicResource(Span.TextColorProperty, "Color.Warn");
            }
            else if (run.Style != DialogRunStyle.Plain)
            {
                span.FontFamily = Fonts.GeistMono400;
                span.FontSize = literalSize;
                span.SetDynamicResource(Span.TextColorProperty, literalInk);
            }

            words.Spans.Add(span);
        }

        label.FormattedText = words;
    }
}
