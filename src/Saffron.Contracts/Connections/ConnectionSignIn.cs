namespace Saffron.Contracts.Connections;

/// <summary>
/// Signing in to a web server through the user's browser (feature 0043). Each of these is the user's own press; nothing else begins a sign-in. How it goes is in
/// <see cref="ConnectionRow.SignIn"/>, which never holds a token, a secret, what guards the answer, or the address the browser is opened with.
/// </summary>
public interface IConnectionSignIn
{
    /// <summary>
    /// Asks the server and the service it names how to sign in, which contacts both. Returns once that has begun: what the user is asked is in
    /// <see cref="ConnectionSignInAttempt.Question"/>. Nothing is registered and no browser or port is opened. One sign-in at a time in the whole app.
    /// </summary>
    Task<ConnectionChange> StartAsync(ConnectionRef connection, CancellationToken cancellationToken);

    /// <summary>The user read <paramref name="question"/> and presses Open in browser. Returns once that has begun; it then waits, for five minutes at most.</summary>
    /// <param name="question">The <see cref="ConnectionSignInQuestion.Id"/> of what was shown: another question than that is not answered.</param>
    Task<ConnectionChange> OpenBrowserAsync(ConnectionRef connection, string question, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the sign-in. Nothing of it is kept, and what the user was signed in to before stays. <see cref="ConnectionChangeOutcome.NotAccepted"/>, with a sentence, when
    /// it came too late: the access was kept already, and the row says that the user is signed in.
    /// </summary>
    Task<ConnectionChange> CancelAsync(ConnectionRef connection, CancellationToken cancellationToken);

    /// <summary>
    /// The id the user has at the service of <paramref name="question"/>, kept for this connection's address and this service only; empty to have none. The question
    /// then says so. It is no secret, and a secret can't be given.
    /// </summary>
    Task<ConnectionChange> SetClientIdAsync(ConnectionRef connection, string question, string clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the access here, and then asks the service to withdraw it, for which nobody waits: <see cref="ConnectionSignInRow.MayCountAt"/> says if it didn't. For
    /// one that is left of a connection that is gone too (<see cref="ConnectionsState.SignInsLeft"/>). Nothing uses the access from the call on.
    /// </summary>
    /// <param name="cancellationToken">
    /// Gives the Sign out up while it waits for its turn or for the keychain's answer: nothing is deleted then, and the access counts again. So leaving the page must not cancel it.
    /// </param>
    Task<ConnectionChange> SignOutAsync(ConnectionRef connection, CancellationToken cancellationToken);
}

/// <summary>A sign-in nothing uses: its connection is gone, or its deletion failed.</summary>
/// <param name="IsKept">Saffron or the keychain has something of it still: <see cref="IConnectionSignIn.SignOutAsync"/> deletes it.</param>
public sealed record ConnectionSignInLeft(ConnectionRef Connection, bool IsKept)
{
    /// <summary>As <see cref="ConnectionLeftover.ProjectName"/>.</summary>
    public string? ProjectName { get; init; }

    /// <summary>The service that may still count the access, where the user can withdraw it; null when there is none.</summary>
    public ConnectionSite? MayCountAt { get; init; }
}

public enum ConnectionSignInState
{
    /// <summary>The server hasn't asked for one.</summary>
    NotAskedFor,

    /// <summary>The server's last answer asked for one, or the user signed out. No agent's turn contacts it.</summary>
    Needed,

    SignedIn,

    /// <summary>The user was signed in, and the access is no good any more.</summary>
    Again,
}

/// <summary>How the sign-in to a web server stands.</summary>
public sealed record ConnectionSignInRow(ConnectionSignInState State)
{
    /// <summary>Sign in, or Sign in again, can be pressed.</summary>
    public bool CanStart { get; init; }

    /// <summary>The server asks for a sign-in and there can be none: why, as a sentence.</summary>
    public string? WhyNot { get; init; }

    /// <summary>The service the user is signed in to, or was; null when there is none.</summary>
    public ConnectionSite? Service { get; init; }

    public DateTimeOffset? Since { get; init; }

    /// <summary>The keychain didn't take the renewed access: when Saffron closes, the user has to sign in again.</summary>
    public bool IsOnlyUntilClosed { get; init; }

    /// <summary>The server wants more than the user allowed (AC-22): they can sign in again, and are then shown what is new.</summary>
    public bool WantsMore { get; init; }

    /// <summary>The connection's address is another, so Saffron deleted the access.</summary>
    public bool WasDeletedForAddress { get; init; }

    /// <summary>
    /// Saffron deleted an access here, or didn't keep one, that this service may still count, and where the user can withdraw it; null when there is none. Also while the
    /// user is signed in with another.
    /// </summary>
    public ConnectionSite? MayCountAt { get; init; }

    /// <summary>Why the last sign-in ended without one, as a sentence; null once another begins, and when the user cancelled it.</summary>
    public string? Problem { get; init; }

    /// <summary>The code of <see cref="Problem"/>.</summary>
    public string? ProblemCode { get; init; }

    /// <summary>The sign-in that is under way for this connection.</summary>
    public ConnectionSignInAttempt? Attempt { get; init; }

    public override string ToString() => $"{nameof(ConnectionSignInRow)} {State}";
}

/// <summary>A host as Saffron contacts it, and as it reads.</summary>
/// <param name="Host">In ASCII, with its port when that isn't the usual one.</param>
public sealed record ConnectionSite(string Host)
{
    /// <summary>The host as it reads, when that isn't <see cref="Host"/>.</summary>
    public string? ReadableHost { get; init; }

    public override string ToString() => nameof(ConnectionSite);
}

public enum ConnectionSignInStep
{
    /// <summary>The server and its service are asked how.</summary>
    Reading,

    /// <summary>The user is asked (<see cref="ConnectionSignInAttempt.Question"/>).</summary>
    Asking,

    /// <summary>The port, the registration and then the browser are being opened.</summary>
    Opening,

    /// <summary>The user is in their browser. The dialog can be left.</summary>
    Waiting,

    /// <summary>The answer came, and the access is fetched and kept.</summary>
    Finishing,
}

/// <param name="Question">What the user is asked, from <see cref="ConnectionSignInStep.Asking"/> on; null before.</param>
public sealed record ConnectionSignInAttempt(ConnectionSignInStep Step, ConnectionSignInQuestion? Question);

/// <summary>What the user is told before their browser opens (feature 0043, AC-10, AC-27). Each text of a service's has its hidden characters replaced.</summary>
/// <param name="Id">Which question this is; opaque.</param>
/// <param name="Server">Who gets the access.</param>
/// <param name="Service">At whom it can act as the user.</param>
/// <param name="Scopes">All that is asked for, in the service's own words; none when it says nothing of that.</param>
public sealed record ConnectionSignInQuestion(string Id, ConnectionSite Server, ConnectionSite Service, IReadOnlyList<ConnectionSignInScope> Scopes)
{
    /// <summary>The most characters a client id can have.</summary>
    public const int MostClientIdCharacters = 512;

    /// <summary>The return address the user registers with the service for their own client id: the port is another each time.</summary>
    public const string ReturnAddress = "http://127.0.0.1/callback";

    /// <summary>
    /// The service's own address, with the path that tells it from others at the same host. To be shown as it is: printable ASCII, https, at most 2,048 characters, with
    /// no user name and no query.
    /// </summary>
    public required string ServiceAddress { get; init; }

    /// <summary>Where the page that opens is, when it has another host or port than <see cref="Service"/>.</summary>
    public ConnectionSite? Page { get; init; }

    /// <summary>The server and the service, or its page, have different hosts or ports: whether they belong together can't be checked, so this is a warning.</summary>
    public bool HostsDiffer { get; init; }

    /// <summary>The access lasts until it is withdrawn.</summary>
    public bool Lasts { get; init; }

    /// <summary>The access is for more than the connection's address: for all below this one. Null when it is for that address alone.</summary>
    public string? ForAllOf { get; init; }

    /// <summary>The service of the last sign-in, when it was another. It can be at the same host as <see cref="Service"/>: then only the addresses tell them apart.</summary>
    public ConnectionSite? LastService { get; init; }

    /// <summary>The address of <see cref="LastService"/>, as <see cref="ServiceAddress"/>; null when that is.</summary>
    public string? LastServiceAddress { get; init; }

    /// <summary>For a project's connection, the project's name as drawn: whoever wrote it chose this server.</summary>
    public string? ProjectName { get; init; }

    /// <summary>How many of the connection's tools are on Allow, and how many agents have it.</summary>
    public int ToolsOnAllow { get; init; }

    /// <inheritdoc cref="ToolsOnAllow"/>
    public int Agents { get; init; }

    /// <summary>The service takes no app by itself: the browser can't be opened before <see cref="IConnectionSignIn.SetClientIdAsync"/>.</summary>
    public bool WantsClientId { get; init; }

    /// <summary>The user's own client id is used, or was given and is for another service or address, so it isn't.</summary>
    public ConnectionClientIdUse ClientId { get; init; }

    public override string ToString() => nameof(ConnectionSignInQuestion);
}

public enum ConnectionClientIdUse
{
    None,
    Used,

    /// <summary>The one the user gave is for another service, or another address of the connection.</summary>
    ForAnother,
}

/// <param name="Shown">As the service has it, with hidden characters replaced.</param>
/// <param name="IsNew">The user hasn't allowed it before.</param>
public sealed record ConnectionSignInScope(string Shown, bool IsNew)
{
    public override string ToString() => nameof(ConnectionSignInScope);
}
