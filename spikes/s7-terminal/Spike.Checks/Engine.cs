using XTerm.Options;

namespace Spike.Terminal;

/// <summary>XTerm.NET set up the way Saffron would: 10,000 lines, the frame's colours, and everything a program could reach out with turned off.</summary>
public static class Engine
{
    // Black to white, then bright black to bright white, from the dark theme's tokens (the spike's own mapping).
    public static readonly string[] Palette =
    [
        "#1b1e24", "#e06c75", "#98c379", "#e5c07b", "#61afef", "#c678dd", "#56b6c2", "#abb2bf",
        "#6e7177", "#e06c75", "#98c379", "#e5c07b", "#61afef", "#c678dd", "#56b6c2", "#d7dce5",
    ];
    public const string Foreground = "#abb2bf", Background = "#21252b", Cursor = "#d7dce5", Selection = "#61afef";

    public static TerminalOptions Options(int cols, int rows, bool locked = true)
    {
        var o = new TerminalOptions { Cols = cols, Rows = rows, Scrollback = 10_000, TermName = "xterm-256color" };
        string[] p = Palette;
        o.Theme = new ThemeOptions
        {
            Foreground = Foreground, Background = Background, Cursor = Cursor,
            Black = p[0], Red = p[1], Green = p[2], Yellow = p[3], Blue = p[4], Magenta = p[5], Cyan = p[6], White = p[7],
            BrightBlack = p[8], BrightRed = p[9], BrightGreen = p[10], BrightYellow = p[11], BrightBlue = p[12], BrightMagenta = p[13], BrightCyan = p[14], BrightWhite = p[15],
        };
        if (locked)
        {
            o.ClipboardWriteEnabled = o.ClipboardReadEnabled = false;
            o.KittyNotificationsEnabled = o.KittyGraphicsEnabled = o.ITerm2ImagesEnabled = o.SixelEnabled = false;
            o.PointerShapesEnabled = o.ChecksumReportsEnabled = o.AllowPasteControls = false;
            o.WindowOptions = new WindowOptions(); // every window operation and report off
        }
        return o;
    }
}
