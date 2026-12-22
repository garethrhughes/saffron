namespace Saffron.Contracts.Workspace;

/// <summary>
/// Settings, General (feature 0037, ADR 0077 point 16): how many threads work at once, and whether Saffron sends a desktop
/// notification. Both live only in the user's own Saffron settings.
/// </summary>
public interface IRunSettings
{
    Task<RunSettings> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Sets the cap. Outside <see cref="RunSettings.LeastCap"/> to <see cref="RunSettings.MostCap"/> it is refused: nothing
    /// changes, and the settings are returned as they stand. Raising it starts queued threads; lowering it stops none.
    /// </summary>
    Task<RunSettings> SetRunningCapAsync(int cap, CancellationToken cancellationToken);

    /// <summary>Turns desktop notifications on or off from now on.</summary>
    Task<RunSettings> SetNotificationsAsync(bool enabled, CancellationToken cancellationToken);
}

/// <param name="RunningCap">How many threads may work at once before a new one waits in the queue.</param>
/// <param name="Notifications">Whether a notification is sent when a thread needs the user, finishes or fails.</param>
public sealed record RunSettings(int RunningCap, bool Notifications)
{
    public const int LeastCap = 1;

    public const int MostCap = 10;

    /// <summary>The cap until the user changes it, and when the saved one cannot be read.</summary>
    public const int DefaultCap = 2;
}
