namespace Saffron.Mcp;

/// <summary>Asks something of a server for at most so long.</summary>
internal static class TimeLimit
{
    /// <summary>
    /// What <paramref name="ask"/> gives, or a <see cref="TimeoutException"/> once <paramref name="limit"/> has passed. Its token is
    /// cancelled then, and when the caller's is; the wait ends at once, whatever <paramref name="ask"/> makes of it.
    /// </summary>
    public static async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> ask, TimeSpan limit, TimeProvider time, CancellationToken cancellationToken)
    {
        CancellationTokenSource late = new(limit, time);
        CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(late.Token, cancellationToken);
        Task<T> asked = ask(either.Token);
        try
        {
            return await asked.WaitAsync(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (late.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
        finally
        {
            // Once the wait is over, never before it, and once what was asked is done with the token, which may be later.
            _ = asked.ContinueWith(
                done =>
                {
                    _ = done.Exception;
                    either.Dispose();
                    late.Dispose();
                },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
