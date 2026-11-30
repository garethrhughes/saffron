namespace Saffron.UI.Infrastructure;

/// <summary>
/// Reads a service's stream off the UI thread and posts each value to it, one post per value, until the
/// subscription is disposed or the stream ends.
/// </summary>
public sealed class Subscription : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private int _disposed;

    private Subscription()
    {
    }

    /// <summary>
    /// Told when a service's stream ends with an exception. The head sets it once, at start-up, to write the
    /// exception's type to the log; UI code has no log of its own. Never given text a user typed.
    /// </summary>
    public static Action<Exception>? Faulted { get; set; }

    /// <summary>Completes when the stream has ended or the subscription was disposed.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    public static Subscription Start<T>(Func<CancellationToken, IAsyncEnumerable<T>> open, IUiDispatcher ui, Action<T> apply, Action? completed = null)
    {
        Subscription subscription = new();
        CancellationToken token = subscription._cancellation.Token;
        subscription.Completion = Task.Run(() => ReadAsync(open, ui, apply, completed, token), CancellationToken.None);
        return subscription;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _cancellation.Cancel();
        _cancellation.Dispose();
    }

    private static async Task ReadAsync<T>(Func<CancellationToken, IAsyncEnumerable<T>> open, IUiDispatcher ui, Action<T> apply, Action? completed, CancellationToken token)
    {
        try
        {
            await foreach (T value in open(token).WithCancellation(token).ConfigureAwait(false))
            {
                ui.Post(() =>
                {
                    // A value that was already queued when the view model let go is dropped, not applied late.
                    if (!token.IsCancellationRequested)
                    {
                        apply(value);
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
#pragma warning disable CA1031 // Whatever a service throws, the window must outlive it: it is reported and the stream ends.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Faulted?.Invoke(exception);
            return;
        }

        if (completed is not null && !token.IsCancellationRequested)
        {
            ui.Post(completed);
        }
    }
}
