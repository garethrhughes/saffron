namespace Saffron.Git;

/// <summary>
/// The environment every git Saffron runs gets (feature 0004, section 3.2; D-8): built from nothing, with the override
/// pairs that make a repository's own configuration unable to name a program. Nothing is inherited: never
/// <c>GIT_DIR</c>, <c>GIT_WORK_TREE</c> or any other variable of the app's own process.
/// </summary>
public static class GitEnvironment
{
    public const string PathVariable = "PATH";
    public const string HomeVariable = "HOME";
    public const string ConfigHomeVariable = "XDG_CONFIG_HOME";

    /// <summary>
    /// The variables every call is given, by name, from what the head captured. Nothing else reaches git but the push's
    /// <see cref="NetworkPassThroughNames"/> and the credential fill's <see cref="CredentialPassThroughNames"/>.
    /// </summary>
    public static IReadOnlyList<string> PassThroughNames { get; } = [PathVariable, HomeVariable, ConfigHomeVariable];

    /// <summary>
    /// What the push alone is given more (feature 0035, AC-6; ADR 0075, point 3), by name, when the head captured them: what the user's
    /// SSH agent, credential helper or askpass needs to reach their session. No other call ever carries them.
    /// </summary>
    public static IReadOnlyList<string> NetworkPassThroughNames { get; } = ["SSH_AUTH_SOCK", "DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR"];

    /// <summary>
    /// What the credential fill alone is given more (feature 0036, AC-2; ADR 0076, point 3), by name, when the head captured them: what the
    /// user's credential helper needs to reach their keyring or show its own window. Never <c>SSH_AUTH_SOCK</c>: the fill needs no network.
    /// </summary>
    public static IReadOnlyList<string> CredentialPassThroughNames { get; } = ["DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR"];

    /// <summary>
    /// What a quiet fill (a check the user did not start) is given more: nothing (review of stream A1, Major 2, decided on record). Not the
    /// display, not the session bus (a Secret Service helper asks the keyring to unlock over it, and the system prompter draws a window),
    /// and not <c>XDG_RUNTIME_DIR</c> (libwayland finds <c>$XDG_RUNTIME_DIR/wayland-0</c> by itself). A helper that needs any of them has
    /// no token for a quiet fill.
    /// </summary>
    public static IReadOnlyList<string> QuietCredentialPassThroughNames { get; } = [];

    /// <summary>
    /// Set empty on every credential fill (review of stream A1, Major 1): git reads it before <c>core.askPass</c> and <c>SSH_ASKPASS</c>, and
    /// runs nothing for an empty one, so no askpass program answers the fill in place of a helper. The push is unchanged.
    /// </summary>
    public const string AskPassVariable = "GIT_ASKPASS";

    /// <summary>Git Credential Manager's switch: on a quiet fill it is <c>never</c>, so the manager does not ask the user anything.</summary>
    public const string CredentialManagerInteractiveVariable = "GCM_INTERACTIVE";

    /// <summary>
    /// Set on every call but those that run the user's commit and push hooks: Python 3.11 and later then never puts the folder it runs in,
    /// the work tree, on its import path. The second lock behind <see cref="FolderSearch"/>, for a program that starts Python itself. A
    /// project's hook may well be <c>python -m tools.check</c>, so with the user's yes Python runs there as in their terminal.
    /// </summary>
    public const string PythonSafePathVariable = "PYTHONSAFEPATH";

    /// <summary>The one pair the credential fill leaves out: Saffron's empty helper list, so the user's own helpers apply.</summary>
    private const string CredentialHelperKey = "credential.helper";

    /// <summary>Every variable the head reads at start-up for Saffron's git, by name: <see cref="PassThroughNames"/>, then <see cref="NetworkPassThroughNames"/>.</summary>
    public static IReadOnlyList<string> CapturedNames { get; } = [.. PassThroughNames, .. NetworkPassThroughNames];

