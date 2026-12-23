using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Hosting;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>The page's changes, one at a time, and what is said of how one ended. The log has which change it was and how it ended.</summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed partial class ConnectionChanges(ConnectionStates states, EngineLifecycle lifecycle, ILogger<ConnectionSettingsService> logger)
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>The version the change that has its turn gave the file; null while it gave it none.</summary>
    public string? Written { get; set; }

    /// <summary>One change, alone. Whatever comes of it, the page is told to look again.</summary>
    public async Task<ConnectionChange> MakeAsync(string what, Func<Task<ConnectionChange>> work, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return await AloneAsync(
            async () =>
            {
                Written = null;
                ConnectionChange change;
                try
                {
                    change = await work().ConfigureAwait(false);
                }
                catch (Exception refused) when (IsNotSaved(refused))
                {
                    change = NotSaved();
                }

                change = change with { Version = Written };
                Changed(logger, what, change.Outcome, change.Keychain);
                return change;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Has <paramref name="work"/> take its turn with the changes. What the keychain said before it is asked again.</summary>
    public async Task<T> AloneAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            states.Forget();
            _one.Release();
            states.Tell();
        }
    }

    /// <summary>The database didn't take a write, or is closed.</summary>
    public static bool IsNotSaved(Exception refused) => refused is StoreWriteException or InvalidOperationException or ChannelClosedException;

    public static async Task<bool> SavedAsync(Func<Task<bool>> write)
    {
        try
        {
            return await write().ConfigureAwait(false);
        }
        catch (Exception refused) when (IsNotSaved(refused))
        {
            return false;
        }
    }

    public static ConnectionChange Told(ConnectionsEdit edit) =>
        edit.Outcome == ConnectionChangeOutcome.Done ? ConnectionChange.Done : new ConnectionChange(edit.Outcome, edit.Reason) { Line = edit.Line };

    public static ConnectionChange NotDeleted(SecretStoreProblem problem) =>
        new(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete a value, so it is still there. No server is given it.", problem);

    public static ConnectionChange NotSaved() => new(ConnectionChangeOutcome.NotSaved, "Saffron couldn't write its own database, so not all of this was done.");

    public static ConnectionChange FileIsAnother() => new(ConnectionChangeOutcome.FileChanged, "The connections file has changed. Look at it again.");

    public static ConnectionChange HasProblem(ProjectFileRead file) => new(ConnectionChangeOutcome.FileHasProblem, file.Proposed.Problems[0].Reason) { Line = file.Proposed.Problems[0].Line };

    [LoggerMessage(EventId = 9020, Level = LogLevel.Information, Message = "Connections page: {What}, {Outcome} ({Keychain})")]
    private static partial void Changed(ILogger logger, string what, ConnectionChangeOutcome outcome, SecretStoreProblem keychain);
}
