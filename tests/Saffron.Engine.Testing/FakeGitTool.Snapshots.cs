using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Git;

namespace Saffron.Engine.Testing;

/// <summary>
/// Snapshots and diffs in memory (feature 0005, section 9.3), so the engine's ordering and failure tests run with no
/// git. A capture reads the real files under the place's work tree and scope and hashes them into a tree id; a store
/// is the place's store folder, made on disk and empty, so a test can see it made and deleted, and a folder that went
/// is a store that vanished. Not git: nothing is ignored, a patch is one hunk (the lines both sides start and end with
/// are context, everything between is removed then added), and <see cref="DiffLimits.MostOutputBytes"/> is not applied.
/// </summary>
public sealed partial class FakeGitTool
{
    private const string AbsentMode = "000000";
    private const string FileMode = "100644";
    private const string ExecutableMode = "100755";
    private const string LinkMode = "120000";
    private const string GitFolderName = ".git";
    private const string NoNewlineNote = "No newline at end of file";
    private const int ContextLines = 3;
    private const int IdLength = 40;

    private static readonly string AbsentId = new('0', IdLength);

    private readonly Dictionary<string, FakeStore> _stores = new(StringComparer.Ordinal);
    private readonly List<int> _callThreads = [];
    private readonly List<SnapshotPlace> _places = [];
    private readonly Queue<Exception> _captureFailures = new();
    private int _capturesCancelled;
    private int _patchesCancelled;
    private int _dying;
    private string? _listFailure;

    /// <summary>When set, the next capture waits for it before it answers; then it is cleared.</summary>
    public Task? CaptureWaitsFor { get; set; }

    /// <summary>When set, a cancelled patch ends only once this completes, as a git that is slow to die (feature 0014: a held end, not a delay).</summary>
    public Task? PatchDiesWhen { get; set; }

    /// <summary>Snapshot or diff calls that were cancelled and have not ended yet. Nothing may remove the store while one is.</summary>
    public int Dying => Volatile.Read(ref _dying);

    /// <summary>For each unlock or removal of a worktree, how many cancelled calls had not ended when it was made.</summary>
    public List<int> DyingAtSettle { get; } = [];

    /// <summary>The next <see cref="ListChangesAsync"/> fails with <paramref name="code"/>.</summary>
    public void FailNextList(string code) => Locked(() => _listFailure = code);

    /// <summary>True: every list answers that its raw output passed the bound (section 8.3).</summary>
    public bool ListsTooLarge { get; set; }

    /// <summary>When set, the next patch waits for it before it answers; then it is cleared.</summary>
    public Task? PatchWaitsFor { get; set; }

    /// <summary>Patches that were cancelled while they waited, as a git that was killed.</summary>
    public int PatchesCancelled => Volatile.Read(ref _patchesCancelled);

    /// <summary>What a capture reports as the checkout's HEAD; null: it has none.</summary>
    public string? HeadCommit { get; set; }

    /// <summary>What every capture reports as left out.</summary>
    public SnapshotSkips Skips { get; set; } = SnapshotSkips.None;

    /// <summary>Asked at every capture: whether the folder holds something no snapshot looks into, such as a submodule.</summary>
    public Func<bool> HoldsUnseen { get; set; } = () => false;

    /// <summary>The place every capture was given, in order.</summary>
    public IReadOnlyList<SnapshotPlace> Places => Locked(() => (IReadOnlyList<SnapshotPlace>)[.. _places]);

    /// <summary>Captures that were cancelled while they waited, as a git that was killed.</summary>
    public int CapturesCancelled => Volatile.Read(ref _capturesCancelled);

    /// <summary>The managed thread each snapshot or diff call was made on, in order: a test can see that none was the caller's.</summary>
    public IReadOnlyList<int> CallThreads => Locked(() => (IReadOnlyList<int>)[.. _callThreads]);

    /// <summary>
    /// The next <paramref name="times"/> calls of <see cref="CaptureTreeAsync"/> fail with <paramref name="code"/> (one of
    /// <see cref="SnapshotCodes"/>) and write nothing. <paramref name="inner"/> stands for what git itself said.
    /// </summary>
    public void FailNextCapture(string code, int times = 1, Exception? inner = null)
    {
        lock (_gate)
        {
            for (int index = 0; index < times; index++)
            {
                _captureFailures.Enqueue(inner is null ? new GitOperationException(code) : new GitOperationException(code, inner));
            }
        }
    }

