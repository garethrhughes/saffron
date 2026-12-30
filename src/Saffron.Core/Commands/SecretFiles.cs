using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Core.Commands;

/// <summary>
/// Feature 0056, AC-20a: which files a command that the approving agent allowed is shown empty: each whose name is on a closed list (<see cref="IsSecretName"/>) and which the
/// last commit doesn't hold (<see cref="CommittedAsync"/>). Asked of the last commit and not of git's ignore rules: an ignore file is the agent's to change, and what git
/// ignores isn't in the commit, so nothing it ignores is missed. Agents never commit. Names only: no file is opened.
/// </summary>
public sealed class SecretFiles
{
    /// <summary>Room for the names of a million files.</summary>
    private const int MostBytes = 64 * 1024 * 1024;

    /// <summary>Far longer than git takes for as many.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>Settings kept on one computer: <c>config.local.yml</c>, <c>settings.local.json</c>.</summary>
    private static readonly string[] SettingsEndings = [".json", ".yml", ".yaml", ".toml", ".ini", ".conf", ".config", ".xml", ".php"];

    private static readonly string[] DatabaseEndings = [".db", ".db3", ".sqlite", ".sqlite3", ".mdf", ".ldf"];

    /// <summary>What SQLite puts beside a database, with some of its rows.</summary>
    private static readonly string[] BesideADatabase = ["-wal", "-shm", "-journal"];

    private readonly Func<CancellationToken, Task<IReadOnlySet<string>?>> _committed;

    /// <param name="git">Lists the commit's files.</param>
    /// <param name="repository">
    /// The repository of the thread's own folder, as Saffron found it when the thread began, with the work tree the command sees as its <see cref="RepositoryFacts.TopLevel"/>;
    /// never one that a command of the thread made. Null: the folder has none, and every file of such a name is shown empty.
    /// </param>
    public SecretFiles(IGitTool git, RepositoryFacts? repository)
    {
        ArgumentNullException.ThrowIfNull(git);
        _committed = cancellationToken => ListedAsync(git, repository, cancellationToken);
    }

    /// <summary>With the committed files' paths listed another way: a test's.</summary>
    internal SecretFiles(Func<CancellationToken, Task<IReadOnlySet<string>?>> committed) => _committed = committed;

    /// <summary>The path on the host of every file the last commit holds; null when they couldn't all be listed, and no command may then start.</summary>
    internal Task<IReadOnlySet<string>?> CommittedAsync(CancellationToken cancellationToken) => _committed(cancellationToken);

    /// <summary>
    /// Whether a file called <paramref name="name"/>, as its bytes are on the disk, is one that often holds a secret: <c>.env</c> and its kin, keys and certificates, this
    /// computer's own settings, and databases. Upper and lower case are the same.
    /// </summary>
    public static bool IsSecretName(ReadOnlySpan<byte> name)
    {
        // The walk asks this of every file there is.
        if (name.Length is < 4 or > 255 || name.IndexOfAny("._"u8) < 0)
        {
            return false;
        }

        Span<char> text = stackalloc char[name.Length];
        for (int index = 0; index < name.Length; index++)
        {
            text[index] = (char)name[index];
        }

        ReadOnlySpan<char> file = text;
        return Is(file, ".env") || Starts(file, ".env.") || Is(file, ".envrc")
            || Starts(file, "id_")
            || Ends(file, ".pem") || Ends(file, ".key") || Ends(file, ".pfx")
            || IsLocalSettings(file)
            || IsDatabase(file);
    }

    private static bool IsLocalSettings(ReadOnlySpan<char> file) =>
        Is(file, "local.settings.json") || Is(file, "local_settings.py")
        || (Starts(file, "appsettings.") && Ends(file, ".json") && file.Length > "appsettings.json".Length)
        || (file.Contains(".local.", StringComparison.OrdinalIgnoreCase) && EndsInOne(file, SettingsEndings));

    private static bool IsDatabase(ReadOnlySpan<char> file)
    {
        foreach (string ending in BesideADatabase)
        {
            if (Ends(file, ending))
            {
                return EndsInOne(file[..^ending.Length], DatabaseEndings);
            }
        }

        return EndsInOne(file, DatabaseEndings);
    }

    private static bool Is(ReadOnlySpan<char> file, string name) => file.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool Starts(ReadOnlySpan<char> file, string start) => file.StartsWith(start, StringComparison.OrdinalIgnoreCase);

    private static bool Ends(ReadOnlySpan<char> file, string end) => file.EndsWith(end, StringComparison.OrdinalIgnoreCase);

    private static bool EndsInOne(ReadOnlySpan<char> file, string[] endings)
    {
        foreach (string ending in endings)
        {
            if (Ends(file, ending))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<IReadOnlySet<string>?> ListedAsync(IGitTool git, RepositoryFacts? repository, CancellationToken cancellationToken)
    {
        HashSet<string> committed = new(StringComparer.Ordinal);
        if (repository is null)
        {
            return committed;
        }

        // The whole repository: a project in a subfolder of it is shown the rest too.
        CommittedPaths listed = await git.ListCommittedPathsAsync(repository with { RelativeFolder = string.Empty }, MostBytes, Limit, cancellationToken).ConfigureAwait(false);
        if (listed.State == CommittedPathsState.NoCommit)
        {
            return committed;
        }

        // As the sandbox names what it finds: links on the way to the folder followed.
        if (listed.State != CommittedPathsState.Listed || FolderPaths.Resolved(repository.TopLevel) is not string top)
        {
            return null;
        }

        foreach (string path in listed.Paths)
        {
            committed.Add(top.TrimEnd('/') + "/" + path);
        }

        return committed;
    }
}