    /// <summary>
    /// The pairs that wall every call off from the network and from credentials (section 3.2): <c>protocol.allow</c>, each protocol by
    /// name, and <c>credential.helper</c>. Dropped on the push alone.
    /// </summary>
    private static readonly HashSet<string> NetworkWallKeys = new(StringComparer.Ordinal)
    {
        "protocol.allow", "protocol.file.allow", "protocol.git.allow", "protocol.ssh.allow", "protocol.http.allow", "protocol.https.allow", "protocol.ext.allow",
        CredentialHelperKey,
    };

    /// <summary>The one protocol a skill's clone uses on purpose (feature 0012, section 3): its own command line allows it.</summary>
    private const string CloneProtocolKey = "protocol.https.allow";

    /// <summary>
    /// Pairs every call carries, as <c>GIT_CONFIG_KEY_n</c>/<c>GIT_CONFIG_VALUE_n</c>: they override every
    /// configuration file (section 3.2's table). The order is fixed.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> FixedPairs { get; } =
    [
        new(HooksPathKey, "/dev/null"),
        new("core.fsmonitor", "false"),
        new("submodule.recurse", "false"),
        new("diff.ignoreSubmodules", "all"),
        new("gc.auto", "0"),
        new("maintenance.auto", "false"),
        new("protocol.allow", "never"),

        // Infosec over feature 0035, R-087: git takes a user's protocol.<name>.allow over protocol.allow, so each is named too.
        new("protocol.file.allow", "never"),
        new("protocol.git.allow", "never"),
        new("protocol.ssh.allow", "never"),
        new("protocol.http.allow", "never"),
        new(CloneProtocolKey, "never"),
        new("protocol.ext.allow", "never"),
        new(CredentialHelperKey, string.Empty),

        // Issue #57: with the user's key on, git 2.48 and later writes a worktree's link relative, and Saffron runs nothing behind a
        // link that is not the absolute one it checks for (ADR 0028, point 6). An older git does not know the key and ignores it.
        new("worktree.useRelativePaths", "false"),
    ];

    /// <summary>
    /// More pairs for a call on a thread's snapshot store (feature 0005, section 3.2), after <see cref="FixedPairs"/>: the
    /// private index is written plain, no conversion on the way in, no global attributes file, no reflog, no signing, and a
    /// commit that does not carry the user's <c>i18n.commitEncoding</c> (Z2d-4).
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> StorePairs { get; } =
    [
        new("core.splitIndex", "false"),
        new("core.untrackedCache", "false"),
        new("core.autocrlf", "false"),
        new("core.safecrlf", "false"),
        new("core.attributesFile", "/dev/null"),
        new("core.logAllRefUpdates", "false"),
        new("commit.gpgSign", "false"),
        new("i18n.commitEncoding", "UTF-8"),
    ];

    /// <summary>On diff calls only: a file above it is binary to the diff, a second lock on the size bound (section 3.2).</summary>
    public static KeyValuePair<string, string> DiffPair { get; } = new("core.bigFileThreshold", "1m");

    public const string IndexVariable = "GIT_INDEX_FILE";
    public const string AuthorDateVariable = "GIT_AUTHOR_DATE";
    public const string CommitterDateVariable = "GIT_COMMITTER_DATE";
    public const string NoSystemAttributesVariable = "GIT_ATTR_NOSYSTEM";
    public const string GlobalConfigVariable = "GIT_CONFIG_GLOBAL";
    public const string NoSystemConfigVariable = "GIT_CONFIG_NOSYSTEM";
    public const string ExcludesFileKey = "core.excludesFile";

    /// <summary>The first of <see cref="FixedPairs"/>: left out on the user's own commit only.</summary>
    public const string HooksPathKey = "core.hooksPath";

    /// <summary>Git's trace in each of its forms: a value here is taken before <c>trace2.normalTarget</c>, <c>perfTarget</c> and <c>eventTarget</c>.</summary>
    private static readonly string[] TraceVariables = ["GIT_TRACE2", "GIT_TRACE2_PERF", "GIT_TRACE2_EVENT"];

