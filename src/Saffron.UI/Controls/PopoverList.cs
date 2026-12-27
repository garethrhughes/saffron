using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Saffron.UI.Controls;

/// <summary>
/// The rows a <see cref="Popover"/> shows and its filter (DQ-48): a list of more than <see cref="FilterThreshold"/>
/// choices gets a filter field at its top, and an owner can ask for one always (the base list). Filtering keeps the
/// choices whose words contain the text, ignoring case, the pinned ones, the section labels that still head one, and a note about one of them.
/// </summary>
public sealed partial class PopoverList : ObservableObject
{
    /// <summary>A list with more choices than this has a filter.</summary>
    public const int FilterThreshold = 8;

    private IReadOnlyList<PopoverItem> _all = [];

    /// <summary>The list's accessible name ("Projects", "Base branch").</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowsFilter { get; private set; }

    /// <summary>The surface's width when the list has one of its own (the agent chip's, WorkflowRows); null sizes it to its rows.</summary>
    [ObservableProperty]
    public partial double? Width { get; private set; }

    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    /// <summary>The rows drawn now, top to bottom.</summary>
    public ObservableCollection<PopoverItem> Shown { get; } = [];

    /// <summary>Fills the list afresh: the filter is emptied.</summary>
    public void Show(string title, IEnumerable<PopoverItem> items, bool alwaysFilter = false, double? width = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        _all = [.. items];
        Title = title;
        Width = width;
        ShowsFilter = alwaysFilter || _all.Count(item => item.IsOption) > FilterThreshold;
        if (FilterText.Length > 0)
        {
            FilterText = string.Empty;
        }
        else
        {
            Refill();
        }
    }

    /// <summary>Empties the list, as when its popover closes.</summary>
    public void Clear()
    {
        _all = [];
        FilterText = string.Empty;
        Shown.Clear();
    }

    partial void OnFilterTextChanged(string value) => Refill();

    private void Refill()
    {
        Shown.Clear();
        foreach (PopoverItem item in Filtered(_all, FilterText.Trim()))
        {
            Shown.Add(item);
        }
    }

    private static IEnumerable<PopoverItem> Filtered(IReadOnlyList<PopoverItem> items, string filter)
    {
        if (filter.Length == 0)
        {
            return items;
        }

        List<PopoverItem> kept = [];
        PopoverItem? section = null;
        foreach (PopoverItem item in items)
        {
            if (item.IsSection)
            {
                section = item;
            }
            else if (item.IsAbout(kept))
            {
                kept.Add(item);
            }
            else if (item.IsOption && (item.IsPinned || item.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                if (section is not null)
                {
                    kept.Add(section);
                    section = null;
                }

                kept.Add(item);
            }
        }

        return kept;
    }
}
