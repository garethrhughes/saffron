namespace Saffron.Contracts.Sandbox;

/// <summary>
/// Feature 0025, AC-1: the package registries agent commands may reach over HTTPS through Saffron's proxy, with the switch that
/// turns that on. Both live only in the user's own Saffron settings; no project file can add to them. Until the user changes the
/// list it is Saffron's defaults, and the switch is on.
/// </summary>
public interface IRegistrySettings
{
    /// <summary>The switch and the list as they stand.</summary>
    Task<RegistrySettingsList> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Turns registry access on or off for every command from now on; the list is kept either way.</summary>
    Task<RegistrySettingsList> SetOnAsync(bool allowed, CancellationToken cancellationToken);

    /// <summary>
    /// Adds <paramref name="entry"/>, an exact host name or <c>*.</c> and a name, to the end of the list, as Saffron compares it
    /// (lower case, IDNA, no trailing dot); one already there is left where it is. One that is refused is not added, and
    /// <see cref="RegistrySettingsList.Problem"/> says why.
    /// </summary>
    Task<RegistrySettingsList> AddAsync(string entry, CancellationToken cancellationToken);

    /// <summary>Takes <paramref name="entry"/> off the list, as <see cref="RegistrySettingsList.Entries"/> gives it.</summary>
    Task<RegistrySettingsList> RemoveAsync(string entry, CancellationToken cancellationToken);
}

/// <param name="On">Whether commands may reach the listed registries.</param>
/// <param name="Entries">In the user's order, as Saffron compares them.</param>
/// <param name="Defaults">The user has not changed the list: these are Saffron's defaults.</param>
/// <param name="Problem">Why the last entry given to add was not added, or why the saved settings could not be read; null otherwise.</param>
public sealed record RegistrySettingsList(bool On, IReadOnlyList<string> Entries, bool Defaults, string? Problem = null);
