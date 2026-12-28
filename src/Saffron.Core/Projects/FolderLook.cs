using Saffron.Contracts.Workspace;

namespace Saffron.Core.Projects;

/// <summary>
/// Looks in a project's folder, for <see cref="IProjectSettings.FolderLimit"/> at most (feature 0047, infosec N-1): on a network folder that is gone a read may never end,
/// and may not heed a cancellation either, so it is left behind, told to stop. Nothing that others wait for may be held around it, and nothing is written in it.
/// </summary>
internal static class FolderLook
{
    /// <param name="late">The answer when the folder gave none in time.</param>
    public static async Task<T> AtMostAsync<T>(Func<CancellationToken, Task<T>> look, T late, TimeProvider time, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(IProjectSettings.FolderLimit, time);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            CancellationToken stopped = stop.Token;
            return await Task.Run(() => look(stopped), stopped).WaitAsync(stopped).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return late;
        }
    }
}
