using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0081: what the walk of a command's folders (<see cref="SocketWalk"/>) finds of git, before each command. In the working
/// folder, every git folder there now, to be bound read-only: each <c>.git</c> folder; each <c>.git</c> file, with the folder it
/// names when that is in the working folder too (a submodule, a linked worktree); and each bare repository, known as git knows
/// one, by its <c>HEAD</c>, <c>objects</c> and <c>refs</c>. In every folder walked, the settings of each repository, a submodule's
/// inside its parent's git folder included, to be shown as <see cref="CommandPolicy.RepositoryConfigKept"/> keeps them.
/// No link is followed. A <c>.git</c> that is a link, a <c>.git</c> file that cannot be read or leads through a link in the
/// working folder, and a path that is not plain text cannot be protected: the command is refused
/// (<see cref="SandboxReasons.GitFolderUnsafe"/>), as it is past the limits (<see cref="SandboxReasons.TooManyGitFolders"/>).
/// </summary>
/// <param name="work">The working folder, resolved.</param>
/// <param name="passedOver">Folders whose git needs nothing here: read-only already, or hidden from the command.</param>
/// <param name="covered">Settings files already laid over.</param>
internal sealed class GitFolderSearch(string work, IReadOnlyList<string> passedOver, IReadOnlyList<string> hidden, IReadOnlyList<string> covered, int mostFolders = GitFolderSearch.MostFolders)
{
    /// <summary>
    /// The most git folders one command's sandbox protects. Each is up to three mounts, and bwrap takes longer over each mount
    /// than the last: 200 repositories take about 0.8 s, 500 about 4.3 s (ADR 0081).
    /// </summary>
    public const int MostFolders = 500;

    /// <summary>The most mounts git folders may need in all (themselves, the folders above them, the settings), well inside bwrap's 9,000 arguments.</summary>
    public const int MostMounts = 1800;

    /// <summary>More than any real <c>.git</c> file or settings file holds.</summary>
    private const int LargestFile = 1024 * 1024;

    private const string PointerStart = "gitdir: ";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _work = Path.TrimEndingDirectorySeparator(work);
    private readonly byte[] _workBytes = Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(work));
    private readonly List<string> _folders = [];
    private readonly List<(string Folder, string Target)> _pointers = [];
    private readonly List<SandboxFile> _settings = [];

    /// <summary>The settings of every repository found, as a command may read them, each at its own path.</summary>
    public IReadOnlyList<SandboxFile> Settings => _settings;

    /// <summary>Looks at one folder the walk has listed, open at <paramref name="folder"/>.</summary>
    public void Look(int folder, byte[] path, IReadOnlyList<(byte[] Name, byte Type)> entries)
    {
        byte[]? git = null;
        bool head = false, objects = false, refs = false, config = false;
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
                    break;
                case 6:
                    config |= name.AsSpan().SequenceEqual("config"u8);
                    break;
                case 7:
                    objects |= name.AsSpan().SequenceEqual("objects"u8);
                    break;
            }
        }

        bool repository = head && objects && refs;
        if (config && (repository || IsGit(LastStep(path))))
        {
            Setting(folder, Text(path) + "/config");
        }

        if ((git is null && !repository) || !IsInWork(path))
        {
            return;
        }

        if (git is null)
        {
            Add(Text(path));
            return;
        }

        string place = Text([.. path, (byte)'/', .. git]);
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
            throw new SandboxStartException(SandboxReasons.GitFolderUnsafe);
        }

        if (stat.IsDirectory)
        {
            Add(place);
        }
        else if (stat.IsRegular)
        {
            Add(place);
            string pointer = Decoded(Posix.ReadRegularFileAt(folder, git, LargestFile) ?? throw new SandboxStartException(SandboxReasons.GitFolderUnsafe));
            if (pointer.StartsWith(PointerStart, StringComparison.Ordinal))
            {
                _pointers.Add((Text(path), pointer[PointerStart.Length..].TrimEnd('\n', '\r')));
            }
        }
    }

    /// <summary>Every git folder and <c>.git</c> file found in the working folder, with what the files name; none inside another.</summary>
    public IReadOnlyList<string> Folders()
    {
        foreach ((string folder, string target) in _pointers)
        {
            if (Named(folder, target) is string named && !IsPassedOver(named))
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

    /// <summary>The folder a <c>.git</c> file names, when it is there and in the working folder; null for one that is not.</summary>
    private string? Named(string folder, string target)
    {
        if (target.Length == 0 || target.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        string written = Path.Combine(folder, target);
        string plain = Path.TrimEndingDirectorySeparator(Path.GetFullPath(written));
        string? resolved = FolderPaths.Resolved(written) is string found ? Path.TrimEndingDirectorySeparator(found) : null;
        if (BwrapArguments.IsInside(plain, _work) && !string.Equals(plain, resolved, StringComparison.Ordinal))
        {
            // Through a link a command could point elsewhere, or not to be told.
            throw new SandboxStartException(SandboxReasons.GitFolderUnsafe);
        }

        // A link outside the working folder is not a command's to change: a project known by another path is followed to this one.
        return resolved is not null && BwrapArguments.IsInside(resolved, _work) && Directory.Exists(resolved) ? resolved : null;
    }

    private void Add(string place)
    {
        if (IsPassedOver(place) || _folders.Any(found => BwrapArguments.IsInside(place, found)))
        {
            return;
        }

        if (_folders.Count == mostFolders)
        {
            throw new SandboxStartException(SandboxReasons.TooManyGitFolders);
        }

        _folders.Add(place);
    }

    private void Setting(int folder, string place)
    {
        if (hidden.Any(each => BwrapArguments.IsInside(place, each)) || covered.Contains(place, StringComparer.Ordinal)
            || Posix.LstatAt(folder, "config"u8.ToArray()) is not { IsRegular: true })
        {
            return;
        }

        if (_settings.Count == MostMounts)
        {
            throw new SandboxStartException(SandboxReasons.TooManyGitFolders);
        }

        // One that cannot be read is covered all the same.
        byte[] content = Posix.ReadRegularFileAt(folder, "config"u8.ToArray(), LargestFile) ?? [];
        _settings.Add(new SandboxFile(place, CommandPolicy.RepositoryConfigKept(Encoding.UTF8.GetString(content))));
    }

    private bool IsPassedOver(string place) =>
        passedOver.Any(each => BwrapArguments.IsInside(place, each)) || hidden.Any(each => BwrapArguments.IsInside(place, each));

    private bool IsInWork(byte[] path) =>
        path.AsSpan().StartsWith(_workBytes) && (path.Length == _workBytes.Length || path[_workBytes.Length] == (byte)'/');

    /// <summary><c>.git</c> in any case: a folder may be on a file system that does not tell them apart.</summary>
    private static bool IsGit(ReadOnlySpan<byte> name) => Ascii.EqualsIgnoreCase(name, ".git"u8);

    private static ReadOnlySpan<byte> LastStep(byte[] path) => path.AsSpan(path.AsSpan().LastIndexOf((byte)'/') + 1);

    private static string Text(byte[] path)
    {
        string text = Decoded(path);
        return text.Any(char.IsControl) ? throw new SandboxStartException(SandboxReasons.GitFolderUnsafe) : text;
    }

    private static string Decoded(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException failure)
        {
            throw new SandboxStartException(SandboxReasons.GitFolderUnsafe, failure);
        }
    }
}
