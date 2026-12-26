using System.Globalization;
using Saffron.Contracts.Shells;
using XTerm.Options;

namespace Saffron.Terminal;

/// <summary>
/// The engine with everything off that a program could reach out of its terminal with (feature 0045, AC-13), each by name, whatever the engine's own default is. It is the second lock:
/// <see cref="OutputFilter"/> lets none of it through. A test fails when a new version has a switch or an event that isn't decided on here.
/// </summary>
internal static class EngineSwitches
{
    /// <summary>What <c>TERM</c> is, and what the engine says it is when it is asked.</summary>
    public const string TerminalName = "xterm-256color";

    public static TerminalOptions Create(ShellSize size, int scrollbackLines) => new()
    {
        Cols = size.Columns,
        Rows = size.Rows,
        Scrollback = scrollbackLines,
        TermName = TerminalName,
        ConvertEol = false,
        Wraparound = true,

        // The clipboard, notifications, pictures and files.
        ClipboardWriteEnabled = false,
        ClipboardReadEnabled = false,
        KittyNotificationsEnabled = false,
        KittyGraphicsEnabled = false,
        ITerm2ImagesEnabled = false,
        SixelEnabled = false,

        // The pointer, the window, and reading back what is on the screen.
        PointerShapesEnabled = false,
        ChecksumReportsEnabled = false,
        WindowOptions = new WindowOptions(),

        // What is typed and pasted is Saffron's to write.
        AllowPasteControls = false,
        KeyboardActionModeAllowed = false,
        KittyKeyboardEnabled = false,
        EnquiryResponse = string.Empty,
        BellSound = false,
        BellStyle = BellStyle.None,

        // Nothing of these is kept should a sequence reach the engine all the same.
        MaxClipboardBytes = 0,
        MaxUserVariables = 0,
        MaxUserVariableBytes = 0,
        MaxImageBytes = 0,
        MaxImageRegistryBytes = 0,
        MaxSixelPixels = 0,
    };

    /// <summary>The theme, for the engine's answers to a program that asks for its colours.</summary>
    public static ThemeOptions Theme(ShellColours colours)
    {
        string[] sixteen = [.. colours.Sixteen.Select(Hex)];
        return new ThemeOptions
        {
            Foreground = Hex(colours.Foreground),
            Background = Hex(colours.Background),
            Cursor = Hex(colours.Cursor),
            Black = sixteen[0],
            Red = sixteen[1],
            Green = sixteen[2],
            Yellow = sixteen[3],
            Blue = sixteen[4],
            Magenta = sixteen[5],
            Cyan = sixteen[6],
            White = sixteen[7],
            BrightBlack = sixteen[8],
            BrightRed = sixteen[9],
            BrightGreen = sixteen[10],
            BrightYellow = sixteen[11],
            BrightBlue = sixteen[12],
            BrightMagenta = sixteen[13],
            BrightCyan = sixteen[14],
            BrightWhite = sixteen[15],
        };
    }

    private static string Hex(int rgb) => $"#{(rgb & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture)}";
}
