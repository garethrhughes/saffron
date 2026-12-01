using Saffron.Contracts.Workspace;

namespace Saffron.Engine.Testing;

/// <summary>The folder chooser with the user's answer set in advance (feature 0004, section 8.3). Null is Cancel.</summary>
public sealed class FakeFolderPicker : IFolderPicker
{
    private int _opened;

    /// <summary>What the next pick answers: a full path, or null for Cancel.</summary>
    public string? Answer { get; set; }

    public int Opened => Volatile.Read(ref _opened);

    public Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _opened);
        return Task.FromResult(Answer);
    }
}
