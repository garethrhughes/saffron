using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// The width each part of the workflow strip takes as drawn (StagesDetails). A part that is not there is 0 and takes no
/// gap: the sentence outside a loop, the round outside a loop, Open report before a report is written.
/// </summary>
/// <param name="Label">"Workflow".</param>
/// <param name="Pills">Every pill and the rules between them, laid out in one line.</param>
public sealed record StripWidths(double Label, double Pills, double Sentence, double Round, double Switch, double Report);

/// <summary>Whether the loop's sentence shows, and how wide the pills' box is (less than <see cref="StripWidths.Pills"/>: it scrolls).</summary>
public sealed record StripFitResult(bool ShowsSentence, double PillsWidth);

/// <summary>
/// DQ-189: the strip is a flex row with 10 between its parts and a spacer before the round. As it narrows the loop's
/// sentence goes first, into the round's tooltip; then only the pills give way, in a box that scrolls sideways. "Workflow",
/// the round, the divider and the switch never move. The arithmetic has no view in it, so it is tested on its own.
/// </summary>
public static class WorkflowStripFit
{
    /// <param name="widths">Each part's width as drawn.</param>
    /// <param name="available">The strip's width inside its padding.</param>
    public static StripFitResult Choose(StripWidths widths, double available)
    {
        ArgumentNullException.ThrowIfNull(widths);

        // The spacer between the left-hand parts and the round has a gap on each side.
        double withSentence = Row(widths, widths.Pills, widths.Sentence) + Metrics.WorkflowStrip.Gap;
        if (widths.Sentence > 0 && withSentence <= available)
        {
            return new StripFitResult(ShowsSentence: true, widths.Pills);
        }

        double withoutSentence = Row(widths, widths.Pills, sentence: 0) + Metrics.WorkflowStrip.Gap;
        if (withoutSentence <= available)
        {
            return new StripFitResult(ShowsSentence: false, widths.Pills);
        }

        // The pills' box takes the rest (flex: 1, no spacer), never more than the pills need and never less than nothing.
        double others = Row(widths, pills: 0, sentence: 0);
        return new StripFitResult(ShowsSentence: false, Math.Clamp(available - others, 0, widths.Pills));
    }

    // Every part but the pills' own width, with a gap between each two parts; the pills' box always counts as a part.
    private static double Row(StripWidths widths, double pills, double sentence)
    {
        double[] parts = [widths.Label, sentence, widths.Round, Metrics.WorkflowStrip.DividerWidth, widths.Switch, widths.Report];
        double[] present = [.. parts.Where(width => width > 0)];
        return pills + present.Sum() + (present.Length * Metrics.WorkflowStrip.Gap);
    }
}
