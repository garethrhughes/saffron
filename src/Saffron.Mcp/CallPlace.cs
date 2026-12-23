namespace Saffron.Mcp;

/// <summary>
/// One call's place among those a server takes at once. It is another's once the library is done with the call and what came of it is known,
/// whichever is last (feature 0039; security over 8864107b, L-5): a call that waited is asked about for the last time as soon as it has the place.
/// </summary>
internal sealed class CallPlace(SemaphoreSlim places)
{
    private int _holds = 2;

    public Task TakeAsync(CancellationToken cancellationToken) => places.WaitAsync(cancellationToken);

    /// <summary>Only for a call that had its place: one that never did gives none back.</summary>
    public void LibraryIsDone() => LetGo();

    public void OutcomeIsKnown() => LetGo();

    private void LetGo()
    {
        if (Interlocked.Decrement(ref _holds) == 0)
        {
            places.Release();
        }
    }
}
