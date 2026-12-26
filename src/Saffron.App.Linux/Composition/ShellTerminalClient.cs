using Saffron.Contracts.Shells;
using Saffron.Platform.Linux.Terminal;
using Saffron.UI.Design;
using Saffron.UI.Terminal;

namespace Saffron.App.Linux.Composition;

/// <summary>Joins the UI's view of a shell to its GTK widget (feature 0045): neither project sees the other.</summary>
internal sealed class ShellTerminalClient(ShellTerminal view) : ITerminalClient
{
    public static TerminalAdapter<ShellTerminal> Adapter { get; } = new(
        new TerminalMetrics(
            Fonts.Face(Fonts.GeistMono400).Family, Metrics.Terminal.FontSize, Metrics.Terminal.TextPadding.Left, Metrics.Terminal.TextPadding.Top, ShellGrid.ColumnWidth, Metrics.Terminal.LineHeight,
            ShellGrid.RowTop, Metrics.Terminal.ShellCursorWidth, Metrics.Terminal.ShellCursorHeight, Metrics.Terminal.ShellCursorLine, Metrics.Terminal.ShellCursorRing, Metrics.Terminal.ShellLine,
            Metrics.Composer.ScrollBarRadius),
        view => new ShellTerminalClient(view));

    public void Attach(ITerminalWidget? widget) => view.Attach(widget is null ? null : new Surface(widget));

    public void Drawn() => view.Drawn();

    public void Sized(double width, double height) => view.Sized(width, height);

    public void SetKeys(bool here) => view.SetKeys(here);

    public void Pressed(ShellKey key) => view.Pressed(key);

    public void Typed(string text) => view.Typed(text);

    public void MenuPressed() => view.MenuPressed();

    public void PressedAt(double x, double y, ShellMouseButton button, int presses, ShellModifiers modifiers) => view.PressedAt(x, y, button, presses, modifiers);

    public void MovedTo(double x, double y, ShellModifiers modifiers) => view.MovedTo(x, y, modifiers);

    public void LetGoAt(double x, double y, ShellMouseButton button, ShellModifiers modifiers) => view.LetGoAt(x, y, button, modifiers);

    public void Wheeled(double lines, double x, double y, ShellModifiers modifiers) => view.Wheeled(lines, x, y, modifiers);

    public void Dropped(string text) => view.Dropped(text);

    public void Read() => view.Read();

    private sealed class Surface(ITerminalWidget widget) : IShellSurface
    {
        private ShellLook? _look;
        private TerminalLook? _drawnIn;

        public void Show(ShellPicture picture)
        {
            ShellLook look = picture.Look;
            if (_drawnIn is null || !ReferenceEquals(_look, look))
            {
                _look = look;
                _drawnIn = new TerminalLook(look.Inks, look.Grounds, look.Foreground, look.Background, look.Cursor, look.Selection, look.SelectedText, look.ScrollThumb);
            }

            widget.Show(new TerminalPicture(picture.Frame, _drawnIn, picture.Thumb));
        }

        public void Clear() => widget.Clear();

        public void Speak(ShellSpoken spoken) => widget.Speak(spoken);

        public bool TakeFocus() => widget.TakeFocus();

        public Task<string?> ReadAsync(ShellClipboard clipboard, CancellationToken cancellationToken) => widget.ReadAsync(clipboard == ShellClipboard.Selected, cancellationToken);

        public void Write(ShellClipboard clipboard, string text) => widget.Write(clipboard == ShellClipboard.Selected, text);

        public void WatchFailed(string type) => widget.WatchFailed(type);

        public void NotReleased() => widget.NotReleased();
    }
}
