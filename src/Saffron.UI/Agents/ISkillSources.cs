using Saffron.Contracts.Threads;

namespace Saffron.UI.Agents;

/// <summary>
/// The skills manager's flows that the Workspace runs (feature 0012): the import from a package or a Git address, Import
/// again, and the file chooser for Export. Each import flow is the same preview, dialog and import as From a folder.
/// </summary>
public interface ISkillSources
{
    /// <summary>True when something was imported.</summary>
    Task<bool> ImportFromFileAsync(ThreadSource into);

    /// <summary>
    /// True when something was imported. <paramref name="previewed"/> is called once the address was fetched and its preview
    /// is about to open (the Git item's boxes close then, DQ-116); <paramref name="cancellationToken"/> stops the fetch, and
    /// a fetch stopped so ends the flow with nothing said.
    /// </summary>
    Task<bool> ImportFromGitAsync(ThreadSource into, string address, string? folder, Action previewed, CancellationToken cancellationToken);

    /// <summary>True when something was imported.</summary>
    Task<bool> ImportAgainAsync(ThreadSource place, DefinitionRef skill);

    /// <summary>The file Export writes, or null when the chooser was cancelled.</summary>
    Task<string?> PickExportFileAsync(string suggestedName);
}
