using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>Each platform's values for commands (feature 0054). Compiled into <c>Saffron.Engine.Testing</c> too, so the stand-in sandbox has the same.</summary>
internal static class CommandPlatforms
{
    /// <summary>Coreutils' <c>env</c> (GNU 8.31, 2019) puts every signal back at its default and becomes the program.</summary>
    public static CommandPlatform Linux { get; } = new(["/usr/local/bin"], ["/usr/bin", "/bin"], ["/usr/bin/env", "--default-signal"], "/bin/true");

    /// <summary>
    /// D-4: a Mac's <c>env</c> has no such option, so its own <c>perl</c> does it. Without the <c>exit 127</c> perl ends with 0 when it cannot start the
    /// program, and a command that never ran would count as passed (ADR 0079). Perl leaves SIGFPE as it came: at its default, unless Saffron itself was started with it ignored. Used by tests alone until part 4 of proposal 0005.
    /// </summary>
    public static CommandPlatform Mac { get; } = new(
        ["/opt/homebrew/bin", "/usr/local/bin"], ["/usr/bin", "/bin", "/usr/sbin", "/sbin"],
        ["/usr/bin/perl", "-e", """$SIG{$_} = "DEFAULT" for grep { !/^(KILL|STOP|NUM\d+|RTMIN|RTMAX|ZERO)$/ } keys %SIG; exec { $ARGV[0] } @ARGV; exit 127""", "--"],
        "/usr/bin/true");
}
