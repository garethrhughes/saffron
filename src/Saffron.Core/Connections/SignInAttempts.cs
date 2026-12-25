using System.Globalization;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>What a sign-in is made with, besides what is kept.</summary>
internal sealed record SignInParts
{
    public required SignIns Kept { get; init; }

    public required ISignInWeb Web { get; init; }

    public required ISignInPageOpener Opener { get; init; }

    public required ConnectionFiles Files { get; init; }

    /// <summary>The connection as its file has it now, when that counts; and whether the file can't say.</summary>
    public required Func<ConnectionRef, CancellationToken, Task<(ConnectionDefinition? Now, bool IsUnsure)>> Current { get; init; }

    public required SeenConnectionTools Tools { get; init; }

    public required IConnectionServers Servers { get; init; }

    /// <summary>A project's name by its stored id.</summary>
    public required Func<string, string?> ProjectName { get; init; }

    public required TimeProvider Time { get; init; }

    public required ILogger<SignInAttempts> Logger { get; init; }
}

/// <summary>What became of a sign-in that was to be ended.</summary>
internal enum SignInEnd
{
    /// <summary>There was none.</summary>
    None,

    Ended,

    /// <summary>The access was kept already.</summary>
    TooLate,
}

/// <summary>
/// The one sign-in there can be at a time in the whole app (feature 0043, AC-1, AC-10, AC-11). Its order is fixed: the server's and the service's details, the
/// question, and only after the user's press the port, the registration and the browser. Whatever ends it, the port is closed, nothing is kept and what was there
/// before stays. The log has how it ended.
/// </summary>
internal sealed partial class SignInAttempts(SignInParts parts)
{
    private const int HttpsPort = 443;

    private readonly Lock _gate = new();
    private readonly Dictionary<ConnectionRef, string> _ended = [];
    private Attempt? _now;

    private sealed class Attempt(ConnectionDefinition connection, SignInChallenge? heard)
    {
        public ConnectionDefinition Connection { get; } = connection;

        public SignInChallenge? Heard { get; } = heard;

        public string Id { get; } = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

        public CancellationTokenSource Over { get; } = new();

        /// <summary>Why it is ended from outside; the first reason counts.</summary>
        public string? Reason { get; set; }

        /// <summary>The user is signed in with what it brought: from here on nothing ends it.</summary>
        public bool IsKept { get; set; }

        public ConnectionSignInStep Step { get; set; } = ConnectionSignInStep.Reading;

        public SignInFound? Found { get; set; }

        /// <summary>What is asked for: what the server wants now, with what was allowed before, and an access that lasts when the service offers one.</summary>
        public IReadOnlyList<string> Scopes { get; set; } = [];

        public IReadOnlyList<string> Granted { get; set; } = [];

        /// <summary>There from before anybody can end this, so whoever does disposes of it.</summary>
        public ConnectionsFollower? Follower { get; set; }

        /// <summary>What it does now. Another begins only once this has ended.</summary>
        public Task Work { get; set; } = Task.CompletedTask;

        public override string ToString() => nameof(Attempt);
    }

    public event Action? Changed;

