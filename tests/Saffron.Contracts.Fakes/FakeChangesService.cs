using System.Runtime.CompilerServices;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

public sealed record ObserveChangesCall(ThreadId Thread, ChangesScope Scope);

public sealed record OpenFileCall(ThreadId Thread, ChangesScope Scope, string FileId);

/// <summary>
/// The Changes service in memory (feature 0005, section 9.3): the list a test or fixture sets for a thread and scope,
/// the diff it sets for a file id, and every call. A file's lines are sent as the engine sends them (section 8.4): the
/// header, then at most <see cref="FirstBatchLines"/> lines, then at most <see cref="BatchLines"/> a batch, then the
/// counts; nothing is paced.
/// </summary>
public sealed class FakeChangesService : IChangesService
{
    public const int FirstBatchLines = 500;
    public const int BatchLines = 2000;

    private static readonly ChangesNotes NoNotes = new(RecordedFrom: null, OutsideChanges: false, Gap: false, SkippedLarge: 0, SkippedNested: 0, SkippedOther: 0);

    private readonly Lock _gate = new();
    private readonly Dictionary<(ThreadId Thread, ChangesScope Scope), ChangesSnapshot> _lists = [];
    private readonly Dictionary<(ThreadId Thread, ChangesScope Scope), Feed<ChangesBatch>> _feeds = [];
    private readonly Dictionary<string, FileDiff> _files = new(StringComparer.Ordinal);
    private readonly List<ObserveChangesCall> _observed = [];
    private readonly List<OpenFileCall> _opened = [];
    private readonly HashSet<ThreadId> _removed = [];

    /// <summary>Why a thread nobody set a list for has none.</summary>
    public ChangesEmpty EmptyByDefault { get; set; } = ChangesEmpty.NothingRecorded;

    /// <summary>When set, the next opened file waits for it before its header is sent; then it is cleared.</summary>
    public Task? OpenWaitsFor { get; set; }

    /// <summary>Every subscription to a list, in order.</summary>
    public IReadOnlyList<ObserveChangesCall> Observed => Locked(() => (IReadOnlyList<ObserveChangesCall>)[.. _observed]);

    /// <summary>Called with each file opened, once it is recorded and has taken <see cref="OpenWaitsFor"/>: the definite moment a test waits on (feature 0014).</summary>
    public Action<OpenFileCall>? OnOpen { get; set; }

    /// <summary>Every file opened, in order.</summary>
    public IReadOnlyList<OpenFileCall> Opened => Locked(() => (IReadOnlyList<OpenFileCall>)[.. _opened]);

    /// <summary>A list with no file, for the reason given.</summary>
    public static ChangesSnapshot Empty(ChangesScope scope, ChangesEmpty why, RecordingState recording = RecordingState.Idle, bool threadIsWorking = false) =>
        new(scope, why, [], MoreFiles: 0, NoNotes, recording, threadIsWorking, SharedFolder: false);

    /// <summary>A list of <paramref name="files"/> with no note.</summary>
    public static ChangesSnapshot Listing(ChangesScope scope, params ChangedFile[] files) =>
        new(scope, ChangesEmpty.None, files, MoreFiles: 0, NoNotes, RecordingState.Idle, ThreadIsWorking: false, SharedFolder: false);

    /// <summary>What <paramref name="thread"/> lists in the snapshot's scope from now on; its observers get a <see cref="ChangesReset"/>.</summary>
    public void Set(ThreadId thread, ChangesSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
        {
            _lists[(thread, snapshot.Scope)] = snapshot;
            if (_feeds.TryGetValue((thread, snapshot.Scope), out Feed<ChangesBatch>? feed))
            {
                feed.Publish(new ChangesBatch([new ChangesReset(snapshot)]));
            }
        }
    }

