using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>The page's side of signing in (feature 0043): the user's presses, and how each connection's sign-in stands.</summary>
internal sealed class ConnectionSignInService(SignInAttempts attempts, SignIns kept, ConnectionChanges changes, IConnectionServers servers) : IConnectionSignIn
{
    public Task<ConnectionChange> StartAsync(ConnectionRef connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return changes.MakeAsync("sign in", () => attempts.StartAsync(connection, cancellationToken), cancellationToken);
    }

    public Task<ConnectionChange> OpenBrowserAsync(ConnectionRef connection, string question, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(question);
        return changes.MakeAsync("open browser", () => Task.FromResult(attempts.OpenBrowser(connection, question)), cancellationToken);
    }

    /// <summary>Takes no turn with the changes: whatever waits for one, this ends at once what can be ended.</summary>
    public async Task<ConnectionChange> CancelAsync(ConnectionRef connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return await attempts.EndAsync(each => each == connection, SignInCodes.Cancelled).WaitAsync(cancellationToken).ConfigureAwait(false) switch
        {
            SignInEnd.None => new ConnectionChange(ConnectionChangeOutcome.Gone),
            SignInEnd.TooLate => new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "The access was kept already, so you are signed in. Sign out to end that."),
            _ => ConnectionChange.Done,
        };
    }

    public Task<ConnectionChange> SetClientIdAsync(ConnectionRef connection, string question, string clientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(clientId);
        return changes.MakeAsync("client id", () => attempts.SetClientIdAsync(connection, question, clientId, cancellationToken), cancellationToken);
    }

    public async Task<ConnectionChange> SignOutAsync(ConnectionRef connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        // From the press on, and not only from its turn: another change can be waiting for the user's answer to the keychain.
        SignIns.Leaving leaving = kept.Withhold(connection);
        try
        {
            return await SignOutAsync(connection, leaving, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            kept.CountAgain(leaving);
        }
    }

    private Task<ConnectionChange> SignOutAsync(ConnectionRef connection, SignIns.Leaving leaving, CancellationToken cancellationToken) =>
        changes.MakeAsync("sign out", async () =>
        {
            await attempts.EndAsync(each => each == connection, SignInCodes.Cancelled).ConfigureAwait(false);
            if (kept.All.FirstOrDefault(each => each.Connection == connection) is not { } row || !(row.HasEntry || row.Owed || row.Client is not null))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            bool isThere = await attempts.IsThereAsync(connection, cancellationToken).ConfigureAwait(false);
            SecretStoreProblem problem = isThere ? await kept.SignOutAsync(connection, cancellationToken, leaving).ConfigureAwait(false) : await kept.ForgetAsync(connection, leaving: leaving).ConfigureAwait(false);
            if (servers.Statuses.Any(status => status.Definition.Ref == connection))
            {
                // What it said with the access goes with it.
                await servers.EndAsync(connection, forget: false, CancellationToken.None).ConfigureAwait(false);
                servers.Excuse(connection, ConnectionCodes.Ended);
            }

            return problem == SecretStoreProblem.None ? ConnectionChange.Done : NotDeleted(problem);
        }, cancellationToken);

    public static ConnectionChange NotDeleted(SecretStoreProblem problem) =>
        new(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete the access, so it is still there. Nothing is sent it.", problem);

    /// <summary>For a web server's row; null for one Saffron runs.</summary>
    public ConnectionSignInRow? RowOf(ConnectionDefinition connection)
    {
        if (connection.Web is null)
        {
            return null;
        }

        // The attempt first: what it kept is there before it is over, so no row says that it is over and that nothing came of it.
        (ConnectionSignInAttempt? attempt, string? ended) = attempts.Of(connection);
        SignInStanding standing = kept.StandingOf(connection);
        KeptSignIn? now = standing.Kept?.Address == connection.Web.Address.Text ? standing.Kept : null;
        ConnectionSignInState state = standing.IsUsable ? ConnectionSignInState.SignedIn
            : now is { HasEntry: true, Owed: false } ? ConnectionSignInState.Again
            : now is { Needed: true } or { Owed: true } || standing.Heard is not null ? ConnectionSignInState.Needed
            : ConnectionSignInState.NotAskedFor;
        string? not = SignInRules.WhyNot(connection);
        bool wantsMore = standing is { IsUsable: true, Heard.WantsMore: true };
        return new ConnectionSignInRow(state)
        {
            CanStart = not is null && (wantsMore || state is ConnectionSignInState.Needed or ConnectionSignInState.Again),
            WhyNot = not is not null && standing.Heard is { ResourceMetadata: not null } ? SignInCodes.Sentence(not) : null,
            Service = SignInAttempts.Shown(now?.Issuer),
            Since = now?.Since,
            IsOnlyUntilClosed = standing.IsOnlyUntilClosed,
            WantsMore = wantsMore,
            WasDeletedForAddress = standing.Notice is { AddressChanged: true },
            MayCountAt = SignInAttempts.Shown(standing.Notice?.MayCountAt),
            Problem = ended is null ? null : SignInCodes.Sentence(ended),
            ProblemCode = ended,
            Attempt = attempt,
        };
    }

    /// <summary>What is kept of sign-ins nothing uses, and what may still count at a service of connections that are gone.</summary>
    /// <param name="isThere">Whether there is such a connection, as far as anybody can say.</param>
    /// <param name="projectName">A project's name by its stored id.</param>
    public IReadOnlyList<ConnectionSignInLeft> Left(Func<ConnectionRef, bool> isThere, Func<string, string?> projectName)
    {
        IReadOnlyList<KeptSignIn> all = kept.All;
        IReadOnlyList<(ConnectionRef Connection, SignInNotice Notice)> notices = kept.Notices;
        return
        [
            .. all.Where(each => each.Owed || (!isThere(each.Connection) && (each.HasEntry || each.Client is not null))).Select(each => each.Connection)
                .Union(notices.Where(each => each.Notice.MayCountAt is not null && !isThere(each.Connection)).Select(each => each.Connection))
                .Select(connection =>
                {
                    KeptSignIn? row = all.FirstOrDefault(each => each.Connection == connection);
                    string? name = row?.ProjectName ?? (connection.ProjectId is string project ? projectName(project) : null);
                    return new ConnectionSignInLeft(connection, IsKept: row is not null)
                    {
                        ProjectName = name is null ? null : HiddenCharacters.Replace(name),
                        MayCountAt = SignInAttempts.Shown(notices.FirstOrDefault(each => each.Connection == connection).Notice?.MayCountAt),
                    };
                })
                .OrderBy(left => left.Connection.Id, StringComparer.Ordinal),
        ];
    }
}
