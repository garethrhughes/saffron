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
}

/// <summary>
/// ADR 0059: the toolchain folders the user listed, bound read-only into every command, and the deny list that no listing
/// can get past. A listed folder is checked by the path it was listed at, by the path it resolves to through its links,
/// and by the resolution of every folder on the way to it, each time a command's mounts are built: it must be inside the
/// home folder and not the home folder itself; it must not be, be inside, or lead into a denied folder, nor hold one
/// (whether or not that one exists yet). A refused folder is left out; the command still runs without it.
/// </summary>
[SupportedOSPlatform("linux")]
public static class ToolchainFolders
{
    /// <summary>
    /// The deny list in the home folder (ADR 0059, point 3): credentials, keys and Saffron's own folder. It may grow by
    /// record; it never shrinks without the owner. Saffron's data folder is denied as well, wherever it is, and so is each
    /// provider runtime's own folder (its login and credentials, R-014), which the head names from the adapter: a vendor's
    /// folder name is written only in its adapter (<c>VendorWordsTests</c>).
    /// </summary>
    public static IReadOnlyList<string> DeniedInHome { get; } =
    [
        ".ssh", ".gnupg", ".aws", ".config", ".docker", ".kube", ".netrc", ".git-credentials", ".local/share/keyrings",
        ".nuget/NuGet", ".npmrc", AppIdentity.GlobalFolderName,
    ];

    /// <summary>The writable scratch the tool home variables name: in the sandbox's own private <c>/tmp</c>.</summary>
    public const string ToolHome = "/tmp/saffron-tool-home";

    /// <summary>Folders below a listed one whose programs go on PATH, in this order, where they exist.</summary>
    private static readonly string[] ProgramFolders = ["shims", "bin"];

    private const string NuGetPackages = ".nuget/packages";
    private const string DotnetProgram = "dotnet";

    /// <summary>Null when <paramref name="folder"/> may be bound, else why not.</summary>
    /// <param name="accountHome">The account's home folder from the password file, when it differs from <paramref name="homeDirectory"/>: its deny list holds too.</param>
    /// <param name="runtimeFolders">The provider runtimes' own folders: denied as the deny list's are.</param>
    public static ToolchainRefusal? Check(string folder, string homeDirectory, string dataDirectory, string? accountHome = null, IReadOnlyList<string>? runtimeFolders = null) =>
        Resolve(folder, homeDirectory, dataDirectory, accountHome, runtimeFolders ?? []).Refusal;

    /// <summary>The binds, PATH entries and tool variables of <paramref name="request"/>; <see cref="ToolchainPlan.None"/> for none.</summary>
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
        foreach (string folder in request.Folders.Distinct(StringComparer.Ordinal))
        {
            (string? source, ToolchainRefusal? refusal) = Resolve(folder, request.HomeDirectory, request.DataDirectory, accountHome, request.RuntimeFolders);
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

            searchPath.AddRange(ProgramFolders.Where(name => Directory.Exists(Path.Combine(source, name))).Select(name => Path.Combine(target, name)));
            if (string.Equals(target, Path.Combine(Path.TrimEndingDirectorySeparator(request.HomeDirectory), NuGetPackages), StringComparison.Ordinal))
            {
                environment["NUGET_PACKAGES"] = target;
            }
        }

        if (binds.Count > 0)
        {
            // Point 4: the tool homes are writable scratch inside the sandbox; nothing a tool writes there outlives the command.
            environment["DOTNET_CLI_HOME"] = ToolHome;

            // The .NET runtime keeps its named mutexes' files under XDG_RUNTIME_DIR, which must exist, else under $HOME/.dotnet,
            // which a listed ~/.dotnet makes read-only (found running this repository's check, AC-15). The command's own
            // private /tmp: nothing of the host's runtime folder is there.
            environment["XDG_RUNTIME_DIR"] = "/tmp";
            environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            environment["DOTNET_NOLOGO"] = "1";
        }

        return new ToolchainPlan(binds, searchPath, environment, refused);
    }

    /// <summary>The folder resolved through its links, or why it is refused.</summary>
    private static (string? Source, ToolchainRefusal? Refusal) Resolve(
        string folder, string homeDirectory, string dataDirectory, string? accountHome, IReadOnlyList<string> runtimeFolders)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        if (Lexical(folder) is not string listed || FolderPaths.Resolved(listed) is not string resolved || !Directory.Exists(resolved))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.NotFound));
        }

        resolved = Path.TrimEndingDirectorySeparator(resolved);
        List<string> homes = [.. new[] { homeDirectory, accountHome }.OfType<string>().Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.Ordinal)];
        List<string> resolvedHomes = [.. homes.Select(home => FolderPaths.Resolved(home) ?? home).Select(Path.TrimEndingDirectorySeparator)];
        if (homes.Any(home => Same(listed, home)) || resolvedHomes.Any(home => Same(resolved, home)))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.Home));
        }

        string home = Path.TrimEndingDirectorySeparator(homeDirectory);
        string resolvedHome = resolvedHomes[0];
        if (!Below(listed, home) || !Below(resolved, resolvedHome))
        {
            return (null, new ToolchainRefusal(ToolchainRefusalKind.OutsideHome));
        }

        // Every way the folder is reached: as listed, as resolved, and each folder on the way to it, resolved.
        List<string> reached = [listed, resolved, .. Prefixes(listed, home).Select(FolderPaths.Resolved).OfType<string>().Select(Path.TrimEndingDirectorySeparator)];
        List<(string Denied, IReadOnlyList<string> Forms)> deniedFolders = [.. Denied(homes, [dataDirectory, .. runtimeFolders])];
        foreach ((string denied, IReadOnlyList<string> forms) in deniedFolders)
        {
            if (reached.Any(path => forms.Any(form => BwrapArguments.IsInside(path, form))))
            {
                return (null, new ToolchainRefusal(ToolchainRefusalKind.Denied, denied));
            }
        }

        foreach ((string denied, IReadOnlyList<string> forms) in deniedFolders)
        {
            if (forms.Any(form => BwrapArguments.IsInside(form, listed) || BwrapArguments.IsInside(form, resolved)))
            {
                return (null, new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, denied));
            }
        }

        return (resolved, null);
    }

    /// <summary>Each denied folder by its lexical path, with that path and the path it resolves to now.</summary>
    private static IEnumerable<(string Denied, IReadOnlyList<string> Forms)> Denied(IReadOnlyList<string> homes, IReadOnlyList<string> saffronAndRuntimeFolders)
    {
        IEnumerable<string> lexical = homes.SelectMany(home => DeniedInHome.Select(name => Path.Combine(home, name)))
            .Concat(saffronAndRuntimeFolders.Where(folder => folder.Length > 0).Select(Path.TrimEndingDirectorySeparator));
        foreach (string denied in lexical)
        {
            string? resolved = FolderPaths.Resolved(denied) is string found ? Path.TrimEndingDirectorySeparator(found) : null;
            yield return (denied, resolved is null || resolved == denied ? [denied] : [denied, resolved]);
        }
    }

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

    /// <summary>A full path, without <c>.</c> or <c>..</c> steps or a trailing separator; null for anything else.</summary>
    private static string? Lexical(string folder) =>
        folder.Length > 0 && Path.IsPathFullyQualified(folder) && !folder.Contains('\0', StringComparison.Ordinal)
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
