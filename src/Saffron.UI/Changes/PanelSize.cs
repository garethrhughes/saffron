using Saffron.Contracts.Windowing;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Changes;

/// <summary>How wide the user made the panel at the thread's right (feature 0050, AC-5; DQ-71), one per window: the same for its every view.</summary>
public sealed class PanelSize(IWindowSizes? sizes, IUiDispatcher ui, TimeProvider? time = null)
    : KeptSize(sizes is null ? null : sizes.ReadPanelWidthAsync, sizes is null ? null : sizes.SetPanelWidthAsync, ui, time)
{
    /// <summary>A width the user takes the edge to: 360 to 640, and no more than leaves the thread its own least width in <paramref name="area"/>.</summary>
    public static double Reach(double width, double area) => Math.Clamp(Math.Round(width), Metrics.DiffPanel.MinimumWidth, Metrics.DiffPanel.MostWidthIn(area));
}
