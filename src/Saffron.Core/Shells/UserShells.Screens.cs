using Saffron.Contracts.Shells;

namespace Saffron.Core.Shells;

/// <summary>What the user does in a shell, handed to its terminal. A shell that is gone takes nothing.</summary>
internal sealed partial class UserShells
{
    public IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, CancellationToken cancellationToken) =>
        Find(shell)?.Terminal.ObserveAsync(cancellationToken) ?? AsyncEnumerable.Empty<ShellFrame>();

    public IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(ShellId shell, CancellationToken cancellationToken) =>
        Find(shell)?.Terminal.ObserveSpokenAsync(cancellationToken) ?? AsyncEnumerable.Empty<ShellSpoken>();

    public void UseColours(ShellColours colours)
    {
        ArgumentNullException.ThrowIfNull(colours);
        List<Shell> open;
        lock (_gate)
        {
            _colours = colours;
            open = [.. _shells.Values];
        }

        open.ForEach(shell => shell.Terminal.UseColours(colours));
    }

    public void Resize(ShellId shell, ShellSize size)
    {
        if (Find(shell)?.Terminal is not { } terminal)
        {
            return;
        }

        int before = terminal.Columns;
        terminal.Resize(Within(size));
        if (terminal.Columns != before)
        {
            lock (_gate)
            {
                _shareChanges++;
            }

            ShareScrollback();
        }
    }

    public void SetFocus(ShellId shell, bool focused) => Find(shell)?.Terminal.SetFocus(focused);

    public void SendKey(ShellId shell, ShellKey key) => Find(shell)?.Terminal.SendKey(key);

    public void SendText(ShellId shell, string text) => Find(shell)?.Terminal.SendText(text);

    public void SendMouse(ShellId shell, ShellMouse mouse) => Find(shell)?.Terminal.SendMouse(mouse);

    public void SendWheel(ShellId shell, int lines, int column, int row, ShellModifiers modifiers) => Find(shell)?.Terminal.SendWheel(lines, column, row, modifiers);

    public Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken) =>
        Find(shell)?.Terminal.PasteAsync(text, cancellationToken) ?? Task.FromResult<ShellPasteResult>(new ShellPasteRefused(ShellPasteRefusal.Ended));

    public Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken) =>
        Find(shell)?.Terminal.ConfirmPasteAsync(question, cancellationToken) ?? Task.FromResult<ShellPasteResult>(new ShellPasteRefused(ShellPasteRefusal.Ended));

    public void ScrollBy(ShellId shell, int lines) => Find(shell)?.Terminal.ScrollBy(lines);

    public void ScrollToLine(ShellId shell, long layout, long line) => Find(shell)?.Terminal.ScrollToLine(layout, line);

    public void ScrollToEnd(ShellId shell) => Find(shell)?.Terminal.ScrollToEnd();

    public void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit) => Find(shell)?.Terminal.BeginSelection(at, unit);

    public void ExtendSelection(ShellId shell, ShellPoint until) => Find(shell)?.Terminal.ExtendSelection(until);

    public void SelectAll(ShellId shell) => Find(shell)?.Terminal.SelectAll();

    public void ClearSelection(ShellId shell) => Find(shell)?.Terminal.ClearSelection();

    public Task<ShellSelectionText?> ReadSelectionAsync(ShellId shell, long selection, ShellTextFor use, CancellationToken cancellationToken) =>
        Find(shell)?.Terminal.ReadSelectionAsync(selection, use, cancellationToken) ?? Task.FromResult<ShellSelectionText?>(null);
}
