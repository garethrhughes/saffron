using Microsoft.Maui;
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

        // What is over goes in the space at the right. A width asked for would not do: the GTK backend measures what is inside at the width there is, not at the one asked
        // for, and a sentence that wraps only at the smaller one then lies over what is under it.
        double space = Metrics.Providers.ContentPadding;
        double column = Math.Min(Metrics.Providers.ContentMaxWidth, Width - (2 * space));
        double rest = Width - (2 * space) - column;
        Title.WidthRequest = column;
        Sections.Padding = new Thickness(space, space, space + rest, space);
    }
}
