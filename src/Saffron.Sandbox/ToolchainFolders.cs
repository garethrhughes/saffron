using System.Runtime.Versioning;
using Saffron.Contracts.Hosting;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>One toolchain folder bound read-only: <paramref name="Source"/> resolved through its links, at <paramref name="Target"/>, the path the user listed.</summary>
public sealed record ToolchainBind(string Source, string Target);

/// <summary>What the toolchain folders add to one command: the binds, the search path ahead of the fixed one, and the tool variables.</summary>
/// <param name="Refused">How many listed folders the deny list left out; never which.</param>
public sealed record ToolchainPlan(IReadOnlyList<ToolchainBind> Binds, IReadOnlyList<string> SearchPath, IReadOnlyDictionary<string, string> Environment, int Refused)
{
    public static ToolchainPlan None { get; } = new([], [], new Dictionary<string, string>(StringComparer.Ordinal), 0);

    /// <summary>Folders under a bound one laid over with an empty one, at their path in the sandbox: a key store (<see cref="ToolchainFolders.MaskedInHome"/>).</summary>
    public IReadOnlyList<string> MaskedFolders { get; init; } = [];

    /// <summary>Files under a bound folder laid over with an empty, read-only one, at their path in the sandbox: a credential file.</summary>
    public IReadOnlyList<string> MaskedFiles { get; init; } = [];

    /// <summary>The folders <c>DOTNET_CLI_HOME</c> and <c>XDG_RUNTIME_DIR</c> name, made by bwrap for the command's user alone; none when nothing is bound.</summary>
    public IReadOnlyList<string> PrivateFolders { get; init; } = [];
}

/// <summary>What is laid over the folders a command is shown at their own path, after every bind: denied folders and key stores emptied, credential files emptied.</summary>
public sealed record ShownOverlays(IReadOnlyList<string> Folders, IReadOnlyList<string> Files)
{
    /// <summary>How many of them lie outside every hidden folder and every folder the command is shown (a link out of home).</summary>
    public int OutsideHidden { get; init; }
}

/// <summary>
/// ADR 0059: the toolchain folders the user listed, bound read-only into every command, and the deny list that no listing
/// can get past. A listed folder is checked by the path it was listed at, by the path it resolves to through its links,
/// and by the resolution of every folder on the way to it, each time a command's mounts are built: it must be inside the
/// home folder and not the home folder itself, and its path must hold no colon; it must not be, be inside, or lead into a
/// denied or masked folder, nor hold a denied one (whether or not that one exists yet); and it must not be, be inside, lead
/// into or hold a folder commands can write (a project, a worktree, the Scratchpad). A refused folder is left out; the
/// command still runs without it. Inside an allowed folder, each key store and credential file of <see cref="MaskedInHome"/>
/// that is there is laid over with an empty one.
/// </summary>
[SupportedOSPlatform("linux")]
public static class ToolchainFolders
{
    /// <summary>
    /// The deny list in the home folder (ADR 0059, point 3; infosec F-4): credentials, keys, browser and mail profiles,
    /// sandboxed apps' own homes. It may grow by record; it never shrinks without the owner. Saffron's own folders are denied
    /// as well, for every channel (<see cref="AppIdentity.KnownChannels"/>): the folder in home, the data folder in
    /// <c>~/.local/share</c> and beside this build's data folder, wherever that is. So is each provider runtime's own folder
    /// (its login and credentials, R-014), which the head names from the adapter: a vendor's folder name is written only in
    /// its adapter (<c>VendorWordsTests</c>).
    /// </summary>
    public static IReadOnlyList<string> DeniedInHome { get; } =
    [
        ".ssh", ".gnupg", ".aws", ".config", ".docker", ".kube", ".netrc", ".git-credentials", ".local/share/keyrings",
        ".nuget/NuGet", ".npmrc", ".azure", ".pki", ".password-store", ".mozilla", ".thunderbird", ".var/app", "snap",
        ".microsoft", ".minikube", ".oci", ".vault-token",
    ];

