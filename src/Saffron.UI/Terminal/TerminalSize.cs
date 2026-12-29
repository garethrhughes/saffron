using Saffron.Contracts.Windowing;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Terminal;

/// <summary>How high the user made the drawer (feature 0044, AC-2; DQ-9), one per window.</summary>
public sealed class TerminalSize(IWindowSizes? sizes, IUiDispatcher ui, TimeProvider? time = null)
    : KeptSize(sizes is null ? null : sizes.ReadTerminalHeightAsync, sizes is null ? null : sizes.SetTerminalHeightAsync, ui, time)
{
    /// <summary>
    /// The height drawn: at least 140, at most 60 % of the window, and no more than leaves <paramref name="room"/> to the composer and the thread, but
    /// never under 140 (AC-2).
    /// </summary>
    /// <param name="chosen">What the user chose, or null.</param>
    /// <param name="window">The window's height.</param>
    /// <param name="room">What the column has left for the drawer.</param>
    public static double Drawn(double? chosen, double window, double room) =>
        Math.Round(Math.Max(Metrics.Terminal.MinHeight, Math.Min(chosen ?? Metrics.Terminal.DefaultHeight, Math.Min(window * Metrics.Terminal.MostOfWindow, room))));

    /// <summary>A height the user takes the splitter to: no further than the window can show.</summary>
    public static double Reach(double height, double window) =>
        Math.Clamp(Math.Round(height), Metrics.Terminal.MinHeight, Math.Max(Metrics.Terminal.MinHeight, window * Metrics.Terminal.MostOfWindow));
}
