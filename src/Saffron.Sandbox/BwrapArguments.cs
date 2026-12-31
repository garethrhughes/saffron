using System.Globalization;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>A file laid over with an empty, read-only one: <paramref name="Path"/> in the sandbox, from the empty file at descriptor <paramref name="Fd"/>.</summary>
public sealed record MaskedFile(string Path, int Fd);

/// <summary>
/// What the toolchain folders add to one command's mounts (ADR 0059): the read-only binds, the key stores laid over with
/// an empty folder and the credential files with an empty file, and the 0700 folders <c>DOTNET_CLI_HOME</c> and <c>XDG_RUNTIME_DIR</c> name.
/// </summary>
public sealed record ToolchainMounts(IReadOnlyList<ToolchainBind> Binds, IReadOnlyList<string> MaskedFolders, IReadOnlyList<MaskedFile> MaskedFiles, IReadOnlyList<string> PrivateFolders)
{
    /// <summary>
    /// Each folder between the working folder and a mask inside it, parents first: bound onto itself, writable, so it is a
    /// mount point a command can neither rename nor remove, and a later command's mask is still laid at the same path.
    /// </summary>
    public IReadOnlyList<string> Pinned { get; init; } = [];

    /// <summary>
    /// ADR 0081: each git folder in the working folder as the command starts, bound read-only with the policy's own read-only
    /// folders. The folders above them are in <see cref="Pinned"/>.
    /// </summary>
    public IReadOnlyList<string> GitFolders { get; init; } = [];

    /// <summary>
    /// ADR 0081: the descriptor Saffron holds for a git folder or a folder above one, by its path: that is mounted there, not what
    /// the path leads to by then. Empty with a bwrap older than <see cref="LinuxCommandSandbox.BindsDescriptorsFrom"/>.
    /// </summary>
    public IReadOnlyDictionary<string, int> Held { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// ADR 0067, point 2: each host socket a command could see, at its path in the sandbox, laid over with an empty, read-only
    /// file after every other mount, the policy's files included, so connecting to it fails.
    /// </summary>
    public IReadOnlyList<MaskedFile> CoveredSockets { get; init; } = [];

    /// <summary>Those of <see cref="MaskedFolders"/> that a command can't write to either.</summary>
    public IReadOnlyList<string> ReadOnlyMasks { get; init; } = [];

    /// <summary>
    /// The most places in the working folder that are bound onto themselves before something is laid over them. bwrap reads its whole list of mounts for each one it makes, so each is
    /// slower than the last: with 1,000 sockets, a second mount for every one took a command's start from 1.4 s to 6 s, and for this many adds a few tenths of a second at most.
    /// </summary>
    public const int MostFoundFirst = 100;

    /// <summary>
    /// How many are, in the order they are laid: folders, files, files that may hold secrets, sockets. Given up past it: for one that goes between Saffron's look and bwrap's mount, bwrap may make
    /// an empty file or folder in its place, with the folders above it, in the user's project. Nothing is shown that wouldn't be, and what is there is covered as before.
    /// </summary>
    public int FoundFirst { get; init; } = MostFoundFirst;

    /// <summary>
    /// ADR 0067, point 2, as built: folders anyone may write (<c>/var/tmp</c> and the like), each replaced by an empty one as
    /// <c>/tmp</c> is, so no shown folder is left for a host process and a command to share.
    /// </summary>
    public IReadOnlyList<string> SharedHidden { get; init; } = [];

    /// <summary>
    /// Feature 0025, AC-6: the run's registry proxy socket, bound read-only at <see cref="RegistryForward.SocketInSandbox"/>
    /// after every other mount, and the forwarder started in place of the program; null for none. The socket cover is worked out
    /// from the mounts without it: the socket is Saffron's own (its folders, the forwarder's, are among <see cref="Binds"/>).
    /// </summary>
    public RegistryMount? Registry { get; init; }

    /// <summary>
    /// Feature 0055, AC-12: the folder the thread's agents share as <c>/tmp</c>, for an agent's own command; null for an empty one. As the registry socket, it is not among
    /// the mounts the socket cover and the git folders are looked for from: nothing in it is looked at for either (AC-15).
    /// </summary>
    public string? Temporary { get; init; }
}

/// <summary>
/// The bwrap argument list of one command (proposal 0002, section 4; feature 0006, section 3.2; spike S10's
/// <c>sandbox.py</c>). bwrap makes the namespaces and the mounts; Saffron writes no namespace or mount code. Pure: the
/// caller resolves the policy's folders first, and <c>SandboxArgumentsTests</c> compares the list text for text.
///
/// In order: every namespace bwrap can make (user, pid, net, ipc, uts, cgroup) so there is no network but loopback, save
/// the network namespace for a run the user allowed with the network (<c>--share-net</c>, feature 0024); the
/// sandbox ends with Saffron, and its program gets a session of its own; <c>/</c> read-only; a minimal <c>/dev</c>, the
/// pid namespace's <c>/proc</c>; a private <c>/tmp</c>, empty or the thread's kept one (feature 0055), and a private, empty <c>/run</c>; each hidden folder replaced by an empty one;
/// each toolchain folder the user listed bound read-only and the 0700 tool home and runtime folder made in that <c>/run</c> (ADR 0059; feature 0055, AC-11); the rest of the work
/// tree read-only; the working folder bound read-write; each read-only folder, and each git folder found in it (ADR 0081), bound over it; the hidden folders inside a
/// shown one hidden again; then the masks, after every bind: each key store, denied folder and credential file a shown
/// folder holds laid over with an empty one; the environment cleared and set from the policy, sorted by name; the filter
/// from <paramref name="seccompFd"/>. Before the environment, each of the policy's files laid read-only over its path from
/// its own descriptor.
/// </summary>
public static class BwrapArguments
{
    public static IReadOnlyList<string> For(SandboxPolicy policy, int seccompFd, string program, IReadOnlyList<string> arguments) =>
        For(policy, seccompFd, [], program, arguments);

