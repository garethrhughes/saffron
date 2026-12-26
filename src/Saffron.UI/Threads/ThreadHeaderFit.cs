using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>What has given way in the thread header, in the order DQ-80 gives (frame ThreadHeader).</summary>
public enum HeaderFit
{
    /// <summary>Everything shows.</summary>
    Full,

    /// <summary>The title is cut at its end, down to 120 px.</summary>
    TitleCut,

    /// <summary>The location chip is its icon, Working its dot, and Terminal and Events are in the ⋯ menu.</summary>
    Compact,

    /// <summary>Changes is the panel icon too.</summary>
    ChangesIcon,
}

/// <summary>
/// The width each part of the header takes as drawn, in full and as it gives way. A part that is not there is 0 and
/// takes no gap: Working while the thread does not work, Pause while it cannot be paused, Terminal once it is in the ⋯ menu.
/// </summary>
public sealed record HeaderWidths(
    double Title, double Chip, double ChipIcon, double Activity, double ActivityDot, double Pause, double Changes, double ChangesIcon, double More, double Terminal = 0);

/// <summary>How far the header has given way, and the width the title is given.</summary>
public sealed record HeaderFitResult(HeaderFit Fit, double TitleWidth);

/// <summary>
/// DQ-80: the header is a flex row with a 12 px gap and an 8 px spacer before the buttons. As it narrows the title is cut
/// to 120 px first; then the chip, Working and Terminal give way; last Changes. Pause and ⋯ never move, and nothing is
/// drawn over anything else. The arithmetic has no view in it, so it is tested on its own.
/// </summary>
public static class ThreadHeaderFit
{
    /// <param name="widths">Each part's widths as drawn.</param>
    /// <param name="available">The header's width inside its padding.</param>
    public static HeaderFitResult Choose(HeaderWidths widths, double available)
    {
        ArgumentNullException.ThrowIfNull(widths);
        double shortest = Math.Min(widths.Title, Metrics.ThreadHeader.TitleMinWidth);
        double full = Others(widths, HeaderFit.Full);
        if (widths.Title + full <= available)
        {
            return new HeaderFitResult(HeaderFit.Full, widths.Title);
        }

        if (shortest + full <= available)
        {
            return new HeaderFitResult(HeaderFit.TitleCut, available - full);
        }

        double compact = Others(widths, HeaderFit.Compact);
        HeaderFit fit = shortest + compact <= available ? HeaderFit.Compact : HeaderFit.ChangesIcon;
        double title = Math.Min(widths.Title, available - Others(widths, fit));
        return new HeaderFitResult(fit, Math.Max(0, title));
    }

    // Every part but the title at this step, with a gap after the title and between each two parts.
    private static double Others(HeaderWidths widths, HeaderFit fit)
    {
        bool compact = fit >= HeaderFit.Compact;
        double[] parts =
        [
            compact ? widths.ChipIcon : widths.Chip,
            compact ? widths.ActivityDot : widths.Activity,
            Metrics.ThreadHeader.SpacerMinWidth,
            widths.Pause,
            fit == HeaderFit.ChangesIcon ? widths.ChangesIcon : widths.Changes,
            compact ? 0 : widths.Terminal,
            widths.More,
        ];
        double[] present = [.. parts.Where(width => width > 0)];
        return present.Sum() + (present.Length * Metrics.ThreadHeader.Gap);
    }
}
