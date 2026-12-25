using Saffron.Contracts.Common;

namespace Saffron.Core.Connections;

/// <summary>
/// The network of a sign-in (feature 0043): what is asked of a server and its sign-in service, and the port the browser comes back to. Each throws
/// <see cref="SignInException"/> with a code and nothing of what was asked or answered. Nothing here is called but for the user's press, a renewal of what they
/// signed in to, or its withdrawal.
/// </summary>
public interface ISignInWeb
{
    /// <summary>Asks the server, and then the service it names, how to sign in. Registers nothing.</summary>
    /// <param name="heard">What the server last asked for when it was used; what it says now counts before that.</param>
    Task<SignInFound> FindAsync(ConnectionDefinition connection, SignInChallenge? heard, CancellationToken cancellationToken);

    /// <summary>Begins to listen on 127.0.0.1 (AC-11, AC-12).</summary>
    ISignInPort Listen();

    /// <summary>Registers Saffron with the service for this one return address (AC-8).</summary>
    Task<SignInClient> RegisterAsync(SignInFound found, string returnAddress, CancellationToken cancellationToken);

    /// <summary>Gives the code back for the tokens.</summary>
    Task<SignInTokens> ExchangeAsync(SignInFound found, SignInClient client, SecretText code, SecretText verifier, string returnAddress, CancellationToken cancellationToken);

    /// <summary>Asks for new tokens at the address the entry holds (AC-18).</summary>
    /// <param name="isUsersOwn">The connection is in the user's own file: only then may the address lead into their private network, if the server was there too.</param>
    Task<SignInTokens> RenewAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken);

    /// <summary>Withdraws the entry's tokens, once (AC-21).</summary>
    /// <returns>Whether the service said that it did. False also when it can't.</returns>
    Task<bool> RevokeAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken);
}

/// <summary>What a server and its service said, all of it checked.</summary>
/// <param name="Server">The connection's address.</param>
/// <param name="Resource">What the access is for, as its details have it.</param>
/// <param name="Scopes">What to ask for: what the server's refusal named, or all its details have.</param>
public sealed record SignInFound(WebAddress Server, bool IsUsersOwn, string Resource, SignInService Service, IReadOnlyList<string> Scopes)
{
    /// <summary>The access is for more of the site than the connection's address.</summary>
    public bool IsForMore { get; init; }

    /// <summary>The server was reached at an address of a private network.</summary>
    public bool WasPrivate { get; init; }

    public override string ToString() => nameof(SignInFound);
}

/// <summary>A port of 127.0.0.1 that waits for one answer. Disposing of it closes it, whatever is on its way.</summary>
public interface ISignInPort : IAsyncDisposable
{
    int Number { get; }

    /// <summary>The first answer that is <paramref name="expected"/>'s. The port is closed when this completes, however it does.</summary>
    Task<SignInAnswer> AnswerAsync(SignInReturn expected, CancellationToken cancellationToken);
}

/// <summary>
/// Opens the page the user signs in on in their browser (feature 0043, AC-10). Asked only by the press on Open in browser of a sign-in's dialog. The address has the
/// sign-in's <c>state</c> in it: whoever implements this neither keeps nor logs it.
/// </summary>
public interface ISignInPageOpener
{
    /// <summary>False when the browser couldn't be opened, or the address isn't in the form that may be. Never throws for that.</summary>
    Task<bool> OpenAsync(SecretText address, CancellationToken cancellationToken);
}

/// <summary>An access token as it is given to one request.</summary>
public sealed class ConnectionToken
{
    /// <param name="address">The one address it may be sent to.</param>
    /// <param name="of">What it was given from.</param>
    public ConnectionToken(SecretText value, string address, object of) => (Value, Address, Of) = (value, address, of);

    public SecretText Value { get; }

    /// <summary>Compared once more where it is sent.</summary>
    public string Address { get; }

    /// <summary>What was kept when it was given: a token that was replaced since isn't refused for the new one.</summary>
    internal object Of { get; }

    public override string ToString() => nameof(ConnectionToken);
}

