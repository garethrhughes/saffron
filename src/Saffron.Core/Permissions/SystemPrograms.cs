namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0031, round 2 (infosec L-3): whether the sandbox's search path finds a program in <c>/usr/bin</c> or <c>/bin</c>,
/// the system's own programs whose options the reading tables describe. The sandbox puts each listed toolchain folder (the
/// folder itself, its <c>shims</c> and its <c>bin</c>) ahead of <c>/usr/local/bin:/usr/bin:/bin</c> (ADR 0059, point 4), so a
/// program by that name in any of them, or in <c>/usr/local/bin</c>, is some other program and is not covered. Every listed
/// folder counts, even one the sandbox would refuse to bind: it fails towards asking. The folders are bound at the path they
/// were listed at, so the host sees what the command would.
/// </summary>
/// <param name="toolchainFolders">The toolchain folders from the user's settings, read at each lookup.</param>
/// <param name="exists">Whether anything is at a path; <see cref="Path.Exists"/> when null.</param>
public sealed class SystemPrograms(Func<IReadOnlyList<string>> toolchainFolders, Func<string, bool>? exists = null)
{
    private static readonly string[] ToolchainProgramFolders = [string.Empty, "shims", "bin"];
    private static readonly string[] AheadOfSystem = ["/usr/local/bin"];
    private static readonly string[] System = ["/usr/bin", "/bin"];

    private readonly Func<string, bool> _exists = exists ?? Path.Exists;

    /// <summary>Whether <paramref name="program"/>, a bare name, is found first in <c>/usr/bin</c> or <c>/bin</c>.</summary>
    public bool Resolves(string program)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        if (program.Contains('/', StringComparison.Ordinal) || program is "." or "..")
        {
            return false;
        }

        IEnumerable<string> ahead = toolchainFolders()
            .SelectMany(folder => ToolchainProgramFolders.Select(name => name.Length == 0 ? folder : Path.Combine(folder, name)))
            .Concat(AheadOfSystem);
        return !ahead.Any(folder => _exists(Path.Combine(folder, program))) && System.Any(folder => _exists(Path.Combine(folder, program)));
    }
}
