using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using HeadingView = Saffron.UI.Workspace.AllThreadsRowTemplate.HeadingView;
using ThreadRowView = Saffron.UI.Workspace.AllThreadsRowTemplate.ThreadRowView;

namespace Saffron.UI.Workspace;

/// <summary>
/// Keeps keyboard focus in All threads' list when its rows move (feature 0037, AC-12): a row that moves is drawn by another view,
/// and the platform drops the focus of the one that is hidden. The focus goes to the same button of the thread's row where it now
/// is, or, when the row has gone or is out of view, to the row now in its place: that row's own button, which opens the thread,
/// never its Retry, so that Enter pressed twice acts on one thread. Resume, on the Queued heading (AC-18), is kept the same way;
/// once it has gone, the focus goes to the first row under it.
/// </summary>
/// <remarks>
/// The focus moves a turn later, once the new view has been laid out. Views are pooled, so which view has the thread is asked then,
/// not when the rows moved, and nothing is done if the list was left or something else took the focus meanwhile.
/// </remarks>
internal sealed class AllThreadsFocus(VirtualList list)
{
    private Held? _held;

    // True once the line that had the focus was hidden: the platform dropped its focus then, though it says so only later.
    private bool _dropped;
    private View? _view;

    /// <summary>Lines are about to move: which line has the focus, if one has.</summary>
    public void BeforeMove(VirtualRows<AllThreadsEntry> rows)
    {
        if (_held is { } waiting && !IsTaken(waiting.From))
        {
            // The rows move again before the focus has followed the first move: it is still this line's.
            _held = IndexOf(rows, waiting.Line) is >= 0 and var now ? waiting with { Index = now } : waiting;
            return;
        }

        _held = null;
        _dropped = false;
        ContentButton? focused = ContentButton.KeyboardFocused;
        for (Element? at = focused; at is not null; at = at.Parent)
        {
            (AllThreadsEntry? line, bool onAction) = at switch
            {
                ThreadRowView row => ((AllThreadsEntry?)row.Thread, ReferenceEquals(focused, row.ActionButton)),
                HeadingView heading => (heading.Heading, true),
                _ => (null, false),
            };
            if (line is not null)
            {
                _held = new Held(line, IndexOf(rows, line), onAction, focused!);
                _view = (View)at;
                _view.PropertyChanged += OnRowChanged;
                return;
            }
        }
    }

    /// <summary>They have moved: the focus follows in the next turn, unless it is where it should be.</summary>
    public void AfterMove(VirtualRows<AllThreadsEntry> rows)
    {
        if (_view is not null)
        {
            _view.PropertyChanged -= OnRowChanged;
            _view = null;
        }

        if (_held is not { } held)
        {
            return;
        }

        if (Target(rows, held) is not { } button || (!_dropped && ReferenceEquals(button, ContentButton.KeyboardFocused)))
        {
            _held = null;
            return;
        }

        list.Dispatcher.Dispatch(() => Follow(rows));
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args) =>
        _dropped |= args.PropertyName == nameof(View.IsVisible) && sender is View { IsVisible: false };

    private void Follow(VirtualRows<AllThreadsEntry> rows)
    {
        if (_held is not { } held)
        {
            return;
        }

        _held = null;
        if (list.IsVisible && !IsTaken(held.From))
        {
            Target(rows, held)?.Focus();
        }
    }

    private ContentButton? Target(VirtualRows<AllThreadsEntry> rows, Held held)
    {
        switch (list.RealisedViewAt(IndexOf(rows, held.Line)))
        {
            case ThreadRowView row when ReferenceEquals(row.Thread, held.Line):
                return held.OnAction ? row.ActionButton : row.OpenButton;
            case HeadingView { Heading.IsPaused: true } heading when ReferenceEquals(heading.Heading, held.Line):
                return heading.ResumeButton;
        }

        return Enumerable.Range(held.Index, Math.Max(0, rows.Count - held.Index)).Concat(Enumerable.Range(0, Math.Min(held.Index, rows.Count)).Reverse())
            .Select(RowAt).FirstOrDefault(near => near is not null)?.OpenButton;
    }

    /// <summary>Something other than the button that had the focus has it now: another button, a keyboard stop or a text field.</summary>
    private bool IsTaken(ContentButton from) =>
        (ContentButton.KeyboardFocused is { } button && !ReferenceEquals(button, from))
        || KeyboardStop.Focused is not null
        || (list.Window is IVisualTreeElement window && window.GetVisualTreeDescendants().Any(element => element is InputView { IsFocused: true }));

    private static int IndexOf(VirtualRows<AllThreadsEntry> rows, AllThreadsEntry entry) => rows.LastIndexOf(line => ReferenceEquals(line, entry));

    private ThreadRowView? RowAt(int index) => list.RealisedViewAt(index) as ThreadRowView;

    /// <param name="Index">Where it was before the last move.</param>
    /// <param name="OnAction">The line's own button had the focus, not the row.</param>
    /// <param name="From">The button that had it.</param>
    private sealed record Held(AllThreadsEntry Line, int Index, bool OnAction, ContentButton From);
}
