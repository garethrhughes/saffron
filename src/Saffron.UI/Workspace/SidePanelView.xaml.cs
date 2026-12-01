using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Workspace;

public sealed partial class SidePanelView : ContentView
{
    public SidePanelView()
    {
        InitializeComponent();
    }

    // DQ-23: a started thread's row has a context menu with Delete thread…. It is built here with the row's own command:
    // on the GTK backend a flyout item declared in XAML gets no binding context, so a bound command never runs.
    private void OnThreadRowBound(object? sender, EventArgs args)
    {
        if (sender is not ContentButton row)
        {
            return;
        }

        FlyoutBase.SetContextFlyout(row, row.BindingContext is SidePanelEntry { DeleteCommand: { } delete }
            ? new MenuFlyout { new MenuFlyoutItem { Text = PlaceSentences.DeleteThreadItem, Command = delete } }
            : null);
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
