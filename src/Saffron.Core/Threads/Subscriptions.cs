using System.Threading.Channels;
using Saffron.Contracts.Threads;
using Saffron.Core.Timing;

namespace Saffron.Core.Threads;

/// <summary>One observer of a thread: changes go in from the engine, batches come out at the rate the coalescer allows.</summary>
internal sealed class ThreadSubscription(TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly DeltaCoalescer _coalescer = new(time);
    private TaskCompletionSource? _signal;
    private bool _completed;

    /// <summary>The newest seq given out when this observer subscribed: its snapshot is read from the store up to it. Set under the thread's lock.</summary>
    public long Watermark { get; set; }

    public void Post(ThreadDelta delta) => Post([delta]);

    /// <summary>Changes that belong together: a batch holds all of them or none.</summary>
    public void Post(IReadOnlyList<ThreadDelta> deltas)
    {
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            foreach (ThreadDelta delta in deltas)
            {
                _coalescer.Post(delta);
            }

            _signal?.TrySetResult();
        }
    }

    /// <summary>Nothing more will be posted; what is pending is still delivered.</summary>
    public void Complete()
    {
        lock (_gate)
        {
            _completed = true;
            _signal?.TrySetResult();
        }
    }

    public void MarkSent()
    {
        lock (_gate)
        {
            _coalescer.MarkSent();
        }
    }

    /// <summary>The next batch, or null when the subscription has completed and nothing is pending.</summary>
    public async ValueTask<ThreadDeltaBatch?> NextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task? signal = null;
            long readyAt;
            lock (_gate)
            {
                if (_coalescer.TryTake(out ThreadDeltaBatch? batch, out readyAt))
                {
                    return batch;
                }

                if (!_coalescer.HasPending)
                {
                    if (_completed)
                    {
                        return null;
                    }

                    _signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    signal = _signal.Task;
                }
            }

            if (signal is not null)
            {
                await signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Deadline.WaitAsync(time, readyAt, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>Fans a value out to every current observer. Each observer has its own unbounded queue, so a slow one holds nobody up.</summary>
internal sealed class Broadcaster<T>
{
    private readonly Lock _gate = new();
    private readonly List<Channel<T>> _channels = [];

    /// <summary>
    /// Adds an observer. The caller holds whatever lock guards the state it publishes, so the snapshot it takes
    /// and the values that follow line up.
    /// </summary>
    public Channel<T> Add()
    {
        Channel<T> channel = Channel.CreateUnbounded<T>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            _channels.Add(channel);
        }

        return channel;
    }

    public void Remove(Channel<T> channel)
    {
        lock (_gate)
        {
            _channels.Remove(channel);
        }

        channel.Writer.TryComplete();
    }

    public void Publish(T value)
    {
        lock (_gate)
        {
            foreach (Channel<T> channel in _channels)
            {
                channel.Writer.TryWrite(value);
            }
        }
    }

    public void CompleteAll()
    {
        lock (_gate)
        {
            foreach (Channel<T> channel in _channels)
            {
                channel.Writer.TryComplete();
            }

            _channels.Clear();
        }
    }
}