    /// <summary>A snapshot started, finished or failed, or a turn started or ended: both scopes' observers get a <see cref="RecordingChanged"/>.</summary>
    public void SetRecording(ThreadId thread, RecordingState recording, bool threadIsWorking)
    {
        lock (_gate)
        {
            foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
            {
                _lists[(thread, scope)] = ListOf(thread, scope) with { Recording = recording, ThreadIsWorking = threadIsWorking };
                if (_feeds.TryGetValue((thread, scope), out Feed<ChangesBatch>? feed))
                {
                    feed.Publish(new ChangesBatch([new RecordingChanged(recording, threadIsWorking)]));
                }
            }
        }
    }

    /// <summary>What opening <see cref="FileDiffHeader.FileId"/> sends. <paramref name="completed"/> null: every line is shown and none omitted.</summary>
    public void SetFile(FileDiffHeader header, IReadOnlyList<DiffLine> lines, FileDiffCompleted? completed = null)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(lines);
        lock (_gate)
        {
            // As the engine counts them.
            FileDiffHeader counted = header.Kind == FileDiffKind.Text
                ? header with { Lines = lines.Count(static line => line.Kind != DiffLineKind.Hunk) + (completed?.OmittedLines ?? 0), LinesAtLeast = completed?.OmittedAtLeast == true } : header;
            _files[header.FileId] = new FileDiff(counted, lines, completed ?? new FileDiffCompleted(lines.Count, OmittedLines: 0, OmittedAtLeast: false, LineEndingsOnly: false));
        }
    }

    /// <summary>The thread was deleted: its list streams end, now and for any later observer.</summary>
    public void Remove(ThreadId thread)
    {
        lock (_gate)
        {
            _removed.Add(thread);
            foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
            {
                FeedOf(thread, scope).Complete();
            }
        }
    }

    public IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _observed.Add(new ObserveChangesCall(thread, scope));
            return FeedOf(thread, scope).ReadAsync(() => _removed.Contains(thread) ? null : new ChangesBatch([new ChangesReset(ListOf(thread, scope))]), cancellationToken);
        }
    }

    public async IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        FileDiff? file;
        Task? held;
        OpenFileCall call = new(thread, scope, fileId);
        lock (_gate)
        {
            _opened.Add(call);
            _files.TryGetValue(fileId, out file);
            held = OpenWaitsFor;
            OpenWaitsFor = null;
        }

        OnOpen?.Invoke(call);

        if (held is not null)
        {
            await held.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (file is null)
        {
            // An id no list names any more: what a snapshot that can no longer be read looks like.
            yield return new FileDiffBatch([new FileDiffOpened(new FileDiffHeader(fileId, string.Empty, ChangeKind.Modified, FileDiffKind.Unreadable, null, null, IsLink: false, null, null))]);
            yield return new FileDiffBatch([new FileDiffCompleted(ShownLines: 0, OmittedLines: 0, OmittedAtLeast: false, LineEndingsOnly: false)]);
            yield break;
        }

        yield return new FileDiffBatch([new FileDiffOpened(file.Header)]);
        for (int sent = 0; sent < file.Lines.Count;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(sent == 0 ? FirstBatchLines : BatchLines, file.Lines.Count - sent);
            yield return new FileDiffBatch([new DiffLinesAppended([.. file.Lines.Skip(sent).Take(count)])]);
            sent += count;
        }

        yield return new FileDiffBatch([file.Completed]);
    }

    private ChangesSnapshot ListOf(ThreadId thread, ChangesScope scope) =>
        _lists.TryGetValue((thread, scope), out ChangesSnapshot? set) ? set : Empty(scope, EmptyByDefault);

    private Feed<ChangesBatch> FeedOf(ThreadId thread, ChangesScope scope)
    {
        if (!_feeds.TryGetValue((thread, scope), out Feed<ChangesBatch>? feed))
        {
            feed = new Feed<ChangesBatch>(_gate);
            _feeds[(thread, scope)] = feed;
        }

        return feed;
    }

    private T Locked<T>(Func<T> read)
    {
        lock (_gate)
        {
            return read();
        }
    }

    private sealed record FileDiff(FileDiffHeader Header, IReadOnlyList<DiffLine> Lines, FileDiffCompleted Completed);
}
