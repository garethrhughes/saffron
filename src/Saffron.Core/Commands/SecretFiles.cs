using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Core.Commands;

/// <summary>
/// Feature 0056, AC-20a: which files a command that the approving agent allowed is shown empty: each whose name is on a closed list (<see cref="IsSecretName"/>) and which the
/// last commit doesn't hold (<see cref="CommittedAsync"/>). Asked of the last commit and not of git's ignore rules: an ignore file is the agent's to change, and what git
/// ignores isn't in the commit, so nothing it ignores is missed. Agents never commit. A <c>.pem</c> is also read, and shown when it holds nothing but certificates and public
/// keys (<see cref="IsPublicPem"/>).
/// </summary>
public sealed class SecretFiles
{
    /// <summary>Room for the names of a million files.</summary>
    private const int MostBytes = 64 * 1024 * 1024;

    /// <summary>Far longer than git takes for as many.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>Whole names: what programs call the file they read a password, a token or a key from.</summary>
    private static readonly string[] SecretNames =
    [
        ".env", ".envrc", ".dev.vars", ".netrc", ".pgpass", ".htpasswd", ".git-credentials", "secrets.json", "secrets.yml", "secrets.yaml", "credentials.json",
        "local.settings.json", "local_settings.py",
    ];

    private static readonly string[] SecretStarts = [".env.", ".env-", ".env_"];

    /// <summary>What a copy of a file is called; a copy of one on the list is on it too.</summary>
    private static readonly string[] CopyEndings = [".bak", ".old", ".orig", "~"];

    /// <summary>Settings kept on one computer: <c>config.local.yml</c>, <c>settings.local.json</c>. In a file that is only data, whatever it is called.</summary>
    private static readonly string[] SettingsEndings = [".json", ".yml", ".yaml", ".toml", ".ini", ".conf", ".config", ".env", ".properties", ".xml"];

    /// <summary>In source code <c>.local.</c> is as often part of a module's name, so there only a name that begins with one of <see cref="SettingsStarts"/>.</summary>
    private static readonly string[] SourceEndings = [".js", ".cjs", ".mjs", ".ts", ".py", ".php", ".rb"];

    /// <summary>The last is WordPress's own.</summary>
    private static readonly string[] SettingsStarts = ["config", "settings", "application", "appsettings", "database", "secrets", "credentials", "wp-config"];

    /// <summary>
    /// Keys and key stores, and what Terraform keeps of its secrets. Not <c>.npmrc</c>, <c>.pypirc</c> or <c>local.properties</c>, which can hold one too: an install needs them.
    /// </summary>
    private static readonly string[] SecretEndings = [".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".ppk", ".p8", ".kdbx", ".env", ".tfvars", ".tfvars.json", ".tfstate"];

    /// <summary>The keys ssh makes, by its own names; <c>id_ecdsa_sk</c> and <c>id_ed25519_sk</c> are two of these with a suffix.</summary>
    private static readonly string[] SshKeys = ["id_rsa", "id_dsa", "id_ecdsa", "id_ed25519"];

    private static readonly string[] DatabaseEndings = [".db", ".db3", ".sqlite", ".sqlite3", ".mdf", ".ldf"];

    /// <summary>What SQLite puts beside a database, with some of its rows.</summary>
    private static readonly string[] BesideADatabase = ["-wal", "-shm", "-journal"];

    private readonly Func<IReadOnlyList<LinkedWorktree>, CancellationToken, Task<IReadOnlySet<string>?>> _committed;

    /// <param name="git">Lists the commit's files.</param>
    /// <param name="repository">
    /// The repository of the thread's own folder, as Saffron found it when the thread began, with the work tree the command sees as its <see cref="RepositoryFacts.TopLevel"/>;
    /// never one that a command of the thread made. Null: the folder has none, and every file of such a name is shown empty.
    /// </param>
    public SecretFiles(IGitTool git, RepositoryFacts? repository)
    {
        ArgumentNullException.ThrowIfNull(git);
        MainWorkTree = MainOf(repository);
        CommonDirectory = repository?.CommonDirectory;
        RepositoryFacts[] shown = repository is null ? [] : MainWorkTree is string main ? [repository, repository with { TopLevel = main, GitDirectory = repository.CommonDirectory }] : [repository];
        _committed = (startedIn, cancellationToken) => ListedAsync(
            git, repository is null ? [] : [.. shown, .. startedIn.Select(worktree => repository with { TopLevel = worktree.Folder, GitDirectory = worktree.GitDirectory })], cancellationToken);
    }

    /// <summary>With the committed files' paths listed another way: a test's.</summary>
    internal SecretFiles(Func<IReadOnlyList<LinkedWorktree>, CancellationToken, Task<IReadOnlySet<string>?>> committed, string? mainWorkTree = null, string? commonDirectory = null) =>
        (_committed, MainWorkTree, CommonDirectory) = (committed, mainWorkTree, commonDirectory);

    /// <summary>
    /// The repository's main work tree, when the thread's folder is another one of it: searched too where the command is shown it, as the files kept out of the commit are there,
    /// and a worktree has none of them. Null when there is none, or its git folder isn't in it.
    /// </summary>
    public string? MainWorkTree { get; }

    /// <summary>The repository's git folder, which has git's record of its worktrees; null without a repository.</summary>
    public string? CommonDirectory { get; }

    /// <summary>The path on the host of every file the last commit holds; null when they couldn't all be listed, and no command may then start.</summary>
    /// <param name="startedIn">The other worktrees the command starts in, each with a last commit of its own (<see cref="ICommandSandbox.WorktreesAround"/>).</param>
    internal Task<IReadOnlySet<string>?> CommittedAsync(IReadOnlyList<LinkedWorktree> startedIn, CancellationToken cancellationToken) => _committed(startedIn, cancellationToken);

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

        ReadOnlySpan<char> file = WithoutCopyEndings(text);
        return IsOne(file, SecretNames) || StartsWithOne(file, SecretStarts) || EndsInOne(file, SecretEndings)
            || (file.Contains(".tfstate.", StringComparison.OrdinalIgnoreCase) && Ends(file, ".backup"))
            || IsServiceAccount(file)
            || IsSshKey(file)
            || IsLocalSettings(file)
            || IsDatabase(file);
    }

