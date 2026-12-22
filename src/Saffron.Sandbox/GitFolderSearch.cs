using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Sandbox;

/// <summary>How much of git one command's folders may hold (<see cref="GitFolderSearch"/>). Past the first the command is refused; past any other, reflogs are shown empty.</summary>
internal sealed record GitFolderLimits
{
    /// <summary>
    /// The most git folders one command's sandbox protects. Each is two mounts (itself and its settings) and one more for each
    /// folder above it, and bwrap takes longer over each mount than the last: 200 repositories side by side take about 1 s, 445 about
    /// 3.5 s, and 445 each in a folder of its own 6 s or more (ADR 0081).
    /// </summary>
    public int MostFolders { get; init; } = 500;

    /// <summary>
    /// The most mounts for git in all (the git folders, the folders above them, the settings, the reflogs), well inside bwrap's
    /// 9,000 arguments. Repositories each in a folder of their own meet it first, at 450.
    /// </summary>
    public int MostMounts { get; init; } = 1800;

    /// <summary>The most reflog files looked through.</summary>
    public int MostReflogs { get; init; } = 20_000;

    /// <summary>The most bytes of reflogs looked through, and, apart from that, copied.</summary>
    public long MostReflogBytes { get; init; } = 256L * 1024 * 1024;

    /// <summary>The largest reflog looked through.</summary>
    public int LargestReflog { get; init; } = 16 * 1024 * 1024;

    /// <summary>The most reflogs laid over one by one: each is a mount.</summary>
    public int MostReflogCovers { get; init; } = 200;

    /// <summary>The most entries of a thread's own repositories looked at after each of its commands; those past it are protected.</summary>
    public int MostOwnEntries { get; init; } = 5000;
}