    private const string NoFile = "/dev/null";

    private static readonly string[] FilterCommands = ["smudge", "clean", "process"];

    /// <summary>
    /// The pairs that neutralise one filter driver defined in the repository's own configuration: its commands
    /// emptied, and not required (an emptied required driver makes git fail, V2c-7).
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> FilterPairs(string driver)
    {
        foreach (string command in FilterCommands)
        {
            yield return new KeyValuePair<string, string>("filter." + driver + "." + command, string.Empty);
        }

        yield return new KeyValuePair<string, string>("filter." + driver + ".required", "false");
    }

    /// <summary>The whole environment of one git call.</summary>
    /// <param name="passThrough">What the head captured; only <see cref="PassThroughNames"/> are read from it.</param>
    /// <param name="readOnly">True for a command that only reads: git takes no optional lock (no index refresh).</param>
    /// <param name="localFilterDrivers">Drivers found in the repository's local or worktree configuration; for a store call, in any scope.</param>
    /// <param name="store">Set for a call on a thread's snapshot store: its pairs and variables are added (feature 0005, section 3.2).</param>
    /// <param name="isolatedHome">
    /// Set for a clone of a skill's repository (feature 0012, section 3): an empty folder of Saffron's own that is the home and
    /// the config home, so neither the user's global config nor the system's is read (no stored credential helper,
    /// <c>insteadOf</c>, proxy or header), nor <c>~/.netrc</c>; no LFS smudge, and no protocol a user rule allows. Every protocol but https is named never here; the
    /// clone's own command line allows https (R-087).
    /// </param>
    /// <param name="userHooks">
    /// The user's own commit (feature 0020, AC-6; ADR 0063, point 2): <c>core.hooksPath</c> is not overridden, so the hooks the
    /// user's configuration names run, as in their terminal. Never with <paramref name="store"/> or <paramref name="isolatedHome"/>.
    /// </param>
    /// <param name="network">
    /// The user's push (feature 0035, AC-6; ADR 0075, point 3): <c>protocol.allow=never</c>, each <c>protocol.&lt;name&gt;.allow=never</c>,
    /// <c>credential.helper=</c> and <c>GIT_NO_LAZY_FETCH</c> are left out, so the user's own protocols, helpers, <c>insteadOf</c>,
    /// <c>pushurl</c> and <c>core.sshCommand</c> apply, and <see cref="NetworkPassThroughNames"/> pass through. <c>GIT_TERMINAL_PROMPT=0</c> stays. Never with <paramref name="store"/> or
    /// <paramref name="isolatedHome"/>.
    /// </param>
    /// <param name="credential">
    /// <c>git credential fill</c> (feature 0036, AC-2; ADR 0076, point 3): only the empty <c>credential.helper</c> pair is left out, so the
    /// user's own helpers apply. Every <c>protocol.*.allow=never</c> pair and <c>GIT_NO_LAZY_FETCH</c> stay: git itself transfers nothing.
    /// <see cref="CredentialPassThroughNames"/> pass through, never <c>SSH_AUTH_SOCK</c>. Never with <paramref name="network"/>,
    /// <paramref name="store"/>, <paramref name="isolatedHome"/> or <paramref name="userHooks"/>. Every fill sets <see cref="AskPassVariable"/>
    /// empty, so no askpass program runs.
    /// </param>
    /// <param name="quiet">
    /// A fill the user did not start: none of <see cref="CredentialPassThroughNames"/> (<see cref="QuietCredentialPassThroughNames"/> is
    /// empty), and <c>GCM_INTERACTIVE=never</c>. Only with <paramref name="credential"/>.
    /// </param>
    /// <param name="staging">With <paramref name="userHooks"/>, a call that stages: <see cref="PythonSafePathVariable"/> is set even so.</param>
    /// <param name="trees">The folders an agent can write, when the call may run a program of the user's: none is searched for one (<see cref="SearchPath"/>), and no settings file is read from a place there (<see cref="UserSettings"/>).</param>
    /// <param name="userConfiguration">
    /// False for the preflight canary's repository (ADR 0075, amendment 7): neither the user's global configuration nor the system's is read,
    /// so no hook, filter or template they define runs there. <c>core.hooksPath</c> does not turn off a hook defined in configuration.
    /// </param>
    internal static Dictionary<string, string> Build(
        IReadOnlyDictionary<string, string> passThrough, bool readOnly, IReadOnlyList<string> localFilterDrivers, StoreCall? store = null, string? isolatedHome = null,
        bool userHooks = false, bool network = false, bool credential = false, bool quiet = false, bool staging = false, AgentTrees? trees = null,
        bool userConfiguration = true, bool wholeHistory = false, bool wholeStat = false)
    {
        ArgumentNullException.ThrowIfNull(passThrough);
        ArgumentNullException.ThrowIfNull(localFilterDrivers);
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        foreach (string name in PassThroughNames)
        {
            if (passThrough.TryGetValue(name, out string? value) && value.Length > 0)
            {
                environment[name] = value;
            }
        }

        if (environment.TryGetValue(SearchPath.Variable, out string? path))
        {
            environment[SearchPath.Variable] = SearchPath.Clean(path, trees);
        }

        if (network && (store is not null || isolatedHome is not null))
        {
            throw new ArgumentException("Only the user's own push has the network.", nameof(network));
        }

        if (credential && (network || userHooks || store is not null || isolatedHome is not null))
        {
            throw new ArgumentException("The credential fill is a call of its own.", nameof(credential));
        }

        if (quiet && !credential)
        {
            throw new ArgumentException("Only the credential fill is quiet.", nameof(quiet));
        }

        IReadOnlyList<string> session = network ? NetworkPassThroughNames : credential ? (quiet ? QuietCredentialPassThroughNames : CredentialPassThroughNames) : [];
        foreach (string name in session)
        {
            if (passThrough.TryGetValue(name, out string? value) && value.Length > 0)
            {
                environment[name] = value;
            }
        }

        environment["LC_ALL"] = "C";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        if (wholeHistory)
        {
            // Feature 0057, AC-2: a line in .git/info/grafts gives a commit other parents, and so hides one from a count. Git warns of a file it can open, and says nothing of one that can't be.
            // Only here: whoever really uses grafts pushes and commits with them.
            environment["GIT_GRAFT_FILE"] = "/dev/null/none";

            // Empty: git takes the repository for a whole one, whatever .git/shallow says.
            environment["GIT_SHALLOW_FILE"] = string.Empty;
        }

        environment["GIT_EDITOR"] = "true";
        if (!userHooks || staging)
        {
            environment[PythonSafePathVariable] = "1";
        }

        if (readOnly)
        {
            environment["GIT_OPTIONAL_LOCKS"] = "0";
        }

        if (credential)
        {
            environment[AskPassVariable] = string.Empty;
            if (quiet)
            {
                environment[CredentialManagerInteractiveVariable] = "never";
            }
        }

        if (!network)
        {
            // R-087: a partial clone's missing object is never fetched from its promisor remote behind a call that has no network.
            environment["GIT_NO_LAZY_FETCH"] = "1";
        }

        if (userHooks && (store is not null || isolatedHome is not null))
        {
            throw new ArgumentException("Only the user's own commit runs their hooks.", nameof(userHooks));
        }

        List<KeyValuePair<string, string>> pairs =
        [
            .. FixedPairs.Where(pair => (!userHooks || pair.Key != HooksPathKey) && (!network || !NetworkWallKeys.Contains(pair.Key))
                && (!credential || pair.Key != CredentialHelperKey) && (isolatedHome is null || pair.Key != CloneProtocolKey)),
        ];
        if (wholeHistory)
        {
            pairs.Add(new("core.commitGraph", "false"));
        }

        if (wholeStat)
        {
            pairs.AddRange([new("core.checkStat", "default"), new("core.trustctime", "true"), new("core.ignoreStat", "false")]);
        }

        if (trees is not null && UserSettings.Outside(environment, trees) is string settings)
        {
            environment[GlobalConfigVariable] = settings;
        }

        if (trees is null)
        {
            // Nothing was looked at before such a call, so the user's settings may be an agent's to write. Git reads where to write its own trace from
            // them, and a listed setting's text goes into it: off, a look writes to no file.
            foreach (string trace in TraceVariables)
            {
                environment[trace] = "0";
            }
        }

        if (!userConfiguration)
        {
            environment[GlobalConfigVariable] = NoFile;
            environment[NoSystemConfigVariable] = "1";
        }

        if (isolatedHome is not null)
        {
            // Infosec 3e step 2, M-1: neither git nor curl finds the user's files through the home folder: no ~/.netrc,
            // no ~/.gitconfig (which a git before 2.32 reads whatever GIT_CONFIG_GLOBAL says), no XDG git config.
            environment[HomeVariable] = isolatedHome;
            environment[ConfigHomeVariable] = isolatedHome;
            environment[GlobalConfigVariable] = NoFile;
            environment[NoSystemConfigVariable] = "1";
            environment["GIT_LFS_SKIP_SMUDGE"] = "1";
            environment["GIT_PROTOCOL_FROM_USER"] = "0";
        }

        if (store is not null)
        {
            // Z2d-5: /etc/gitattributes plays no part; core.attributesFile does not cover it.
            environment[NoSystemAttributesVariable] = "1";

            // Infosec F-4, V2d-18: neither the user's global configuration nor the system's is read on a store call. In
            // them core.checkStat, core.trustctime and core.ignoreStat made a snapshot miss a changed file, and a key a
            // later git adds could do the same. The one global key kept on purpose follows as a pair.
            environment[GlobalConfigVariable] = NoFile;
            environment[NoSystemConfigVariable] = "1";
            pairs.AddRange(StorePairs);
            if (!string.IsNullOrEmpty(store.ExcludesFile))
            {
                pairs.Add(new KeyValuePair<string, string>(ExcludesFileKey, store.ExcludesFile));
            }

            if (store.Diff)
            {
                pairs.Add(DiffPair);
            }

            if (store.IndexFile is not null)
            {
                environment[IndexVariable] = store.IndexFile;
            }

            if (store.CommitDate is not null)
            {
                environment[AuthorDateVariable] = store.CommitDate;
                environment[CommitterDateVariable] = store.CommitDate;
            }
        }

        foreach (string driver in localFilterDrivers)
        {
            pairs.AddRange(FilterPairs(driver));
        }

        environment["GIT_CONFIG_COUNT"] = pairs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (int index = 0; index < pairs.Count; index++)
        {
            string number = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            environment["GIT_CONFIG_KEY_" + number] = pairs[index].Key;
            environment["GIT_CONFIG_VALUE_" + number] = pairs[index].Value;
        }

        return environment;
    }
}

/// <summary>What a call on a thread's snapshot store adds to the environment (feature 0005, section 3.2).</summary>
/// <param name="IndexFile">The thread's private index: on every command that reads or writes an index.</param>
/// <param name="CommitDate">The author and committer date of a snapshot commit, as <c>@&lt;unix seconds&gt; +0000</c>.</param>
/// <param name="Diff">A diff call: <see cref="GitEnvironment.DiffPair"/> is added.</param>
/// <param name="ExcludesFile">
/// The user's own <c>core.excludesFile</c>, as the scan read it from their global or the system configuration and as they
/// wrote it (git expands a leading <c>~/</c> itself): a store call reads neither file, and what the user ignores
/// everywhere is theirs to say. Null when unset: git then looks in its default place under the home folder.
/// </param>
public sealed record StoreCall(string? IndexFile = null, string? CommitDate = null, bool Diff = false, string? ExcludesFile = null);
