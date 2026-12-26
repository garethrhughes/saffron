namespace Saffron.Contracts.Windowing;

/// <summary>
/// The sizes the user gave the window's parts, kept across launches in Saffron's own settings (feature 0044, AC-2; DQ-9). Numbers alone: nothing of a
/// thread or of the user. What is kept is what the user chose; the window brings it into range as it draws.
/// </summary>
public interface IWindowSizes
{
    /// <summary>How high the user made the terminal drawer; null for the default, which is also what a damaged value reads as.</summary>
    Task<double?> ReadTerminalHeightAsync(CancellationToken cancellationToken);

    /// <summary>Keeps <paramref name="height"/>; null goes back to the default. A height no drawer can have (not finite, or not above 0) is refused: nothing changes.</summary>
    Task SetTerminalHeightAsync(double? height, CancellationToken cancellationToken);
}
