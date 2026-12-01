using Saffron.Contracts.Workspace;

namespace Saffron.Platform.Files;

/// <summary>
/// The folder chooser on a head that has none yet (feature 0004, section 2.2): Windows and Mac Catalyst until slice 9.
/// Every pick is a Cancel, so Open folder does nothing there.
/// </summary>
public sealed class UnavailableFolderPicker : IFolderPicker
{
    public Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(null);
    }
}
