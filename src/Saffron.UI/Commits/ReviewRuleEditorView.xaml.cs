using Microsoft.Maui.Controls;

namespace Saffron.UI.Commits;

/// <summary>The page the review rule's editor stands in: it draws the open list of agents (<see cref="ReviewRuleEditor.Menu"/>) over itself, beside the row's button.</summary>
public interface IRuleMenuHost
{
    void PlaceRuleMenu(VisualElement beside);
}

/// <summary>The review rule in rows (feature 0047, round B; DQ-218).</summary>
public sealed partial class ReviewRuleEditorView : ContentView
{
    public ReviewRuleEditorView()
    {
        InitializeComponent();
    }

    private void OnChoose(object? sender, EventArgs args)
    {
        for (Element? parent = Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IRuleMenuHost host)
            {
                host.PlaceRuleMenu((VisualElement)sender!);
                return;
            }
        }
    }
}