    /// <summary>For the page: the sign-in of this connection that is under way, and why its last one ended.</summary>
    public (ConnectionSignInAttempt? Attempt, string? Ended) Of(ConnectionDefinition connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_gate)
        {
            return _now is Attempt now && now.Connection.Ref == connection.Ref
                ? (new ConnectionSignInAttempt(now.Step, now.Found is SignInFound found ? Question(now, found, connection) : null), null) : (null, _ended.GetValueOrDefault(connection.Ref));
        }
    }

    public async Task<ConnectionChange> StartAsync(ConnectionRef connection, CancellationToken cancellationToken)
    {
        if ((await parts.Current(connection, cancellationToken).ConfigureAwait(false)).Now is not ConnectionDefinition now)
        {
            return new ConnectionChange(ConnectionChangeOutcome.Gone);
        }

        if (SignInRules.WhyNot(now) is string not)
        {
            return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, SignInCodes.Sentence(not));
        }

        SignInStanding standing = parts.Kept.StandingOf(now);
        if (standing.Heard is null && standing.Kept is not ({ Needed: true } or { Owed: true }) && !standing.IsUsable)
        {
            return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, SignInCodes.Sentence(SignInCodes.NotAskedFor));
        }

        Attempt attempt = new(now, standing.Heard);
        attempt.Follower = parts.Files.Follow(() => LooseLook(attempt));
        attempt.Follower.Include([connection.ProjectId]);
        bool isAnother;
        lock (_gate)
        {
            isAnother = _now is not null;
            if (!isAnother)
            {
                _now = attempt;
                _ended.Remove(connection);
            }
        }

        if (isAnother)
        {
            attempt.Follower.Dispose();
            return new ConnectionChange(ConnectionChangeOutcome.SignInRunning, "Another sign-in is under way. Finish or cancel it first.");
        }

        Begin(attempt, () => ReadAsync(attempt), isWhole: false);
        return ConnectionChange.Done;
    }

    public ConnectionChange OpenBrowser(ConnectionRef connection, string question)
    {
        Attempt attempt;
        SignInClientId? client;
        lock (_gate)
        {
            if (Asking(connection, question) is not Attempt asking)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            attempt = asking;
            client = ClientOf(attempt, attempt.Found!);
            if (client is null && attempt.Found!.Service.Registration is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, SignInCodes.Sentence(SignInCodes.WantsClientId));
            }

            // From here on a second press finds nothing to answer.
            attempt.Step = ConnectionSignInStep.Opening;
        }

        Begin(attempt, () => SignInAsync(attempt, attempt.Found!, client), isWhole: true);
        return ConnectionChange.Done;
    }

    public async Task<ConnectionChange> SetClientIdAsync(ConnectionRef connection, string question, string clientId, CancellationToken cancellationToken)
    {
        string id = clientId.Trim();
        if (id.Length > ConnectionSignInQuestion.MostClientIdCharacters || (id.Length > 0 && !SignInDocuments.IsClientId(id)))
        {
            return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "A client id has at most 512 characters, and none that can't be seen or is outside ASCII.");
        }

        Attempt? attempt;
        lock (_gate)
        {
            attempt = Asking(connection, question);
        }

        if (attempt is null)
        {
            return new ConnectionChange(ConnectionChangeOutcome.Gone);
        }

        await parts.Kept.SetClientIdAsync(connection, id.Length == 0 ? null : new SignInClientId(id, attempt.Found!.Server.Text, attempt.Found.Service.Issuer), cancellationToken).ConfigureAwait(false);
        return ConnectionChange.Done;
    }

    /// <summary>Whether a file has the connection, or can't say.</summary>
    public async Task<bool> IsThereAsync(ConnectionRef connection, CancellationToken cancellationToken) =>
        await parts.Current(connection, cancellationToken).ConfigureAwait(false) is { Now: not null } or { IsUnsure: true };

    /// <summary>Ends the sign-in of <paramref name="connection"/> if there is one, and completes once nothing of it goes on.</summary>
    /// <param name="code">One of <see cref="SignInCodes"/>.</param>
    public async Task<SignInEnd> EndAsync(Func<ConnectionRef, bool> connection, string code)
    {
        Attempt? attempt;
        lock (_gate)
        {
            attempt = _now is Attempt now && connection(now.Connection.Ref) ? now : null;
        }

        if (attempt is null)
        {
            return SignInEnd.None;
        }

        await StopAsync(attempt, code).ConfigureAwait(false);
        lock (_gate)
        {
            return attempt.IsKept ? SignInEnd.TooLate : SignInEnd.Ended;
        }
    }

    /// <summary>Forgets why the last sign-in ended, for connections that are gone: one of the same name later isn't theirs.</summary>
    public void Forget(Func<ConnectionRef, bool> gone)
    {
        lock (_gate)
        {
            foreach (ConnectionRef each in _ended.Keys.Where(gone).ToArray())
            {
                _ended.Remove(each);
            }
        }
    }

    private Attempt? Asking(ConnectionRef connection, string question) =>
        _now is { Step: ConnectionSignInStep.Asking, Reason: null } now && now.Connection.Ref == connection && now.Id == question ? now : null;

    /// <summary>The user's own id, when it is for this address and this service (AC-8).</summary>
    private SignInClientId? ClientOf(Attempt attempt, SignInFound found) =>
        parts.Kept.StandingOf(attempt.Connection).Kept?.Client is SignInClientId client && client.Address == found.Server.Text && client.Issuer == found.Service.Issuer ? client : null;

    // --- its course

    /// <summary>Has <paramref name="work"/> be what the sign-in does. An exception of it ends the sign-in, and so does its end once there is nothing more to ask.</summary>
    /// <param name="isWhole">The sign-in is over when <paramref name="work"/> is; without it, work that went well leaves it to the user's answer or <see cref="StopAsync"/>.</param>
    private void Begin(Attempt attempt, Func<Task> work, bool isWhole)
    {
        lock (_gate)
        {
            // As one, so that work which is over at once and followed by the next doesn't take its place.
            attempt.Work = Task.Run(async () =>
            {
                string? code = await CourseAsync(work).ConfigureAwait(false);
                if (isWhole || code is not null)
                {
                    Finish(attempt, code);
                }

                Changed?.Invoke();
            });
        }

        Changed?.Invoke();
    }

    /// <summary>Null when it went well.</summary>
    private async Task<string?> CourseAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
            return null;
        }
        catch (SignInException refused)
        {
            return refused.Code;
        }
        catch (OperationCanceledException)
        {
            return SignInCodes.Cancelled;
        }
        catch (Exception failure)
        {
            // Its text can have anything in it.
            Failed(parts.Logger, failure.GetType().Name);
            return ConnectionChanges.IsNotSaved(failure) ? SignInCodes.NotSaved : SignInCodes.NotReached;
        }
    }

    /// <param name="code">Null when the user is signed in.</param>
    private void Finish(Attempt attempt, string? code)
    {
        // Before anybody is told that it is over. It can come twice.
        attempt.Follower?.Dispose();
        lock (_gate)
        {
            if (!ReferenceEquals(_now, attempt))
            {
                return;
            }

            _now = null;
            code = code is null ? null : attempt.Reason ?? code;
            if (code is not (null or SignInCodes.Cancelled))
            {
                _ended[attempt.Connection.Ref] = code;
            }
        }

        Ended(parts.Logger, code ?? "done");
    }

    private async Task StopAsync(Attempt attempt, string code)
    {
        Task work;
        lock (_gate)
        {
            attempt.Reason ??= code;
            work = attempt.Work;
        }

        await attempt.Over.CancelAsync().ConfigureAwait(false);
        await work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // One that only waited for the user's press has nobody else to end it.
        Finish(attempt, code);
        Changed?.Invoke();
    }

    private void LooseLook(Attempt attempt) => _ = Task.Run(async () =>
    {
        if (await WhyOverAsync(attempt).ConfigureAwait(false) is string code)
        {
            await StopAsync(attempt, code).ConfigureAwait(false);
        }
    });

    /// <summary>
    /// Null while the connection is what the user began with: there, accepted, at the same address and with no key where the access goes. Else
    /// <see cref="SignInCodes.Changed"/>, or <see cref="SignInCodes.FileNotRead"/> when the file can't say.
    /// </summary>
    private async Task<string?> WhyOverAsync(Attempt attempt)
    {
        (ConnectionDefinition? now, bool isUnsure) = await NowAsync(attempt).ConfigureAwait(false);
        return now?.RunsAs(attempt.Connection) == true ? null : now is null && isUnsure ? SignInCodes.FileNotRead : SignInCodes.Changed;
    }

    private async Task<(ConnectionDefinition? Now, bool IsUnsure)> NowAsync(Attempt attempt)
    {
        try
        {
            return await parts.Current(attempt.Connection.Ref, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return (null, true);
        }
    }

    private async Task CheckAsync(Attempt attempt)
    {
        if (await WhyOverAsync(attempt).ConfigureAwait(false) is string code)
        {
            throw new SignInException(code);
        }

        attempt.Over.Token.ThrowIfCancellationRequested();
    }

    private void Go(Attempt attempt, ConnectionSignInStep step)
    {
        lock (_gate)
        {
            attempt.Step = step;
        }

        Changed?.Invoke();
    }

    private async Task ReadAsync(Attempt attempt)
    {
        SignInFound found = await parts.Web.FindAsync(attempt.Connection, attempt.Heard, attempt.Over.Token).ConfigureAwait(false);
        IReadOnlyList<string> granted = await parts.Kept.GrantedAsync(attempt.Connection, attempt.Over.Token).ConfigureAwait(false);
        await CheckAsync(attempt).ConfigureAwait(false);
        lock (_gate)
        {
            // Only what was allowed at this very service is asked for again: another one's names mean something else (AC-22).
            attempt.Granted = parts.Kept.StandingOf(attempt.Connection).Kept?.Issuer == found.Service.Issuer ? granted : [];
            string[] lasting = found.Service.OffersOfflineAccess ? [SignInRules.OfflineAccess] : [];
            attempt.Scopes = [.. (attempt.Heard is { WantsMore: true } ? attempt.Granted : []).Concat(found.Scopes).Concat(lasting).Distinct(StringComparer.Ordinal)];
            attempt.Found = found;
            attempt.Step = ConnectionSignInStep.Asking;
        }

        Changed?.Invoke();
    }

    private async Task SignInAsync(Attempt attempt, SignInFound found, SignInClientId? own)
    {
        CancellationToken over = attempt.Over.Token;
        await CheckAsync(attempt).ConfigureAwait(false);
        SignInSecrets secrets = new();
        SignInClient client;
        SignInAnswer answer;
        string returnAddress;
        using (CancellationTokenSource limit = new(ConnectionLimits.SignIn, parts.Time))
        {
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(over, limit.Token);
            try
            {
                await using ISignInPort port = parts.Web.Listen();
                string path = own is null ? secrets.Path : SignInRules.FixedReturnPath;
                returnAddress = string.Create(CultureInfo.InvariantCulture, $"http://{SignInRules.ReturnHost}:{port.Number}{path}");
                client = own is null ? await parts.Web.RegisterAsync(found, returnAddress, either.Token).ConfigureAwait(false) : new SignInClient(own.Id, null, SignInDocuments.NoSecret);
                SecretText page = SignInRules.PageAddress(found.Service.Page, client.Id, secrets, returnAddress, found.Resource, attempt.Scopes) ?? throw new SignInException(SignInCodes.PageTooLong);
                await CheckAsync(attempt).ConfigureAwait(false);
                Go(attempt, ConnectionSignInStep.Waiting);
                answer = await AnswerAsync(port, new SignInReturn(path, secrets.State, found.Service.Issuer, found.Service.NamesItself), page, either.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!over.IsCancellationRequested)
            {
                throw new SignInException(SignInCodes.TimedOut);
            }
        }

        Go(attempt, ConnectionSignInStep.Finishing);
        SignInTokens tokens = await parts.Web.ExchangeAsync(found, client, answer.Code ?? throw new SignInException(answer.Problem ?? SignInCodes.ServiceError), secrets.Verifier, returnAddress, over).ConfigureAwait(false);
        DateTimeOffset now = parts.Time.GetUtcNow();
        SignInEntry entry = new(found.Server.Text, found.Service.Issuer, found.Resource, client, found.Service.Token, tokens.Access)
        {
            RevocationAddress = found.Service.Revocation,
            Refresh = tokens.Refresh,
            Until = SignInEntry.UntilOf(tokens, now),
            Scopes = tokens.Scopes ?? attempt.Scopes,
            WasPrivate = found.WasPrivate,
            Since = now,
        };
        bool asksAnew;
        try
        {
            asksAnew = await KeepAsync(attempt, entry).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nobody has it.
            parts.Kept.Discard(entry, attempt.Connection.Ref);
            throw;
        }

        // The tools once more, for one that was asked about in between; and the file can have changed as the keychain took it.
        string? unasked = asksAnew ? await WhyNotAnewAsync(attempt).ConfigureAwait(false) : null;
        string? changed = await WhyOverAsync(attempt).ConfigureAwait(false);
        if (unasked is not null || changed == SignInCodes.Changed)
        {
            SetKept(attempt, false);
            await parts.Kept.SignOutAsync(attempt.Connection.Ref, CancellationToken.None).ConfigureAwait(false);
        }

        if ((unasked ?? changed) is string code)
        {
            throw new SignInException(code);
        }

        parts.Servers.ValuesChanged(attempt.Connection.Ref);
        await parts.Servers.RestartAsync(attempt.Connection.Ref, cutOffCalls: false, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The port waits before the browser opens, so that no answer comes too soon.</summary>
    private async Task<SignInAnswer> AnswerAsync(ISignInPort port, SignInReturn expected, SecretText page, CancellationToken cancellationToken)
    {
        Task<SignInAnswer> answering = port.AnswerAsync(expected, cancellationToken);

        // The system may ask which browser, and nobody can end that but the user. So it is waited for no longer than the answer, which ends with the sign-in.
        Task<bool> opening = parts.Opener.OpenAsync(page, cancellationToken);
        _ = opening.ContinueWith(static done => _ = done.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        await Task.WhenAny(answering, opening).ConfigureAwait(false);
        if (opening.IsCompleted && !await opening.ConfigureAwait(false))
        {
            await port.DisposeAsync().ConfigureAwait(false);
            await ((Task)answering).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw new SignInException(SignInCodes.NoBrowser);
        }

        return await answering.ConfigureAwait(false);
    }

    /// <summary>
    /// A project's tools that are on Allow ask once more when the access is another than the user had when they set them (AC-27). That is put down before the access is
    /// there, so none is used with it unasked, and must be again after, for one that was asked about in between. No call waits for a prompt of the keychain's meanwhile.
    /// </summary>
    /// <returns>Whether they are to ask once more.</returns>
    private async Task<bool> KeepAsync(Attempt attempt, SignInEntry entry)
    {
        ConnectionRef connection = attempt.Connection.Ref;
        bool isAnother = parts.Kept.StandingOf(attempt.Connection).Kept is not { HasEntry: true } kept || kept.Issuer != entry.Issuer || entry.Scopes.Except(attempt.Granted, StringComparer.Ordinal).Any();
        bool asksAnew = !connection.IsUsers && isAnother;
        if (asksAnew && await WhyNotAnewAsync(attempt).ConfigureAwait(false) is string code)
        {
            throw new SignInException(code);
        }

        await CheckAsync(attempt).ConfigureAwait(false);
        SecretStoreProblem problem = await parts.Kept.KeepAsync(connection, entry, connection.ProjectId is string project ? parts.ProjectName(project) : null, IsWanted, attempt.Over.Token).ConfigureAwait(false);
        if (problem != SecretStoreProblem.None)
        {
            throw new SignInException(SignInCodes.NotKept);
        }

        SetKept(attempt, true);
        return asksAnew;

        // Whichever is first counts, this or what ends the sign-in: both are said under the lock.
        bool IsWanted()
        {
            lock (_gate)
            {
                return attempt.IsKept = attempt.Reason is null;
            }
        }
    }

    private void SetKept(Attempt attempt, bool isKept)
    {
        lock (_gate)
        {
            attempt.IsKept = isKept;
        }
    }

    /// <summary>Has the tools that are on Allow ask once more. Null when they do; else why nobody can say that they do.</summary>
    private async Task<string?> WhyNotAnewAsync(Attempt attempt)
    {
        (ConnectionDefinition? now, bool isUnsure) = await NowAsync(attempt).ConfigureAwait(false);
        if (now is null)
        {
            return isUnsure ? SignInCodes.FileNotRead : SignInCodes.Changed;
        }

        return await ConnectionChanges.SavedAsync(async () =>
        {
            await parts.Tools.ReplaceAsync(now, () => Task.FromResult(ConnectionChange.Done), CancellationToken.None).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false) ? null : SignInCodes.NotSaved;
    }

    // --- what the user is asked (AC-10, AC-27)

    private ConnectionSignInQuestion Question(Attempt attempt, SignInFound found, ConnectionDefinition now)
    {
        WebAddress service = SignInRules.ReadIssuer(found.Service.Issuer)!;
        KeptSignIn? kept = parts.Kept.StandingOf(attempt.Connection).Kept;
        SignInClientId? own = ClientOf(attempt, found);

        // Several services can share a host, so the whole address counts; one that is only written in another way is the same.
        WebAddress? last = SignInRules.ReadIssuer(kept?.LastIssuer) is WebAddress before && before.Text != service.Text ? before : null;
        return new ConnectionSignInQuestion(
            attempt.Id, Shown(found.Server), Shown(service), [.. attempt.Scopes.Select(scope => new ConnectionSignInScope(HiddenCharacters.Replace(scope), !attempt.Granted.Contains(scope, StringComparer.Ordinal)))])
        {
            ServiceAddress = service.Text,
            Page = SignInRules.IsOnSameSite(found.Service.Page, service) ? null : Shown(found.Service.Page),
            HostsDiffer = !SignInRules.IsOnSameSite(service, found.Server) || !SignInRules.IsOnSameSite(found.Service.Page, found.Server),
            Lasts = attempt.Scopes.Contains(SignInRules.OfflineAccess, StringComparer.Ordinal),
            ForAllOf = found.IsForMore ? SignInRules.ReadAddress(found.Resource)?.Text : null,
            LastService = last is null ? null : Shown(last),
            LastServiceAddress = last?.Text,
            ProjectName = attempt.Connection.ProjectId is string project && parts.ProjectName(project) is string name ? HiddenCharacters.Replace(name) : null,
            ToolsOnAllow = now.Tools.Count(tool => tool.Value == ConnectionSwitch.Allow),
            Agents = now.Agents.Count + now.ProjectAgents.Count,
            WantsClientId = own is null && found.Service.Registration is null,
            ClientId = own is not null ? ConnectionClientIdUse.Used : kept?.Client is not null ? ConnectionClientIdUse.ForAnother : ConnectionClientIdUse.None,
        };
    }

    /// <summary>A service by its name, for the page; null for one that can't be read.</summary>
    public static ConnectionSite? Shown(string? issuer) => SignInRules.ReadIssuer(issuer) is WebAddress address ? Shown(address) : null;

    private static ConnectionSite Shown(WebAddress address)
    {
        string port = address.Port == HttpsPort ? string.Empty : string.Create(CultureInfo.InvariantCulture, $":{address.Port}");
        return new ConnectionSite(address.Host + port) { ReadableHost = address.ReadableHost is string readable ? readable + port : null };
    }

    [LoggerMessage(EventId = 9042, Level = LogLevel.Information, Message = "A sign-in ended: {Outcome}")]
    private static partial void Ended(ILogger logger, string outcome);

    [LoggerMessage(EventId = 9043, Level = LogLevel.Warning, Message = "A sign-in failed: {Failure}")]
    private static partial void Failed(ILogger logger, string failure);
}
