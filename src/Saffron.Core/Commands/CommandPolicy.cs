using System.Globalization;
using System.Text;

namespace Saffron.Core.Commands;

/// <summary>
/// The policy of one agent command (proposal 0002, section 4, "The policy"; feature 0006, section 3.3), built by Core
/// for each call from the thread's folder. The same in every kind: the home folder and Saffron's data folder empty
/// except the working folder (and a repository's git folders, read-only); the environment cleared to the names below,
/// the git pin and ADR 0028's git overrides, so no token can be there and no rc file is read.
/// </summary>
public static class CommandPolicy
{
    /// <summary>ADR 0067, point 3: set to <c>1</c> in every command's environment. It says the process is in Saffron's sandbox, and promises nothing else.</summary>
    public const string SandboxVariable = "SAFFRON_SANDBOX";

    /// <summary>The folder in the data folder a turn with no repository of its own has its git pinned to; never made (contract 8).</summary>
    public const string NoRepositoryFolder = "no-git-repository";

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
        string workingDirectory, IReadOnlyList<string> readOnlyInside, string homeDirectory, string dataDirectory, string? gitDirectory, string? gitWorkTree) =>
        For(workingDirectory, readOnlyInside, homeDirectory, dataDirectory, gitDirectory, gitWorkTree, toolchains: []);

    /// <summary>
    /// As above, with the toolchain folders the user listed in Saffron's settings, bound read-only (ADR 0059);
    /// <paramref name="runtimeFolders"/>, the provider runtimes' own folders, are denied with the sandbox's deny list;
    /// <paramref name="writableFolders"/>, the folders commands can write, and the working folder are never bound either.
    /// <paramref name="neverAround"/>, from the sandbox (<see cref="ICommandSandbox.NeverShownAround"/>), are folders the rest
    /// of a work tree may not be, hold or sit inside; <paramref name="notInsideAround"/>
    /// (<see cref="ICommandSandbox.NotInsideAround"/>), folders it may hold but not be or sit inside.
    /// </summary>
    public static SandboxPolicy For(
        string workingDirectory, IReadOnlyList<string> readOnlyInside, string homeDirectory, string dataDirectory, string? gitDirectory, string? gitWorkTree,
        IReadOnlyList<string> toolchains, IReadOnlyList<string>? runtimeFolders = null, IReadOnlyList<string>? writableFolders = null,
        IReadOnlyList<string>? neverAround = null, IReadOnlyList<string>? notInsideAround = null)
    {
        ArgumentNullException.ThrowIfNull(toolchains);
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        ArgumentNullException.ThrowIfNull(readOnlyInside);
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        bool repository = gitDirectory is not null && gitWorkTree is not null;

        // A project in a subfolder of its repository: the rest of the work tree is shown read-only (review M4), unless that
        // would show the home folder, the data folder, Saffron's own folder in home or a folder the sandbox never shows (its
        // deny list, the runtimes' own folders): then the working folder alone is bound, and the command has no repository,
        // so neither the tree nor its git folder (history, config) is shown through git.
        bool inSubfolder = repository
            && !string.Equals(Path.TrimEndingDirectorySeparator(gitWorkTree!), Path.TrimEndingDirectorySeparator(workingDirectory), StringComparison.Ordinal)
            && Diagnostics.FolderPaths.IsInside(workingDirectory, gitWorkTree!);
        bool refused = inSubfolder
            && (NeverHeldAround(homeDirectory, dataDirectory).Any(folder => Holds(gitWorkTree!, folder))
                || (neverAround ?? []).Concat(OwnFolders(homeDirectory)).Any(folder => Holds(gitWorkTree!, folder) || Holds(folder, gitWorkTree!))
                || (notInsideAround ?? []).Any(folder => Holds(folder, gitWorkTree!)));
        if (refused)
        {
            repository = false;
            readOnlyInside = [.. readOnlyInside.Where(entry => Holds(workingDirectory, entry))];
        }

        bool subfolder = inSubfolder && !refused;
        string tree = repository ? gitWorkTree! : workingDirectory;
        string git = repository ? gitDirectory! : Path.Combine(dataDirectory, NoRepositoryFolder);
        Dictionary<string, string> environment = new(StringComparer.Ordinal)
        {
            ["HOME"] = homeDirectory,
            ["LANG"] = "C.UTF-8",
            ["TERM"] = "dumb",

            // ADR 0067, point 3: no build server or reused node outlives the command (the sandbox kills what it leaves), no
            // banner or telemetry, and a name that says the process is in Saffron's sandbox and promises nothing else.
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            [SandboxVariable] = "1",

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

        return new SandboxPolicy(workingDirectory, readOnlyInside, [homeDirectory, dataDirectory], environment)
        {
            ReadOnlyAround = subfolder ? [tree] : [],
            RuntimeFolders = [.. (runtimeFolders ?? []).Where(folder => folder.Length > 0)],
            DataDirectory = dataDirectory,
            Toolchains = toolchains.Count == 0 ? null : new ToolchainRequest(homeDirectory, dataDirectory, [.. toolchains])
            {
                RuntimeFolders = [.. runtimeFolders ?? []],
                WritableFolders = [.. (writableFolders ?? []).Append(workingDirectory).Distinct(StringComparer.Ordinal)],
            },
        };
    }

    /// <summary>
    /// <paramref name="policy"/> with git's user settings an empty file (feature 0055, AC-8): the home folder's <c>.gitconfig</c> and <c>.config/git/config</c>
    /// are not read, whatever put them there. For a run of a command the guard calls plain, and only for it. Git before 2.32 does not know the
    /// variable, so there the guard lets less stand beside git.
    /// </summary>
    public static SandboxPolicy WithoutUserGitSettings(SandboxPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy with { Environment = new Dictionary<string, string>(policy.Environment, StringComparer.Ordinal) { ["GIT_CONFIG_GLOBAL"] = "/dev/null" } };
    }

    /// <summary>
    /// Feature 0056, AC-20a: <paramref name="policy"/> reaching <paramref name="hosts"/> too, with both limits when the approving agent allowed them and neither when the user did.
    /// The one place that decides it. Without hosts, as it is.
    /// </summary>
    /// <param name="secrets">What finds the files that may hold secrets in the thread's folder.</param>
    public static SandboxPolicy ReachingNamedHosts(SandboxPolicy policy, IReadOnlyList<string> hosts, NamedHostsAllowedBy allowedBy, SecretFiles secrets)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(secrets);
        if (hosts.Count == 0)
        {
            return policy;
        }

        bool limited = allowedBy == NamedHostsAllowedBy.ApprovingAgent;
        return policy with
        {
            NamedHosts = hosts,
            AllowedBy = allowedBy,
            MostSentToNamedSite = limited ? Registry.RegistryLimits.MostSentToNamedSite : null,
            SecretFiles = limited ? secrets : null,
        };
    }

    /// <summary>Whether <paramref name="policy"/> says of its named sites what <see cref="ReachingNamedHosts"/> does: who allowed them, and both limits or neither.</summary>
    internal static bool SaysWhoAllowedItsHosts(SandboxPolicy policy)
    {
        bool limited = policy.AllowedBy == NamedHostsAllowedBy.ApprovingAgent;
        return (policy.NamedHosts.Count == 0 || policy.AllowedBy is not null) && policy.MostSentToNamedSite is not null == limited && policy.SecretFiles is not null == limited;
    }

    /// <summary>
    /// Folders the rest of a work tree may not be, nor hold: a home folder kept as a git work tree (a dotfiles repository)
    /// with a project inside it that has no repository of its own would otherwise show all of home to every command. A
    /// worktree inside the data folder may still be shown around its project.
    /// </summary>
    private static IEnumerable<string> NeverHeldAround(string homeDirectory, string dataDirectory) => [homeDirectory, dataDirectory];

    /// <summary>Saffron's own folder in home, for every channel: the rest of a work tree may not be, hold or sit inside one.</summary>
    private static IEnumerable<string> OwnFolders(string homeDirectory) =>
        Contracts.Hosting.AppIdentity.KnownChannels.Select(channel => Path.Combine(homeDirectory, "." + channel));

    /// <summary><paramref name="tree"/> is <paramref name="folder"/> or holds it, each resolved through its links; the root holds everything.</summary>
    private static bool Holds(string tree, string folder)
    {
        string root = Path.TrimEndingDirectorySeparator(Diagnostics.FolderPaths.Resolved(tree) ?? tree);
        string held = Path.TrimEndingDirectorySeparator(Diagnostics.FolderPaths.Resolved(folder) ?? folder);
        return string.Equals(held, root, StringComparison.Ordinal)
            || held.StartsWith(root.EndsWith('/') ? root : root + "/", StringComparison.Ordinal);
    }

    private const string ConfigFile = "config";

    /// <summary>
    /// The <c>core</c> settings a worktree's git needs from its main repository's config to read the repository and the work
    /// tree as the user's git does (the format, and how the file system behaves). Nothing that names a remote, a program,
    /// a credential, a header or another file.
    /// </summary>
    private static readonly string[] KeptCoreKeys =
    [
        "bare", "filemode", "symlinks", "ignorecase", "precomposeunicode", "protecthfs", "protectntfs", "autocrlf", "eol", "safecrlf", "checkstat", "trustctime",
    ];

    /// <summary>
    /// R-054 option (b), ADR 0081: the config of a thread's repository (in <paramref name="commonDirectory"/>) is shown
    /// to commands as only what <see cref="RepositoryConfigKept"/> keeps, so a token in a remote URL, a header or a helper
    /// cannot be read; git status, log and diff still work. A config that cannot be read is covered all the same.
    /// One that keeps the repository's references elsewhere refuses every command (point 11).
    /// </summary>
    public static SandboxPolicy HidingRepositoryConfig(SandboxPolicy policy, string commonDirectory)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentException.ThrowIfNullOrEmpty(commonDirectory);
        string path = Path.Combine(commonDirectory, ConfigFile);
        string text;
        try
        {
            text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            text = string.Empty;
        }

        return policy with
        {
            Files = [.. policy.Files, new SandboxFile(path, RepositoryConfigKept(text))],
            Refusal = Git.ReferenceStorage.IsElsewhere(text) ? SandboxReasons.ReferencesElsewhere : policy.Refusal,
        };
    }

    /// <summary>
    /// The settings of a git config <paramref name="text"/> that are kept for a command (R-054 option (b)): the repository's
    /// format version (0 when absent), the <see cref="KeptCoreKeys"/>, every <c>extensions</c> key, and which submodules are
    /// active (<c>submodule.active</c>, <c>submodule.&lt;name&gt;.active</c>: git tells an initialised one by it), each only when its
    /// line is plain (a bare key or <c>key = value</c> of letters, digits and <c>.-_+</c>, a comment after it allowed).
    /// Anything else, another subsection, a quoted or continued value, an include, is dropped. Keys come out in lower case.
    /// </summary>
    public static string RepositoryConfigKept(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string version = "0";
        List<(string Key, string Value)> core = [];
        List<(string Key, string Value)> extensions = [];
        List<(string Header, string Value)> active = [];
        string? section = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[')
            {
                // Only a plain [core], [extensions] or [submodule] header, or a plainly named submodule's, on a line of its own;
                // anything else ends what is kept.
                section = PlainSubmodule(line) ?? (line[^1] == ']' && line.IndexOfAny([' ', '\t', '"', '.']) < 0 ? line[1..^1].ToLowerInvariant() : null);
                continue;
            }

            if (section is null || PlainSetting(line) is not (string key, string value))
            {
                continue;
            }

            if (section.StartsWith(SubmoduleSection, StringComparison.Ordinal))
            {
                if (key == "active")
                {
                    active.Add((section, value));
                }

                continue;
            }

            if (section is not ("core" or "extensions"))
            {
                continue;
            }

            if (section == "extensions")
            {
                extensions.Add((key, value));
            }
            else if (key == "repositoryformatversion")
            {
                version = value;
            }
            else if (KeptCoreKeys.Contains(key, StringComparer.Ordinal))
            {
                core.Add((key, value));
            }
        }

        StringBuilder kept = new StringBuilder("[core]\n\trepositoryformatversion = ").Append(version).Append('\n');
        foreach ((string key, string value) in core)
        {
            kept.Append('\t').Append(key).Append(" = ").Append(value).Append('\n');
        }

        if (extensions.Count > 0)
        {
            kept.Append("[extensions]\n");
            foreach ((string key, string value) in extensions)
            {
                kept.Append('\t').Append(key).Append(" = ").Append(value).Append('\n');
            }
        }

        foreach ((string header, string value) in active)
        {
            kept.Append('[').Append(header).Append("]\n\tactive = ").Append(value).Append('\n');
        }

        return kept.ToString();
    }

    private const string SubmoduleSection = "submodule";

    /// <summary>The section of a <c>[submodule "name"]</c> line whose name is plain, as a path is; null for any other line.</summary>
    private static string? PlainSubmodule(string line)
    {
        const string start = "[" + SubmoduleSection + " \"";
        if (!line.StartsWith(start, StringComparison.OrdinalIgnoreCase) || !line.EndsWith("\"]", StringComparison.Ordinal) || line.Length < start.Length + 3)
        {
            return null;
        }

        string name = line[start.Length..^2];
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+' or '/' or ' ') ? $"{SubmoduleSection} \"{name}\"" : null;
    }

    /// <summary>A plain <c>key = value</c> or bare <c>key</c> line, its key lower-cased; null for anything else.</summary>
    private static (string Key, string Value)? PlainSetting(string line)
    {
        int equals = line.IndexOf('=', StringComparison.Ordinal);
        string key = (equals < 0 ? line : line[..equals]).Trim();
        string value = equals < 0 ? "true" : line[(equals + 1)..];
        int comment = value.IndexOfAny(['#', ';']);
        if (comment >= 0)
        {
            value = value[..comment];
        }

        value = value.Trim();
        return key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && value.Length > 0
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+')
            ? (key.ToLowerInvariant(), value)
            : null;
    }

    /// <summary>
    /// Issue #2: the runtime's stubs, made empty in the working folder as it started this turn, kept out of the agent's
    /// <c>git status</c>. Of <paramref name="stubs"/> (each absent before the turn), only one that is now an empty regular
    /// file, not a link nor reached through one, inside the work tree, is named, anchored at the work tree's root, in
    /// <see cref="SandboxPolicy.GitExcludes"/>. A stub with content is the project's and is never named. With none to name the
    /// policy is returned as it is.
    /// </summary>
    public static SandboxPolicy IgnoringRuntimeStubs(SandboxPolicy policy, IReadOnlyList<string> stubs)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(stubs);
        if (stubs.Count == 0 || !policy.Environment.TryGetValue("GIT_WORK_TREE", out string? tree))
        {
            return policy;
        }

        string root = Path.TrimEndingDirectorySeparator(tree);
        StringBuilder patterns = new();
        foreach (string stub in stubs.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (stub.StartsWith(root + "/", StringComparison.Ordinal) && IsEmptyRegularFile(stub) && Pattern(stub[(root.Length + 1)..]) is string pattern)
            {
                patterns.Append(pattern).Append('\n');
            }
        }

        return patterns.Length == 0 ? policy : policy with { GitExcludes = patterns.ToString() };
    }

    /// <summary>
    /// Feature 0054, D-2: <paramref name="policy"/> with what its sandbox alone knows, which a sandbox adds as it starts a run: the platform's search
    /// path (whatever the policy has: <see cref="Permissions.SystemPrograms"/> trusts programs by those folders), the run's temporary folder, and, when it has <see cref="SandboxPolicy.GitExcludes"/>, the file
    /// <c>core.excludesFile</c> names in command scope. The sandbox makes that file.
    /// </summary>
    public static SandboxPolicy ForRun(SandboxPolicy policy, CommandPlatform platform, string temporaryFolder, string excludesFile)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentException.ThrowIfNullOrEmpty(temporaryFolder);
        ArgumentException.ThrowIfNullOrEmpty(excludesFile);
        Dictionary<string, string> environment = new(policy.Environment, StringComparer.Ordinal);
        environment["PATH"] = platform.SearchPath;
        environment["TMPDIR"] = temporaryFolder;
        if (policy.GitExcludes is not null)
        {
            int count = int.Parse(environment["GIT_CONFIG_COUNT"], CultureInfo.InvariantCulture);
            string number = count.ToString(CultureInfo.InvariantCulture);
            environment["GIT_CONFIG_KEY_" + number] = "core.excludesFile";
            environment["GIT_CONFIG_VALUE_" + number] = excludesFile;
            environment["GIT_CONFIG_COUNT"] = (count + 1).ToString(CultureInfo.InvariantCulture);
        }

        return policy with { Environment = environment };
    }

    /// <summary>Now an empty regular file, reached by its own path: no link at it or on the way to it.</summary>
    private static bool IsEmptyRegularFile(string path)
    {
        try
        {
            FileInfo file = new(path);
            return file.LinkTarget is null && file.Exists && file.Length == 0
                && string.Equals(Diagnostics.FolderPaths.Resolved(path), path, StringComparison.Ordinal);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>An exclude pattern for exactly <paramref name="relative"/> from the work tree's root; null for a name a line cannot hold plainly (a line break, a trailing space).</summary>
    private static string? Pattern(string relative)
    {
        if (relative.Length == 0 || relative.EndsWith(' ') || relative.Contains('\n', StringComparison.Ordinal) || relative.Contains('\r', StringComparison.Ordinal))
        {
            return null;
        }

        StringBuilder pattern = new("/");
        foreach (char c in relative)
        {
            if (c is '*' or '?' or '[' or '\\')
            {
                pattern.Append('\\');
            }

            pattern.Append(c);
        }

        return pattern.ToString();
    }
}
