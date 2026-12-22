using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// A thread's strip and Stages view (feature 0018), as a test or a fixture sets them: a thread with nothing set runs no
/// workflow. Each value published replaces what a reader shows, as the engine's does.
/// </summary>
public sealed class FakeThreadStages : IThreadStages
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ThreadId, StagesView> _views = [];
    private readonly Dictionary<ThreadId, Feed<StagesView>> _viewFeeds = [];
    private readonly Dictionary<(ThreadId Thread, string Key), StageDetail?> _details = [];
    private readonly Dictionary<(ThreadId Thread, string Key), Feed<DetailValue>> _detailFeeds = [];
    // Open readers of a row's detail, and of the thread's view under a null key.
    private readonly Dictionary<(ThreadId Thread, string? Key), int> _readers = [];
    private readonly List<(ThreadId Thread, string? Key, int Count, TaskCompletionSource Done)> _readerWaits = [];

    /// <summary>Sets the thread's view, and sends it to whoever follows the thread.</summary>
    public void Publish(ThreadId thread, StagesView view)
    {
        lock (_gate)
        {
            _views[thread] = view;
            ViewFeed(thread).Publish(view);
        }
    }

    /// <summary>Sets what row <paramref name="key"/> shows opened, and sends it to whoever has it open.</summary>
    public void PublishDetail(ThreadId thread, string key, StageDetail? detail)
    {
        lock (_gate)
        {
            _details[(thread, key)] = detail;
            DetailFeed(thread, key).Publish(new DetailValue(detail));
        }
    }

    /// <summary>How many readers have row <paramref name="key"/> open now.</summary>
    public int DetailReaders(ThreadId thread, string key)
    {
        lock (_gate)
        {
            return ReadersLocked(thread, key);
        }
    }

    /// <summary>Completes when exactly <paramref name="count"/> readers have row <paramref name="key"/> open; fails after ten seconds.</summary>
    public Task DetailReadersBecome(ThreadId thread, string key, int count) => ReadersBecome(thread, key, count);

    /// <summary>Completes when exactly <paramref name="count"/> readers follow the thread's view; fails after ten seconds.</summary>
    public Task StagesReadersBecome(ThreadId thread, int count) => ReadersBecome(thread, null, count);

    /// <summary>When set, each reader waits for it before its first view, so a test says when that view arrives.</summary>
    public TaskCompletionSource? HoldFirstView { get; set; }

    public async IAsyncEnumerable<StagesView> ObserveStagesAsync(
        ThreadId thread, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Feed<StagesView> feed;
        lock (_gate)
        {
            feed = ViewFeed(thread);
            SetReaders(thread, null, ReadersLocked(thread, null) + 1);
        }

        try
        {
            if (HoldFirstView is { } hold)
            {
                await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            await foreach (StagesView view in feed.ReadAsync(
                () => _views.TryGetValue(thread, out StagesView? current) ? current : StagesView.None, cancellationToken).ConfigureAwait(false))
            {
                yield return view;
            }
        }
        finally
        {
            lock (_gate)
            {
                SetReaders(thread, null, ReadersLocked(thread, null) - 1);
            }
        }
    }

    public Task<StageDetail?> ReadStageDetailAsync(ThreadId thread, string key, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_details.TryGetValue((thread, key), out StageDetail? detail) ? detail : null);
        }
    }

    public async IAsyncEnumerable<StageDetail?> ObserveStageDetailAsync(
        ThreadId thread, string key, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Feed<DetailValue> feed;
        lock (_gate)
        {
            feed = DetailFeed(thread, key);
            SetReaders(thread, key, ReadersLocked(thread, key) + 1);
        }

        try
        {
            await foreach (DetailValue value in feed.ReadAsync(
                () => new DetailValue(_details.TryGetValue((thread, key), out StageDetail? detail) ? detail : null), cancellationToken).ConfigureAwait(false))
            {
                yield return value.Detail;
            }
        }
        finally
        {
            lock (_gate)
            {
                SetReaders(thread, key, ReadersLocked(thread, key) - 1);
            }
        }
    }

    private Task ReadersBecome(ThreadId thread, string? key, int count)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (ReadersLocked(thread, key) == count)
            {
                return Task.CompletedTask;
            }

            _readerWaits.Add((thread, key, count, done));
        }

        return done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private void SetReaders(ThreadId thread, string? key, int count)
    {
        _readers[(thread, key)] = count;
        foreach ((ThreadId Thread, string? Key, int Count, TaskCompletionSource Done) wait in _readerWaits.ToArray())
        {
            if (wait.Thread == thread && wait.Key == key && wait.Count == count)
            {
                wait.Done.TrySetResult();
                _readerWaits.Remove(wait);
            }
        }
    }

    private int ReadersLocked(ThreadId thread, string? key) => _readers.TryGetValue((thread, key), out int count) ? count : 0;

    private Feed<StagesView> ViewFeed(ThreadId thread)
    {
        if (!_viewFeeds.TryGetValue(thread, out Feed<StagesView>? feed))
        {
            feed = new Feed<StagesView>(_gate);
            _viewFeeds[thread] = feed;
        }

        return feed;
    }

    private Feed<DetailValue> DetailFeed(ThreadId thread, string key)
    {
        if (!_detailFeeds.TryGetValue((thread, key), out Feed<DetailValue>? feed))
        {
            feed = new Feed<DetailValue>(_gate);
            _detailFeeds[(thread, key)] = feed;
        }

        return feed;
    }

    // A feed carries classes only, and a row that is not there is null.
    private sealed record DetailValue(StageDetail? Detail);
}
