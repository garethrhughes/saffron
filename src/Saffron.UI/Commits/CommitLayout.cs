using Saffron.UI.Design;

namespace Saffron.UI.Commits;

/// <summary>The Commit panel's sizes that depend on its height (review of stream C, minor 9).</summary>
public static class CommitLayout
{
    /// <summary>The strip over the footer's greatest height in a panel this tall, with this much above the body and this footer.</summary>
    /// <remarks>
    /// The body keeps <see cref="Metrics.CommitPanel.BodyFloor"/> so the message box stays in sight; past that the strip scrolls itself,
    /// never shorter than <see cref="Metrics.CommitPanel.StatusFloor"/>.
    /// </remarks>
    public static double StatusMaximum(double panel, double above, double footer) =>
        Math.Max(panel - above - footer - Metrics.CommitPanel.Rule - Metrics.CommitPanel.BodyFloor, Metrics.CommitPanel.StatusFloor);
}
