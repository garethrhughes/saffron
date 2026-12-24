namespace Saffron.Contracts.Windowing;

/// <summary>
/// Opens a link of an agent's reply in the user's browser (feature 0041, AC-13; R-096). Asked only by the dialog that showed the address, at the press
/// of its Open in browser: no agent, tool or command reaches it.
/// </summary>
public interface IReplyLinkOpener
{
    /// <summary>
    /// False when the browser couldn't be opened, or <paramref name="address"/> isn't the canonical form of an address that may be opened. Never throws for that.
    /// </summary>
    /// <param name="address">The string the dialog showed (<see cref="Threads.TextLink.Address"/>), which is handed on as it is.</param>
    Task<bool> OpenAsync(string address, CancellationToken cancellationToken);
}