    /// <summary>
    /// Key stores and credential files that toolchain folders hold (review of ADR 0059's build; infosec F-3): hidden even when
    /// the folder holding them is listed (a folder laid over with an empty one, a file with an empty read-only file), and a
    /// listed folder inside one is refused. <c>~/.dotnet/corefx</c> is the .NET certificate store, private keys included.
    /// Cargo's own config (<c>config</c>, <c>config.toml</c>) may hold a registry token or a proxy's password, and Gradle's
    /// init scripts repository credentials: they are hidden whole, settings and all (ADR 0059 review, C-2); a project's own
    /// config still applies. It may grow by record.
    /// </summary>
    public static IReadOnlyList<string> MaskedInHome { get; } =
    [
        ".dotnet/corefx", ".cargo/credentials", ".cargo/credentials.toml", ".cargo/config", ".cargo/config.toml", ".gradle/gradle.properties",
        ".gradle/init.gradle", ".gradle/init.gradle.kts", ".gradle/init.d", ".m2/settings.xml", ".m2/settings-security.xml",
        ".terraform.d/credentials.tfrc.json", ".gem/credentials", ".pub-cache/credentials.json", ".android/adbkey", ".android/debug.keystore",
    ];

    /// <summary>
    /// The writable scratch the tool home variables name: in the sandbox's own <c>/run</c>, which is empty for every command (feature 0055, AC-11; ADR 0091, point 3).
    /// Never in <c>/tmp</c>, which an agent's commands keep: what one left there could steer a later one's tools. The folder that holds it, where the registry
    /// socket is bound, is not it.
    /// </summary>
    public const string ToolHome = "/run/saffron/home";

    /// <summary>
    /// The folder <c>XDG_RUNTIME_DIR</c> names: in the sandbox's own <c>/run</c>, made by bwrap with mode 0700, as a runtime
    /// folder must be. Its path is short, as a socket's address holds 107 bytes. The .NET runtime keeps its named mutexes' files there, else under <c>$HOME/.dotnet</c>, which a listed
    /// <c>~/.dotnet</c> makes read-only (found running this repository's check, AC-15).
    /// </summary>
    public const string RuntimeDirectory = "/run/saffron/runtime";

    /// <summary>Folders below a listed one whose programs go on PATH, in this order, where they exist.</summary>
    private static readonly string[] ProgramFolders = ["shims", "bin"];

    private const string NuGetPackages = ".nuget/packages";
    private const string DotnetProgram = "dotnet";
    private const string DataHome = ".local/share";

    /// <summary>Null when <paramref name="folder"/> may be bound, else why not.</summary>
    /// <param name="accountHome">The account's home folder from the password file, when it differs from <paramref name="homeDirectory"/>: its deny list holds too.</param>
    /// <param name="runtimeFolders">The provider runtimes' own folders: denied as the deny list's are.</param>
    public static ToolchainRefusal? Check(string folder, string homeDirectory, string dataDirectory, string? accountHome = null, IReadOnlyList<string>? runtimeFolders = null) =>
        Check(folder, new ToolchainRequest(homeDirectory, dataDirectory, []) { RuntimeFolders = runtimeFolders ?? [] }, accountHome);

    /// <summary>Null when <paramref name="folder"/> may be bound, else why not, checked against all of <paramref name="around"/> but its folders.</summary>
    public static ToolchainRefusal? Check(string folder, ToolchainRequest around, string? accountHome)
    {
        ArgumentNullException.ThrowIfNull(around);
        return Resolve(folder, around, accountHome).Refusal;
    }

