using Saffron.Core.Diagnostics;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// The empty files and folders the CLI makes in its working directory on every start (V-10: its sandbox's
/// placeholders). Several are names a JavaScript runtime or package manager reads from its working directory
/// (<c>.env</c>, <c>bunfig.toml</c>, <c>.npmrc</c>, <c>package.json</c>), so a write to one could steer a later turn
/// (infosec F1). V-15 found CLI 2.1.332 reads none of them on start, and refuses some writes but not all; Saffron
/// denies every write to them by rule, calls a write that ran a breach, and refuses to start a turn when one is not
/// as the CLI makes it.
/// </summary>
internal static class FolderPlaceholders
{
    /// <summary>The folders, as paths relative to the working directory.</summary>
    public static IReadOnlyList<string> Folders { get; } = [".claude", ".claude/agents", ".claude/commands", "node_modules", "node_modules/.bin"];

    /// <summary>The folders whose whole contents are the runtime's: nothing under them is written by an agent.</summary>
    public static IReadOnlyList<string> KeptFolders { get; } = [".claude", "node_modules"];

    /// <summary>The empty files. Together with the folders, the 22 entries of the V-10 recording.</summary>
    public static IReadOnlyList<string> Files { get; } =
    [
        ".env", ".env.development", ".env.development.local", ".env.local", ".env.production", ".env.production.local", ".env.test", ".env.test.local",
        ".gitmodules", ".npmrc", ".yarnrc", ".yarnrc.yml", "bunfig.toml", "package.json", "package-lock.json", "pnpm-lock.yaml", "yarn.lock",
    ];

    /// <summary>
    /// Files the CLI does not make, which a version manager's shim reads from its working directory to choose the
    /// program it runs (asdf, mise, nvm, pyenv, rbenv; infosec C2 of the second round). If the CLI or a program it
    /// starts is reached through a shim on PATH, one of these written by an agent would choose what the next turn
    /// runs. Writes to them are denied by rule like the placeholders', and before every spawn they must be absent.
    /// </summary>
    public static IReadOnlyList<string> AbsentFiles { get; } =
    [
        ".tool-versions", ".mise.toml", "mise.toml", ".mise.local.toml", "mise.local.toml", ".node-version", ".nvmrc", ".python-version", ".ruby-version",
    ];

    /// <summary>A path relative to the working directory, with <c>/</c> between parts, that names a placeholder file, a file that must be absent, a kept folder, or anything under one.</summary>
    public static bool IsProtected(string relative) =>
        Files.Contains(relative, StringComparer.Ordinal) || AbsentFiles.Contains(relative, StringComparer.Ordinal)
        || KeptFolders.Any(folder => string.Equals(relative, folder, StringComparison.Ordinal) || relative.StartsWith(folder + "/", StringComparison.Ordinal));

    /// <summary>
    /// True when every placeholder in <paramref name="workingDirectory"/> is absent or as the CLI makes it: a file
    /// that is regular, empty and not a link; a folder that is a folder and not a link; and every one of
    /// <see cref="AbsentFiles"/> is absent. Read without following links.
    /// Absent means "not there" (ENOENT) only: a placeholder that cannot be read refuses (infosec N4 of the second
    /// round). What it does not cover: the contents of the two folders (writes under them are denied by rule and are
    /// a breach).
    /// </summary>
    public static bool AreAsTheCliMakesThem(string workingDirectory, IFileIdentityReader files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (string name in Files)
        {
            if (files.Lookup(Path.Combine(workingDirectory, name)) is not { IsAbsent: true } and not { Identity: { IsLink: false, IsRegularFile: true, Size: 0 } })
            {
                return false;
            }
        }

        foreach (string name in AbsentFiles)
        {
            if (files.Lookup(Path.Combine(workingDirectory, name)) is not { IsAbsent: true })
            {
                return false;
            }
        }

        foreach (string name in Folders)
        {
            if (files.Lookup(Path.Combine(workingDirectory, name)) is not { IsAbsent: true } and not { Identity: { IsLink: false, IsDirectory: true } })
            {
                return false;
            }
        }

        return true;
    }
}
