using Microsoft.Maui.Controls;

namespace Saffron.UI.Workspace;

public sealed partial class SidePanelView : ContentView
{
    public SidePanelView()
    {
        InitializeComponent();
    }
}

/// <summary>Picks the side panel's row template from the entry's kind.</summary>
public sealed class SidePanelTemplateSelector : DataTemplateSelector
{
    public DataTemplate? SectionLabel { get; set; }

    public DataTemplate? EmptyNote { get; set; }

    public DataTemplate? ScratchpadThread { get; set; }

    public DataTemplate? Project { get; set; }

    public DataTemplate? ProjectThread { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) => ((SidePanelEntry)item).Kind switch
    {
        SidePanelEntryKind.SectionLabel => SectionLabel!,
        SidePanelEntryKind.EmptyNote => EmptyNote!,
        SidePanelEntryKind.ScratchpadThread => ScratchpadThread!,
        SidePanelEntryKind.Project => Project!,
        _ => ProjectThread!,
    };
}
