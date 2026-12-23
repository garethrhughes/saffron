using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Files;

/// <summary>A head that can't open a file in another program yet: the page then shows where the file is (feature 0040, AC-10).</summary>
public sealed class UnavailableFileOpener : IFileOpener
{
    public Task<bool> OpenAsync(string path, CancellationToken cancellationToken) => Task.FromResult(false);
}
