using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// One value stream with any number of readers. A reader's first value is taken under the same lock that
/// adds it to the readers, so no published value falls between the snapshot and the subscription.
/// </summary>
internal sealed class Feed<T>(Lock gate)
    where T : class
{
    // The owner's lock (it is re-entrant), so a reader's first value is consistent with what the owner publishes.
    private readonly Lock _gate = gate;
    private readonly List<Channel<T>> _readers = [];
    private bool _completed;

    public void Publish(T value)
    {
        lock (_gate)
        {
            foreach (Channel<T> reader in _readers)
            {
                reader.Writer.TryWrite(value);
            }
        }
    }

    /// <summary>Ends every reader's stream, now and for any reader that arrives later.</summary>
    public void Complete()
    {
        lock (_gate)
        {
            _completed = true;
            foreach (Channel<T> reader in _readers)
            {
                reader.Writer.TryComplete();
            }
        }
    }

    public async IAsyncEnumerable<T> ReadAsync(Func<T?> first, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Channel<T> channel = Channel.CreateUnbounded<T>(new UnboundedChannelOptions { SingleReader = true });
        T? initial;
        lock (_gate)
        {
            initial = first();
            if (_completed)
            {
                channel.Writer.TryComplete();
            }
            else
            {
                _readers.Add(channel);
            }
        }

        try
        {
            if (initial is not null)
            {
                yield return initial;
            }

            await foreach (T value in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return value;
            }
        }
        finally
        {
            lock (_gate)
            {
                _readers.Remove(channel);
            }
        }
    }
}