    /// <param name="fileFds">One descriptor for each of the policy's <see cref="SandboxPolicy.Files"/>, in order, holding its content.</param>
    public static IReadOnlyList<string> For(SandboxPolicy policy, int seccompFd, IReadOnlyList<int> fileFds, string program, IReadOnlyList<string> arguments) =>
        For(policy, seccompFd, fileFds, [], program, arguments);

    /// <param name="toolchains">ADR 0059: each toolchain folder the deny list allowed, bound read-only at its own path after the hidden folders that hold it.</param>
    public static IReadOnlyList<string> For(
        SandboxPolicy policy, int seccompFd, IReadOnlyList<int> fileFds, IReadOnlyList<ToolchainBind> toolchains, string program, IReadOnlyList<string> arguments) =>
        For(policy, seccompFd, fileFds, new ToolchainMounts(toolchains, [], [], []), program, arguments);

    /// <param name="mounts">ADR 0059: the toolchain binds, the masks laid over what they must not show, and the private tool home and runtime folder.</param>
    public static IReadOnlyList<string> For(
        SandboxPolicy policy, int seccompFd, IReadOnlyList<int> fileFds, ToolchainMounts mounts, string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        IReadOnlyList<ToolchainBind> toolchains = mounts.Binds;
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(fileFds);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);
        string work = policy.WorkingDirectory;

        // Feature 0024, AC-4 (ADR 0068, points 1 and 2): a run the user allowed with the network keeps every other namespace,
        // and every mount after this; only the network namespace is the host's.
        IReadOnlyList<string> namespaces = policy.Network ? ["--unshare-all", "--share-net"] : ["--unshare-all"];
        // Feature 0055, AC-12: the thread's kept folder at the same place, for an agent's own command alone.
        IReadOnlyList<string> temporary = mounts.Temporary is string kept ? ["--bind", kept, Temporary] : ["--tmpfs", Temporary];
        List<string> list =
        [
            .. namespaces,
            "--die-with-parent",
            "--new-session",
            "--ro-bind", "/", "/",
            "--dev", "/dev",
            "--proc", "/proc",
            .. temporary,
            "--tmpfs", "/run",
        ];
        foreach (string folder in mounts.SharedHidden)
        {
            list.AddRange(["--tmpfs", folder]);
        }