/// <summary>
/// ADR 0081: what the walk of a command's folders (<see cref="SocketWalk"/>) finds of git, before each command. In the working
/// folder, every git folder there now, to be bound read-only: each <c>.git</c> folder; each <c>.git</c> file, with the folder it
/// names when that is in the working folder too (a submodule, a linked worktree); and each bare repository, known as git knows
/// one, by its <c>HEAD</c>, <c>objects</c> and <c>refs</c>, with any <c>.git</c> in it. In every folder walked, the settings of each repository, a submodule's
/// inside its parent's git folder included, to be shown as <see cref="CommandPolicy.RepositoryConfigKept"/> keeps them.
/// No link is followed. A <c>.git</c> that is a link, a <c>.git</c> file that cannot be read or leads through a link in the
/// working folder, and a path that is not plain text cannot be protected: the command is refused
/// (<see cref="SandboxReasons.GitFolderUnsafe"/>, naming the place to the user), as is one whose repository keeps its references
/// outside its git folder (<see cref="SandboxReasons.ReferencesElsewhere"/>), and as it is past the limits (<see cref="SandboxReasons.TooManyGitFolders"/>).
/// </summary>
/// <param name="work">The working folder, resolved.</param>
/// <param name="passedOver">Folders whose git needs nothing here: read-only already, or hidden from the command.</param>
/// <param name="covered">Settings files already laid over.</param>
/// <param name="limits">How much of it there may be; null for <see cref="GitFolderLimits"/>' own.</param>
/// <param name="isOwn">
/// Told each git folder, <c>.git</c> file and repository met in the working folder, one inside another too: whether it is the thread's own
/// (<see cref="OwnRepositories"/>), and gets nothing here. Null: none is.
/// </param>
internal sealed class GitFolderSearch(
    string work, IReadOnlyList<string> passedOver, IReadOnlyList<string> hidden, IReadOnlyList<string> covered, GitFolderLimits? limits = null, Func<string, bool>? isOwn = null)
{
    /// <summary>More than any real <c>.git</c> file or settings file holds.</summary>
    private const int LargestFile = 1024 * 1024;

    private const byte UnknownType = 0;
    private const byte RegularType = 8;

    private const string PointerStart = "gitdir: ";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _work = Path.TrimEndingDirectorySeparator(work);
    private readonly byte[] _workBytes = Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(work));
    private readonly List<string> _folders = [];
    private readonly List<(string Place, string Target)> _pointers = [];
    private readonly List<SandboxFile> _settings = [];
    private readonly GitFolderLimits _limits = limits ?? new GitFolderLimits();

    /// <summary>The folder of each repository's reflogs met so far, or known before; each byte of its path one character.</summary>
    private readonly HashSet<string> _logs = new(StringComparer.Ordinal);
    private readonly List<(string Logs, SandboxFile File)> _reflogs = [];
    private readonly HashSet<string> _emptied = new(StringComparer.Ordinal);
    private readonly byte[] _piece = new byte[64 * 1024];
    private int _reflogsRead;
    private long _reflogBytes;
    private long _copiedBytes;
    private IReadOnlyList<string> _shown = [];

    /// <summary>The settings of every repository found, as a command may read them, each at its own path.</summary>
    public IReadOnlyList<SandboxFile> Settings => _settings;

    /// <summary>
    /// Folders outside the working folder walked for settings alone (<see cref="LinuxCommandSandbox.KeptOutside"/>), each known
    /// to be shown to the command: a hidden folder around one does not hide it.
    /// </summary>
    public IReadOnlyList<string> Shown
    {
        get => _shown;
        set
        {
            _shown = value;
            _logs.UnionWith(value.Where(folder => folder.EndsWith("/logs", StringComparison.Ordinal)).Select(folder => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(folder))));
        }
    }

    /// <summary>
    /// Each reflog that holds an address with a user name or password, without them (<see cref="AddressSecrets"/>); one that
    /// cannot be read, or is larger than is read, as empty. No other reflog is here: it is shown as it is.
    /// </summary>
    public IReadOnlyList<SandboxFile> Reflogs => [.. _reflogs.Where(reflog => !_emptied.Contains(reflog.Logs)).Select(reflog => reflog.File)];

    /// <summary>The <c>logs</c> folder of each repository whose reflogs could not all be looked at within the limits, or have a name that is not plain text: shown empty.</summary>
    public IReadOnlyList<string> EmptiedFolders => [.. _emptied.Order(StringComparer.Ordinal)];

    /// <summary>Looks at one folder the walk has listed, open at <paramref name="folder"/>.</summary>
    public void Look(int folder, byte[] path, IReadOnlyList<(byte[] Name, byte Type)> entries)
    {
        byte[]? git = null;
        bool head = false, objects = false, refs = false, config = false, logs = false, common = false;
        foreach ((byte[] name, byte _) in entries)
        {
            // By length first: almost no entry is one of these.
            switch (name.Length)
            {
                case 4 when IsGit(name):
                    git = git is null || name.AsSpan().SequenceEqual(".git"u8) ? name : git;
                    break;
                case 4:
                    head |= name.AsSpan().SequenceEqual("HEAD"u8);
                    refs |= name.AsSpan().SequenceEqual("refs"u8);
                    logs |= name.AsSpan().SequenceEqual("logs"u8);
                    break;
                case 6:
                    config |= name.AsSpan().SequenceEqual("config"u8);
                    break;
                case 7:
                    objects |= name.AsSpan().SequenceEqual("objects"u8);
                    break;
                case 9:
                    common |= name.AsSpan().SequenceEqual("commondir"u8);
                    break;
            }
        }

        if (LogsAbove(path) is string above)
        {
            Reflogged(folder, path, entries, above);
        }

        bool repository = head && objects && refs;
        if (logs && head && (repository || common || IsGit(LastStep(path))) && !IsOwn(path))
        {
            // Walked after this folder, as all below it is.
            _logs.Add(Encoding.Latin1.GetString(path) + "/logs");
        }

        if (config && (repository || IsGit(LastStep(path))) && !IsOwn(path))
        {
            Setting(folder, Named(path) + "/config");
        }

        if ((git is null && !repository) || !IsInWork(path))
        {
            return;
        }

        if (git is null)
        {
            Add(Named(path));
            return;
        }

        string place = Named([.. path, (byte)'/', .. git]);
        if (IsPassedOver(place))
        {
            return;
        }

        if (Posix.LstatAt(folder, git) is not EntryStat stat)
        {
            // Gone since it was listed.
            return;
        }

        if (stat.IsLink)
        {
            throw Unsafe(place, _work);
        }

        if (stat.IsDirectory)
        {
            Add(place);
        }
        else if (stat.IsRegular)
        {
            Add(place);
            string pointer = Posix.ReadRegularFileAt(folder, git, LargestFile) is byte[] content && Decoded(content) is string text ? text : throw Unsafe(place, _work);
            if (pointer.StartsWith(PointerStart, StringComparison.Ordinal))
            {
                _pointers.Add((place, pointer[PointerStart.Length..].TrimEnd('\n', '\r')));
            }
        }

        if (repository)
        {
            // Bare, with a .git in it. One read-only already (above) is the thread's own, which git reads before the folder
            // around it: that folder stays the thread's to write.
            Add(Named(path));
        }
    }

    /// <summary>Every git folder and <c>.git</c> file found in the working folder, with what the files name; none inside another.</summary>
    public IReadOnlyList<string> Folders()
    {
        foreach ((string place, string target) in _pointers)
        {
            if (LedTo(place, target) is string named && !IsPassedOver(named))
            {
                Add(named);
            }
        }

        _pointers.Clear();
        List<string> outermost = [];
        foreach (string folder in _folders.Distinct(StringComparer.Ordinal).OrderBy(folder => folder.Length).ThenBy(folder => folder, StringComparer.Ordinal))
        {
            if (!outermost.Any(outer => BwrapArguments.IsInside(folder, outer)))
            {
                outermost.Add(folder);
            }
        }

        return outermost;
    }

    /// <summary>The folder the <c>.git</c> file at <paramref name="place"/> names, when it is there and in the working folder; null for one that is not.</summary>
    private string? LedTo(string place, string target)
    {
        if (target.Length == 0 || target.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        string written = Path.Combine(Path.GetDirectoryName(place)!, target);
        string plain = Path.TrimEndingDirectorySeparator(Path.GetFullPath(written));
        string? resolved = FolderPaths.Resolved(written) is string found ? Path.TrimEndingDirectorySeparator(found) : null;
        if (BwrapArguments.IsInside(plain, _work) && !string.Equals(plain, resolved, StringComparison.Ordinal))
        {
            // Through a link a command could point elsewhere, or not to be told.
            throw Unsafe(place, _work);
        }

        // A link outside the working folder is not a command's to change: a project known by another path is followed to this one.
        return resolved is not null && BwrapArguments.IsInside(resolved, _work) && Directory.Exists(resolved) ? resolved : null;
    }

    private void Add(string place)
    {
        // Each is judged before one inside another is dropped: the thread's own around it hides none.
        if (IsPassedOver(place) || isOwn?.Invoke(place) == true || _folders.Any(found => BwrapArguments.IsInside(place, found)))
        {
            return;
        }

        if (_folders.Count == _limits.MostFolders)
        {
            throw new SandboxStartException(SandboxReasons.TooManyGitFolders);
        }

        _folders.Add(place);
    }

    private void Setting(int folder, string place)
    {
        if (IsHidden(place) || covered.Contains(place, StringComparer.Ordinal) || Posix.StateAt(folder, "config"u8.ToArray()) is not EntryState state)
        {
            return;
        }

        if (state.Stat.IsLink)
        {
            // Nothing is laid over a link, but git reads through it: one that leads to something Saffron cannot look through is refused.
            if (FolderPaths.Resolved(place) is string real && Path.Exists(real))
            {
                RefuseElsewhere(place, Posix.ReadRegularFile(real, LargestFile) ?? throw Unsafe(place, _work));
            }

            return;
        }

        if (!state.Stat.IsRegular)
        {
            return;
        }

        if (state.Size > LargestFile)
        {
            // Git reads one of any size, and Saffron could not say what is in it.
            throw Unsafe(place, _work);
        }

        if (_settings.Count == _limits.MostMounts)
        {
            throw new SandboxStartException(SandboxReasons.TooManyGitFolders);
        }

        // One that cannot be read is covered all the same.
        byte[] content = Posix.ReadRegularFileAt(folder, "config"u8.ToArray(), LargestFile) ?? [];
        RefuseElsewhere(place, content);
        _settings.Add(new SandboxFile(place, CommandPolicy.RepositoryConfigKept(Encoding.UTF8.GetString(content))));
    }

    /// <summary>ADR 0081, point 11: a repository whose settings, the file at <paramref name="place"/>, put its references outside its git folder refuses the command.</summary>
    private void RefuseElsewhere(string place, byte[] settings)
    {
        if (ReferenceStorage.IsElsewhere(Encoding.UTF8.GetString(settings)))
        {
            throw new SandboxStartException(SandboxReasons.ReferencesElsewhere) { HeldBy = FromWork(place, _work) };
        }
    }

    /// <summary>The <c>logs</c> folder of a repository that <paramref name="path"/> is or is in, each byte one character; null for any other folder.</summary>
    private string? LogsAbove(byte[] path)
    {
        ReadOnlySpan<byte> step = "/logs"u8;
        for (int from = 0; path.AsSpan(from).IndexOf(step) is >= 0 and int at;)
        {
            from += at + step.Length;
            if ((from == path.Length || path[from] == (byte)'/') && _logs.Count > 0 && Encoding.Latin1.GetString(path, 0, from) is string logs && _logs.Contains(logs))
            {
                return logs;
            }
        }

        return null;
    }

    /// <summary>Looks through each reflog in one folder of a repository's, whose <c>logs</c> folder is <paramref name="above"/>.</summary>
    private void Reflogged(int folder, byte[] path, IReadOnlyList<(byte[] Name, byte Type)> entries, string above)
    {
        string logs = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(above));
        if (_emptied.Contains(logs) || IsHidden(logs))
        {
            return;
        }

        foreach ((byte[] name, byte type) in entries)
        {
            if (type is not (UnknownType or RegularType) || Posix.LstatAt(folder, name) is not { IsRegular: true })
            {
                continue;
            }

            if (_reflogsRead++ >= _limits.MostReflogs || _reflogBytes >= _limits.MostReflogBytes)
            {
                Empty(logs, above);
                return;
            }

            bool? address = Posix.Holds(folder, name, AddressSecrets.SchemeEnd, _piece, _limits.LargestReflog, out long read);
            _reflogBytes += read;
            byte[]? shown = address == false && read <= _limits.LargestReflog ? null
                : address is null || Posix.ReadRegularFileAt(folder, name, _limits.LargestReflog) is not byte[] content ? []
                : AddressSecrets.OfReflog(content);
            if (shown is null)
            {
                continue;
            }

            _copiedBytes += shown.Length;
            if (_reflogs.Count >= _limits.MostReflogCovers || _copiedBytes > _limits.MostReflogBytes
                || Decoded([.. path, (byte)'/', .. name]) is not string place || place.Any(char.IsControl))
            {
                Empty(logs, above);
                return;
            }

            _reflogs.Add((logs, new SandboxFile(place, string.Empty) { Bytes = shown }));
        }
    }

    private void Empty(string logs, string above)
    {
        // One whose own path is not plain text cannot be named to bwrap at all.
        _emptied.Add(Named(Encoding.Latin1.GetBytes(above)));
        _reflogs.RemoveAll(reflog => string.Equals(reflog.Logs, logs, StringComparison.Ordinal));
    }

    private bool IsHidden(string place) =>
        hidden.Any(each => BwrapArguments.IsInside(place, each) && !Shown.Any(shown => BwrapArguments.IsInside(place, shown) && BwrapArguments.IsInside(shown, each)));

    /// <summary>The folder at <paramref name="path"/>, a repository or its git folder, is the thread's own: what its commands left there is theirs to see.</summary>
    private bool IsOwn(byte[] path) =>
        isOwn is not null && IsInWork(path) && Decoded(path) is string place && !IsPassedOver(place) && isOwn(place);

    private bool IsPassedOver(string place) =>
        passedOver.Any(each => BwrapArguments.IsInside(place, each)) || hidden.Any(each => BwrapArguments.IsInside(place, each));

    private bool IsInWork(byte[] path) =>
        path.AsSpan().StartsWith(_workBytes) && (path.Length == _workBytes.Length || path[_workBytes.Length] == (byte)'/');

    /// <summary><c>.git</c> in any case: a folder may be on a file system that does not tell them apart.</summary>
    private static bool IsGit(ReadOnlySpan<byte> name) => Ascii.EqualsIgnoreCase(name, ".git"u8);

    private static ReadOnlySpan<byte> LastStep(byte[] path) => path.AsSpan(path.AsSpan().LastIndexOf((byte)'/') + 1);

    /// <summary>The path as text; one that is not plain text refuses the command.</summary>
    private string Named(byte[] path) =>
        Decoded(path) is string text && !text.Any(char.IsControl) ? text : throw Unsafe(Encoding.UTF8.GetString(path), _work);

    private static string? Decoded(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>The refusal for the git folder at <paramref name="place"/>, which it names from the working folder <paramref name="work"/> for the user alone.</summary>
    internal static SandboxStartException Unsafe(string place, string work) =>
        new(SandboxReasons.GitFolderUnsafe) { HeldBy = FromWork(place, work) };

    private static string FromWork(string place, string work) => place.StartsWith(work + "/", StringComparison.Ordinal) ? place[(work.Length + 1)..] : place;
}