    /// <summary>The next <see cref="CaptureTreeAsync"/> throws <paramref name="failure"/> as it is: what a git tool with a defect might do.</summary>
    public void ThrowFromNextCapture(Exception failure) => Locked(() =>
    {
        _captureFailures.Enqueue(failure);
        return true;
    });

    /// <summary>A ref with no row, as a crash between the ref and its row leaves (section 3.4, step 10). The store must exist.</summary>
    public void PlantRef(SnapshotPlace place, int number)
    {
        ArgumentNullException.ThrowIfNull(place);
        lock (_gate)
        {
            FakeStore store = StoreOf(place) ?? throw new InvalidOperationException("No capture has made the store.");
            store.Refs[number] = IdOf(Encoding.UTF8.GetBytes("planted " + number.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>The snapshot refs in the place's store: number to commit.</summary>
    public IReadOnlyDictionary<int, string> SnapshotRefs(SnapshotPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return Locked(() => _stores.TryGetValue(place.StoreDirectory, out FakeStore? store) && Directory.Exists(place.StoreDirectory)
            ? new Dictionary<int, string>(store.Refs)
            : []);
    }

    public async Task<TreeCapture> CaptureTreeAsync(SnapshotPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        RecordSnapshotCall("capture", notify: false);
        lock (_gate)
        {
            _places.Add(place);
        }

        Task? held = CaptureWaitsFor;
        CaptureWaitsFor = null;
        NotifyCalled();
        try
        {
            if (held is not null)
            {
                await held.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _capturesCancelled);
            throw;
        }

        Exception? failure = Locked(() =>
        {
            bool queued = _captureFailures.TryDequeue(out Exception? next);
            return !Available ? new GitOperationException(MissingCode) : queued ? next : null;
        });
        if (failure is not null)
        {
            throw failure;
        }

        string top = place.Scope.Length == 0 ? place.WorkTree : Path.Combine(place.WorkTree, place.Scope.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(place.WorkTree) || !Directory.Exists(top))
        {
            throw new GitOperationException(SnapshotCodes.WorkspaceMissing);
        }

        SortedDictionary<string, FakeEntry> tree = new(StringComparer.Ordinal);
        Dictionary<string, byte[]> blobs = new(StringComparer.Ordinal);
        Walk(place.WorkTree, top, tree, blobs);
        string treeId = TreeIdOf(tree);
        lock (_gate)
        {
            bool made = !_stores.TryGetValue(place.StoreDirectory, out FakeStore? store) || !Directory.Exists(place.StoreDirectory);
            if (made)
            {
                store = new FakeStore();
                _stores[place.StoreDirectory] = store;
                Directory.CreateDirectory(place.StoreDirectory);
            }

            bool holdsUnseen = HoldsUnseen();
            bool seeded = store!.Seeded;
            store.Seeded = true;
            store.Trees[treeId] = tree;
            foreach ((string id, byte[] content) in blobs)
            {
                store.Blobs[id] = content;
            }

            // As the real tool: a store is new until a snapshot is written into it (X2d-I4).
            return new TreeCapture(treeId, HeadCommit, Skips, holdsUnseen, seeded ? SnapshotSeeds.Kept : SnapshotSeeds.CheckoutIndex, !store.HoldsSnapshot);
        }
    }

    public Task<string> WriteSnapshotAsync(SnapshotPlace place, int number, string kind, string tree, string? parent, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        RecordSnapshotCall("snapshot");
        lock (_gate)
        {
            string? code = !Available ? MissingCode
                : StoreOf(place) is not FakeStore store ? SnapshotCodes.StoreFailed
                : !store.Trees.ContainsKey(tree) ? SnapshotCodes.GitFailed

                // As git: a parent the store does not have is "not a valid object" (X2d-I4).
                : parent is not null && !store.Commits.ContainsKey(parent) ? SnapshotCodes.GitFailed
                : store.Refs.ContainsKey(number) ? SnapshotCodes.RefExists
                : null;
            if (code is not null)
            {
                return Task.FromException<string>(new GitOperationException(code));
            }

            string commit = IdOf(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{tree}\n{parent}\n{number}\n{kind}\n{at.ToUnixTimeSeconds()}")));
            FakeStore written = StoreOf(place)!;
            written.Commits[commit] = tree;
            written.Refs[number] = commit;
            written.HoldsSnapshot = true;
            return Task.FromResult(commit);
        }
    }

    public Task<int> PruneSnapshotRefsAsync(SnapshotPlace place, IReadOnlySet<int> keep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(keep);
        RecordSnapshotCall("prune");
        lock (_gate)
        {
            if (!Available)
            {
                return Task.FromException<int>(new GitOperationException(MissingCode));
            }

            if (StoreOf(place) is not FakeStore store)
            {
                return Task.FromResult(0);
            }

            int[] gone = [.. store.Refs.Keys.Where(number => !keep.Contains(number))];
            foreach (int number in gone)
            {
                store.Refs.Remove(number);
            }

            return Task.FromResult(gone.Length);
        }
    }

    public Task<ChangeList> ListChangesAsync(SnapshotPlace place, string fromCommit, string toCommit, int mostFiles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        RecordSnapshotCall("changes");
        lock (_gate)
        {
            if (!Available)
            {
                return Task.FromException<ChangeList>(new GitOperationException(MissingCode));
            }

            if (_listFailure is string failing)
            {
                _listFailure = null;
                return Task.FromException<ChangeList>(new GitOperationException(failing));
            }

            if (StoreOf(place) is not FakeStore store || TreeOf(store, fromCommit) is not { } from || TreeOf(store, toCommit) is not { } to)
            {
                // A commit that is no longer there: what a diff against a store that vanished says (section 6.3).
                return Task.FromException<ChangeList>(new GitOperationException(SnapshotCodes.GitFailed));
            }

            List<ChangedEntry> entries = [];
            foreach (string path in from.Keys.Union(to.Keys).Order(StringComparer.Ordinal))
            {
                bool before = from.TryGetValue(path, out FakeEntry? old);
                bool after = to.TryGetValue(path, out FakeEntry? now);
                if (before && after && old == now)
                {
                    continue;
                }

                RawChange change = !before ? RawChange.Added
                    : !after ? RawChange.Deleted
                    : (old!.Mode == LinkMode) != (now!.Mode == LinkMode) ? RawChange.TypeChanged
                    : RawChange.Modified;
                entries.Add(new ChangedEntry(change, old?.Mode ?? AbsentMode, now?.Mode ?? AbsentMode, old?.Blob ?? AbsentId, now?.Blob ?? AbsentId, Encoding.UTF8.GetBytes(path)));
            }

            return Task.FromResult(ListsTooLarge ? new ChangeList([], 0, TooLargeToList: true) : new ChangeList([.. entries.Take(mostFiles)], entries.Count, TooLargeToList: false));
        }
    }

    public async Task<FilePatch> ReadPatchAsync(SnapshotPlace place, string fromCommit, string toCommit, ChangedEntry entry, DiffLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(limits);
        RecordSnapshotCall("patch", notify: false);
        Task? held = PatchWaitsFor;
        PatchWaitsFor = null;
        NotifyCalled();
        if (held is not null)
        {
            // A real git does not die the moment it is told to: from the cancel, the call is still in the store until the
            // test lets it end. It is counted as dying in the cancel itself, so whoever cancelled sees it so at once.
            Task? dies = PatchDiesWhen;
            int marked = 0;
            CancellationTokenRegistration dyingFrom = dies is null ? default : cancellationToken.Register(() =>
            {
                Volatile.Write(ref marked, 1);
                Interlocked.Increment(ref _dying);
            });
            try
            {
                await held.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _patchesCancelled);
                if (dies is not null)
                {
                    await dies.ConfigureAwait(false);
                }

                throw;
            }
            finally
            {
                await dyingFrom.DisposeAsync().ConfigureAwait(false);
                if (Volatile.Read(ref marked) == 1)
                {
                    Interlocked.Decrement(ref _dying);
                }
            }
        }

        return await PatchAsync(place, entry, limits).ConfigureAwait(false);
    }

    private Task<FilePatch> PatchAsync(SnapshotPlace place, ChangedEntry entry, DiffLimits limits)
    {
        byte[]? old;
        byte[]? now;
        lock (_gate)
        {
            if (!Available)
            {
                return Task.FromException<FilePatch>(new GitOperationException(MissingCode));
            }

            if (StoreOf(place) is not FakeStore store || !TryBlob(store, entry.OldId, out old) || !TryBlob(store, entry.NewId, out now))
            {
                return Task.FromException<FilePatch>(new GitOperationException(SnapshotCodes.GitFailed));
            }
        }

        long? oldBytes = old?.LongLength;
        long? newBytes = now?.LongLength;
        if (oldBytes > limits.MostBlobBytes || newBytes > limits.MostBlobBytes)
        {
            return Task.FromResult(new FilePatch(Binary: false, oldBytes, newBytes, TooLarge: true, [], TotalLines: 0, TotalIsAtLeast: false));
        }

        if (IsBinary(old) || IsBinary(now))
        {
            return Task.FromResult(new FilePatch(Binary: true, oldBytes, newBytes, TooLarge: false, [], TotalLines: 0, TotalIsAtLeast: false));
        }

        List<PatchLine> lines = OneHunk(old ?? [], now ?? []);
        return Task.FromResult(new FilePatch(Binary: false, oldBytes, newBytes, TooLarge: false, [.. lines.Take(limits.MostLines)], lines.Count, TotalIsAtLeast: false));
    }

    /// <summary>Files and links under <paramref name="folder"/>, by their path from the work tree's top. A <c>.git</c> entry is never read, and a link never followed.</summary>
    private static void Walk(string workTree, string folder, SortedDictionary<string, FakeEntry> tree, Dictionary<string, byte[]> blobs)
    {
        foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (entry.Name == GitFolderName)
            {
                continue;
            }

            if (entry.LinkTarget is null && entry is DirectoryInfo)
            {
                Walk(workTree, entry.FullName, tree, blobs);
                continue;
            }

            byte[] content = entry.LinkTarget is string target ? Encoding.UTF8.GetBytes(target) : File.ReadAllBytes(entry.FullName);
            string mode = entry.LinkTarget is not null ? LinkMode
                : !OperatingSystem.IsWindows() && (File.GetUnixFileMode(entry.FullName) & UnixFileMode.UserExecute) != 0 ? ExecutableMode
                : FileMode;
            string blob = IdOf(content);
            blobs[blob] = content;
            tree[Path.GetRelativePath(workTree, entry.FullName).Replace(Path.DirectorySeparatorChar, '/')] = new FakeEntry(mode, blob);
        }
    }

    private static string TreeIdOf(SortedDictionary<string, FakeEntry> tree)
    {
        StringBuilder listing = new();
        foreach ((string path, FakeEntry entry) in tree)
        {
            listing.Append(entry.Mode).Append(' ').Append(entry.Blob).Append('\t').Append(path).Append('\0');
        }

        return IdOf(Encoding.UTF8.GetBytes(listing.ToString()));
    }

    /// <summary>40 hex characters, as a sha-1 object id looks.</summary>
    private static string IdOf(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content))[..IdLength];

    private static bool IsBinary(byte[]? content) => content is not null && Array.IndexOf(content, (byte)0) >= 0;

    private static bool TryBlob(FakeStore store, string id, out byte[]? content)
    {
        content = null;
        return id == AbsentId || store.Blobs.TryGetValue(id, out content);
    }

    private static SortedDictionary<string, FakeEntry>? TreeOf(FakeStore store, string commit) =>
        store.Commits.TryGetValue(commit, out string? tree) ? store.Trees[tree] : null;

    private static List<PatchLine> OneHunk(byte[] old, byte[] now)
    {
        (string[] before, bool beforeEndsOpen) = LinesOf(old);
        (string[] after, bool afterEndsOpen) = LinesOf(now);
        if (old.AsSpan().SequenceEqual(now))
        {
            return [];
        }

        int head = 0;
        while (head < before.Length && head < after.Length && before[head] == after[head] && !IsOpenEnd(head))
        {
            head++;
        }

        int tail = 0;
        while (tail < before.Length - head && tail < after.Length - head && before[^(tail + 1)] == after[^(tail + 1)] && beforeEndsOpen == afterEndsOpen)
        {
            tail++;
        }

        int leading = Math.Min(ContextLines, head);
        int trailing = Math.Min(ContextLines, tail);
        int removed = before.Length - head - tail;
        int added = after.Length - head - tail;
        int oldCount = leading + removed + trailing;
        int newCount = leading + added + trailing;
        int first = head - leading;
        List<PatchLine> lines =
        [
            new PatchLine(
                PatchMarkers.Hunk,
                string.Create(CultureInfo.InvariantCulture, $"@@ -{(oldCount == 0 ? first : first + 1)},{oldCount} +{(newCount == 0 ? first : first + 1)},{newCount} @@"),
                null,
                null),
        ];
        for (int index = first; index < head; index++)
        {
            lines.Add(new PatchLine(PatchMarkers.Context, before[index], index + 1, index + 1));
        }

        for (int index = head; index < head + removed; index++)
        {
            lines.Add(new PatchLine(PatchMarkers.Removed, before[index], index + 1, null));
            AddNoteAfterAnOpenEnd(index, before.Length, beforeEndsOpen);
        }

        for (int index = head; index < head + added; index++)
        {
            lines.Add(new PatchLine(PatchMarkers.Added, after[index], null, index + 1));
            AddNoteAfterAnOpenEnd(index, after.Length, afterEndsOpen);
        }

        for (int offset = 0; offset < trailing; offset++)
        {
            int oldIndex = head + removed + offset;
            int newIndex = head + added + offset;
            lines.Add(new PatchLine(PatchMarkers.Context, before[oldIndex], oldIndex + 1, newIndex + 1));
            AddNoteAfterAnOpenEnd(oldIndex, before.Length, beforeEndsOpen);
        }

        return lines;

        // A last line with no newline is the same line on both sides only when neither has one.
        bool IsOpenEnd(int index) =>
            (beforeEndsOpen && index == before.Length - 1) != (afterEndsOpen && index == after.Length - 1);

        void AddNoteAfterAnOpenEnd(int index, int count, bool endsOpen)
        {
            if (endsOpen && index == count - 1)
            {
                lines.Add(new PatchLine(PatchMarkers.Note, NoNewlineNote, null, null));
            }
        }
    }

    /// <summary>The content's lines without their newline, and whether the last one has none.</summary>
    private static (string[] Lines, bool EndsOpen) LinesOf(byte[] content)
    {
        if (content.Length == 0)
        {
            return ([], false);
        }

        string text = Encoding.UTF8.GetString(content);
        bool endsOpen = text[^1] != '\n';
        return ((endsOpen ? text : text[..^1]).Split('\n'), endsOpen);
    }

    /// <param name="notify">False for a call that tells <see cref="CalledAsync"/> itself, once it has taken its hold.</param>
    private void RecordSnapshotCall(string verb, bool notify = true)
    {
        lock (_gate)
        {
            _calls.Add(verb);
            _callThreads.Add(Environment.CurrentManagedThreadId);
        }

        if (notify)
        {
            NotifyCalled();
        }
    }

    /// <summary>The place's store, or null when no capture made one or its folder has gone.</summary>
    private FakeStore? StoreOf(SnapshotPlace place) =>
        _stores.TryGetValue(place.StoreDirectory, out FakeStore? store) && Directory.Exists(place.StoreDirectory) ? store : null;

    private sealed record FakeEntry(string Mode, string Blob);

    private sealed class FakeStore
    {
        public bool Seeded { get; set; }

        /// <summary>A snapshot has been written into the store.</summary>
        public bool HoldsSnapshot { get; set; }

        public Dictionary<string, SortedDictionary<string, FakeEntry>> Trees { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, byte[]> Blobs { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Commits { get; } = new(StringComparer.Ordinal);

        public Dictionary<int, string> Refs { get; } = [];
    }
}