        // A project in a subfolder of its repository sees the rest of the work tree, read-only, under the working folder's bind.
        IReadOnlyList<string> around = [.. policy.ReadOnlyAround.Where(folder => !string.Equals(folder.TrimEnd('/'), work.TrimEnd('/'), StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).OrderBy(folder => folder.Length).ThenBy(folder => folder, StringComparer.Ordinal)];

        // A hidden folder holding the working folder goes first, so the working folder is bound inside it; one inside
        // the working folder goes after, so the bind cannot show it again. Parents before children. The working folder
        // itself is never hidden.
        IEnumerable<string> hidden = policy.Hidden.Where(folder => !string.Equals(folder.TrimEnd('/'), work.TrimEnd('/'), StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).OrderBy(folder => folder.Length).ThenBy(folder => folder, StringComparer.Ordinal);
        foreach (string folder in hidden.Where(folder => !IsInside(folder, work) && !around.Any(shown => IsInside(folder, shown) && !IsInside(work, folder))))
        {
            list.AddRange(["--tmpfs", folder]);
        }

        // ADR 0059: each toolchain folder, read-only at its own path, inside the hidden home folder that holds it; parents first.
        foreach (ToolchainBind bind in toolchains.OrderBy(bind => bind.Target.Length).ThenBy(bind => bind.Target, StringComparer.Ordinal))
        {
            list.AddRange(["--ro-bind", bind.Source, bind.Target]);
        }

        // The tool home and XDG_RUNTIME_DIR's folder, for the command's user alone (--perms on --dir is in bwrap 0.5.0, Saffron's oldest).
        foreach (string folder in mounts.PrivateFolders)
        {
            list.AddRange(["--perms", "0700", "--dir", folder]);
        }

        foreach (string folder in around)
        {
            list.AddRange(["--ro-bind", folder, folder]);
        }

        list.AddRange(["--bind", work, work]);

        // Each folder above a mask in the working folder, onto itself and still writable, before the read-only folders in
        // it are bound: a mount point, so no command renames or removes it and the next command's mask lands where this one's did.
        foreach (string folder in mounts.Pinned.Where(folder => IsInside(folder, work) && !string.Equals(folder.TrimEnd('/'), work.TrimEnd('/'), StringComparison.Ordinal)))
        {
            list.AddRange(Bound("--bind", folder, mounts.Held));
        }

        foreach (string folder in policy.ReadOnlyInside.Concat(mounts.GitFolders).Distinct(StringComparer.Ordinal).OrderBy(folder => folder.Length).ThenBy(folder => folder, StringComparer.Ordinal))
        {
            list.AddRange(Bound("--ro-bind", folder, mounts.Held));
        }

        // Hidden again after the binds: a hidden folder inside the working folder, or inside a folder shown around it.
        foreach (string folder in hidden.Where(folder => IsInside(folder, work) || around.Any(shown => IsInside(folder, shown) && !IsInside(work, folder))))
        {
            list.AddRange(["--tmpfs", folder]);
        }

        // After every bind, so none can show them again: what no shown folder may show, a key store or denied folder
        // emptied, a credential file laid over with an empty one (the toolchain folders, the rest of the work tree and the
        // working folder alike).
        // Each in the working folder is bound onto itself first. Where the place of a mount is missing, bwrap makes it, with the folders above it, and in this folder that would be
        // in the user's project; what a bind shows it never makes, and looks for first. So one that has gone since Saffron looked stops the start, which is made again. Only the first
        // places are (FoundFirst).
        int left = mounts.FoundFirst;
        void There(string host, string place)
        {
            if (left > 0)
            {
                left--;
                list.AddRange(["--ro-bind", host, place]);
            }
        }

        void Inside(string place)
        {
            if (IsInside(place, work))
            {
                There(place, place);
            }
        }

        foreach (string folder in mounts.MaskedFolders)
        {
            Inside(folder);
            list.AddRange(["--tmpfs", folder]);
            if (mounts.ReadOnlyMasks.Contains(folder, StringComparer.Ordinal))
            {
                list.AddRange(["--remount-ro", folder]);
            }
        }

        foreach (MaskedFile file in mounts.MaskedFiles)
        {
            Inside(file.Path);
            list.AddRange(["--ro-bind-data", file.Fd.ToString(CultureInfo.InvariantCulture), file.Path]);
        }

        // Last of the mounts: each file laid read-only over its path, so no bind above can show what it covers (R-054 b, issue #2).
        if (fileFds.Count != policy.Files.Count)
        {
            throw new ArgumentException("One descriptor is needed for each file of the policy.", nameof(fileFds));
        }

        for (int index = 0; index < policy.Files.Count; index++)
        {
            // As Inside, by its path on the host.
            if (policy.Files[index].Over is string host)
            {
                There(host, policy.Files[index].Path);
            }

            list.AddRange(["--ro-bind-data", fileFds[index].ToString(CultureInfo.InvariantCulture), policy.Files[index].Path]);
        }

        // ADR 0067, point 2: last of all, each host socket a command could still see, laid over so it cannot be connected to.
        foreach (MaskedFile socket in mounts.CoveredSockets)
        {
            Inside(socket.Path);
            list.AddRange(["--ro-bind-data", socket.Fd.ToString(CultureInfo.InvariantCulture), socket.Path]);
        }

        // Feature 0025, AC-6: the run's own proxy socket, after every mount and cover, so none lays anything over it.
        RegistryMount? registry = mounts.Registry;
        if (registry is not null)
        {
            list.AddRange(["--ro-bind", registry.Socket, RegistryForward.SocketInSandbox]);
        }

        // With a forwarder, it is started with its own environment alone, and gives the command the policy's, as its arguments.
        IEnumerable<KeyValuePair<string, string>> environment = registry?.Forwarder.Environment ?? policy.Environment;
        list.AddRange(["--chdir", work, "--clearenv"]);
        foreach ((string name, string value) in environment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            list.AddRange(["--setenv", name, value]);
        }

        list.AddRange(["--seccomp", seccompFd.ToString(CultureInfo.InvariantCulture), "--"]);
        if (registry is not null)
        {
            list.Add(registry.Forwarder.Program);
            list.AddRange(registry.Forwarder.LeadingArguments);
            list.Add(RegistryForward.Mark);
            list.AddRange(policy.Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));
            list.Add("--");
        }

        list.Add(program);
        list.AddRange(arguments);
        return list;
    }

