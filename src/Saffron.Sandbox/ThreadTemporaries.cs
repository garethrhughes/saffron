using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>How much a thread's kept <c>/tmp</c> may hold, and how long it may take to look through after a command (feature 0054, AC-15). A test sets less.</summary>
internal sealed record TemporaryLimits
{
    /// <summary>By what it takes on disk, and by its files' own sizes.</summary>
    public ulong MostBytes { get; init; } = 2UL * 1024 * 1024 * 1024;

    public int MostEntries { get; init; } = 100_000;

    /// <summary>Folders inside folders: each open one takes a descriptor.</summary>
    public int MostDepth { get; init; } = 256;

    public TimeSpan MostTime { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// The kept <c>/tmp</c> folders on disk (feature 0054, AC-14 and AC-15): put out of the way by a rename in the folder that holds them, then deleted one after another in the
/// background. What cannot be deleted is tried again with the next, and at the next start. Anything a command can leave is dealt with by descriptors and raw names, and no
/// link is ever followed. Nothing about a path is logged.
/// </summary>
internal sealed partial class ThreadTemporaries(ILogger logger)
{
    private const string Gone = ".gone-";
    private const uint OwnerOnly = 0x1C0; // 0700

    /// <summary>How long one try at one folder may take: a program that did not end could add to it for ever, and the next try goes on from there.</summary>
    private static readonly TimeSpan MostDeleting = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Lock _deleting = new();
    private Task _deleted = Task.CompletedTask;

    /// <summary>For tests: completes when everything put out of the way until now has been deleted, or has failed to be.</summary>
    public Task Deleted
    {
        get
        {
            lock (_gate)
            {
                return _deleted;
            }
        }
    }

    /// <summary>Puts everything in <paramref name="root"/> out of the way now, and deletes it after that.</summary>
    public Task Sweep(string root)
    {
        try
        {
            if (Posix.Lstat(root) is EntryStat found && found.IsDirectory)
            {
                using Posix.FolderEntries? entries = Posix.FolderEntries.Open(Posix.FromRoot, Encoding.UTF8.GetBytes(root));
                List<byte[]> names = [];
                while (entries?.Next() is byte[] name)
                {
                    names.Add(name);
                }

                foreach (byte[] name in names.Where(name => !IsGone(name)))
                {
                    if (!Posix.Move(entries!.Descriptor, name, entries.Descriptor, NewName("start"u8)))
                    {
                        NotPutAside(logger);
                    }
                }

                return DeleteAside(root);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            NotPutAside(logger);
        }

        return Task.CompletedTask;
    }

    /// <summary>A new, empty folder at <paramref name="folder"/>, the user's alone, in place of whatever is there; false when it could not be made.</summary>
    public bool Renew(string folder)
    {
        string root = Path.GetDirectoryName(folder)!;
        try
        {
            PrivateFiles.CreateDirectory(root);
            if (Posix.Lstat(root) is not EntryStat parent || !parent.IsDirectory)
            {
                return false;
            }

            if (Posix.Lstat(folder) is not null && !PutAside(root, Path.GetFileName(folder)))
            {
                NotPutAside(logger);
                return false;
            }

            PrivateFiles.CreateDirectory(folder);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            _ = DeleteAside(root);
        }
    }

    /// <summary>Deletes <paramref name="folder"/> and everything put out of the way of it; false when any is left.</summary>
    public bool Delete(string folder)
    {
        string root = Path.GetDirectoryName(folder)!;
        byte[] name = Encoding.UTF8.GetBytes(Path.GetFileName(folder));
        try
        {
            return DeleteWhere(root, each => each.AsSpan().SequenceEqual(name) || (each.AsSpan().StartsWith(name) && IsGone(each))) == 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool PutAside(string root, string name)
    {
        int descriptor = Posix.OpenFolder(Posix.FromRoot, Encoding.UTF8.GetBytes(root));
        if (descriptor < 0)
        {
            return false;
        }

        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(name);
            return Posix.Move(descriptor, bytes, descriptor, NewName(bytes));
        }
        finally
        {
            Posix.Close(descriptor);
        }
    }

    private static byte[] NewName(ReadOnlySpan<byte> before) => [.. before, .. Encoding.ASCII.GetBytes(Gone + Guid.NewGuid().ToString("N"))];

    private static bool IsGone(byte[] name) => name.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Gone)) >= 0;

    private Task DeleteAside(string root)
    {
        lock (_gate)
        {
            return _deleted = _deleted.ContinueWith(
                _ =>
                {
                    int left;
                    try
                    {
                        left = DeleteWhere(root, IsGone);
                    }
#pragma warning disable CA1031 // Whatever stopped it, the folders are out of every command's reach, and are deleted at the next start.
                    catch (Exception)
#pragma warning restore CA1031
                    {
                        left = 1;
                    }

                    if (left > 0)
                    {
                        NotDeleted(logger, left);
                    }
                },
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>Deletes each entry of <paramref name="root"/> that <paramref name="chosen"/> picks; how many are left.</summary>
    private int DeleteWhere(string root, Func<byte[], bool> chosen)
    {
        if (Posix.Lstat(root) is not EntryStat found)
        {
            return 0;
        }

        using Posix.FolderEntries? entries = found.IsDirectory ? Posix.FolderEntries.Open(Posix.FromRoot, Encoding.UTF8.GetBytes(root)) : null;
        if (entries is null)
        {
            return 1;
        }

        List<byte[]> names = [];
        while (entries.Next() is byte[] name)
        {
            if (chosen(name))
            {
                names.Add(name);
            }
        }

        if (names.Count == 0)
        {
            // Nothing to wait for another deletion for.
            return 0;
        }

        lock (_deleting)
        {
            return names.Count(name => !DeleteTree(entries.Descriptor, name, Stopwatch.GetTimestamp()));
        }
    }

    /// <summary>
    /// Deletes one entry and all in it. Each folder in it is first moved up to its top, so that a tree of any depth takes two descriptors and no path is ever longer than one
    /// name. False when something could not be deleted, or a program goes on adding to it.
    /// </summary>
    private static bool DeleteTree(int parent, byte[] name, long started)
    {
        if (Posix.LstatAt(parent, name) is not EntryStat entry)
        {
            return true;
        }

        if (!entry.IsDirectory)
        {
            return Posix.Remove(parent, name, isFolder: false);
        }

        Posix.SetMode(parent, name, OwnerOnly);
        using (Posix.FolderEntries? top = Posix.FolderEntries.Open(parent, name))
        {
            if (top is null)
            {
                return false;
            }

            bool any;
            bool removed;
            do
            {
                (any, removed) = (false, false);
                top.Rewind();
                while (Stopwatch.GetElapsedTime(started) < MostDeleting && top.Next() is byte[] inside)
                {
                    any = true;
                    removed |= DeleteOne(top.Descriptor, inside);
                }
            }
            while (any && removed && Stopwatch.GetElapsedTime(started) < MostDeleting);
        }

        return Posix.Remove(parent, name, isFolder: true);
    }

    /// <summary>Deletes one entry at the top of a tree, its own folders moved beside it; false when it is still there.</summary>
    private static bool DeleteOne(int top, byte[] name)
    {
        if (Posix.LstatAt(top, name) is not EntryStat entry)
        {
            return true;
        }

        if (!entry.IsDirectory)
        {
            return Posix.Remove(top, name, isFolder: false);
        }

        Posix.SetMode(top, name, OwnerOnly);
        using (Posix.FolderEntries? folder = Posix.FolderEntries.Open(top, name))
        {
            if (folder is null)
            {
                return false;
            }

            while (folder.Next() is byte[] inside)
            {
                if (Posix.LstatAt(folder.Descriptor, inside) is not EntryStat found)
                {
                    continue;
                }

                if (!found.IsDirectory)
                {
                    Posix.Remove(folder.Descriptor, inside, isFolder: false);
                }
                else if (Posix.SetMode(folder.Descriptor, inside, OwnerOnly))
                {
                    // A folder without the owner's right to write cannot be moved.
                    Posix.Move(folder.Descriptor, inside, top, Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")));
                }
            }
        }

        return Posix.Remove(top, name, isFolder: true);
    }

    [LoggerMessage(EventId = 7011, Level = LogLevel.Warning, Message = "A thread's temporary folder could not be put out of the way")]
    private static partial void NotPutAside(ILogger logger);

    [LoggerMessage(EventId = 7012, Level = LogLevel.Warning, Message = "Temporary folders not deleted yet: {Count}. They are deleted later, at the next start at the latest")]
    private static partial void NotDeleted(ILogger logger, int count);
}

/// <summary>One thread's kept <c>/tmp</c> on Linux: a folder in Saffron's data folder, bound over the sandbox's own.</summary>
internal sealed partial class KeptTemporary(string folder, ThreadTemporaries folders, TemporaryLimits limits, TimeProvider time, ILogger logger) : ThreadTemporary
{
    private const uint OwnerOnly = 0x1C0; // 0700
    private const uint SetIds = 0xC00; // 06000
    private const uint Permissions = 0xFFF;

    private readonly Lock _gate = new();
    private TemporaryNote? _replaced;
    private TemporaryNote? _without;

    // Used only while the thread's folder is held.
    private bool _usable;
    private bool _inUse;
    private LeftOver _left;

    public override TemporaryNote? Without
    {
        get
        {
            lock (_gate)
            {
                return _without;
            }
        }
    }

    public override TemporaryNote? TakeReplaced()
    {
        lock (_gate)
        {
            TemporaryNote? replaced = _replaced;
            _replaced = null;
            return replaced;
        }
    }

    /// <summary>
    /// The folder to bind for the command about to start; null when it is to have an empty <c>/tmp</c>. What is there from before this run of the app, or could not be
    /// replaced, or stopped bwrap, is never given.
    /// </summary>
    public string? Begin(bool inTheWay)
    {
        _inUse = false;
        _left = LeftOver.NotKnown;
        if (!inTheWay && !(_usable && IsThere()))
        {
            _usable = folders.Renew(folder);
        }

        _inUse = !inTheWay && _usable;
        lock (_gate)
        {
            _without = inTheWay ? TemporaryNote.InTheWay : _usable ? null : TemporaryNote.NotMade;
        }

        return _inUse ? folder : null;
    }

    /// <summary>What was found of the last start's processes when it ended.</summary>
    public void Left(LeftOver left) => _left = left;

    /// <summary>bwrap could not bind it: another takes its place at the next start.</summary>
    public void Spoiled() => _usable = false;

    public override void Ended(bool mayHaveRun)
    {
        if (!_inUse)
        {
            return;
        }

        _inUse = false;
        if (!mayHaveRun && _left == LeftOver.NotKnown)
        {
            // bwrap made no process, or none that ran anything.
            return;
        }

        long started = time.GetTimestamp();
        TemporaryNote? why = _left == LeftOver.Nothing ? Cleaned(started) : TemporaryNote.ReplacedNotEnded;
        if (why is TemporaryNote replaced)
        {
            _usable = folders.Renew(folder);
            lock (_gate)
            {
                _replaced = replaced;
            }

            long milliseconds = (long)time.GetElapsedTime(started).TotalMilliseconds;
            Replaced(logger, replaced, milliseconds);
        }
    }

    private bool IsThere()
    {
        try
        {
            return Posix.Lstat(folder) is EntryStat found && found.IsDirectory;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Removes what may not stay and measures the rest; why it must be replaced instead, or null.</summary>
    private TemporaryNote? Cleaned(long started)
    {
        try
        {
            byte[] path = Encoding.UTF8.GetBytes(folder);
            if (!Posix.SetMode(Posix.FromRoot, path, OwnerOnly))
            {
                return TemporaryNote.ReplacedUnreadable;
            }

            return Walked(path, started);
        }
#pragma warning disable CA1031 // Whatever a command left that this cannot deal with, the next command finds an empty folder.
        catch (Exception)
#pragma warning restore CA1031
        {
            return TemporaryNote.ReplacedUnreadable;
        }
    }

    private TemporaryNote? Walked(byte[] path, long started)
    {
        Stack<Posix.FolderEntries> open = new();
        HashSet<ulong> linked = [];
        ulong size = 0;
        ulong onDisk = 0;
        int count = 0;
        try
        {
            open.Push(Posix.FolderEntries.Open(Posix.FromRoot, path) ?? throw new IOException("The folder is not there."));
            while (open.TryPeek(out Posix.FolderEntries? here))
            {
                if (here.Next() is not byte[] name)
                {
                    open.Pop().Dispose();
                    continue;
                }

                if (++count > limits.MostEntries || time.GetElapsedTime(started) > limits.MostTime)
                {
                    return TemporaryNote.ReplacedTooMuch;
                }

                if (Posix.SizeAt(here.Descriptor, name) is not (EntryStat entry, ulong itsSize, ulong itsOnDisk))
                {
                    continue;
                }

                if (!entry.IsRegular && !entry.IsDirectory && !entry.IsLink)
                {
                    // A socket, a pipe or a device: nothing answers there any more, and a program could wait at it for ever.
                    if (!Posix.Remove(here.Descriptor, name, isFolder: false))
                    {
                        return TemporaryNote.ReplacedUnreadable;
                    }

                    continue;
                }

                // A file with several names is counted once.
                if (entry.Links < 2 || entry.IsDirectory || linked.Add(entry.Inode))
                {
                    size = Sum(size, entry.IsRegular ? itsSize : 0);
                    onDisk = Sum(onDisk, itsOnDisk);
                }

                if (size > limits.MostBytes || onDisk > limits.MostBytes)
                {
                    return TemporaryNote.ReplacedTooMuch;
                }

                if (!entry.IsLink && (entry.Mode & SetIds) != 0 && !Posix.SetMode(here.Descriptor, name, entry.Mode & Permissions & ~SetIds))
                {
                    return TemporaryNote.ReplacedUnreadable;
                }

                if (entry.IsDirectory)
                {
                    if (open.Count >= limits.MostDepth)
                    {
                        return TemporaryNote.ReplacedTooMuch;
                    }

                    // One closed to its owner throws, or its entries do.
                    open.Push(Posix.FolderEntries.Open(here.Descriptor, name) ?? throw new IOException("A folder could not be opened."));
                }
            }

            return null;
        }
        finally
        {
            while (open.TryPop(out Posix.FolderEntries? left))
            {
                left.Dispose();
            }
        }
    }

    private static ulong Sum(ulong one, ulong other) => one > ulong.MaxValue - other ? ulong.MaxValue : one + other;

    // Why and how long: never a path, a name or what it held.
    [LoggerMessage(EventId = 7013, Level = LogLevel.Information, Message = "A thread's temporary folder was replaced: {Reason}, after {Milliseconds} ms")]
    private static partial void Replaced(ILogger logger, TemporaryNote reason, long milliseconds);
}
