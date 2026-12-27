using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// The colour role a command's own colour is drawn in (feature 0044, AC-10; ADR 0085 point 5). Every one reaches 4.5 to 1 on <c>term-bg</c> in the
/// three themes, which <c>danger</c> does not in flexoki-dark. A bright one is 80% of the plain over the title ink (DQ-401). Bright black is plain text here: the quiet ink is
/// Saffron's own, for the command, the end line and what wasn't kept, so no printed line looks like one of them.
/// </summary>
public static class OutputColours
{
    public static string RoleOf(OutputColor colour) => colour switch
    {
        OutputColor.Red => "Color.TermDanger",
        OutputColor.Green => "Color.Ok",
        OutputColor.Yellow => "Color.Warn",
        OutputColor.Blue => "Color.Accent",
        OutputColor.Magenta => "Color.Tag3",
        OutputColor.Cyan => "Color.Tag1",
        OutputColor.BrightRed => "Color.TermDangerBright",
        OutputColor.BrightGreen => "Color.OkBright",
        OutputColor.BrightYellow => "Color.WarnBright",
        OutputColor.BrightBlue => "Color.AccentBright",
        OutputColor.BrightMagenta => "Color.Tag3Bright",
        OutputColor.BrightCyan => "Color.Tag1Bright",
        OutputColor.BrightWhite => "Color.TitleInk",
        _ => "Color.TextPrimary",
    };
}
