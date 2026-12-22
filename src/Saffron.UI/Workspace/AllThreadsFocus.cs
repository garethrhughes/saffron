using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using ThreadRowView = Saffron.UI.Workspace.AllThreadsRowTemplate.ThreadRowView;

namespace Saffron.UI.Workspace;

/// <summary>
/// Keeps keyboard focus in All threads' list when its rows move (feature 0037, AC-12): a row that moves is drawn by another view,
/// and the platform drops the focus of the one that is hidden. The focus goes to the same button of the thread's row where it now
/// is, or, when the row has gone or is out of view, to the row now in its place: that row's own button, which opens the thread,
/// never its Retry, so that Enter pressed twice acts on one thread.
/// </summary>
internal sealed class AllThreadsFocus(VirtualList list)
{
    private (AllThreadsThread Thread, int Index, bool OnAction)? _held;

    /// <summary>Lines are about to move: which row has the focus, if one has.</summary>
    public void BeforeMove(VirtualRows<AllThreadsEntry> rows)
    {
        _held = null;
        ContentButton? focused = ContentButton.KeyboardFocused;
        for (Element? at = focused; at is not null; at = at.Parent)
        {
            if (at is ThreadRowView { Thread: { } thread } view)
            {
                _held = (thread, rows.LastIndexOf(line => ReferenceEquals(line, thread)), ReferenceEquals(focused, view.ActionButton));
                return;
            }
        }
    }

    /// <summary>They have moved: the focus follows, once the new view has been laid out.</summary>
    public void AfterMove(VirtualRows<AllThreadsEntry> rows)
    {
        if (_held is not var (thread, index, onAction))
        {
            return;
        }

        _held = null;
        ContentButton? button = RowAt(rows.LastIndexOf(line => ReferenceEquals(line, thread))) is { } row ? (onAction ? row.ActionButton : row.OpenButton)
            : Enumerable.Range(index, Math.Max(0, rows.Count - index)).Concat(Enumerable.Range(0, Math.Min(index, rows.Count)).Reverse())
                .Select(RowAt).FirstOrDefault(near => near is not null)?.OpenButton;
        if (button is not null)
        {
            list.Dispatcher.Dispatch(() => button.Focus());
        }
    }

    private ThreadRowView? RowAt(int index) => list.RealisedViewAt(index) as ThreadRowView;
}
