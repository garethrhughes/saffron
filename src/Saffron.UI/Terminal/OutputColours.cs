using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// The colour role a command's own colour is drawn in (feature 0044, AC-10; ADR 0085 point 5). Every one reaches 4.5 to 1 on <c>term-bg</c> in the
/// three themes, which <c>danger</c> does not in flexoki-dark. The bright forms are the plain ones. PLACEHOLDER (DQ-396).
/// </summary>
public static class OutputColours
{
    public static string RoleOf(OutputColor colour) => colour switch
    {
        OutputColor.Red or OutputColor.BrightRed => "Color.TermDanger",
        OutputColor.Green or OutputColor.BrightGreen => "Color.Ok",
        OutputColor.Yellow or OutputColor.BrightYellow => "Color.Warn",
        OutputColor.Blue or OutputColor.BrightBlue => "Color.Accent",
        OutputColor.Magenta or OutputColor.BrightMagenta => "Color.Tag3",
        OutputColor.Cyan or OutputColor.BrightCyan => "Color.Tag1",
        _ => "Color.TextPrimary",
    };
}
