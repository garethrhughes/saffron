using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Connections;

/// <summary>
/// Reads and writes the user's <c>connections.yml</c>, in the channel's folder in the home folder (feature 0039; <see cref="AppIdentity.GlobalFolderName"/>).
/// A project's own file is not read, and nothing is remembered: each read is the file as it is now. A link is never followed. Never logs
/// anything of the file.
/// </summary>
/// <param name="homeDirectory">Null: there is no connection.</param>
/// <param name="agents">Where agents write: with one of theirs around, at or in the folder, the file is an agent's to write and nothing in it counts.</param>
/// <param name="openRegular">As <see cref="DefinitionStore"/>'s: opens a regular file without following a link or waiting; null where there is no such opener.</param>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
public sealed partial class ConnectionsStore(IYamlReader yaml, string? homeDirectory, AgentFolders agents, Func<string, string, FileOpening>? openRegular = null)
{
    private readonly string? _folder = homeDirectory is null ? null : Path.Combine(homeDirectory, AppIdentity.GlobalFolderName);

    private const string None = "none";
    private const string TemporaryPrefix = ".connections-";
    private const string NotWrittenReason = "The connections file couldn't be written.";

    // One change at a time: each is decided on the file the one before it left.
    private readonly SemaphoreSlim _writing = new(1, 1);

    /// <summary>For tests: done after the new file is written beside the old one, as another program could, before the last look.</summary>
    internal Action? BeforeMove { get; init; }

    /// <summary>For tests: done once the folder was found to be no link, before the new file is made in it.</summary>
    internal Action? BeforeCreate { get; init; }

    public async Task<ConnectionsRead> ReadAsync(CancellationToken cancellationToken) => (await ReadTextAsync(cancellationToken).ConfigureAwait(false)).Read;

    /// <summary>
    /// Writes the connection <paramref name="id"/> as <paramref name="meant"/>, or takes it out for null, when the file is still the one of
    /// <paramref name="version"/> (<see cref="ConnectionsRead.Version"/>; feature 0040, AC-9 to AC-11): looked at once more just before the
    /// new file, made beside it for the user alone, takes its place. What another program writes between that look and the step itself is
    /// lost. Never throws but for <paramref name="cancellationToken"/>, and writes nothing unless the outcome is done.
    /// </summary>
    public Task<ConnectionsEdit> ChangeAsync(string version, string id, ConnectionDefinition? meant, CancellationToken cancellationToken) =>
        EditAsync(version, text => ConnectionsFileEdit.Change(yaml, text, id, meant), cancellationToken);

    /// <summary>Adds connections that aren't there, in one write, as <see cref="ChangeAsync"/> changes one: all of them or none.</summary>
    public Task<ConnectionsEdit> AddAsync(string version, IReadOnlyList<ConnectionDefinition> added, CancellationToken cancellationToken) =>
        EditAsync(version, text => ConnectionsFileEdit.Add(yaml, text, added).Edit, cancellationToken);

