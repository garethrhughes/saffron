using Microsoft.Maui.Controls;

namespace Saffron.UI.Commits;

/// <summary>The review rule in the Commit panel (feature 0020; feature 0047, round B).</summary>
public sealed partial class ReviewRuleSection : ContentView
{
    public ReviewRuleSection()
    {
        InitializeComponent();
    }

    /// <summary>The rule's rows, once Change is pressed.</summary>
    internal ReviewRuleEditorView Editor => EditorView;
}
