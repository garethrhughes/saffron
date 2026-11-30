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
    private readonly List<(Func<ThreadView, bool> Condition, TaskCompletionSource Met)> _waiters = [];
    private readonly Task _pump;

    public ThreadView(IThreadService threads, ThreadId thread, int newestItems = 200)
    {
        ArgumentNullException.ThrowIfNull(threads);
        _pump = Task.Run(() => PumpAsync(threads.ObserveAsync(thread, newestItems, _stop.Token)));
    }

    public ThreadHeader? Header { get; private set; }

    public ComposerState? Composer { get; private set; }

    public bool HasOlder { get; private set; }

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
    public Task WaitForAsync(Func<ThreadView, bool> condition, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        TaskCompletionSource met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (condition(this))
            {
                return Task.CompletedTask;
            }

            _waiters.Add((condition, met));
        }

        return met.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(20));
    }

    public Task WaitForStateAsync(ThreadState state) => WaitForAsync(view => view.Header?.State == state);

    /// <summary>Waits until the thread holds <paramref name="userMessages"/> messages from the user and is in <paramref name="state"/>: the end of that turn, not of an earlier one.</summary>
    public Task WaitForTurnAsync(int userMessages, ThreadState state) =>
        WaitForAsync(view => view.Header?.State == state && view._items.OfType<UserMessageItem>().Count() == userMessages);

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
        }
    }

    private void Apply(ThreadDelta delta)
    {
        switch (delta)
        {
            case ThreadReset reset:
                Header = reset.Snapshot.Header;
                Composer = reset.Snapshot.Composer;
                HasOlder = reset.Snapshot.HasOlder;
                _items.Clear();
                _items.AddRange(reset.Snapshot.Items);
                _tails.Clear();
                foreach (AgentMessageItem streaming in _items.OfType<AgentMessageItem>().Where(item => item.IsStreaming))
                {
                    for (int index = 0; index < streaming.Blocks.Count; index++)
                    {
                        if (!streaming.Blocks[index].IsClosed)
                        {
                            _tails[(streaming.Seq, index)] = streaming.Blocks[index].Spans[0].Text;
                        }
                    }
                }

                break;
            case HeaderChanged header:
                Header = header.Header;
                break;
            case ComposerChanged composer:
                Composer = composer.Composer;
                break;
            case ItemsAppended appended:
                _items.AddRange(appended.Items);
                break;
            case ItemReplaced replaced:
                _items[_items.FindIndex(item => item.Seq == replaced.Item.Seq)] = replaced.Item;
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
            case ThreadRemoved:
                Removed = true;
                break;
            default:
                break;
        }
    }

    private void Change(long seq, Func<AgentMessageItem, AgentMessageItem> change)
    {
        int index = _items.FindIndex(item => item.Seq == seq);
        _items[index] = change((AgentMessageItem)_items[index]);
    }
}
