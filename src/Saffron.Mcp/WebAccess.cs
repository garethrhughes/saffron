using Saffron.Core.Connections;
using Saffron.Core.Secrets;

namespace Saffron.Mcp;

/// <summary>What the user signed in to, for one start of a connection to a web server (feature 0043, AC-17 to AC-20): asked for at each request, and told how each went.</summary>
/// <param name="prompt">For the first messages of a start the user pressed for, until one is answered. What comes later is a turn's.</param>
internal sealed class WebAccess(IConnectionTokens tokens, ConnectionDefinition connection, SecretPrompt prompt)
{
    private volatile bool _isAnswered;

    /// <summary>The token to send now, renewed if it had run out; null to send none.</summary>
    /// <exception cref="WebFailure">Nothing may be sent.</exception>
    public async Task<ConnectionToken?> TakeAsync(CancellationToken cancellationToken)
    {
        ConnectionTokenRead read = await tokens.ReadAsync(connection, _isAnswered ? SecretPrompt.Never : prompt, cancellationToken).ConfigureAwait(false);
        return read.Problem is string problem ? throw new WebFailure(problem) : read.Token;
    }

    /// <summary>The token that is here already, for a last word nobody waits for. Asks and renews nothing.</summary>
    public ConnectionToken? Here() => tokens.Here(connection);

    public Task WorkedAsync(ConnectionToken? token)
    {
        _isAnswered = true;
        return tokens.WorkedAsync(connection, token);
    }

    public Task<string> RefusedAsync(ConnectionToken? token, bool isForbidden, SignInChallenge? challenge, CancellationToken cancellationToken) =>
        tokens.RefusedAsync(connection, token, isForbidden, challenge, cancellationToken);
}
