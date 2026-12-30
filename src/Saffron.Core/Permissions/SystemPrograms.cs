using Saffron.Core.Commands;

namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0031, round 2 (infosec L-3): whether the sandbox's search path finds a program in the system's own folders
/// (<see cref="CommandPlatform.SystemFolders"/>), whose programs' options the reading tables describe. The sandbox puts each listed toolchain folder (the
/// folder itself, its <c>shims</c> and its <c>bin</c>) ahead of the platform's search path (ADR 0059, point 4), so a
/// program by that name in any of them, or in a folder ahead of the system's, is some other program and is not covered. Every listed
/// folder counts, even one the sandbox would refuse to bind: it fails towards asking. The folders are bound at the path they
/// were listed at, so the host sees what the command would.
/// </summary>
/// <param name="toolchainFolders">The toolchain folders from the user's settings, read at each lookup.</param>
/// <param name="platform">The sandbox's values, the same its search path is made of; null without a sandbox, and no program is then the system's.</param>
/// <param name="exists">Whether anything is at a path; <see cref="Path.Exists"/> when null.</param>
public sealed class SystemPrograms(Func<IReadOnlyList<string>> toolchainFolders, CommandPlatform? platform, Func<string, bool>? exists = null)
{
    private static readonly string[] ToolchainProgramFolders = [string.Empty, "shims", "bin"];

    private readonly Func<string, bool> _exists = exists ?? Path.Exists;

    /// <summary>Whether <paramref name="path"/> is <paramref name="program"/> in one of the system's own folders, by its name alone.</summary>
    public bool Holds(string? path, string program) => platform is not null && platform.SystemFolders.Any(folder => string.Equals(path, Path.Combine(folder, program), StringComparison.Ordinal));

    /// <summary>Whether <paramref name="program"/>, a bare name, is found first in one of the system's own folders.</summary>
    public bool Resolves(string program)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        if (platform is null || program.Contains('/', StringComparison.Ordinal) || program is "." or "..")
        {
            return false;
        }

        IEnumerable<string> ahead = toolchainFolders()
            .SelectMany(folder => ToolchainProgramFolders.Select(name => name.Length == 0 ? folder : Path.Combine(folder, name)))
            .Concat(platform.AheadOfSystem);
        return !ahead.Any(folder => _exists(Path.Combine(folder, program))) && platform.SystemFolders.Any(folder => _exists(Path.Combine(folder, program)));
    }
}
