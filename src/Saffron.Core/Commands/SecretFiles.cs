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

    /// <summary>Settings kept on one computer: <c>config.local.yml</c>, <c>settings.local.json</c>.</summary>
    private static readonly string[] SettingsEndings = [".json", ".yml", ".yaml", ".toml", ".ini", ".conf", ".config", ".xml", ".php"];

    /// <summary>
    /// Keys and key stores, and what Terraform keeps of its secrets. Not <c>.npmrc</c>, <c>.pypirc</c> or <c>local.properties</c>, which can hold one too: an install needs them.
    /// </summary>
    private static readonly string[] SecretEndings = [".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".ppk", ".tfvars", ".tfstate", ".tfstate.backup"];

    /// <summary>The keys ssh makes, by its own names; <c>id_ecdsa_sk</c> and <c>id_ed25519_sk</c> are two of these with a suffix.</summary>
    private static readonly string[] SshKeys = ["id_rsa", "id_dsa", "id_ecdsa", "id_ed25519"];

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
        return Is(file, ".env") || Starts(file, ".env.") || Is(file, ".envrc") || Is(file, ".netrc")
            || EndsInOne(file, SecretEndings)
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
