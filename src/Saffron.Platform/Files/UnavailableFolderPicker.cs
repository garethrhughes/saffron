using Saffron.Contracts.Workspace;

namespace Saffron.Platform.Files;

/// <summary>
/// The folder and file choosers on a head that has none yet (feature 0004, section 2.2; feature 0012): Windows and Mac
/// Catalyst until slice 9. Every pick is a Cancel, so Open folder, From a file and Export do nothing there.
/// </summary>
public sealed class UnavailableFolderPicker : IFolderPicker, IFileChooser
{
    public Task<string?> PickFolderAsync(CancellationToken cancellationToken) => Cancelled(cancellationToken);

    public Task<string?> PickFileAsync(CancellationToken cancellationToken) => Cancelled(cancellationToken);

    public Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken cancellationToken) => Cancelled(cancellationToken);

    private static Task<string?> Cancelled(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(null);
    }
}
