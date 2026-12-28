using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>
/// The menu of a thread's text (feature 0048, part 2): its entries, and where it opens. It is told what to copy, never what the text is, and its words are fixed (AC-8c).
/// Opened by <see cref="ThreadSelector"/> alone. UI thread only.
/// </summary>
public sealed partial class ThreadTextMenu : ObservableObject
{
    [ObservableProperty]
    public partial IReadOnlyList<PopupMenuItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>Where its corner is wanted, from the corner of <see cref="Over"/>.</summary>
    public Point At { get; private set; }

    /// <summary>The place that it is opened on: a thread's list, its Changes, a stage's detail, a dialog.</summary>
    internal View? Over { get; private set; }

    /// <summary>Whether the keyboard is in its view. Set by that view; without it, it is taken to be.</summary>
    internal Func<bool>? HasKeys { get; set; }

    /// <summary>What a screen reader is to hear: why an entry does nothing.</summary>
    internal event Action<string>? Announced;

    /// <summary>Told as it is about to go, while it still has the keyboard: whether that is to go back to where it was.</summary>
    internal event Action<bool>? Closing;

    internal void Open(IReadOnlyList<PopupMenuItem> items, Point at, View? over = null)
    {
        Over = over;
        At = at;
        Items = [.. items.Select(item => item with { Command = new RelayCommand(() => Choose(item)) })];
        IsOpen = true;
    }

    /// <summary>A press anywhere else.</summary>
    [RelayCommand]
    public void Close() => Close(givesKeysBack: true);

    /// <param name="givesKeysBack">False when something else has come that takes them, as a dialog.</param>
    internal void Close(bool givesKeysBack)
    {
        if (IsOpen)
        {
            Closing?.Invoke(givesKeysBack);
            IsOpen = false;
        }
    }

    /// <summary>The key of an entry, pressed while the menu is open: as if it was chosen. Any other of these does nothing.</summary>
    internal void Take(string keyCap)
    {
        if (Items.FirstOrDefault(item => item.KeyCap == keyCap) is { } item)
        {
            item.Command.Execute(null);
        }
    }

    private void Choose(PopupMenuItem item)
    {
        // A dimmed one says why, and does nothing (AC-8c).
        if (item.DimmedBecause is { } reason)
        {
            Announced?.Invoke(reason);
            return;
        }

        Close();
        item.Command.Execute(null);
    }
}
