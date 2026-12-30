using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Changes;

/// <summary>The files one list named, so that a file's id can be turned back into its entry (feature 0005, section 9.1).</summary>
internal sealed record ListedChanges(string FromCommit, string ToCommit, IReadOnlyList<ChangedEntry> Entries);

/// <summary>
/// What a thread changed, read from its snapshots (feature 0005, section 8). Everything here runs on the thread pool,
/// whichever thread asks: a reader is handed finished batches through a small queue, so the UI thread only applies them
/// (section 8.4). Git is asked behind the thread's gate, one call at a time, and a reader that cancels, a thread that is
/// deleted and the app leaving each end a git that is running.
///
/// Held in memory: per thread, the last list made for each scope (at most <see cref="ChangesOptions.MostFiles"/>
/// entries); of a file's patch, nothing once its batches are handed over. Nothing is kept across files.
/// </summary>
internal sealed partial class ChangesService(
    ThreadCatalog catalog, IGitTool git, IAppPaths paths, TimeProvider time, ChangesOptions options, ILogger<ChangesService> logger) : IChangesService
{
    private const char IdSeparator = ':';
    private const string AbsentMode = "000000";
    private const string LinkMode = "120000";
    private const string GitlinkMode = "160000";
    private const char CarriageReturn = '\r';

    /// <summary>Batches made and not yet taken by the reader: the producer waits beyond this, so a slow reader holds no patch in memory twice.</summary>
    private const int QueuedBatches = 2;

    private static readonly ChangesNotes NoNotes = new(RecordedFrom: null, OutsideChanges: false, Gap: false, SkippedLarge: 0, SkippedNested: 0, SkippedOther: 0);

    public IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, CancellationToken cancellationToken) =>
        PumpAsync<ChangesBatch>((writer, token) => ListAsync(thread, scope, writer, token), cancellationToken);

    public IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileId);
        return PumpAsync<FileDiffBatch>((writer, token) => FileAsync(thread, fileId, writer, token), cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="produce"/> on the thread pool and hands its batches to the reader. The reader's thread does
    /// nothing but take them; when it stops reading, the producer is cancelled and waited for.
    /// </summary>
    private static async IAsyncEnumerable<T> PumpAsync<T>(Func<ChannelWriter<T>, CancellationToken, Task> produce, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Channel<T> channel = Channel.CreateBounded<T>(new BoundedChannelOptions(QueuedBatches) { SingleReader = true, SingleWriter = true });
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationToken stopping = stop.Token;
        Task producer = Task.Run(
            async () =>
            {
                try
                {
                    await produce(channel.Writer, stopping).ConfigureAwait(false);
                    channel.Writer.TryComplete();
                }
                catch (OperationCanceledException)
                {
                    // The reader left, the thread was deleted or the app is leaving: the stream ends.
                    channel.Writer.TryComplete();
                }
#pragma warning disable CA1031 // Whatever ends the producer, the reader must be told: it is waiting on the queue.
                catch (Exception failure)
#pragma warning restore CA1031
                {
                    channel.Writer.TryComplete(failure);
                }
            },
            CancellationToken.None);
        try
        {
            await foreach (T batch in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return batch;
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
        }
    }

    /// <summary>What the thread looks like at one moment, read under its lock.</summary>
    private sealed record ThreadLook(bool Deleted, SnapshotRecord[] Rows, RecordingState Recording, bool Working, bool IsWorkflow, CancellationToken Stop)
    {
        /// <summary>Changes when a snapshot is written: the list is then made again.</summary>
        public (int Count, string? Newest) Version => (Rows.Length, Rows.Length == 0 ? null : Rows[^1].CommitId);
    }

    private static ThreadLook Look(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            RecordingState recording = entry.Recording ? RecordingState.Recording : entry.ChangesNotRecorded ? RecordingState.Failed : RecordingState.Idle;
            return new ThreadLook(entry.Deleted, [.. entry.Snapshots], recording, entry.State is ThreadState.Working or ThreadState.NeedsYou,
                entry.Workflow is not null || entry.UnreadableWorkflow is not null, entry.SnapshotStop.Token);
        }
    }

    /// <summary>Section 8.4, point 1: one reset, another whenever a snapshot is written, and a recording change when one starts, ends or fails.</summary>
    private async Task ListAsync(ThreadId thread, ChangesScope listed, ChannelWriter<ChangesBatch> writer, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return;
        }

        using IDisposable? scope = ThreadScope(entry);
        Channel<bool> ticks;
        lock (entry.Gate)
        {
            ticks = entry.ChangeTicks.Add();
            if (entry.Deleted)
            {
                ticks.Writer.TryComplete();
            }
        }

        try
        {
            (int, string?)? version = null;
            (RecordingState, bool)? said = null;
            do
            {
                while (ticks.Reader.TryRead(out _))
                {
                }

                ThreadLook look = Look(entry);
                if (look.Deleted)
                {
                    return;
                }

                if (version != look.Version)
                {
                    if (version is null && look.Recording == RecordingState.Recording && look.Rows.Length > 0)
                    {
                        // Review R9: a snapshot holds the thread's gate, and the list would wait behind it with the panel
                        // blank. What is known without git is said first: nothing is listed yet, and a snapshot is
                        // being taken. The list follows when the gate is free.
                        ChangesSnapshot waiting = new(
                            listed, ChangesEmpty.None, [], MoreFiles: 0, NoNotes, look.Recording, look.Working, SharedFolder: entry.Workspace is { Kind: WorkspaceKind.Checkout });
                        await writer.WriteAsync(new ChangesBatch([new ChangesReset(waiting)]), cancellationToken).ConfigureAwait(false);
                    }

                    using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, look.Stop);
                    ChangesSnapshot snapshot = await BuildAsync(entry, listed, look, either.Token).ConfigureAwait(false);
                    await writer.WriteAsync(new ChangesBatch([new ChangesReset(snapshot)]), cancellationToken).ConfigureAwait(false);
                }
                else if (said != (look.Recording, look.Working))
                {
                    await writer.WriteAsync(new ChangesBatch([new RecordingChanged(look.Recording, look.Working)]), cancellationToken).ConfigureAwait(false);
                }

                version = look.Version;
                said = (look.Recording, look.Working);
            }
            while (await ticks.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            entry.ChangeTicks.Remove(ticks);
        }
    }

    private async Task<ChangesSnapshot> BuildAsync(ThreadEntry entry, ChangesScope scope, ThreadLook look, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        WorkspaceRecord? workspace = entry.Workspace;
        (ChangesEmpty empty, IReadOnlyList<ChangedFile> files, int more, ChangesNotes notes) = await ReadListAsync(entry, scope, look, cancellationToken).ConfigureAwait(false);
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        ChangesListed(logger, scope, files.Count, more, empty, milliseconds);
        bool tooMany = empty == ChangesEmpty.TooLargeToList;
        return new ChangesSnapshot(
            scope, empty, files, tooMany ? 0 : more, notes, look.Recording, look.Working, SharedFolder: workspace is { Kind: WorkspaceKind.Checkout },
            RoundOf(scope, look.Rows), MostListed: tooMany ? more : 0);
    }

    /// <summary>
    /// DQ-82: the round a scope's list ends at, as the turns that have ended up to its newer snapshot. Turns are counted,
    /// not steps: an answer asked for again is one turn whose end carries the second attempt's step (review 0001, 3b m2;
    /// review of the 0001 fixes, item 2). Walking the rows in order, a turn's start (the baseline, a late baseline, a
    /// before-turn marker) opens a turn and its end closes it. A turn is counted at its end's row, or, when its end could
    /// not be recorded (design answers m-1), at the next turn's start. A turn still open at the list's end is the running
    /// one (the whole thread's newer snapshot, while a turn runs), and is left out. Each turn writes at most one start and
    /// one end, so the count never adds a turn. It can miss one: a turn whose end has no after-turn row (not recorded, or
    /// written as the late baseline) when the next turn's start has no row either (it changed nothing, or failed).
    /// </summary>
    private static int RoundOf(ChangesScope scope, SnapshotRecord[] rows)
    {
        if (SnapshotPairs.For(scope, rows) is not SnapshotPair pair)
        {
            return 0;
        }

        int turns = 0;
        bool open = false;
        foreach (SnapshotRecord row in rows.Where(row => row.N <= pair.To.N))
        {
            if (row.Kind == SnapshotKinds.AfterTurn)
            {
                turns++;
                open = false;
            }
            else
            {
                turns += open ? 1 : 0;
                open = true;
            }
        }

        return turns;
    }

    // More: files beyond those listed; for too many to list, the bound passed (DQ-95), 0 when the listing passed its size bound.
    private async Task<(ChangesEmpty Empty, IReadOnlyList<ChangedFile> Files, int More, ChangesNotes Notes)> ReadListAsync(
        ThreadEntry entry, ChangesScope scope, ThreadLook look, CancellationToken cancellationToken)
    {
        if (entry.Workspace is not WorkspaceRecord workspace)
        {
            return (ChangesEmpty.Scratchpad, [], 0, NoNotes);
        }

        if (git.Availability.Status != GitStatus.Found)
        {
            return (ChangesEmpty.GitUnavailable, [], 0, NoNotes);
        }

        if (SnapshotPlaces.For(paths, workspace) is not SnapshotPlace place)
        {
            return (ChangesEmpty.NotARepository, [], 0, NoNotes);
        }

        SnapshotRecord[] rows = look.Rows;
        if (rows.Length == 0)
        {
            return (ChangesEmpty.NothingRecorded, [], 0, NoNotes);
        }

        DateTimeOffset? recordedFrom = rows[0].Kind == SnapshotKinds.LateBaseline ? rows[0].CreatedAt : null;
        if (SnapshotPairs.For(scope, rows) is not SnapshotPair pair)
        {
            return (ChangesEmpty.NoRoundYet, [], 0, NoNotes with { RecordedFrom = recordedFrom });
        }

        ChangesNotes notes = new(
            recordedFrom,

            // Section 5: a marker is written when the folder moved between this thread's turns. One that follows a failed attempt
            // may hold the thread's own unrecorded changes, so it is not said to be anyone else's. One with the tree of the row before
            // it is written only because the folder is no longer whole for its snapshots (feature 0051): nothing changed. Between two
            // steps of a workflow one is written for what the step before it changed: it is said only where none ran (issue #114).
            OutsideChanges: scope == ChangesScope.WholeThread
                && rows.Zip(rows.Skip(1)).Any(both => both.Second.Kind == SnapshotKinds.BeforeTurn && !both.Second.Gap && both.Second.TreeId != both.First.TreeId && both.Second.N <= pair.To.N
                    && !(look.IsWorkflow && both.Second.OwnWork)),
            Gap: scope == ChangesScope.ThisRound && pair.To.Gap,
            pair.To.Skips.TooLarge, pair.To.Skips.Nested, pair.To.Skips.Other);
        if (pair.From.TreeId == pair.To.TreeId)
        {
            return (ChangesEmpty.NoChanges, [], 0, notes);
        }

        ChangeList list;
        try
        {
            list = await BehindTheGateAsync(entry, token => git.ListChangesAsync(place, pair.From.CommitId, pair.To.CommitId, options.MostFiles, token), cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure)
        {
            return (failure.Code is SnapshotCodes.GitMissing or SnapshotCodes.GitChanged ? ChangesEmpty.GitUnavailable : ChangesEmpty.Unreadable, [], 0, notes);
        }

        if (list.TooLargeToList)
        {
            return (ChangesEmpty.TooLargeToList, [], 0, notes);
        }

        if (list.Total > options.MostListedFiles)
        {
            return (ChangesEmpty.TooLargeToList, [], options.MostListedFiles, notes);
        }

        if (list.Entries.Count == 0)
        {
            return (ChangesEmpty.NoChanges, [], 0, notes);
        }

        lock (entry.Gate)
        {
            entry.Lists[scope] = new ListedChanges(pair.From.CommitId, pair.To.CommitId, list.Entries);
        }

        List<ChangedFile> files = [];
        for (int ordinal = 0; ordinal < list.Entries.Count; ordinal++)
        {
            ChangedEntry changed = list.Entries[ordinal];
            files.Add(new ChangedFile(
                IdOf(pair.From.CommitId, pair.To.CommitId, ordinal), KindOf(changed.Change), DiffText.Path(changed.Path.Span, options.MostLineCharacters),
                changed.Change == RawChange.Renamed ? DiffText.Path(changed.OldPath.Span, options.MostLineCharacters) : null));
        }

        return (ChangesEmpty.None, files, Math.Max(0, list.Total - list.Entries.Count), notes);
    }

    /// <summary>Section 12: what is logged of a thread's changes, git's own lines included, names the thread by its id and nothing else (X2d-I6).</summary>
    private IDisposable? ThreadScope(ThreadEntry entry) => logger.BeginScope(new Dictionary<string, object>(StringComparer.Ordinal) { ["threadId"] = entry.Id });

    /// <summary>One git call on the thread's store at a time (section 6.3). A thread deleted meanwhile is not asked about.</summary>
    private static async Task<T> BehindTheGateAsync<T>(ThreadEntry entry, Func<CancellationToken, Task<T>> ask, CancellationToken cancellationToken)
    {
        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (entry.Gate)
            {
                if (entry.Deleted)
                {
                    throw new OperationCanceledException();
                }
            }

            return await ask(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    private static string IdOf(string fromCommit, string toCommit, int ordinal) =>
        string.Create(CultureInfo.InvariantCulture, $"{fromCommit}{IdSeparator}{toCommit}{IdSeparator}{ordinal}");

    private static ChangeKind KindOf(RawChange change) => change switch
    {
        RawChange.Added => ChangeKind.Added,
        RawChange.Deleted => ChangeKind.Deleted,
        RawChange.Renamed => ChangeKind.Renamed,
        _ => ChangeKind.Modified,
    };

    /// <summary>Section 8.4, point 2: the header, the lines in batches, the counts, and the stream ends (X2d-0-1).</summary>
    private async Task FileAsync(ThreadId thread, string fileId, ChannelWriter<FileDiffBatch> writer, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return;
        }

        using IDisposable? scope = ThreadScope(entry);
        long started = Stopwatch.GetTimestamp();
        ThreadLook look = Look(entry);
        if (look.Deleted)
        {
            return;
        }

        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, look.Stop);
        CancellationToken token = either.Token;
        (FileDiffHeader header, FilePatch? patch) = await OpenAsync(entry, look, fileId, token).ConfigureAwait(false);
        await writer.WriteAsync(new FileDiffBatch([new FileDiffOpened(header)]), token).ConfigureAwait(false);
        IReadOnlyList<PatchLine> lines = header.Kind == FileDiffKind.Text && patch is not null ? patch.Lines : [];
        int shown = 0;
        int size = options.FirstBatchLines;
        TimeSpan pace = TimeSpan.FromSeconds(1.0 / options.BatchesPerSecond);
        long sentAt = 0;
        while (shown < lines.Count)
        {
            if (shown > 0 && pace - time.GetElapsedTime(sentAt) is TimeSpan wait && wait > TimeSpan.Zero)
            {
                // At most so many batches a second: the UI thread is given time between them (AC-6).
                await Task.Delay(wait, time, token).ConfigureAwait(false);
            }

            int take = Math.Min(size, lines.Count - shown);
            DiffLine[] batch = new DiffLine[take];
            for (int index = 0; index < take; index++)
            {
                batch[index] = Drawn(lines[shown + index]);
            }

            await writer.WriteAsync(new FileDiffBatch([new DiffLinesAppended(batch)]), token).ConfigureAwait(false);
            sentAt = time.GetTimestamp();
            shown += take;
            size = options.BatchLines;
        }

        int omitted = patch is null || header.Kind != FileDiffKind.Text ? 0 : Math.Max(0, patch.TotalLines - patch.Lines.Count);
        bool atLeast = header.Kind == FileDiffKind.Text && patch is { TotalIsAtLeast: true };
        bool lineEndingsOnly = header.Kind == FileDiffKind.Text && patch is not null && omitted == 0 && !atLeast && OnlyLineEndingsDiffer(patch.Lines);
        await writer.WriteAsync(new FileDiffBatch([new FileDiffCompleted(shown, omitted, atLeast, lineEndingsOnly)]), token).ConfigureAwait(false);
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        FileDiffRead(logger, header.Kind, shown, omitted, header.OldBytes ?? -1, header.NewBytes ?? -1, milliseconds);
    }

    /// <summary>The file's header, and its patch when git was asked for one. A file that cannot be found or read opens as unreadable.</summary>
    private async Task<(FileDiffHeader Header, FilePatch? Patch)> OpenAsync(ThreadEntry entry, ThreadLook look, string fileId, CancellationToken cancellationToken)
    {
        FileDiffHeader unreadable = new(fileId, string.Empty, ChangeKind.Modified, FileDiffKind.Unreadable, OldBytes: null, NewBytes: null, IsLink: false, OldMode: null, NewMode: null);
        if (SnapshotPlaces.For(paths, entry.Workspace) is not SnapshotPlace place || ParseId(fileId) is not (string fromCommit, string toCommit, int ordinal))
        {
            return (unreadable, null);
        }

        // The id is the reader's: git is given its two commits only when they are this thread's own snapshots.
        if (!look.Rows.Any(row => row.CommitId == fromCommit) || !look.Rows.Any(row => row.CommitId == toCommit))
        {
            return (unreadable, null);
        }

        try
        {
            IReadOnlyList<ChangedEntry> entries = await EntriesAsync(entry, place, fromCommit, toCommit, cancellationToken).ConfigureAwait(false);
            if (ordinal >= entries.Count)
            {
                return (unreadable, null);
            }

            ChangedEntry changed = entries[ordinal];
            FileDiffHeader header = new(
                fileId, DiffText.Path(changed.Path.Span, options.MostLineCharacters), KindOf(changed.Change), FileDiffKind.Text, OldBytes: null, NewBytes: null,
                IsLink: changed.OldMode == LinkMode || changed.NewMode == LinkMode, ModeOf(changed.OldMode), ModeOf(changed.NewMode));
            if (changed.OldMode == GitlinkMode || changed.NewMode == GitlinkMode)
            {
                // Section 8.3: a nested repository is named, never opened.
                return (header with { Kind = FileDiffKind.NestedRepository }, null);
            }

            if (changed.OldId == changed.NewId && changed.OldMode != AbsentMode && changed.NewMode != AbsentMode)
            {
                return (header with { Kind = changed.OldMode == changed.NewMode ? FileDiffKind.RenamedOnly : FileDiffKind.ModeOnly }, null);
            }

            DiffLimits limits = new(options.MostBlobBytes, options.MostLines, options.MostPatchBytes);
            FilePatch patch = await BehindTheGateAsync(entry, token => git.ReadPatchAsync(place, fromCommit, toCommit, changed, limits, token), cancellationToken).ConfigureAwait(false);
            FileDiffKind kind = patch.TooLarge ? FileDiffKind.TooLarge
                : patch.Binary ? FileDiffKind.Binary
                : patch.TotalLines == 0 ? FileDiffKind.Empty
                : FileDiffKind.Text;
            header = header with { Kind = kind, OldBytes = patch.OldBytes, NewBytes = patch.NewBytes };

            // DQ-68: a link after the change is said with where it points, from its one added line, and no line is sent.
            // Infosec L-3: only when that line is the whole target, as it is. One of more lines, or with a carriage return
            // or a hidden character, opens as its lines, which carry their tags.
            if (kind == FileDiffKind.Text && changed.NewMode == LinkMode && LinkTarget(patch) is string target)
            {
                return (header with { Kind = FileDiffKind.Link, LinkTarget = target }, patch);
            }

            // How much there is, before its lines: a long file is not opened unasked (feature 0050, AC-13).
            return kind == FileDiffKind.Text
                ? (header with { Lines = patch.TotalLines - patch.Lines.Count(static line => line.Marker is PatchMarkers.Hunk), LinesAtLeast = patch.TotalIsAtLeast }, patch)
                : (header, patch);
        }
        catch (GitOperationException)
        {
            return (unreadable, null);
        }
    }

    /// <summary>
    /// A link's target when its one added line is all of it and draws exactly as it is: no carriage return, no hidden
    /// character, no tab turned to spaces, not cut at the bound.
    /// </summary>
    private string? LinkTarget(FilePatch patch)
    {
        PatchLine[] added = [.. patch.Lines.Where(line => line.Marker == PatchMarkers.Added).Take(2)];
        if (added.Length != 1 || patch.TotalLines > patch.Lines.Count)
        {
            return null;
        }

        string drawn = DiffText.Line(added[0].Text, options.MostLineCharacters).Text;
        return drawn == added[0].Text ? drawn : null;
    }

    /// <summary>The entries the id's two commits list:the list an observer was last given, or git asked again (the id outlives a newer list).</summary>
    private async Task<IReadOnlyList<ChangedEntry>> EntriesAsync(ThreadEntry entry, SnapshotPlace place, string fromCommit, string toCommit, CancellationToken cancellationToken)
    {
        lock (entry.Gate)
        {
            if (entry.Lists.Values.FirstOrDefault(listed => listed.FromCommit == fromCommit && listed.ToCommit == toCommit) is ListedChanges kept)
            {
                return kept.Entries;
            }
        }

        ChangeList list = await BehindTheGateAsync(entry, token => git.ListChangesAsync(place, fromCommit, toCommit, options.MostFiles, token), cancellationToken).ConfigureAwait(false);
        return list.Entries;
    }

    private static (string From, string To, int Ordinal)? ParseId(string fileId)
    {
        string[] parts = fileId.Split(IdSeparator);
        return parts.Length == 3 && IsObjectId(parts[0]) && IsObjectId(parts[1])
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int ordinal)
            ? (parts[0], parts[1], ordinal)
            : null;
    }

    /// <summary>40 or 64 lower-case hex characters: nothing else is ever handed to git as a commit.</summary>
    private static bool IsObjectId(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigitLower);

    private static string? ModeOf(string mode) => mode == AbsentMode ? null : mode;

    private DiffLine Drawn(PatchLine line)
    {
        DiffLineKind kind = line.Marker switch
        {
            PatchMarkers.Added => DiffLineKind.Added,
            PatchMarkers.Removed => DiffLineKind.Removed,
            PatchMarkers.Hunk => DiffLineKind.Hunk,
            PatchMarkers.Note => DiffLineKind.Note,
            _ => DiffLineKind.Context,
        };
        (string text, _, IReadOnlyList<HiddenCharacter> hidden) = DiffText.Line(line.Text, options.MostLineCharacters);
        return new DiffLine(kind, text, line.OldNumber, line.NewNumber, hidden.Count == 0 ? null : hidden);
    }

    /// <summary>Section 8.2: the removed lines and the added lines are the same but for a carriage return at their ends.</summary>
    private static bool OnlyLineEndingsDiffer(IReadOnlyList<PatchLine> lines)
    {
        List<string> removed = [.. lines.Where(line => line.Marker == PatchMarkers.Removed).Select(line => line.Text)];
        List<string> added = [.. lines.Where(line => line.Marker == PatchMarkers.Added).Select(line => line.Text)];
        return removed.Count > 0 && removed.Count == added.Count && !removed.SequenceEqual(added, StringComparer.Ordinal)
            && removed.Select(WithoutCarriageReturn).SequenceEqual(added.Select(WithoutCarriageReturn), StringComparer.Ordinal);

        static string WithoutCarriageReturn(string text) => text.Length > 0 && text[^1] == CarriageReturn ? text[..^1] : text;
    }

    // Section 12: counts, kinds, sizes and milliseconds. Never a path, a file name, a commit id or a line.
    [LoggerMessage(EventId = 1072, Level = LogLevel.Information, Message = "Changes listed: {Scope}, {Files} files, {More} more, state {State}, {Milliseconds} ms")]
    private static partial void ChangesListed(ILogger logger, ChangesScope scope, int files, int more, ChangesEmpty state, long milliseconds);

    [LoggerMessage(EventId = 1073, Level = LogLevel.Information, Message = "File diff read: {Kind}, {Lines} lines, {Omitted} omitted, {OldBytes} bytes before, {NewBytes} after, {Milliseconds} ms")]
    private static partial void FileDiffRead(ILogger logger, FileDiffKind kind, int lines, int omitted, long oldBytes, long newBytes, long milliseconds);
}
