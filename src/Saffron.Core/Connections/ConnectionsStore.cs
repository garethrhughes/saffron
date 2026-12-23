using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Connections;

/// <summary>
/// Reads the user's <c>connections.yml</c> from the channel's folder in the home folder (feature 0039; <see cref="AppIdentity.GlobalFolderName"/>).
/// A project's own file is not read, and nothing is remembered: each read is the file as it is now. A link is never followed. Never logs
/// anything of the file.
/// </summary>
/// <param name="homeDirectory">Null: there is no connection.</param>
/// <param name="openRegular">As <see cref="DefinitionStore"/>'s: opens a regular file without following a link or waiting; null where there is no such opener.</param>
public sealed class ConnectionsStore(IYamlReader yaml, string? homeDirectory, Func<string, string, FileOpening>? openRegular = null)
{
    private readonly string? _folder = homeDirectory is null ? null : Path.Combine(homeDirectory, AppIdentity.GlobalFolderName);

    public async Task<ConnectionsRead> ReadAsync(CancellationToken cancellationToken)
    {
        if (_folder is null)
        {
            return ConnectionsRead.Nothing;
        }

        try
        {
            if (DefinitionStore.IsLink(_folder))
            {
                throw new DefinitionFormatException(null, $"The folder ~/{AppIdentity.GlobalFolderName} is a symlink.");
            }

            byte[] bytes = await DefinitionStore.ReadFileAsync(Path.Combine(_folder, ConnectionsFile.FileName), ConnectionsFile.MaxBytes, cancellationToken, openRegular).ConfigureAwait(false);
            return ConnectionsFile.Parse(yaml, DefinitionStore.Decode(bytes));
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return ConnectionsRead.Nothing;
        }
        catch (DefinitionFormatException refused)
        {
            return ConnectionsFile.Refused(refused);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new ConnectionsRead([], [new ConnectionProblem(null, null, "The file could not be read.")]);
        }
    }

    /// <summary>
    /// Calls <paramref name="changed"/> each time the file may have changed (feature 0039, AC-15: a connection taken out of the file
    /// ends its server then, not at some later turn), until the watch is disposed. Null where nothing can be watched: the file is
    /// still read at each turn and call.
    /// </summary>
    public IDisposable? Watch(Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (_folder is null || !Directory.Exists(_folder))
        {
            return null;
        }

        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(_folder, ConnectionsFile.FileName)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Changed += (_, _) => changed();
            watcher.Created += (_, _) => changed();
            watcher.Deleted += (_, _) => changed();
            watcher.Renamed += (_, _) => changed();
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception failure) when (failure is IOException or ArgumentException)
        {
            // The user's limit on watches is used up, or the folder has just gone.
            watcher?.Dispose();
            return null;
        }
    }
}