    /// <summary>The binds, masks, PATH entries and tool variables of <paramref name="request"/>; <see cref="ToolchainPlan.None"/> for none.</summary>
    public static ToolchainPlan Plan(ToolchainRequest? request, string? accountHome)
    {
        if (request is null || request.Folders.Count == 0)
        {
            return ToolchainPlan.None;
        }

        List<ToolchainBind> binds = [];
        List<string> searchPath = [];
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        int refused = 0;
        List<(string Path, IReadOnlyList<string> Forms)> writable = [.. WithForms(request.WritableFolders)];
        foreach (string folder in request.Folders.Distinct(StringComparer.Ordinal))
        {
            (string? source, ToolchainRefusal? refusal) = Resolve(folder, request, accountHome);
            if (refusal is not null || source is null)
            {
                refused++;
                continue;
            }

            string target = Lexical(folder)!;
            binds.Add(new ToolchainBind(source, target));
            if (File.Exists(Path.Combine(source, DotnetProgram)) && IsProgram(Path.Combine(source, DotnetProgram)))
            {
                searchPath.Add(target);
                environment.TryAdd("DOTNET_ROOT", target);
            }
            else if (HoldsProgram(source))
            {
                searchPath.Add(target);
            }

            // C-3: a program folder that resolves into, or holds, a folder commands can write never goes on PATH.
            searchPath.AddRange(ProgramFolders
                .Where(name => Directory.Exists(Path.Combine(source, name)) && !ReachesWritable(Path.Combine(source, name), writable))
                .Select(name => Path.Combine(target, name)));
            if (string.Equals(target, Path.Combine(Path.TrimEndingDirectorySeparator(request.HomeDirectory), NuGetPackages), StringComparison.Ordinal))
            {
                environment["NUGET_PACKAGES"] = target;
            }
        }

        if (binds.Count == 0)
        {
            return new ToolchainPlan(binds, searchPath, environment, refused);
        }

        // Point 4: the tool homes are writable scratch inside the sandbox; nothing a tool writes there outlives the command.
        environment["DOTNET_CLI_HOME"] = ToolHome;
        environment["XDG_RUNTIME_DIR"] = RuntimeDirectory;
        environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        environment["DOTNET_NOLOGO"] = "1";

        // The first run of a .NET SDK makes an HTTPS development certificate in the certificate store, which is laid over
        // empty: it would make a new key in the sandbox for every command and throw it away.
        environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";
        (List<string> maskedFolders, List<string> maskedFiles) = Masks(binds, Homes(request.HomeDirectory, accountHome));
        return new ToolchainPlan(binds, searchPath, environment, refused)
        {
            MaskedFolders = maskedFolders,
            MaskedFiles = maskedFiles,
            PrivateFolders = [ToolHome, RuntimeDirectory],
        };
    }

    /// <summary>The folder resolved through its links, or why it is refused.</summary>
    private static (string? Source, ToolchainRefusal? Refusal) Resolve(string folder, ToolchainRequest around, string? accountHome)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentException.ThrowIfNullOrEmpty(around.HomeDirectory);
        ArgumentException.ThrowIfNullOrEmpty(around.DataDirectory);

