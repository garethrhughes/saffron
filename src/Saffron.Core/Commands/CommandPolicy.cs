namespace Saffron.Core.Commands;

/// <summary>
/// The policy of one agent command (proposal 0002, section 4, "The policy"; feature 0006, section 3.3), built by Core
/// for each call from the thread's folder. The same in every kind: the home folder and Saffron's data folder empty
/// except the working folder (and a repository's git folders, read-only); the environment cleared to the names below,
/// the git pin and ADR 0028's git overrides, so no token can be there and no rc file is read.
/// </summary>
public static class CommandPolicy
{
    /// <summary>The folder in the data folder a turn with no repository of its own has its git pinned to; never made (contract 8).</summary>
    public const string NoRepositoryFolder = "no-git-repository";

    /// <summary>A fixed search path: the user's own PATH names folders in the home folder, which the command cannot see.</summary>
    public const string SearchPath = "/usr/local/bin:/usr/bin:/bin";

    /// <summary>
    /// ADR 0028 and feature 0004, section 5.5: the repository's own config cannot make the agent's git run a program, ask for
    /// a credential or reach a remote. Command scope overrides every file.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> GitOverrides { get; } =
    [
        new("core.hooksPath", "/dev/null"),
        new("core.fsmonitor", "false"),
        new("submodule.recurse", "false"),
        new("gc.auto", "0"),
        new("maintenance.auto", "false"),
        new("protocol.allow", "never"),
        new("credential.helper", string.Empty),
    ];

    /// <summary>
    /// The policy for a command in <paramref name="workingDirectory"/>. <paramref name="gitDirectory"/> and
    /// <paramref name="gitWorkTree"/> are the thread's repository, or null for one with none (the Scratchpad, a folder
    /// that is not a repository), whose git is then pinned to a folder in the data folder that never exists.
    /// </summary>
    public static SandboxPolicy For(
        string workingDirectory, IReadOnlyList<string> readOnlyInside, string homeDirectory, string dataDirectory, string? gitDirectory, string? gitWorkTree)
    {
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        ArgumentNullException.ThrowIfNull(readOnlyInside);
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        string tree = gitDirectory is not null && gitWorkTree is not null ? gitWorkTree : workingDirectory;
        string git = gitDirectory is not null && gitWorkTree is not null ? gitDirectory : Path.Combine(dataDirectory, NoRepositoryFolder);
        Dictionary<string, string> environment = new(StringComparer.Ordinal)
        {
            ["PATH"] = SearchPath,
            ["HOME"] = homeDirectory,
            ["LANG"] = "C.UTF-8",
            ["TERM"] = "dumb",
            ["TMPDIR"] = "/tmp",

            // Review round 3 of slice 2c (contract 7): the agent's git uses the thread's repository wherever a command runs,
            // and discovery never climbs above the work tree's folder.
            ["GIT_DIR"] = git,
            ["GIT_WORK_TREE"] = tree,
            ["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(tree)) ?? tree,
            ["GIT_OPTIONAL_LOCKS"] = "0",
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_CONFIG_COUNT"] = GitOverrides.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        for (int index = 0; index < GitOverrides.Count; index++)
        {
            string number = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            environment["GIT_CONFIG_KEY_" + number] = GitOverrides[index].Key;
            environment["GIT_CONFIG_VALUE_" + number] = GitOverrides[index].Value;
        }

        // A project in a subfolder of its repository: the rest of the work tree is shown read-only (review M4).
        bool subfolder = !string.Equals(Path.TrimEndingDirectorySeparator(tree), Path.TrimEndingDirectorySeparator(workingDirectory), StringComparison.Ordinal)
            && Diagnostics.FolderPaths.IsInside(workingDirectory, tree);
        return new SandboxPolicy(workingDirectory, readOnlyInside, [homeDirectory, dataDirectory], environment) { ReadOnlyAround = subfolder ? [tree] : [] };
    }
}
