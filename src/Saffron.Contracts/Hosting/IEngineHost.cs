namespace Saffron.Contracts.Hosting;

public enum EngineStartOutcome { Ready, MigrationFailedAndRestored, DatabaseNewerThanApp, StorageUnavailable, AlreadyRunning }

/// <param name="LogDirectory">Shown on the start-up error page so the user can find the log.</param>
public sealed record EngineStart(EngineStartOutcome Outcome, string LogDirectory);

/// <summary>Opens the store, runs migrations and recovers interrupted threads. Called once by a head, off the UI thread.</summary>
public interface IEngineHost
{
    Task<EngineStart> StartAsync(CancellationToken cancellationToken);

    /// <summary>Pauses every working thread (kills its process tree) and flushes the store.</summary>
    Task StopAsync(CancellationToken cancellationToken);
}
