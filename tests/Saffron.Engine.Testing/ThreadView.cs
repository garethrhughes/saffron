using Saffron.Contracts.Threads;

namespace Saffron.Engine.Testing;

/// <summary>
/// What a view model would hold for one thread, built by applying every batch of a subscription in order. A
/// test waits on it for a condition, so it never sleeps and never polls the engine.
/// </summary>
public sealed class ThreadView : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<ThreadItem> _items = [];
    private readonly List<ThreadDeltaBatch> _batches = [];
    private readonly Dictionary<(long Seq, int Block), string> _tails = [];
    private readonly Dictionary<long, string> _live = [];
    private readonly Dictionary<long, string?> _liveTails = [];
    private readonly Dictionary<long, ToolOutputChanged> _liveOutputs = [];
    private readonly List<(Func<ThreadView, bool> Condition, Func<ThreadView, string?>? Refuted, TaskCompletionSource Met)> _waiters = [];
    private readonly Task _pump;

    private readonly Func<Task>? _settle;

    /// <summary>Whether this view has been shown the thread working, waiting for the user or queued.</summary>
    private bool _seenAtWork;

    /// <summary>
    /// Whether the thread's latest rest (Done, Failed or Stopped) came after this view saw it at work; cleared when the view
    /// sees it at work again, so a rest before a Retry refutes nothing after it (review M9).
    /// </summary>
    private bool _restedAfterWork;

    /// <param name="settle">
    /// Awaited after a waited-for condition is met, before the wait returns. The engine tells its observers of a
    /// change when the write for it is queued, a moment before it is committed; a test that reads the database
    /// next passes the store's flush here, so what it reads is what the view has just shown.
    /// </param>
    public ThreadView(IThreadService threads, ThreadId thread, int newestItems = 200, Func<Task>? settle = null)
    {
        ArgumentNullException.ThrowIfNull(threads);
        _settle = settle;
        _pump = Task.Run(() => PumpAsync(threads.ObserveAsync(thread, newestItems, _stop.Token)));
    }

    public ThreadHeader? Header { get; private set; }

    public ComposerState? Composer { get; private set; }

    /// <summary>The thread's pull request as the panel would draw it (feature 0036): from the snapshot, then each PullRequestChanged.</summary>
    public Saffron.Contracts.Commits.PullRequestView? PullRequest { get; private set; }

    /// <summary>The failure card as the view would draw it: from the snapshot, then each FailureChanged.</summary>
    public FailureCard? Failure { get; private set; }

    public bool HasOlder { get; private set; }

    /// <summary>The approval card while a call waits for the user (feature 0003, section 6.2).</summary>
    public ApprovalCard? Approval { get; private set; }

    /// <summary>The rounds card shown, if any (feature 0016, section 4).</summary>
    public RoundsCard? Rounds { get; private set; }

    /// <summary>The sign-off card shown, if any (feature 0016, section 5).</summary>
    public GateCard? Gate { get; private set; }

    public bool Removed { get; private set; }

    public bool Completed { get; private set; }

    public IReadOnlyList<ThreadItem> Items
    {
        get
        {
            lock (_gate)
            {
                return [.. _items];
            }
        }
    }

    public IReadOnlyList<ThreadDeltaBatch> Batches
    {
        get
        {
            lock (_gate)
            {
                return [.. _batches];
            }
        }
    }

    /// <summary>The text of a message as shown: each block's spans, or its tail text while it streams, joined by blank lines.</summary>
    public string TextOf(long seq)
    {
        lock (_gate)
        {
            AgentMessageItem message = _items.OfType<AgentMessageItem>().Single(item => item.Seq == seq);
            return string.Join("\n\n", message.Blocks.Select((block, index) => block.IsClosed ? string.Concat(block.Spans.Select(span => span.Text)) : _tails.GetValueOrDefault((seq, index), string.Empty)));
        }
    }

    /// <summary>Completes when the view satisfies <paramref name="condition"/>; fails the test after <paramref name="timeout"/>.</summary>
    /// <param name="refuted">
    /// Says why the condition can no longer come true, or null while it still can. A wait that is refuted fails at once
    /// with that sentence, where it would otherwise run to its limit (review R3 of slice 2d).
    /// </param>
    /// <param name="step">
    /// Gives the end of the next step of a long wait, such as the start of the next program of a check of many projects: a definite signal each (ADR 0056). The limit is then how long the
    /// thread may go without one, whatever the whole takes on a busy machine; a thread that is stuck still fails the wait after the usual limit.
    /// </param>
    public async Task WaitForAsync(Func<ThreadView, bool> condition, TimeSpan? timeout = null, Func<ThreadView, string?>? refuted = null, Func<Task>? step = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        TaskCompletionSource met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool already;
        lock (_gate)
        {
            already = condition(this);
            if (!already && refuted?.Invoke(this) is string why)
            {
                // Feature 0026, AC-1: a wait that can no longer succeed when it begins fails at once too.
                throw new InvalidOperationException(why);
            }

            if (!already)
            {
                _waiters.Add((condition, refuted, met));
            }
        }

        if (!already)
        {
            TimeSpan limit = timeout ?? Patience.Limit;
            try
            {
                if (step is not null)
                {
                    while (await Task.WhenAny(met.Task, step()).WaitAsync(limit).ConfigureAwait(false) != met.Task)
                    {
                    }
                }

                await met.Task.WaitAsync(limit).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw Patience.RanOut("a condition on a thread's view, which showed " + Shown(), limit);
            }
        }

        if (_settle is not null)
        {
            await _settle().ConfigureAwait(false);
        }
    }

    /// <summary>The live output a running call's row was last given (feature 0022, AC-1); null when none was.</summary>
    /// <summary>The last two lines the engine worked out with a running call's live output (review of c90393f, m4).</summary>
    public string? LiveTailOf(long seq)
    {
        lock (_gate)
        {
            return _liveTails.GetValueOrDefault(seq);
        }
    }

    /// <summary>All that a running call's row was last given of its output (feature 0044).</summary>
    public ToolOutputChanged? LiveLinesOf(long seq)
    {
        lock (_gate)
        {
            return _liveOutputs.GetValueOrDefault(seq);
        }
    }

    public string? LiveOutputOf(long seq)
    {
        lock (_gate)
        {
            return _live.GetValueOrDefault(seq);
        }
    }

    /// <summary>The tool rows as shown now, in order.</summary>
    public IReadOnlyList<ToolCallItem> ToolCalls
    {
        get
        {
            lock (_gate)
            {
                return [.. _items.OfType<ToolCallItem>()];
            }
        }
    }

    /// <summary>
    /// Waits for something the thread shows while it is at work or waiting for the user, such as a card (feature 0026,
    /// AC-1). Once this view has seen the thread at work and then seen it come to rest as Done, Failed or Stopped, the
    /// wait fails at once, saying so, where it would otherwise run to its limit.
    /// </summary>
    public Task WaitWhileAtWorkAsync(Func<ThreadView, bool> condition, Func<Task>? step = null) => WaitForAsync(condition, refuted: CameToRest(), step: step);

    public Task WaitForStateAsync(ThreadState state, Func<Task>? step = null) =>
        WaitForAsync(view => view.Header?.State == state, refuted: EndedOtherwise(state, userMessages: null), step: step);

    /// <summary>Waits until the thread holds <paramref name="userMessages"/> messages from the user and is in <paramref name="state"/>: the end of that turn, not of an earlier one.</summary>
    public Task WaitForTurnAsync(int userMessages, ThreadState state) =>
        WaitForAsync(view => view.Header?.State == state && view.UserMessages == userMessages, refuted: EndedOtherwise(state, userMessages));

    private int UserMessages => _items.OfType<UserMessageItem>().Count();

    /// <summary>
    /// A turn that has ended does not end again. Once this view has seen the thread at work since the wait began (of the
    /// turn waited for, when one is named) and then seen it come to rest in another state than the one waited for, the
    /// wait cannot succeed and says so. A state the thread was resting in before it was seen at work refutes nothing: a
    /// test may wait for Done on a failed thread it has just told to retry, or before the view has heard anything.
    /// </summary>
    private static Func<ThreadView, string?> EndedOtherwise(ThreadState awaited, int? userMessages)
    {
        bool seenAtWork = false;
        return view =>
        {
            if (view.Header is not { State: ThreadState now } || (userMessages is int turn && view.UserMessages != turn))
            {
                return null;
            }

            if (now is ThreadState.Working or ThreadState.NeedsYou or ThreadState.Queued)
            {
                seenAtWork = true;
                return null;
            }

            return seenAtWork && now != awaited && now is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped
                ? $"Waiting for {awaited}: the thread came to rest as {now} instead."
                : null;
        };
    }

    /// <summary>
    /// What the view showed when a wait ran out (feature 0026, AC-1): the thread's state and reason, and which cards were
    /// up, so the next one to run out says where the thread stood. States and counts only, never a command or its output.
    /// </summary>
    private string Shown()
    {
        lock (_gate)
        {
            string state = Header is ThreadHeader header ? $"{header.State} ({header.Reason})" : "no header";
            return $"{state}, {(Approval is null ? "no approval card" : "an approval card")}, {(Gate is null ? "no sign-off card" : "a sign-off card")}, {_items.Count} items after {_batches.Count} batches";
        }
    }

    /// <summary>Refutes a wait once this view has seen the thread at work and then at rest as Done, Failed or Stopped.</summary>
    private static Func<ThreadView, string?> CameToRest() => view =>
        view._restedAfterWork ? $"The thread came to rest as {view.Header!.State} instead." : null;

    /// <summary>Notes the state the view was shown. Under the view's lock.</summary>
    private void Saw(ThreadState state)
    {
        if (state is ThreadState.Working or ThreadState.NeedsYou or ThreadState.Queued)
        {
            _seenAtWork = true;
            _restedAfterWork = false;
        }
        else if (state is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped)
        {
            _restedAfterWork = _seenAtWork;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _pump.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The subscription was cancelled by this dispose.
        }

        _stop.Dispose();
    }

    private async Task PumpAsync(IAsyncEnumerable<ThreadDeltaBatch> batches)
    {
        await foreach (ThreadDeltaBatch batch in batches.ConfigureAwait(false))
        {
            lock (_gate)
            {
                _batches.Add(batch);
                foreach (ThreadDelta delta in batch.Deltas)
                {
                    Apply(delta);
                }

                Notify();
            }
        }

        lock (_gate)
        {
            Completed = true;
            Notify();
        }
    }

    private void Notify()
    {
        for (int index = _waiters.Count - 1; index >= 0; index--)
        {
            if (_waiters[index].Condition(this))
            {
                _waiters[index].Met.TrySetResult();
                _waiters.RemoveAt(index);
            }
            else if (_waiters[index].Refuted?.Invoke(this) is string why)
            {
                _waiters[index].Met.TrySetException(new InvalidOperationException(why));
                _waiters.RemoveAt(index);
            }
        }
    }

    private void Apply(ThreadDelta delta)
    {
        switch (delta)
        {
            case ThreadReset reset:
                Header = reset.Snapshot.Header;
                Saw(Header.State);
                Composer = reset.Snapshot.Composer;
                Failure = reset.Snapshot.Failure;
                Approval = reset.Snapshot.Approval;
                Rounds = reset.Snapshot.Rounds;
                Gate = reset.Snapshot.Gate;
                PullRequest = reset.Snapshot.PullRequest;
                HasOlder = reset.Snapshot.HasOlder;
                _items.Clear();
                _items.AddRange(reset.Snapshot.Items);
                _tails.Clear();
                foreach (AgentMessageItem streaming in _items.OfType<AgentMessageItem>().Where(item => item.IsStreaming))
                {
                    ReadTails(streaming);
                }

                break;
            case HeaderChanged header:
                Header = header.Header;
                Saw(Header.State);
                break;
            case RoundsCardChanged rounds:
                Rounds = rounds.Card;
                break;
            case GateCardChanged gate:
                Gate = gate.Card;
                break;
            case ComposerChanged composer:
                Composer = composer.Composer;
                break;
            case PullRequestChanged pullRequest:
                PullRequest = pullRequest.PullRequest;
                break;
            case ItemsAppended appended:
                _items.AddRange(appended.Items);
                foreach (AgentMessageItem message in appended.Items.OfType<AgentMessageItem>())
                {
                    ReadTails(message);
                }

                break;
            case ItemReplaced replaced:
                _items[_items.FindIndex(item => item.Seq == replaced.Item.Seq)] = replaced.Item;
                if (replaced.Item is AgentMessageItem whole)
                {
                    ReadTails(whole);
                }

                break;
            case BlockOpened opened:
                Change(opened.Seq, message =>
                {
                    if (opened.BlockIndex != message.Blocks.Count)
                    {
                        throw new InvalidOperationException($"Block {opened.BlockIndex} opened when the message had {message.Blocks.Count} blocks.");
                    }

                    return message with { Blocks = [.. message.Blocks, new TextBlock(opened.Kind, [new TextSpan(string.Empty)], IsClosed: false)] };
                });
                _tails[(opened.Seq, opened.BlockIndex)] = string.Empty;
                break;
            case TailTextAppended text:
                _tails[(text.Seq, text.BlockIndex)] = _tails[(text.Seq, text.BlockIndex)] + text.Text;
                break;
            case BlockClosed closed:
                Change(closed.Seq, message =>
                {
                    if (message.Blocks[closed.BlockIndex].IsClosed)
                    {
                        throw new InvalidOperationException($"Block {closed.BlockIndex} was closed twice.");
                    }

                    List<TextBlock> blocks = [.. message.Blocks];
                    blocks[closed.BlockIndex] = closed.Block;
                    return message with { Blocks = blocks };
                });
                break;
            case MessageClosed done:
                Change(done.Seq, message => message with { IsStreaming = false, WasInterrupted = done.WasInterrupted });
                break;
            case ToolOutputChanged live:
                _live[live.Seq] = live.Text;
                _liveTails[live.Seq] = live.Tail;
                _liveOutputs[live.Seq] = live;
                break;
            case FailureChanged failure:
                Failure = failure.Card;
                break;
            case ApprovalChanged approval:
                Approval = approval.Card;
                break;
            case ThreadRemoved:
                Removed = true;
                break;
            default:
                break;
        }
    }

    private void ReadTails(AgentMessageItem streaming)
    {
        for (int index = 0; index < streaming.Blocks.Count; index++)
        {
            if (!streaming.Blocks[index].IsClosed)
            {
                _tails[(streaming.Seq, index)] = streaming.Blocks[index].Spans[0].Text;
            }
        }
    }

    private void Change(long seq, Func<AgentMessageItem, AgentMessageItem> change)
    {
        int index = _items.FindIndex(item => item.Seq == seq);
        _items[index] = change((AgentMessageItem)_items[index]);
    }
}
