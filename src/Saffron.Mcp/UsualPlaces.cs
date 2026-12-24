using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;

namespace Saffron.Mcp;

/// <summary>
/// Where version managers and installers put a user's programs (issue #86, AC-48). A desktop often starts Saffron with a <c>PATH</c> that has none of these
/// folders. What is found is only told to the user, who can have it used by its full path: nothing here runs it, and no start looks here.
/// </summary>
internal static class UsualPlaces
{
    private static readonly string[] Folders = [".asdf/shims", ".local/share/mise/shims", ".volta/bin", ".local/bin", ".cargo/bin", ".bun/bin"];

    /// <summary>The first program named <paramref name="name"/> that can be run and that no start would refuse for itself; null when there is none.</summary>
    public static string? Find(string name, string? home, string? path, AgentFolders agents, Func<string, string, FileOpening>? open) =>
        name.Length == 0 || name is "." or ".." || name.Contains('/', StringComparison.Ordinal) || !Path.IsPathFullyQualified(home ?? string.Empty)
            ? null
            : Folders.Select(folder => CommandPath.Find(Path.Combine(home!, folder, name), null))
                .FirstOrDefault(program => program is not null && ProgramRule.Check(program, [], [], [], home, home!, path, agents, open).Refusal is null);
}
