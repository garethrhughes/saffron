namespace Saffron.Core.PullRequests;

/// <summary>
/// Opens an address in the user's browser through the platform's own launcher (feature 0036, AC-14; ADR 0076, point 9). Called only
/// from the user's click, through the engine, which built the address itself and checked it starts with the host's own prefix.
/// Implemented in the platform project (GTK4's URI launcher on Linux); the UI never starts a process.
/// </summary>
public interface ILinkOpener
{
    /// <summary>Hands <paramref name="link"/> to the platform's launcher. False when it could not.</summary>
    Task<bool> OpenAsync(Uri link, CancellationToken cancellationToken);
}