    /// <summary>A folder bound onto itself: from the descriptor held for it, or by its path.</summary>
    private static string[] Bound(string option, string folder, IReadOnlyDictionary<string, int> held) =>
        held.TryGetValue(folder, out int descriptor)
            ? [option + "-fd", descriptor.ToString(CultureInfo.InvariantCulture), folder]
            : [option, folder, folder];

    /// <summary>Room in <see cref="MostArguments"/> for what a start adds to these (<see cref="SandboxInit.Arguments"/>, a kept <c>/tmp</c>).</summary>
    internal const int KeptForStart = 20;

    /// <summary>
    /// <paramref name="mounts"/> with fewer places bound first (<see cref="ToolchainMounts.FoundFirst"/>) where bwrap would otherwise be given too many arguments: a command that can start without
    /// those is never refused for them.
    /// </summary>
    internal static ToolchainMounts WithinLimit(SandboxPolicy policy, int seccompFd, IReadOnlyList<int> fileFds, ToolchainMounts mounts, string program, IReadOnlyList<string> arguments)
    {
        const int Most = MostArguments - KeptForStart;
        return For(policy, seccompFd, fileFds, mounts, program, arguments).Count <= Most
            ? mounts
            : mounts with { FoundFirst = Math.Clamp((Most - For(policy, seccompFd, fileFds, mounts with { FoundFirst = 0 }, program, arguments).Count) / 3, 0, mounts.FoundFirst) };
    }

    /// <summary>bwrap refuses more arguments than this.</summary>
    internal const int MostArguments = 9000;

    /// <summary>Where a command's own temporary folder is.</summary>
    public const string Temporary = "/tmp";

    /// <summary>The same folder as <paramref name="parent"/>, or below it.</summary>
    internal static bool IsInside(string folder, string parent)
    {
        string trimmedParent = parent.TrimEnd('/');
        return string.Equals(folder.TrimEnd('/'), trimmedParent, StringComparison.Ordinal)
            || folder.StartsWith(trimmedParent + "/", StringComparison.Ordinal);
    }
}
