using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// "Copied", beside a table, or over the top right of one as wide as its row, for a moment after Ctrl+C on it (feature 0047, DQ-367, DQ-518). It never says what was copied (G-S17), and takes no press. A screen
/// reader hears of the copy from the thread, as of every other (<c>ThreadSelection.Announced</c>), so this isn't said again.
/// </summary>
internal sealed class CopiedMark : Border
{
    public const string Words = "Copied";

    public CopiedMark()
    {
        InputTransparent = true;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReplyTable.CopiedRadius };
        Padding = Metrics.ReplyTable.CopiedPadding;
        SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
        Label words = new() { Text = Words };
        words.SetDynamicResource(StyleProperty, TextStyles.Hint);
        words.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Content = words;
        DesignId.SetId(this, "span:Copied");
        AutomationProperties.SetIsInAccessibleTree(this, false);
        AutomationProperties.SetExcludedWithChildren(this, true);
    }
}
