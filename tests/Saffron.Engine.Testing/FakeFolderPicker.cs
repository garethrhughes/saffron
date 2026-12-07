using Saffron.Contracts.Workspace;

namespace Saffron.Engine.Testing;

/// <summary>The folder and file choosers with the user's answers set in advance (feature 0004, section 8.3; feature 0012). Null is Cancel.</summary>
public sealed class FakeFolderPicker : IFolderPicker, IFileChooser
{
    private int _opened;

    /// <summary>What the next folder pick answers: a full path, or null for Cancel.</summary>
    public string? Answer { get; set; }

    /// <summary>What the next file pick answers.</summary>
    public string? FileAnswer { get; set; }

    /// <summary>What the next save pick answers.</summary>
    public string? SaveAnswer { get; set; }

    public int Opened => Volatile.Read(ref _opened);

    public Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _opened);
        return Task.FromResult(Answer);
    }

    public Task<string?> PickFileAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _opened);
        return Task.FromResult(FileAnswer);
    }

    public Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _opened);
        return Task.FromResult(SaveAnswer);
    }
}
