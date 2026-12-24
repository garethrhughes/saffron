namespace Saffron.Contracts.Windowing;

/// <summary>
/// Opens a settings file of the user's own in the program the desktop opens it with (feature 0040, AC-10). The path is one the engine gave, such as
/// <see cref="Connections.ConnectionGroup.Path"/>: never one from a text on the page, a file or a server.
/// </summary>
public interface IFileOpener
{
    /// <summary>False when it could not be opened, or isn't a plain file; the page then shows where the file is. Never throws for that.</summary>
    Task<bool> OpenAsync(string path, CancellationToken cancellationToken);
}
