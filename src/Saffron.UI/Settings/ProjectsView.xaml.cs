using Microsoft.Maui.Controls;
using Saffron.UI.Commits;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ProjectsView : ContentView, IRuleMenuHost
{
    public ProjectsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitContent();
    }

    /// <summary>The rule's list of agents opens under the button that asked for it.</summary>
    public void PlaceRuleMenu(VisualElement beside) => RuleMenu.Anchor = beside;

    private void OnChoosePlace(object? sender, EventArgs args) => PlaceMenu.Anchor = (VisualElement)sender!;

    // The frame's column is 760 wide and starts at the left; a narrower window gets what there is.
    private void FitContent()
    {
        if (Width <= 0)
        {
            return;
        }

        double gutters = 2 * Metrics.Providers.ContentPadding;
        double column = Math.Min(Metrics.Providers.ContentMaxWidth, Width - gutters);
        Title.WidthRequest = column;
        Sections.WidthRequest = column + gutters;
    }
}