        // Infosec F-5: the folder's path goes on PATH, which a colon would split.
        if (folder.Contains(':', StringComparison.Ordinal))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.BadPath));
        }

        if (Lexical(folder) is not string listed || FolderPaths.Resolved(listed) is not string resolved || !Directory.Exists(resolved))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.NotFound));
        }

        resolved = Path.TrimEndingDirectorySeparator(resolved);
        List<string> homes = Homes(around.HomeDirectory, accountHome);
        List<string> resolvedHomes = [.. homes.Select(home => FolderPaths.Resolved(home) ?? home).Select(Path.TrimEndingDirectorySeparator)];
        if (homes.Any(home => Same(listed, home)) || resolvedHomes.Any(home => Same(resolved, home)))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.Home));
        }

        string home = homes[0];
        if (!Below(listed, home) || !Below(resolved, resolvedHomes[0]))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.OutsideHome));
        }

        // Every way the folder is reached: as listed, as resolved, and each folder on the way to it, resolved.
        List<string> reached = [listed, resolved, .. Prefixes(listed, home).Select(FolderPaths.Resolved).OfType<string>().Select(Path.TrimEndingDirectorySeparator)];
        List<(string Path, IReadOnlyList<string> Forms)> denied = [.. WithForms(DeniedFolders(homes, around.DataDirectory, around.RuntimeFolders))];
        List<(string Path, IReadOnlyList<string> Forms)> masked = [.. WithForms(homes.SelectMany(each => MaskedInHome.Select(name => Path.Combine(each, name))))];
        if (FirstReaching(reached, [.. denied, .. masked]) is string into)
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.Denied, into));
        }

        if (FirstHeld(listed, resolved, denied) is string held)
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, held));
        }

        // Infosec F-2: a folder commands can write, bound read-only into every command, would let one thread's commands put
        // a program on every other thread's PATH; one holding such a folder would show other repositories to every command.
        List<(string Path, IReadOnlyList<string> Forms)> writable = [.. WithForms(around.WritableFolders)];
        if (FirstReaching(reached, writable) is string writes)
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.Writable, writes));
        }

        return FirstHeld(listed, resolved, writable) is string holds
            ? (null, new ToolchainRefusal(ToolchainRefusalKind.HoldsWritable, holds))
            : (resolved, null);
    }

    /// <summary>The program folder, resolved through its links, is, is inside or holds one of <paramref name="writable"/>; or cannot be resolved.</summary>
    private static bool ReachesWritable(string programFolder, IReadOnlyList<(string Path, IReadOnlyList<string> Forms)> writable)
    {
        if (FolderPaths.Resolved(programFolder) is not string resolved)
        {
            return true;
        }

        resolved = Path.TrimEndingDirectorySeparator(resolved);
        return FirstReaching([programFolder, resolved], writable) is not null || FirstHeld(programFolder, resolved, writable) is not null;
    }

    /// <summary>The home folder and the account's own, when it differs; without trailing separators.</summary>
    internal static List<string> Homes(string? homeDirectory, string? accountHome) =>
        [.. new[] { homeDirectory, accountHome }.OfType<string>().Where(home => home.Length > 0).Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Every folder no listing may reach: the deny list and each channel's own folders in each home folder, this build's
    /// data folder and each channel's beside it, and the provider runtimes' own folders.
    /// </summary>
    private static IEnumerable<string> DeniedFolders(IReadOnlyList<string> homes, string? dataDirectory, IReadOnlyList<string> runtimeFolders) =>
        NeverShown(homes, runtimeFolders).Concat(SaffronData(homes, dataDirectory)).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// The folders no command is shown, nor a work tree around one that is, holds or sits inside one: the deny list and
    /// Saffron's own folder in each home folder, and the provider runtimes' own folders.
    /// </summary>
    internal static IEnumerable<string> NeverShown(IReadOnlyList<string> homes, IReadOnlyList<string> runtimeFolders) =>
        homes.SelectMany(home => DeniedInHome.Concat(AppIdentity.KnownChannels.Select(channel => "." + channel)).Select(name => Path.Combine(home, name)))
            .Concat(runtimeFolders.Where(folder => folder.Length > 0).Select(Path.TrimEndingDirectorySeparator))
            .Distinct(StringComparer.Ordinal);

    /// <summary>Each masked path (<see cref="MaskedInHome"/>) in each home folder.</summary>
    internal static IEnumerable<string> MaskedIn(IReadOnlyList<string> homes) =>
        homes.SelectMany(home => MaskedInHome.Select(name => Path.Combine(home, name))).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Saffron's data folders: each channel's in each home folder, this build's and each channel's beside it. A work tree
    /// may sit inside one (a thread's worktree) but never be or hold one.
    /// </summary>
    internal static IEnumerable<string> SaffronData(IReadOnlyList<string> homes, string? dataDirectory)
    {
        IEnumerable<string> inHomes = homes.SelectMany(home => AppIdentity.KnownChannels.Select(channel => Path.Combine(home, DataHome, channel)));
        if (string.IsNullOrEmpty(dataDirectory))
        {
            return inHomes;
        }

        string trimmed = Path.TrimEndingDirectorySeparator(dataDirectory);
        IEnumerable<string> data = Path.GetDirectoryName(trimmed) is string parent ? [trimmed, .. AppIdentity.KnownChannels.Select(channel => Path.Combine(parent, channel))] : [trimmed];
        return inHomes.Concat(data).Distinct(StringComparer.Ordinal);
    }

    /// <summary>Every path each of <paramref name="folders"/> is known by: as written, and resolved through its links now.</summary>
    internal static IEnumerable<string> AllForms(IEnumerable<string> folders) => WithForms(folders).SelectMany(folder => folder.Forms).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// The first denied or masked path whose written path, below the working folder, passes through a link there (one of
    /// its steps, itself included, is a link): a command could change that link, so the path's masks cannot be trusted and
    /// the command is refused (<see cref="SandboxReasons.ProtectedPathUnsafe"/>, as for a read-only entry). The way to the
    /// working folder may be a link; only the steps below it count. Null when there is none.
    /// </summary>
    public static string? LinkedInWorkingFolder(SandboxPolicy policy, string? accountHome)
    {
        ArgumentNullException.ThrowIfNull(policy);
        List<string> homes = HomesOf(policy, accountHome);
        string work = Path.TrimEndingDirectorySeparator(policy.WorkingDirectory);
        work = FolderPaths.Resolved(work) is string resolved ? Path.TrimEndingDirectorySeparator(resolved) : work;
        IEnumerable<string> candidates = DeniedFolders(homes, DataDirectoryOf(policy), RuntimeFoldersOf(policy)).Concat(MaskedIn(homes)).Distinct(StringComparer.Ordinal);
        return candidates.FirstOrDefault(candidate => StepsBelow(candidate, work) is string[] steps && ThroughALink(work, steps));
    }

    /// <summary>The steps of <paramref name="path"/> below the first of its parents that is, or resolves to, <paramref name="work"/>; null when none does.</summary>
    private static string[]? StepsBelow(string path, string work)
    {
        string[] segments = Path.TrimEndingDirectorySeparator(path).Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int index = 1; index < segments.Length; index++)
        {
            string prefix = "/" + string.Join('/', segments[..index]);
            if (string.Equals(prefix, work, StringComparison.Ordinal) || string.Equals(FolderPaths.Resolved(prefix), work, StringComparison.Ordinal))
            {
                return segments[index..];
            }
        }

        return null;
    }

    /// <summary>Walks <paramref name="steps"/> down from <paramref name="work"/> without following a link: whether one of them is a link.</summary>
    private static bool ThroughALink(string work, string[] steps)
    {
        string path = work;
        foreach (string step in steps)
        {
            path = Path.Combine(path, step);
            FileSystemInfo info = new FileInfo(path);
            if (!info.Exists)
            {
                info = new DirectoryInfo(path);
            }

            if (info.LinkTarget is not null)
            {
                return true;
            }

            if (!info.Exists)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>The folders the sandbox makes for itself, empty: nothing of the host's in them is shown to lay over.</summary>
    private static IReadOnlyList<string> SandboxOwnFolders { get; } = ["/tmp", "/run", "/dev", "/proc"];

    /// <summary>
    /// Each folder between <paramref name="workingDirectory"/> and a mask inside it, parents first (by depth, then by name):
    /// the folders <see cref="ToolchainMounts.Pinned"/> binds onto themselves. The walk down from the working folder follows
    /// no link: it stops at a step that is one, or that is not a folder.
    /// </summary>
    public static IReadOnlyList<string> PinnedAbove(string workingDirectory, IEnumerable<string> masks)
    {
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        ArgumentNullException.ThrowIfNull(masks);
        string work = Path.TrimEndingDirectorySeparator(workingDirectory);
        HashSet<string> pinned = new(StringComparer.Ordinal);
        foreach (string mask in masks)
        {
            if (StrictlyBelow(Path.TrimEndingDirectorySeparator(mask), work) is not string relative)
            {
                continue;
            }

            string[] steps = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string path = work;
            foreach (string step in steps.SkipLast(1))
            {
                path = Path.Combine(path, step);
                DirectoryInfo folder = new(path);
                if (step is "." or ".." || folder.LinkTarget is not null || !folder.Exists)
                {
                    break;
                }

                pinned.Add(path);
            }
        }

        return [.. pinned.OrderBy(path => path.Count(character => character == '/')).ThenBy(path => path, StringComparer.Ordinal)];
    }

    /// <summary>The home folders of <paramref name="policy"/>: its <c>HOME</c> and the account's, when known; without trailing separators.</summary>
    internal static List<string> HomesOf(SandboxPolicy policy, string? accountHome) =>
        Homes(policy.Environment.TryGetValue("HOME", out string? named) ? named : null, accountHome);

    /// <summary>The runtimes' own folders a policy names, with or without toolchain folders listed.</summary>
    internal static IReadOnlyList<string> RuntimeFoldersOf(SandboxPolicy policy) =>
        [.. policy.RuntimeFolders.Concat(policy.Toolchains?.RuntimeFolders ?? []).Distinct(StringComparer.Ordinal)];

    /// <summary>Saffron's data folder a policy names, with or without toolchain folders listed.</summary>
    internal static string? DataDirectoryOf(SandboxPolicy policy) => policy.DataDirectory ?? policy.Toolchains?.DataDirectory;

    /// <summary>
    /// Every denied folder or file and every masked path that the command could reach, to be laid over with an empty one
    /// after every bind: one a folder the command is shown holds (the working folder, the rest of the work tree, the
    /// read-only folders, each at its own path: <paramref name="policy"/> as the sandbox resolved it), and one outside every
    /// hidden folder and the sandbox's own, which the read-only root shows (a denied entry in a home folder that links out of
    /// it, R-054). One that is a link is not laid over (its target is); one that holds the working folder is not either, or
    /// the working folder would be hidden. The toolchain folders' own masks are <see cref="Plan"/>'s.
    /// </summary>
    public static ShownOverlays Overlays(SandboxPolicy policy, string? accountHome)
    {
        ArgumentNullException.ThrowIfNull(policy);
        List<string> homes = HomesOf(policy, accountHome);
        string work = policy.WorkingDirectory;
        List<string> shown = [work, .. policy.ReadOnlyAround, .. policy.ReadOnlyInside];
        List<string> unseen = [.. policy.Hidden.Select(folder => FolderPaths.Resolved(folder) ?? folder).Select(Path.TrimEndingDirectorySeparator), .. SandboxOwnFolders];
        IEnumerable<string> candidates = DeniedFolders(homes, DataDirectoryOf(policy), RuntimeFoldersOf(policy))
            .Concat(homes.SelectMany(each => MaskedInHome.Select(name => Path.Combine(each, name))));
        SortedSet<string> folders = new(StringComparer.Ordinal);
        SortedSet<string> files = new(StringComparer.Ordinal);
        foreach ((string _, IReadOnlyList<string> forms) in WithForms(candidates))
        {
            bool Reached(string form) =>
                shown.Any(folder => Below(form, Path.TrimEndingDirectorySeparator(folder))) || !unseen.Any(folder => BwrapArguments.IsInside(form, folder));
            foreach (string form in forms.Where(form => Reached(form) && !BwrapArguments.IsInside(work, form)))
            {
                // Only a path the kernel reaches as written, with no link on it: bwrap mounts over that path itself.
                if (!string.Equals(FolderPaths.Resolved(form), form, StringComparison.Ordinal))
                {
                    continue;
                }

                if (Directory.Exists(form))
                {
                    folders.Add(form);
                }
                else if (File.Exists(form))
                {
                    files.Add(form);
                }
            }
        }

        bool OutsideEverything(string path) =>
            !shown.Any(folder => Below(path, Path.TrimEndingDirectorySeparator(folder))) && !unseen.Any(folder => BwrapArguments.IsInside(path, folder));
        return new ShownOverlays([.. folders], [.. files]) { OutsideHidden = folders.Concat(files).Count(OutsideEverything) };
    }

    /// <summary>Each folder by its lexical path, with that path and the path it resolves to now.</summary>
    private static IEnumerable<(string Path, IReadOnlyList<string> Forms)> WithForms(IEnumerable<string> folders)
    {
        foreach (string folder in folders.Where(folder => folder.Length > 0).Select(Path.TrimEndingDirectorySeparator))
        {
            string? resolved = FolderPaths.Resolved(folder) is string found ? Path.TrimEndingDirectorySeparator(found) : null;
            yield return (folder, resolved is null || resolved == folder ? [folder] : [folder, resolved]);
        }
    }

    /// <summary>The first of <paramref name="folders"/> that one of <paramref name="reached"/> is, or is inside.</summary>
    private static string? FirstReaching(IReadOnlyList<string> reached, IReadOnlyList<(string Path, IReadOnlyList<string> Forms)> folders) =>
        folders.FirstOrDefault(folder => reached.Any(path => folder.Forms.Any(form => BwrapArguments.IsInside(path, form)))).Path;

    /// <summary>The first of <paramref name="folders"/> that the listed folder holds, as listed or as resolved.</summary>
    private static string? FirstHeld(string listed, string resolved, IReadOnlyList<(string Path, IReadOnlyList<string> Forms)> folders) =>
        folders.FirstOrDefault(folder => folder.Forms.Any(form => BwrapArguments.IsInside(form, listed) || BwrapArguments.IsInside(form, resolved))).Path;

    /// <summary>
    /// Where each masked path that is there shows inside the bound folders, by its lexical path and the path it resolves to,
    /// at the path the folder is bound at: folders and files apart, sorted. A masked entry that is itself a link is not laid
    /// over: its target is, where a bound folder shows it, through the resolved form.
    /// </summary>
    private static (List<string> Folders, List<string> Files) Masks(IReadOnlyList<ToolchainBind> binds, IReadOnlyList<string> homes)
    {
        SortedSet<string> folders = new(StringComparer.Ordinal);
        SortedSet<string> files = new(StringComparer.Ordinal);
        foreach ((string _, IReadOnlyList<string> forms) in WithForms(homes.SelectMany(home => MaskedInHome.Select(name => Path.Combine(home, name)))))
        {
            foreach (ToolchainBind bind in binds)
            {
                foreach (string form in forms)
                {
                    if ((StrictlyBelow(form, bind.Source) ?? StrictlyBelow(form, bind.Target)) is not string relative)
                    {
                        continue;
                    }

                    string host = Path.Combine(bind.Source, relative);
                    string shown = Path.Combine(bind.Target, relative);
                    if (new FileInfo(host).LinkTarget is not null)
                    {
                        continue;
                    }

                    if (Directory.Exists(host))
                    {
                        folders.Add(shown);
                    }
                    else if (File.Exists(host))
                    {
                        files.Add(shown);
                    }
                }
            }
        }

        return ([.. folders], [.. files]);
    }

    /// <summary>The path of <paramref name="path"/> below <paramref name="folder"/>, or null when it is not strictly below it.</summary>
    private static string? StrictlyBelow(string path, string folder) =>
        Below(path, folder) ? path[(folder.Length + 1)..] : null;

    /// <summary>Each folder from the one just below <paramref name="home"/> down to <paramref name="listed"/>'s parent.</summary>
    private static IEnumerable<string> Prefixes(string listed, string home)
    {
        string path = home;
        string[] steps = listed[(home.Length + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < steps.Length - 1; index++)
        {
            path = Path.Combine(path, steps[index]);
            yield return path;
        }
    }

    /// <summary>A full path, without <c>.</c> or <c>..</c> steps or a trailing separator, and without a colon; null for anything else.</summary>
    private static string? Lexical(string folder) =>
        folder.Length > 0 && Path.IsPathFullyQualified(folder) && folder.IndexOfAny(['\0', ':']) < 0
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
            : null;

    private static bool Same(string path, string other) => string.Equals(path, other, StringComparison.Ordinal);

    private static bool Below(string path, string folder) => path.StartsWith(folder + "/", StringComparison.Ordinal);

    /// <summary>The folder itself holds a program: a regular file anyone may run.</summary>
    private static bool HoldsProgram(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder).Any(IsProgram);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsProgram(string file)
    {
        try
        {
            FileInfo info = new(file);
            return info.LinkTarget is null && (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