/// <param name="Token">Null when there is none to send.</param>
/// <param name="Problem">One of <see cref="ConnectionCodes"/>, for which nothing may be sent at all.</param>
public sealed record ConnectionTokenRead(ConnectionToken? Token, string? Problem);

/// <summary>What the user signed in to, for the one place that sends it (feature 0043, AC-17 to AC-20). None is asked for a connection that sends a key of its own there.</summary>
public interface IConnectionTokens
{
    /// <summary>Asked before each request. One that ran out is renewed first.</summary>
    /// <param name="prompt"><see cref="SecretPrompt.Allowed"/> while the user's own press is being answered: then a server that wants a sign-in is asked all the same.</param>
    Task<ConnectionTokenRead> ReadAsync(ConnectionDefinition connection, Secrets.SecretPrompt prompt, CancellationToken cancellationToken);

    /// <summary>The token that is here and hasn't run out. Reads, renews and asks nothing.</summary>
    ConnectionToken? Here(ConnectionDefinition connection);

    /// <summary>The server took a request with <paramref name="token"/>, or with none.</summary>
    Task WorkedAsync(ConnectionDefinition connection, ConnectionToken? token);

    /// <summary>
    /// The server answered 401, or 403 (<paramref name="isForbidden"/>). A token that was good before is renewed after a 401, whether or not the caller waits for that,
    /// and never after a 403.
    /// </summary>
    /// <param name="challenge">What it asks for; null when it doesn't say.</param>
    /// <returns>What to say of the request, one of <see cref="ConnectionCodes"/>; <see cref="ConnectionCodes.AccessRenewed"/> when the next one can work.</returns>
    Task<string> RefusedAsync(ConnectionDefinition connection, ConnectionToken? token, bool isForbidden, SignInChallenge? challenge, CancellationToken cancellationToken);
}

/// <summary>Where nobody signs in.</summary>
public sealed class NoConnectionTokens : IConnectionTokens
{
    public Task<ConnectionTokenRead> ReadAsync(ConnectionDefinition connection, Secrets.SecretPrompt prompt, CancellationToken cancellationToken) => Task.FromResult(new ConnectionTokenRead(null, null));

    public ConnectionToken? Here(ConnectionDefinition connection) => null;

    public Task WorkedAsync(ConnectionDefinition connection, ConnectionToken? token) => Task.CompletedTask;

    public Task<string> RefusedAsync(ConnectionDefinition connection, ConnectionToken? token, bool isForbidden, SignInChallenge? challenge, CancellationToken cancellationToken) => Task.FromResult(Asked(challenge));

    internal static string Asked(SignInChallenge? challenge) => challenge?.ResourceMetadata is null ? ConnectionCodes.WantsKey : ConnectionCodes.WantsSignIn;
}

/// <summary>Where no head gives a sign-in's network: there is none.</summary>
internal sealed class UnavailableSignInWeb : ISignInWeb
{
    public Task<SignInFound> FindAsync(ConnectionDefinition connection, SignInChallenge? heard, CancellationToken cancellationToken) => throw new SignInException(SignInCodes.NotReached);

    public ISignInPort Listen() => throw new SignInException(SignInCodes.NoPort);

    public Task<SignInClient> RegisterAsync(SignInFound found, string returnAddress, CancellationToken cancellationToken) => throw new SignInException(SignInCodes.NotReached);

    public Task<SignInTokens> ExchangeAsync(SignInFound found, SignInClient client, SecretText code, SecretText verifier, string returnAddress, CancellationToken cancellationToken) =>
        throw new SignInException(SignInCodes.NotReached);

    public Task<SignInTokens> RenewAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken) => throw new SignInException(SignInCodes.NotReached, isLasting: false);

    public Task<bool> RevokeAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken) => Task.FromResult(false);
}

/// <summary>Where no browser can be opened.</summary>
public sealed class NoSignInPages : ISignInPageOpener
{
    public Task<bool> OpenAsync(SecretText address, CancellationToken cancellationToken) => Task.FromResult(false);
}
