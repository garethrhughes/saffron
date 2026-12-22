using System.Globalization;
using Saffron.Contracts.Workspace;
using Saffron.Core.Storage;

namespace Saffron.Core.Workspace;

/// <summary>
/// Feature 0037, AC-8 (ADR 0077 point 16): how many threads work at once, and the notifications switch, kept in Saffron's own
/// settings (the settings table of its database in the app-data folder) and nowhere else. The engine reads the values in memory
/// (<see cref="RunningCap"/>, <see cref="NotificationsOn"/>); a change shows there once the store holds it.
/// </summary>
internal sealed class RunSettingsService(IThreadStore store, TimeProvider time) : IRunSettings
{
    /// <summary>The cap: a JSON whole number, <see cref="RunSettings.LeastCap"/> to <see cref="RunSettings.MostCap"/>. Absent until the user changes it.</summary>
    public const string CapKey = "threads.running_cap";

    /// <summary>The switch: JSON <c>true</c> or <c>false</c>. Absent until the user changes it, which is on.</summary>
    public const string NotificationsKey = "notifications.enabled";

    private readonly Lock _gate = new();

    /// <summary>The last change: each waits for the one before it, so two changes never write over each other.</summary>
    private Task _changing = Task.CompletedTask;

    private volatile int _cap = RunSettings.DefaultCap;

    private volatile bool _notifications = true;

    /// <summary>Raised after the cap has changed, with the new cap. A handler returns at once.</summary>
    public event Action<int>? CapChanged;

    /// <summary>Raised after the switch has been turned off, once the store holds it. A handler returns at once.</summary>
    public event Action? NotificationsTurnedOff;

    /// <summary>How many threads may work before a new one waits in the queue.</summary>
    public int RunningCap => _cap;

    /// <summary>Whether a desktop notification may be sent now.</summary>
    public bool NotificationsOn => _notifications;

    private RunSettings Current => new(_cap, _notifications);

    /// <summary>
    /// Reads both at the engine's start. A cap that is not one is the default. A switch that cannot be read is off: a thread's
    /// title is not put on the desktop when Saffron cannot tell that the user wants it there.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        string? cap = await store.ReadSettingAsync(CapKey, cancellationToken).ConfigureAwait(false);
        _cap = int.TryParse(cap, NumberStyles.None, CultureInfo.InvariantCulture, out int saved) && InRange(saved) ? saved : RunSettings.DefaultCap;
        string? notifications = await store.ReadSettingAsync(NotificationsKey, cancellationToken).ConfigureAwait(false);
        _notifications = notifications is null or "true";
    }

    public Task<RunSettings> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

    public Task<RunSettings> SetRunningCapAsync(int cap, CancellationToken cancellationToken) =>
        !InRange(cap)
            ? Task.FromResult(Current)
            : ChangeAsync(async () =>
            {
                if (cap == _cap)
                {
                    return;
                }

                await WriteAsync(CapKey, cap.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                _cap = cap;
                CapChanged?.Invoke(cap);
            }, cancellationToken);

    public Task<RunSettings> SetNotificationsAsync(bool enabled, CancellationToken cancellationToken) =>
        ChangeAsync(async () =>
        {
            await WriteAsync(NotificationsKey, enabled ? "true" : "false").ConfigureAwait(false);
            _notifications = enabled;
            if (!enabled)
            {
                NotificationsTurnedOff?.Invoke();
            }
        }, cancellationToken);

    private static bool InRange(int cap) => cap is >= RunSettings.LeastCap and <= RunSettings.MostCap;

    private Task<RunSettings> ChangeAsync(Func<Task> change, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Task<RunSettings> changed = ChangeAfterAsync(_changing, change, cancellationToken);
            _changing = changed;
            return changed;
        }
    }

    private async Task<RunSettings> ChangeAfterAsync(Task previous, Func<Task> change, CancellationToken cancellationToken)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Given up in time, nothing is changed. From here on the write may commit, so a caller that gives up must not leave the value in
        // the store and not in memory (infosec over feature 0037, L-4).
        cancellationToken.ThrowIfCancellationRequested();
        await change().ConfigureAwait(false);
        return Current;
    }

    private async Task WriteAsync(string key, string json) =>
        await store.WriteAsync(new WriteCommand([new SetSetting(key, json, time.GetUtcNow())], Flush: true), CancellationToken.None).ConfigureAwait(false);
}