    /// <summary>
    /// Whether a <c>.pem</c> that holds <paramref name="content"/> is nobody's secret: it has at least one block, each is a certificate or a public key, and nothing in it, a
    /// comment included, speaks of a private key.
    /// </summary>
    public static bool IsPublicPem(ReadOnlySpan<byte> content)
    {
        string text = System.Text.Encoding.Latin1.GetString(content);
        if (text.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        const string Begin = "-----BEGIN ";
        bool any = false;
        for (int at = text.IndexOf(Begin, StringComparison.Ordinal); at >= 0; at = text.IndexOf(Begin, at, StringComparison.Ordinal))
        {
            at += Begin.Length;
            int end = text.IndexOf("-----", at, StringComparison.Ordinal);
            if (end < 0 || text[at..end] is not ("CERTIFICATE" or "X509 CERTIFICATE" or "TRUSTED CERTIFICATE" or "PUBLIC KEY" or "RSA PUBLIC KEY"))
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    /// <summary>One of ssh's names, or one with a suffix that somebody gave it (<c>id_rsa_work</c>); never the public half.</summary>
    private static bool IsSshKey(ReadOnlySpan<char> file)
    {
        if (!Starts(file, "id_") || Ends(file, ".pub"))
        {
            return false;
        }

        foreach (string key in SshKeys)
        {
            if (Starts(file, key) && (file.Length == key.Length || !char.IsAsciiLetterOrDigit(file[key.Length])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The key file of a cloud's service account, as its console and people name it.</summary>
    private static bool IsServiceAccount(ReadOnlySpan<char> file) =>
        Ends(file, ".json") && (file.Contains("service-account", StringComparison.OrdinalIgnoreCase) || file.Contains("service_account", StringComparison.OrdinalIgnoreCase));

    private static bool IsLocalSettings(ReadOnlySpan<char> file) =>
        (Starts(file, "appsettings.") && Ends(file, ".json") && file.Length > "appsettings.json".Length)
        || (file.Contains(".local.", StringComparison.OrdinalIgnoreCase)
            && (EndsInOne(file, SettingsEndings) || (EndsInOne(file, SourceEndings) && StartsWithOne(file, SettingsStarts))));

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

    private static ReadOnlySpan<char> WithoutCopyEndings(ReadOnlySpan<char> file)
    {
        for (int at = 0; at < CopyEndings.Length; at++)
        {
            if (Ends(file, CopyEndings[at]))
            {
                file = file[..^CopyEndings[at].Length];
                at = -1;
            }
        }

        return file;
    }

    private static bool IsOne(ReadOnlySpan<char> file, string[] names)
    {
        foreach (string name in names)
        {
            if (file.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsWithOne(ReadOnlySpan<char> file, string[] starts)
    {
        foreach (string start in starts)
        {
            if (Starts(file, start))
            {
                return true;
            }
        }

        return false;
    }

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

    /// <summary>The folder the repository's git folder is in, when that is another than the thread's work tree.</summary>
    private static string? MainOf(RepositoryFacts? repository) =>
        repository is not null && Path.GetFileName(repository.CommonDirectory) == ".git" && Path.GetDirectoryName(repository.CommonDirectory) is string main && main != repository.TopLevel
            ? main
            : null;

    /// <summary>The files of the last commit of each of <paramref name="workTrees"/>, the thread's first.</summary>
    private static async Task<IReadOnlySet<string>?> ListedAsync(IGitTool git, RepositoryFacts[] workTrees, CancellationToken cancellationToken)
    {
        HashSet<string> committed = new(StringComparer.Ordinal);
        foreach (RepositoryFacts workTree in workTrees)
        {
            if (!await AddedAsync(git, workTree, committed, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }
        }

        return committed;
    }

    private static async Task<bool> AddedAsync(IGitTool git, RepositoryFacts repository, HashSet<string> committed, CancellationToken cancellationToken)
    {
        // The whole repository: a project in a subfolder of it is shown the rest too.
        CommittedPaths listed = await git.ListCommittedPathsAsync(repository with { RelativeFolder = string.Empty }, MostBytes, Limit, cancellationToken).ConfigureAwait(false);
        if (listed.State == CommittedPathsState.NoCommit)
        {
            return true;
        }

        // As the sandbox names what it finds: links on the way to the folder followed.
        if (listed.State != CommittedPathsState.Listed || FolderPaths.Resolved(repository.TopLevel) is not string top)
        {
            return false;
        }

        foreach (string path in listed.Paths)
        {
            committed.Add(top.TrimEnd('/') + "/" + path);
        }

        return true;
    }
}
