using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0081, the proposed rule: the git folders, <c>.git</c> files and bare repositories (places) one thread's commands made in its
/// folder. The next command of the thread may write them; every other is read-only to it. A place is the thread's own when a
/// command of it ended by itself, the place itself (device, inode, time of birth) was not there when that command started, and it
/// was born after that; and as long as nothing but the thread's commands changes anything in it. No program can set a time of
/// birth, or the time of a change. Whatever cannot be told protects.
/// <para>
/// Used while the thread's folder is held: <see cref="IsOwn"/> as the folder is searched before a command, <see cref="Begin"/> as
/// the sandbox starts, <see cref="Ended"/> before the folder is let go. Each start looks anew.
/// </para>
/// </summary>
/// <param name="mostEntries">The most entries looked at after a command, in all its places together.</param>
/// <param name="time">The clock a command's start and end are read from, to compare with the file system's own times.</param>
internal sealed partial class OwnRepositories(ILogger logger, int mostEntries, TimeProvider time) : ThreadRepositories
{
    private Dictionary<Identity, Remembered> _remembered = [];

    // Of the command being started or running.
    private readonly HashSet<Identity> _before = [];
    private readonly HashSet<Identity> _ownBefore = [];
    private readonly Dictionary<string, bool> _judged = new(StringComparer.Ordinal);
    private long? _started;
    private Func<IReadOnlyCollection<string>>? _search;

    /// <summary>One place, whatever its path: a number is used again once its file is gone, a time of birth is not.</summary>
    private readonly record struct Identity(uint DeviceMajor, uint DeviceMinor, ulong Inode, long Born)
    {
        public static Identity? Of(EntryState state) =>
            state.Born is long born ? new Identity(state.Stat.DeviceMajor, state.Stat.DeviceMinor, state.Stat.Inode, born) : null;
    }

    /// <summary>Where a place was, what every entry of it looked like (<see cref="Look"/>), and how many there were.</summary>
    private sealed record Remembered(string Path, byte[] Look, int Entries);

    /// <summary>A new look before a start: nothing of an earlier one counts.</summary>
    public void Looking()
    {
        _before.Clear();
        _ownBefore.Clear();
        _judged.Clear();
        _started = null;
        _search = null;
    }

    /// <summary>
    /// Whether the place at <paramref name="path"/>, met in the search before a command, is the thread's own: known by itself, at
    /// the same path, and with every entry as it was. Every place met is asked about, one inside another too: it was there before.
    /// </summary>
    public bool IsOwn(string path)
    {
        if (_judged.TryGetValue(path, out bool judged))
        {
            return judged;
        }

        bool own = false;
        try
        {
            if (Posix.StateAt(path) is EntryState state && Identity.Of(state) is Identity identity)
            {
                _before.Add(identity);
                if (_remembered.TryGetValue(identity, out Remembered? known) && string.Equals(known.Path, path, StringComparison.Ordinal))
                {
                    int left = known.Entries;
                    own = Look(path, state, long.MaxValue, ref left) is byte[] look && look.AsSpan().SequenceEqual(known.Look);
                }

                if (own)
                {
                    _ownBefore.Add(identity);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Not to be told: protected.
        }

        _judged[path] = own;
        return own;
    }

    /// <summary>The sandbox is about to be started. <paramref name="search"/> gives every place there once the command has ended.</summary>
    public void Begin(Func<IReadOnlyCollection<string>> search)
    {
        _search = search;
        _started = Now;
    }

    public override void Ended(bool byItself)
    {
        // Otherwise what was known before is left exactly as it was: not looked at, nothing added. The next start compares every
        // entry with it, so whatever the command, or anyone, changed is protected.
        if (byItself && _started is long started && _search is not null)
        {
            Dictionary<Identity, Remembered> own = [];
            long ended = Now;
            try
            {
                int left = mostEntries;
                foreach (string path in _search().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    int before = left;
                    if (Posix.StateAt(path) is EntryState state && Identity.Of(state) is Identity identity
                        && (_ownBefore.Contains(identity) || (!_before.Contains(identity) && identity.Born > started))
                        && Look(path, state, ended, ref left) is byte[] look)
                    {
                        own[identity] = new Remembered(path, look, before - left);
                    }
                }

                _remembered = own;
                Kept(logger, own.Count, (Now - ended) / 1_000_000);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or SandboxStartException)
            {
                // Not all looked at: what was known before stays, as above.
            }
        }

        Looking();
    }

    private long Now => (time.GetUtcNow() - DateTimeOffset.UnixEpoch).Ticks * 100;

    /// <summary>
    /// One value for a place and every entry in it: path, kind and mode, device, inode, size, and the times of its content and of its last
    /// change. No content is read and no link followed. Null when that cannot be told: something in it that cannot be looked at, a
    /// mount or another device, a change after <paramref name="latest"/>, or more than <paramref name="left"/> entries.
    /// </summary>
    private static byte[]? Look(string path, EntryState state, long latest, ref int left)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            return Added(hash, [], state, latest, ref left)
                && (!state.Stat.IsDirectory || Entered(hash, Posix.FromRoot, Encoding.UTF8.GetBytes(path), [], state, latest, 0, ref left))
                ? hash.GetHashAndReset()
                : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool Entered(IncrementalHash hash, int parent, byte[] name, byte[] path, EntryState top, long latest, int depth, ref int left)
    {
        int folder = depth > SocketWalk.Deepest ? -1 : Posix.OpenFolder(parent, name);
        if (folder < 0)
        {
            return false;
        }

        try
        {
            List<(byte[] Name, byte Type)> entries = Posix.Entries(folder);
            entries.Sort(static (one, other) => one.Name.AsSpan().SequenceCompareTo(other.Name));
            foreach ((byte[] inner, byte _) in entries)
            {
                byte[] below = [.. path, (byte)'/', .. inner];
                if (Posix.StateAt(folder, inner) is not EntryState state
                    || (state.Stat.DeviceMajor, state.Stat.DeviceMinor, state.Stat.MountId) != (top.Stat.DeviceMajor, top.Stat.DeviceMinor, top.Stat.MountId)
                    || !Added(hash, below, state, latest, ref left)
                    || (state.Stat.IsDirectory && !Entered(hash, folder, inner, below, top, latest, depth + 1, ref left)))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            Posix.Close(folder);
        }
    }

    private static bool Added(IncrementalHash hash, byte[] path, EntryState state, long latest, ref int left)
    {
        if (left-- <= 0 || state.Changed > latest)
        {
            return false;
        }

        Span<byte> record = stackalloc byte[4 + 4 + (5 * 8)];
        BinaryPrimitives.WriteInt32LittleEndian(record, path.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(record[4..], state.Stat.Mode);
        BinaryPrimitives.WriteUInt64LittleEndian(record[8..], state.Stat.Inode);
        BinaryPrimitives.WriteUInt64LittleEndian(record[16..], state.Size);
        BinaryPrimitives.WriteInt64LittleEndian(record[24..], state.Modified);
        BinaryPrimitives.WriteInt64LittleEndian(record[32..], state.Changed);
        BinaryPrimitives.WriteUInt64LittleEndian(record[40..], ((ulong)state.Stat.DeviceMajor << 32) | state.Stat.DeviceMinor);
        hash.AppendData(record);
        hash.AppendData(path);
        return true;
    }

    // The count only, never a path.
    [LoggerMessage(EventId = 7006, Level = LogLevel.Debug, Message = "Repositories kept as the thread's own after a command: {Count}, in {Milliseconds} ms")]
    private static partial void Kept(ILogger logger, int count, long milliseconds);
}
