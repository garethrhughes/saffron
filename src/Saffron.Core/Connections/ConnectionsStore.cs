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
/// <param name="agents">Where agents write: with one of theirs around, at or in the folder, the file is an agent's to write and nothing in it counts.</param>
/// <param name="openRegular">As <see cref="DefinitionStore"/>'s: opens a regular file without following a link or waiting; null where there is no such opener.</param>
public sealed class ConnectionsStore(IYamlReader yaml, string? homeDirectory, AgentFolders agents, Func<string, string, FileOpening>? openRegular = null)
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
            // Infosec over stream A, F-1: at each read, as a project added long ago is never looked at again.
            if (agents.Touch(_folder))
            {
                return new ConnectionsRead([], [new ConnectionProblem(null, null, $"A project in Saffron is ~/{AppIdentity.GlobalFolderName}, holds it or is inside it, so an agent could change this file. No connection is used while that project is in Saffron. Read the file before you remove the project: an agent may have changed it.")])
                {
                    AgentsCanWrite = true,
                    IsMissing = !File.Exists(Path.Combine(_folder, ConnectionsFile.FileName)),
                };
            }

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
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // Whatever it was: the file is not to be used, and what reads it at each change goes on.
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
        return _folder is null ? null : ConnectionsWatch.Begin(_folder, changed);
    }
}