    private async Task<ConnectionsEdit> EditAsync(string version, Func<string, ConnectionsEdit> change, CancellationToken cancellationToken)
    {
        if (_folder is null)
        {
            return NotWritten();
        }

        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (ConnectionsRead read, string text) = await ReadTextAsync(cancellationToken).ConfigureAwait(false);
            if (NotAsShown(read, version) is ConnectionsEdit refused)
            {
                return refused;
            }

            ConnectionsEdit edit = change(text);
            return edit.Text is null ? edit
                : string.Equals(edit.Text, text, StringComparison.Ordinal) ? edit with { Version = version }
                : await WriteAsync(_folder, version, edit, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return NotWritten();
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <summary>What <see cref="ChangeAsync"/> would answer but for the writing, with nothing written.</summary>
    public async Task<ConnectionsEdit> TryChangeAsync(string version, string id, ConnectionDefinition? meant, CancellationToken cancellationToken)
    {
        (ConnectionsRead read, string text) = await ReadTextAsync(cancellationToken).ConfigureAwait(false);
        return NotAsShown(read, version) ?? ConnectionsFileEdit.Change(yaml, text, id, meant);
    }

    /// <summary>What <see cref="AddAsync"/> would answer but for the writing, with nothing written, and which of <paramref name="added"/> stops it, when it is one.</summary>
    public async Task<(ConnectionsEdit Edit, int? Stopped)> TryAddAsync(string version, IReadOnlyList<ConnectionDefinition> added, CancellationToken cancellationToken)
    {
        (ConnectionsRead read, string text) = await ReadTextAsync(cancellationToken).ConfigureAwait(false);
        return NotAsShown(read, version) is ConnectionsEdit refused ? (refused, null) : ConnectionsFileEdit.Add(yaml, text, added);
    }

    private static ConnectionsEdit NotWritten() => new(null, ConnectionChangeOutcome.NotWritten, NotWrittenReason);

    /// <summary>Why nothing is written on what <paramref name="version"/> showed; null when the file is that one still.</summary>
    internal static ConnectionsEdit? NotAsShown(ConnectionsRead read, string version) =>
        read.Problems.Count > 0 ? new ConnectionsEdit(null, ConnectionChangeOutcome.FileHasProblem, read.Problems[0].Reason, read.Problems[0].Line)
        : !string.Equals(read.Version, version, StringComparison.Ordinal) ? new ConnectionsEdit(null, ConnectionChangeOutcome.FileChanged, "The connections file has changed. Look at it again.")
        : null;

    private async Task<ConnectionsEdit> WriteAsync(string folder, string version, ConnectionsEdit edit, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            PrivateFiles.CreateDirectory(folder);
        }

        if (FolderPaths.Resolved(folder) is not string real)
        {
            return NotWritten();
        }

        string file = Path.Combine(folder, ConnectionsFile.FileName);
        string temporary = Path.Combine(folder, TemporaryPrefix + Guid.NewGuid().ToString("N"));
        byte[] bytes = Encoding.UTF8.GetBytes(edit.Text!);
        bool made = false;
        try
        {
            // Never one that is there, and nobody else's to read from its first moment on.
            FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = PrivateFiles.FileMode;
            }

            BeforeCreate?.Invoke();
            FileStream stream = new(temporary, options);
            await using (stream.ConfigureAwait(false))
            {
                made = true;
                if (!SkillFileWriter.OpenedInside(stream.SafeFileHandle, temporary, real))
                {
                    return NotWritten();
                }

                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            BeforeMove?.Invoke();
            (ConnectionsRead now, _) = await ReadTextAsync(cancellationToken).ConfigureAwait(false);
            if (NotAsShown(now, version) is ConnectionsEdit refused)
            {
                return refused;
            }

            File.Move(temporary, file, overwrite: version != None);
            made = false;
            return edit with { Version = DefinitionStore.Hash(bytes) };
        }
        finally
        {
            if (made)
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>
    /// At start, before anything is written: takes away what a crash left of a change, which can hold what the user had just taken out of the file. Only a file of a name
    /// <see cref="WriteAsync"/> gives, in the folder itself. What can't be taken away stays, and stops nothing.
    /// </summary>
    /// <returns>How many went.</returns>
    public int ClearLeft()
    {
        int cleared = 0;
        try
        {
            if (_folder is null || !Directory.Exists(_folder) || DefinitionStore.IsLink(_folder) || agents.Touch(_folder))
            {
                return 0;
            }

            foreach (string path in Directory.EnumerateFiles(_folder, TemporaryPrefix + "*").Where(path => LeftName().IsMatch(Path.GetFileName(path)) && !DefinitionStore.IsLink(path)).ToList())
            {
                File.Delete(path);
                cleared++;
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }

        return cleared;
    }

    [GeneratedRegex(@"\A\.connections-[0-9a-f]{32}\z")]
    private static partial Regex LeftName();

    /// <returns>The file as it is, and its text when it could be read; no version when it is not to be used whatever it says.</returns>
    private async Task<(ConnectionsRead Read, string Text)> ReadTextAsync(CancellationToken cancellationToken)
    {
        if (_folder is null)
        {
            return (ConnectionsRead.Nothing, string.Empty);
        }

        try
        {
            // Infosec over stream A, F-1: at each read, as a project added long ago is never looked at again.
            if (agents.Touch(_folder))
            {
                return (new ConnectionsRead([], [new ConnectionProblem(null, null, $"A project in Saffron is ~/{AppIdentity.GlobalFolderName}, holds it or is inside it, so an agent could change this file. No connection is used while that project is in Saffron. Read the file before you remove the project: an agent may have changed it.")])
                {
                    AgentsCanWrite = true,
                    IsMissing = !File.Exists(Path.Combine(_folder, ConnectionsFile.FileName)),
                }, string.Empty);
            }

            if (DefinitionStore.IsLink(_folder))
            {
                throw new DefinitionFormatException(null, $"The folder ~/{AppIdentity.GlobalFolderName} is a symlink.");
            }

            byte[] bytes = await DefinitionStore.ReadFileAsync(Path.Combine(_folder, ConnectionsFile.FileName), ConnectionsFile.MaxBytes, cancellationToken, openRegular).ConfigureAwait(false);
            string version = DefinitionStore.Hash(bytes);
            try
            {
                string text = DefinitionStore.Decode(bytes);
                return (ConnectionsFile.Parse(yaml, text) with { Version = version }, text);
            }
            catch (DefinitionFormatException refused)
            {
                return (ConnectionsFile.Refused(refused) with { Version = version }, string.Empty);
            }
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return (ConnectionsRead.Nothing with { Version = None }, string.Empty);
        }
        catch (DefinitionFormatException refused)
        {
            return (ConnectionsFile.Refused(refused), string.Empty);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // Whatever it was: the file is not to be used, and what reads it at each change goes on.
            return (new ConnectionsRead([], [new ConnectionProblem(null, null, "The file could not be read.")]), string.Empty);
        }
    }

    /// <summary>
    /// Calls <paramref name="changed"/> each time the file may have changed (feature 0039, AC-15: a connection taken out of the file
    /// ends its server then, not at some later turn), until the watch is disposed. Null where nothing can be watched: the file is
    /// still read at each turn and call.
    /// </summary>
    internal ConnectionsWatch? Watch(Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return _folder is null ? null : ConnectionsWatch.Begin(_folder, changed);
    }

    /// <summary>There is a home folder, so there is something to watch.</summary>
    internal bool CanBeWatched => _folder is not null;
}
