namespace Saffron.Mcp;

/// <summary>Tasks whose end is waited for no longer, or not at all.</summary>
internal static class LooseEnds
{
    /// <summary>Waits for what a kill or a closed input should bring about, but not for ever: something out of reach may still hold the server's streams.</summary>
    public static async Task WithinAsync(Task task, TimeSpan limit, TimeProvider time)
    {
        try
        {
            await task.WaitAsync(limit, time).ConfigureAwait(false);
        }
        catch (Exception)
        {
            Forget(task);
        }
    }

    /// <summary>Lets go of a task whose failure says nothing new, so it is not reported as one nobody saw.</summary>
    public static void Forget(Task task) =>
        _ = task.ContinueWith(static done => _ = done.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
