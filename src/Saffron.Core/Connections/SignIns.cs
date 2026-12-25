using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>What the database has of one connection's sign-in (feature 0043, AC-16): no token, no scope and nothing the service gave.</summary>
/// <param name="Address">The connection's address all but the client id is about; null when there is nothing about one.</param>
/// <param name="HasEntry">The keychain has the entry, or may.</param>
/// <param name="Owed">Its deletion was asked for: it is used for nothing any more, and stays on the list until the keychain has let it go.</param>
/// <param name="Needed">The server's last answer asked for a sign-in, and what is kept, if anything, is no good for it.</param>
internal sealed record KeptSignIn(ConnectionRef Connection, string? Address, bool HasEntry, bool Owed, bool Needed)
{
    /// <summary>The service signed in to, and when.</summary>
    public string? Issuer { get; init; }

    public DateTimeOffset? Since { get; init; }

    /// <summary>The service of the last sign-in, which stays after Sign out (AC-10).</summary>
    public string? LastIssuer { get; init; }

    /// <summary>The id the user has at a service, with the connection's address and the service it is for (AC-8).</summary>
    public SignInClientId? Client { get; init; }

    /// <summary>For a project's connection, the project's name when the user signed in.</summary>
    public string? ProjectName { get; init; }

    public override string ToString() => nameof(KeptSignIn);
}

internal sealed record SignInClientId(string Id, string Address, string Issuer)
{
    public override string ToString() => nameof(SignInClientId);
}

/// <summary>What the page is told of what became of an access, until Saffron ends or the user signs in again. Nothing of it is kept.</summary>
/// <param name="AddressChanged">The access was deleted as the connection's address is another.</param>
/// <param name="MayCountAt">The service that may still count an access Saffron deleted; null for none.</param>
internal sealed record SignInNotice(bool AddressChanged, string? MayCountAt)
{
    public override string ToString() => nameof(SignInNotice);
}

/// <summary>How a connection's sign-in stands, for the page.</summary>
internal sealed record SignInStanding(KeptSignIn? Kept, bool IsUsable, bool IsOnlyUntilClosed, SignInChallenge? Heard, SignInNotice? Notice)
{
    public override string ToString() => nameof(SignInStanding);
}

/// <summary>
/// What the user signed in to (feature 0043, AC-16 to AC-22): the entry in the keychain, one for each connection, and in the database that there is one. An entry says
/// itself what it is for and is sent to nothing else. A renewal belongs to the entry it began with: when that is gone or another by then, its answer is dropped.
/// Nothing here opens a browser or a port. A token is never logged.
/// </summary>
/// <param name="current">The connection as its file has it now, when that counts; and whether the file can't say.</param>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed partial class SignIns(
    ISecretStore secrets, IThreadStore store, ISignInWeb web, Func<ConnectionRef, CancellationToken, Task<(ConnectionDefinition? Now, bool IsUnsure)>> current, TimeProvider time, ILogger<SignIns> logger) : IConnectionTokens
{
    public const string SecretKind = "connection-sign-in";
    public const string SettingPrefix = "connections.signin.";

    // One change of the keychain and the database at a time. No file is read while it is held, but the keychain can be asking the user, for as long as they like: whatever
    // must hold from the first moment is said before its turn (see _leaving).
    private readonly SemaphoreSlim _one = new(1, 1);

    // Guards what is below it.
    private readonly Lock _gate = new();
    private readonly Dictionary<ConnectionRef, KeptSignIn> _kept = [];
    private readonly Dictionary<ConnectionRef, Live> _live = [];
    private readonly Dictionary<ConnectionRef, (Live Of, Task<string?> Task)> _renewals = [];
    private readonly Dictionary<ConnectionRef, (string Address, SignInChallenge Challenge)> _heard = [];
    private readonly Dictionary<ConnectionRef, SignInNotice> _notices = [];
    private readonly HashSet<Task> _loose = [];

    // The accesses that are to be deleted once it is their turn: used for nothing from here on.
    private readonly List<Leaving> _leaving = [];

    /// <summary>One entry as it is used. Another object for each: whoever had the one before has another.</summary>
    private sealed class Live(SignInEntry entry)
    {
        public SignInEntry Entry { get; } = entry;

        /// <summary>The server took it once, or it was kept from an earlier run: only then is a 401 its age and not its worth (AC-18).</summary>
        public bool IsProven { get; set; }

        /// <summary>The keychain doesn't have it.</summary>
        public bool IsOnlyHere { get; init; }

        public override string ToString() => nameof(Live);
    }

    /// <summary>One that is to be deleted.</summary>
    /// <param name="only">Null, or the row this was decided on: another that takes its place stays.</param>
    internal sealed class Leaving(ConnectionRef connection, KeptSignIn? only)
    {
        public ConnectionRef Connection { get; } = connection;

        public KeptSignIn? Only { get; } = only;
    }

    /// <summary>Something the page shows is another.</summary>
    public event Action? Changed;

    public static SecretKey KeyOf(ConnectionRef connection) => new(SecretKind, IdOf(connection));

    /// <summary>The connection as its file has it now, when that counts; and whether the file can't say.</summary>
    public static async Task<(ConnectionDefinition? Now, bool IsUnsure)> CurrentAsync(ConnectionFiles files, ConnectionRef connection, CancellationToken cancellationToken)
    {
        ConnectionsRead read = await files.ReadAsync(connection.ProjectId, cancellationToken).ConfigureAwait(false);
        return (read.Find(connection), read.Explains(connection));
    }

    /// <summary>Saffron closes: a renewal under way is given its time, as the service may take the old refresh token once only.</summary>
    public async Task EndAsync()
    {
        Task[] renewals;
        lock (_gate)
        {
            renewals = [.. _renewals.Values.Select(each => each.Task)];
        }

        await Task.WhenAll(renewals).WaitAsync(ConnectionLimits.Quit, time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private static string IdOf(ConnectionRef connection) => $"{ConnectionScope.Of(connection)}/{connection.Id}";

    public IReadOnlyList<KeptSignIn> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _kept.Values];
            }
        }
    }

    /// <summary>What may still count somewhere, of connections there are and of some that are gone.</summary>
    public IReadOnlyList<(ConnectionRef Connection, SignInNotice Notice)> Notices
    {
        get
        {
            lock (_gate)
            {
                return [.. _notices.Select(each => (each.Key, each.Value))];
            }
        }
    }

    /// <summary>Reads what is kept, at the engine's start. A row that can't be read is one to be deleted: the keychain may have its entry.</summary>
    /// <returns>How many say nothing at all.</returns>
    public async Task<int> LoadAsync(CancellationToken cancellationToken)
    {
        int unreadable = 0;
        foreach ((string setting, string json) in await store.ReadSettingsAsync(SettingPrefix, cancellationToken).ConfigureAwait(false))
        {
            if (Named(setting[SettingPrefix.Length..]) is not ConnectionRef connection)
            {
                unreadable++;
                continue;
            }

            lock (_gate)
            {
                _kept[connection] = Parse(connection, json) ?? new KeptSignIn(connection, null, HasEntry: true, Owed: true, Needed: false);
            }
        }

        return unreadable;
    }

    // --- as it is used (IConnectionTokens)

    public async Task<ConnectionTokenRead> ReadAsync(ConnectionDefinition connection, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (SignInRules.WhyNot(connection) is not null)
        {
            return Nothing;
        }

        if (Kept(connection.Ref) is { HasEntry: true } kept && kept.Address != connection.Web!.Address.Text)
        {
            await ReviewAsync(connection.Ref, cancellationToken).ConfigureAwait(false);
        }

        (Live? live, string? problem) = await LiveAsync(connection, prompt, cancellationToken).ConfigureAwait(false);
        if (live is not null && (live.Entry.Until <= time.GetUtcNow() || IsOnItsWayOut(connection.Ref, live)))
        {
            problem = await RenewedAsync(connection, live, cancellationToken).ConfigureAwait(false);
            live = problem is null && Usable(connection.Ref) is Live renewed && IsFor(renewed, connection) ? renewed : null;
            problem ??= live is null ? ConnectionCodes.MustSignIn : null;
        }

        if (live is not null)
        {
            return new ConnectionTokenRead(new ConnectionToken(live.Entry.Access, live.Entry.Address, live), null);
        }

        // The user's own press asks a server that wants a sign-in all the same: it may have changed its mind, and it says what it wants.
        problem ??= IsNeeded(connection) ? ConnectionCodes.MustSignIn : null;
        return problem == ConnectionCodes.MustSignIn && prompt == SecretPrompt.Allowed ? Nothing : new ConnectionTokenRead(null, problem);
    }

    private static ConnectionTokenRead Nothing { get; } = new(null, null);

    public ConnectionToken? Here(ConnectionDefinition connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return StandingOf(connection).IsUsable && Of(connection.Ref) is Live live && !(live.Entry.Until <= time.GetUtcNow()) ? new ConnectionToken(live.Entry.Access, live.Entry.Address, live) : null;
    }

    public async Task WorkedAsync(ConnectionDefinition connection, ConnectionToken? token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (token?.Of is Live live)
        {
            live.IsProven = true;
            return;
        }

        bool wasAsked;
        lock (_gate)
        {
            // It goes without a sign-in, whatever it said before.
            wasAsked = _heard.Remove(connection.Ref);
        }

        if (wasAsked)
        {
            Changed?.Invoke();
        }

        if (IsNeeded(connection))
        {
            await TryAloneAsync(() => Kept(connection.Ref) is { HasEntry: false, Needed: true } kept ? WriteAsync(kept with { Needed = false }) : Task.CompletedTask).ConfigureAwait(false);
        }
    }

    public async Task<string> RefusedAsync(ConnectionDefinition connection, ConnectionToken? token, bool isForbidden, SignInChallenge? challenge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Hear(connection, challenge);
        if (SignInRules.WhyNot(connection) is not null)
        {
            Changed?.Invoke();
            return NoConnectionTokens.Asked(challenge);
        }

        if (token?.Of is not Live sent)
        {
            string code = NoConnectionTokens.Asked(challenge);
            if (code == ConnectionCodes.WantsSignIn)
            {
                await NeedAsync(connection, null).ConfigureAwait(false);
            }

            Changed?.Invoke();
            return code;
        }

        if (isForbidden)
        {
            // It is known who asks: another access of the same kind changes nothing, so none is asked for (AC-22).
            sent.IsProven = true;
            Changed?.Invoke();
            return challenge is { WantsMore: true } ? ConnectionCodes.WantsMoreAccess : ConnectionCodes.AccessRefused;
        }

        if (!ReferenceEquals(Of(connection.Ref), sent))
        {
            // It was renewed, replaced or deleted since this was sent: nothing is to be renewed for it (AC-18).
            return Of(connection.Ref) is null ? ConnectionCodes.MustSignIn : ConnectionCodes.AccessRenewed;
        }

        if (!sent.IsProven || sent.Entry.Refresh is null)
        {
            await NeedAsync(connection, sent).ConfigureAwait(false);
            return ConnectionCodes.MustSignIn;
        }

        return await RenewedAsync(connection, sent, cancellationToken).ConfigureAwait(false) ?? ConnectionCodes.AccessRenewed;
    }

    /// <summary>What the server asks for is remembered while Saffron runs. That it wants more than was allowed stays so until the user signs in again (AC-22).</summary>
    private void Hear(ConnectionDefinition connection, SignInChallenge? challenge)
    {
        if (challenge is null || connection.Web is not ConnectionWeb site)
        {
            return;
        }

        lock (_gate)
        {
            if (challenge.WantsMore || !(_heard.TryGetValue(connection.Ref, out (string Address, SignInChallenge Challenge) before) && before.Address == site.Address.Text && before.Challenge.WantsMore))
            {
                _heard[connection.Ref] = (site.Address.Text, challenge);
            }
        }
    }

    /// <summary>The entry that may be sent for <paramref name="connection"/>, from the keychain when it isn't here yet.</summary>
    private async Task<(Live? Live, string? Problem)> LiveAsync(ConnectionDefinition connection, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        KeptSignIn? kept;
        lock (_gate)
        {
            kept = _kept.GetValueOrDefault(connection.Ref);
            if (kept is not { HasEntry: true, Owed: false } || IsLeaving(connection.Ref) || kept.Address != connection.Web!.Address.Text)
            {
                return (null, null);
            }

            if (_live.TryGetValue(connection.Ref, out Live? here))
            {
                // Its own address counts: the row is of before when the database didn't take the one of this access.
                return (kept.Needed && !here.IsOnlyHere) || !IsFor(here, connection) ? (null, null) : (here, null);
            }

            if (kept.Needed)
            {
                return (null, null);
            }
        }

        SecretReadResult read = await secrets.GetAsync(KeyOf(connection.Ref), prompt, cancellationToken).ConfigureAwait(false);
        if (read is SecretUnavailable)
        {
            return (null, ConnectionCodes.AccessNotRead);
        }

        if (read is not SecretFound { Value: SecretText text } || SignInEntry.Read(text) is not SignInEntry entry || entry.Address != kept.Address || entry.Issuer != kept.Issuer)
        {
            // Someone deleted it in the keychain, or it is of a sign-in that was cut short.
            await TryAloneAsync(() => ReferenceEquals(Kept(connection.Ref), kept) ? WriteAsync(kept with { Needed = true }) : Task.CompletedTask).ConfigureAwait(false);
            return (null, null);
        }

        lock (_gate)
        {
            if (!_live.TryGetValue(connection.Ref, out Live? live) && ReferenceEquals(_kept.GetValueOrDefault(connection.Ref), kept))
            {
                _live[connection.Ref] = live = new Live(entry) { IsProven = true };
            }

            // Null when the user signed out while the keychain was asked; another when they signed in again.
            return (live is not null && !IsLeaving(connection.Ref) && IsFor(live, connection) ? live : null, null);
        }
    }

    private static bool IsFor(Live live, ConnectionDefinition connection) => live.Entry.Address == connection.Web?.Address.Text;

    /// <summary>Under the lock: the access is to be deleted, and waits for its turn.</summary>
    private bool IsLeaving(ConnectionRef connection) =>
        _leaving.Exists(each => each.Connection == connection && (each.Only is null || ReferenceEquals(each.Only, _kept.GetValueOrDefault(connection))));

    /// <summary>What may be sent now: nothing of what is to be deleted.</summary>
    private Live? Usable(ConnectionRef connection)
    {
        lock (_gate)
        {
            return IsLeaving(connection) ? null : _live.GetValueOrDefault(connection);
        }
    }

    private Live? Of(ConnectionRef connection)
    {
        lock (_gate)
        {
            return _live.GetValueOrDefault(connection);
        }
    }

    private KeptSignIn? Kept(ConnectionRef connection)
    {
        lock (_gate)
        {
            return _kept.GetValueOrDefault(connection);
        }
    }

    /// <summary>
    /// The server refused <paramref name="live"/> already and it is being renewed, or was by now, so another request with it would only be refused too. A renewal that has
    /// put another there, and is about to end, says nothing of that one.
    /// </summary>
    private bool IsOnItsWayOut(ConnectionRef connection, Live live)
    {
        lock (_gate)
        {
            return !ReferenceEquals(_live.GetValueOrDefault(connection), live) || (_renewals.TryGetValue(connection, out (Live Of, Task<string?> Task) under) && ReferenceEquals(under.Of, live));
        }
    }

    /// <summary>The server's last answer asked for a sign-in, or the user signed out and the keychain has it still (AC-20).</summary>
    private bool IsNeeded(ConnectionDefinition connection)
    {
        lock (_gate)
        {
            return _kept.GetValueOrDefault(connection.Ref) is KeptSignIn kept && (kept.Needed || kept.Owed || IsLeaving(connection.Ref)) && kept.Address == connection.Web!.Address.Text;
        }
    }

    /// <summary>The user has to sign in: <paramref name="sent"/> is no good, or there is none. Only while that is still so.</summary>
    private Task<bool> NeedAsync(ConnectionDefinition connection, Live? sent) => TryAloneAsync(async () =>
    {
        KeptSignIn? kept = Kept(connection.Ref);
        string address = connection.Web!.Address.Text;
        if (!ReferenceEquals(Of(connection.Ref), sent) || (kept is not null && (kept.Owed || (kept.HasEntry && kept.Address != address))))
        {
            return;
        }

        bool isSaid = kept is { Needed: true } && kept.Address == address;
        KeptSignIn needed = (kept ?? new KeptSignIn(connection.Ref, address, HasEntry: false, Owed: false, Needed: true)) with { Address = address, Needed = true };
        lock (_gate)
        {
            // As one, and before the database is asked: a request in between would else have the keychain give the refused access again, as one that worked before.
            _live.Remove(connection.Ref);
            if (!isSaid)
            {
                _kept[connection.Ref] = needed;
            }
        }

        if (!isSaid)
        {
            await WroteAsync(needed).ConfigureAwait(false);
        }
    });

    // --- renewal (AC-18)

    /// <summary>Waits for the one renewal of <paramref name="live"/>, which whoever stops waiting doesn't stop.</summary>
    /// <returns>Null when there is a new access; else what to say of the request.</returns>
    private async Task<string?> RenewedAsync(ConnectionDefinition connection, Live live, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task<string?> renewal;
            bool isIts;
            lock (_gate)
            {
                if (IsLeaving(connection.Ref))
                {
                    return ConnectionCodes.MustSignIn;
                }

                if (!ReferenceEquals(_live.GetValueOrDefault(connection.Ref), live))
                {
                    return _live.ContainsKey(connection.Ref) ? null : ConnectionCodes.MustSignIn;
                }

                if (!_renewals.TryGetValue(connection.Ref, out (Live Of, Task<string?> Task) under))
                {
                    under = (live, Task.Run(() => RenewAsync(connection, live), CancellationToken.None));
                    _renewals[connection.Ref] = under;
                }

                (isIts, renewal) = (ReferenceEquals(under.Of, live), under.Task);
            }

            string? problem = await renewal.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (isIts)
            {
                return problem;
            }
        }
    }

    private async Task<string?> RenewAsync(ConnectionDefinition connection, Live live)
    {
        string? problem;
        try
        {
            problem = await AskAnewAsync(connection, live).ConfigureAwait(false);
        }
        catch (Exception) when (Forgotten())
        {
            throw;
        }

        Forgotten();
        Renewed(logger, problem ?? "done");
        Changed?.Invoke();
        return problem;

        bool Forgotten()
        {
            lock (_gate)
            {
                _renewals.Remove(connection.Ref);
            }

            return false;
        }
    }

    private async Task<string?> AskAnewAsync(ConnectionDefinition connection, Live live)
    {
        if (!await StandsAsync(connection.Ref, live.Entry.Address).ConfigureAwait(false))
        {
            // A project's file that isn't what was accepted withholds the access: it isn't renewed either (AC-21).
            return ConnectionCodes.AccessNotRenewed;
        }

        SignInTokens tokens;
        using (CancellationTokenSource limit = new(ConnectionLimits.SignInAnswer, time))
        {
            try
            {
                tokens = await web.RenewAsync(live.Entry, connection.Ref.IsUsers, limit.Token).ConfigureAwait(false);
            }
            catch (SignInException refused) when (refused.IsLasting)
            {
                await NeedAsync(connection, live).ConfigureAwait(false);
                return Of(connection.Ref) is null ? ConnectionCodes.MustSignIn : null;
            }
            catch (Exception fault) when (fault is SignInException or OperationCanceledException)
            {
                return ConnectionCodes.AccessNotRenewed;
            }
        }

        bool stands = await StandsAsync(connection.Ref, live.Entry.Address).ConfigureAwait(false);
        SignInEntry entry = live.Entry.With(tokens, time.GetUtcNow());
        return await AloneAsync(async () =>
        {
            if (!stands || !ReferenceEquals(Of(connection.Ref), live) || Kept(connection.Ref) is not { HasEntry: true, Owed: false } kept)
            {
                // What it was for is gone, or is withheld, and what it gave is nobody's. The row is a second guard, which nothing reaches now: an access goes from here in
                // the same moment as its row says so.
                Discard(entry, connection.Ref);
                return !stands ? ConnectionCodes.AccessNotRenewed : Of(connection.Ref) is null ? ConnectionCodes.MustSignIn : null;
            }

            // In the keychain before it is used: some services take the old refresh token once, and never again.
            SecretStoreProblem problem = await secrets.SetAsync(KeyOf(connection.Ref), entry.ToText(), LabelOf(connection.Ref, kept.ProjectName), SecretPrompt.Never, CancellationToken.None).ConfigureAwait(false);
            bool isKept = problem == SecretStoreProblem.None;
            lock (_gate)
            {
                _live[connection.Ref] = new Live(entry) { IsOnlyHere = !isKept };
            }

            if (kept.Needed == isKept)
            {
                // What the keychain has is used up, so after this run the user signs in again.
                await TryAsync(() => WriteAsync(kept with { Needed = !isKept })).ConfigureAwait(false);
            }

            return null;
        }).ConfigureAwait(false);
    }

    /// <summary>The connection is still there, counts, and is at <paramref name="address"/>.</summary>
    private async Task<bool> StandsAsync(ConnectionRef connection, string address) =>
        (await current(connection, CancellationToken.None).ConfigureAwait(false)).Now is ConnectionDefinition now && SignInRules.WhyNot(now) is null && now.Web!.Address.Text == address;

    // --- the user's doing

    /// <summary>How <paramref name="connection"/>'s sign-in stands. Asks neither the keychain nor anybody.</summary>
    public SignInStanding StandingOf(ConnectionDefinition connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        string? address = connection.Web?.Address.Text;
        lock (_gate)
        {
            KeptSignIn? kept = _kept.GetValueOrDefault(connection.Ref);
            kept = kept is not null && IsLeaving(connection.Ref) ? kept with { Owed = true } : kept;
            Live? live = _live.GetValueOrDefault(connection.Ref);
            (string Address, SignInChallenge Challenge)? heard = _heard.TryGetValue(connection.Ref, out (string Address, SignInChallenge Challenge) said) && said.Address == address ? said : null;
            bool isUsable = kept is { HasEntry: true, Owed: false } && kept.Address == address && (live is null || IsFor(live, connection)) && (!kept.Needed || live is { IsOnlyHere: true });
            return new SignInStanding(kept, isUsable, isUsable && live is { IsOnlyHere: true }, heard?.Challenge, _notices.GetValueOrDefault(connection.Ref));
        }
    }

    /// <summary>
    /// What the user has allowed so far at <paramref name="issuer"/>, to show what a sign-in would add. Nothing when it can't be read, or was for another address or
    /// service, whose names mean something else (AC-22); nor for one that is to be deleted, or that isn't what its row says, which can be one the user never had.
    /// </summary>
    public async Task<IReadOnlyList<string>> GrantedAsync(ConnectionDefinition connection, string issuer, CancellationToken cancellationToken) =>
        Kept(connection.Ref) is { Owed: false } row && row.Issuer == issuer && await EntryOfAsync(connection.Ref, SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false) is SignInEntry entry
            && entry.Address == connection.Web?.Address.Text && entry.Issuer == issuer ? entry.Scopes : [];

    /// <summary>Keeps what the user just signed in to, in place of what was there (AC-21). When the keychain doesn't take it, what was there stays as it was.</summary>
    /// <param name="isWanted">
    /// Asked once, the moment the keychain has it: false when the user cancelled by then. It goes again and what was there is put back; only when that can't be done, so
    /// that the user would have neither, it is kept all the same.
    /// </param>
    /// <param name="cancellationToken">Ends the wait for the keychain, whose prompt can stay open for ever.</param>
    /// <returns>None once it is kept.</returns>
    /// <exception cref="StoreWriteException">The database doesn't take it: then the same holds.</exception>
    /// <exception cref="OperationCanceledException">The user cancelled in time. What was there before is as it was.</exception>
    public async Task<SecretStoreProblem> KeepAsync(ConnectionRef connection, SignInEntry entry, string? projectName, Func<bool> isWanted, CancellationToken cancellationToken)
    {
        SignInEntry? before = await EntryOfAsync(connection, SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
        return await AloneAsync(async () =>
        {
            // The one that is there by now: a renewal can have put another since the keychain was asked.
            before = Of(connection)?.Entry ?? before;
            KeptSignIn? kept = Kept(connection);
            bool replaces = kept is { HasEntry: true, Owed: false };
            KeptSignIn next = new(connection, entry.Address, HasEntry: true, Owed: false, Needed: true) { Issuer = entry.Issuer, Since = entry.Since, LastIssuer = entry.Issuer, Client = kept?.Client, ProjectName = projectName };
            if (!replaces)
            {
                // On the list before it is in the keychain, so there is none that Saffron doesn't know of.
                await WriteAsync(next).ConfigureAwait(false);
            }

            // Null when the wait for it was ended: then it can have taken it or not.
            SecretStoreProblem? problem = null;
            try
            {
                problem = await secrets.SetAsync(KeyOf(connection), entry.ToText(), LabelOf(connection, projectName), SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // As said.
            }

            if (problem is SecretStoreProblem refused and not SecretStoreProblem.None)
            {
                if (refused == SecretStoreProblem.Failed)
                {
                    // It may have it all the same.
                    await IsAsBeforeAsync(connection, entry, before, kept, next, refused).ConfigureAwait(false);
                }
                else if (!replaces)
                {
                    await TryAsync(() => RowBackAsync(connection, kept, next, null)).ConfigureAwait(false);
                }

                return refused;
            }

            if ((problem is null || !isWanted()) && await IsAsBeforeAsync(connection, entry, before, kept, next, problem).ConfigureAwait(false))
            {
                throw new OperationCanceledException(cancellationToken);
            }

            // The keychain has it. When the database doesn't say so, it is used until Saffron ends.
            await TryAsync(() => WriteAsync(next with { Needed = false })).ConfigureAwait(false);
            lock (_gate)
            {
                _live[connection] = new Live(entry) { IsOnlyHere = _kept.GetValueOrDefault(connection)?.Needed != false };
                _heard.Remove(connection);
                _notices.Remove(connection);
            }

            if (before is { Client.IsOwn: true })
            {
                Withdraw(before, connection, isTold: true);
            }

            return SecretStoreProblem.None;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="left">None: the keychain let go of whatever it had. Null: it never took the new one. Else it has one still, that or the one of before.</param>
    private Task RowBackAsync(ConnectionRef connection, KeptSignIn? before, KeptSignIn next, SecretStoreProblem? left) =>
        left is not (null or SecretStoreProblem.None) ? WriteAsync(next with { Owed = true, Issuer = before?.Issuer, Since = before?.Since, LastIssuer = before?.LastIssuer })
        : before is null ? DropAsync(connection)
        : WriteAsync(left is null || !before.Owed ? before : SignedOut(before));

    /// <summary>
    /// Has it all be as before a new entry that isn't to stay: the user cancelled as the keychain took it or was about to, or the keychain only said that it failed. No
    /// prompt opens for it: they have just ended one.
    /// </summary>
    /// <param name="answer">What the keychain said of the new one: None when it has it, null when the wait for it was ended.</param>
    /// <returns>False when the new one is there and can't be taken back without leaving the user with none.</returns>
    private async Task<bool> IsAsBeforeAsync(ConnectionRef connection, SignInEntry entry, SignInEntry? before, KeptSignIn? kept, KeptSignIn next, SecretStoreProblem? answer)
    {
        bool isTaken = answer == SecretStoreProblem.None;
        bool replaces = kept is { HasEntry: true, Owed: false };
        if (replaces && before is null && !kept!.Needed)
        {
            // The one of before could not be read, so it can't be put back, and isn't to be deleted unseen.
            if (isTaken)
            {
                return false;
            }

            SecretReadResult there = await secrets.GetAsync(KeyOf(connection), SecretPrompt.Never, CancellationToken.None).ConfigureAwait(false);
            if (there is SecretUnavailable { Problem: SecretStoreProblem.Locked } || (there is SecretFound { Value: SecretText text } && SignInEntry.Read(text)?.Access.Reveal() != entry.Access.Reveal()))
            {
                return true;
            }
        }

        SecretStoreProblem problem;
        if (replaces && before is not null)
        {
            problem = await secrets.SetAsync(KeyOf(connection), before.ToText(), LabelOf(connection, kept!.ProjectName), SecretPrompt.Never, CancellationToken.None).ConfigureAwait(false);
            if (problem == SecretStoreProblem.Locked && answer is null)
            {
                // It was locked all along: the prompt that was open was to unlock it, and the one of before is there still.
                problem = SecretStoreProblem.None;
            }
        }
        else
        {
            // Locked says here that it has one, this or one the user signed out of: then that stays on the list.
            problem = await secrets.DeleteAsync(KeyOf(connection), SecretPrompt.Never, CancellationToken.None).ConfigureAwait(false);
        }

        if (!replaces)
        {
            await TryAsync(() => RowBackAsync(connection, kept, next, problem)).ConfigureAwait(false);
            return true;
        }

        if (problem != SecretStoreProblem.None && isTaken)
        {
            return false;
        }

        if (problem != SecretStoreProblem.None || before is null)
        {
            lock (_gate)
            {
                // Nobody can say which one the keychain has: the one of before is used from here until Saffron ends, unless it was no good any more.
                if (before is not null && !kept!.Needed)
                {
                    _live[connection] = new Live(before) { IsProven = _live.GetValueOrDefault(connection)?.IsProven != false, IsOnlyHere = true };
                }
            }

            await TryAsync(() => WriteAsync(kept! with { Needed = true })).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Withdraws what a service gave and nobody keeps. With a client id of the user's some services would take back the access that stays with it, so then it isn't
    /// withdrawn, and the page says that it may still count.
    /// </summary>
    public void Discard(SignInEntry entry, ConnectionRef connection)
    {
        if (!entry.Client.IsOwn && Kept(connection) is { HasEntry: true, Owed: false })
        {
            Note(connection, notice => notice with { MayCountAt = entry.Issuer });
            return;
        }

        Withdraw(entry, connection, isTold: false);
    }

    /// <summary>The user's own id at a service (AC-8, AC-24); null to have none.</summary>
    public Task SetClientIdAsync(ConnectionRef connection, SignInClientId? client, CancellationToken cancellationToken) => AloneAsync(async () =>
    {
        await WriteAsync((Kept(connection) ?? new KeptSignIn(connection, null, HasEntry: false, Owed: false, Needed: false)) with { Client = client }).ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>
    /// From here on nothing uses the access to <paramref name="connection"/>, as it is to be deleted: for a press that has to wait before it can be. Whoever calls this hands
    /// it on to the deletion, whose turn ends it, and calls <see cref="CountAgain"/> in any case.
    /// </summary>
    public Leaving Withhold(ConnectionRef connection) => Withhold(connection, null);

    private Leaving Withhold(ConnectionRef connection, KeptSignIn? only)
    {
        Leaving leaving = new(connection, only);
        lock (_gate)
        {
            _leaving.Add(leaving);
        }

        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Whoever called never gets it, so nobody else would take it away.
            lock (_gate)
            {
                _leaving.Remove(leaving);
            }

            throw;
        }

        return leaving;
    }

    /// <summary>When the deletion's turn never came, nothing was deleted, and the access counts again. Else this does nothing.</summary>
    public void CountAgain(Leaving leaving)
    {
        bool isStillThere;
        lock (_gate)
        {
            isStillThere = _leaving.Remove(leaving);
        }

        if (isStillThere)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>The user signs out. From the first moment nothing uses the access; then the keychain lets it go, and last the service is told.</summary>
    /// <param name="leaving">What <see cref="Withhold(ConnectionRef)"/> gave, when it was called before.</param>
    public Task<SecretStoreProblem> SignOutAsync(ConnectionRef connection, CancellationToken cancellationToken, Leaving? leaving = null) =>
        DeleteAsync(leaving ?? Withhold(connection), SecretPrompt.Allowed, SignedOut, cancellationToken);

    private static KeptSignIn SignedOut(KeptSignIn kept) => kept with { HasEntry = false, Owed = false, Needed = true, Issuer = null, Since = null };

    /// <summary>The connection is gone, and with it all that is kept of its sign-in.</summary>
    /// <param name="leaving">As for <see cref="SignOutAsync"/>.</param>
    public Task<SecretStoreProblem> ForgetAsync(ConnectionRef connection, SecretPrompt prompt = SecretPrompt.Allowed, Leaving? leaving = null) =>
        DeleteAsync(leaving ?? Withhold(connection), prompt, _ => null, CancellationToken.None);

    /// <summary>
    /// Deletes the access to an address that is no longer the connection's (AC-21), whoever changed it, and says so. A file with a mistake, a project's the user hasn't
    /// answered about, or one that hasn't the connection, says nothing.
    /// </summary>
    public async Task ReviewAsync(ConnectionRef connection, CancellationToken cancellationToken)
    {
        KeptSignIn? kept;
        lock (_gate)
        {
            kept = _kept.GetValueOrDefault(connection);
            if (kept is not { HasEntry: true, Owed: false } || IsLeaving(connection))
            {
                return;
            }
        }

        if (await current(connection, cancellationToken).ConfigureAwait(false) is { Now: ConnectionDefinition now } && now.Web?.Address.Text != kept.Address)
        {
            await MovedAsync(connection, kept).ConfigureAwait(false);
        }
    }

    /// <summary>The user accepted a project's file, with <paramref name="connections"/>: an access to another address goes, and all of a connection it hasn't.</summary>
    /// <returns>Why the keychain has one still.</returns>
    public async Task<SecretStoreProblem> AcceptedAsync(string projectId, IReadOnlyList<ConnectionDefinition> connections)
    {
        SecretStoreProblem left = SecretStoreProblem.None;
        foreach (KeptSignIn kept in All.Where(kept => kept.Connection.ProjectId == projectId))
        {
            ConnectionDefinition? now = connections.FirstOrDefault(each => each.Ref == kept.Connection);
            SecretStoreProblem problem = now is null ? await ForgetAsync(kept.Connection).ConfigureAwait(false)
                : kept.HasEntry && now.Web?.Address.Text != kept.Address ? await MovedAsync(kept.Connection, kept).ConfigureAwait(false)
                : SecretStoreProblem.None;
            left = left == SecretStoreProblem.None ? problem : left;
        }

        return left;
    }

    private async Task<SecretStoreProblem> MovedAsync(ConnectionRef connection, KeptSignIn of)
    {
        try
        {
            return await DeleteAsync(
                Withhold(connection, only: of), SecretPrompt.Never, kept => kept with { HasEntry = false, Owed = false, Needed = false, Address = null, Issuer = null, Since = null }, CancellationToken.None, addressChanged: true).ConfigureAwait(false);
        }
        catch (Exception refused) when (ConnectionChanges.IsNotSaved(refused))
        {
            // It is sent nowhere all the same: the entry says which address it is for.
            return SecretStoreProblem.None;
        }
    }

    /// <param name="leaving">What is to go. With a row it was decided on, nothing is done to another.</param>
    /// <param name="after">The row once the entry is gone; null for none.</param>
    private async Task<SecretStoreProblem> DeleteAsync(Leaving leaving, SecretPrompt prompt, Func<KeptSignIn, KeptSignIn?> after, CancellationToken cancellationToken, bool addressChanged = false)
    {
        try
        {
            SignInEntry? entry = await EntryOfAsync(leaving.Connection, prompt, cancellationToken).ConfigureAwait(false);
            return await AloneAsync(() => DeleteAloneAsync(leaving, entry, prompt, after, addressChanged), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CountAgain(leaving);
        }
    }

    private async Task<SecretStoreProblem> DeleteAloneAsync(Leaving leaving, SignInEntry? entry, SecretPrompt prompt, Func<KeptSignIn, KeptSignIn?> after, bool addressChanged)
    {
        ConnectionRef connection = leaving.Connection;
        KeptSignIn? kept;
        KeptSignIn owed;
        bool goes;
        lock (_gate)
        {
            // From here the row says it, so that a sign-in that comes next isn't withheld too.
            _leaving.Remove(leaving);
            kept = _kept.GetValueOrDefault(connection);
            if (kept is null || (leaving.Only is not null && !ReferenceEquals(kept, leaving.Only)))
            {
                return SecretStoreProblem.None;
            }

            // The one that is there by now: a renewal can have put another since the keychain was asked.
            entry = _live.GetValueOrDefault(connection)?.Entry ?? entry;
            goes = kept.HasEntry || kept.Owed;
            owed = kept with { Owed = true };

            // As one, and before the database is asked: a request in between would else have the keychain give the access again, and could have it renewed.
            if (goes)
            {
                _kept[connection] = owed;
            }

            _live.Remove(connection);
            _heard.Remove(connection);
            _notices.Remove(connection);
        }

        if (goes)
        {
            // On the list, so that a deletion that is cut short is done later. The keychain is asked whether or not the database takes it.
            bool isSaved = await WroteAsync(owed).ConfigureAwait(false);
            if (addressChanged)
            {
                Note(connection, notice => notice with { AddressChanged = true });
            }

            SecretStoreProblem refused = await secrets.DeleteAsync(KeyOf(connection), prompt, CancellationToken.None).ConfigureAwait(false);
            if (entry is not null)
            {
                Withdraw(entry, connection, isTold: true);
            }

            if (refused != SecretStoreProblem.None)
            {
                if (!isSaved)
                {
                    // Neither took it, so the next run would use it: then that is what is said.
                    await WriteAsync(owed).ConfigureAwait(false);
                }

                return refused;
            }
        }

        await (after(kept) is KeptSignIn next ? WriteAsync(next) : DropAsync(connection)).ConfigureAwait(false);
        return SecretStoreProblem.None;
    }

    /// <summary>
    /// Has the database say too what counts here already: that an access is to be deleted, or is no good. When it doesn't take it, it stays so while Saffron runs, as
    /// the access would be used again if it were taken back.
    /// </summary>
    /// <returns>Whether the database has it.</returns>
    private async Task<bool> WroteAsync(KeptSignIn row)
    {
        if (await ConnectionChanges.SavedAsync(async () =>
        {
            await WriteAsync(row).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false))
        {
            return true;
        }

        Changed?.Invoke();
        return false;
    }

    /// <summary>The entry as it is, whatever its row says of its use; null when there is none that can be read.</summary>
    private async Task<SignInEntry?> EntryOfAsync(ConnectionRef connection, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        if (Of(connection) is Live live)
        {
            return live.Entry;
        }

        return Kept(connection) is { HasEntry: true } && await secrets.GetAsync(KeyOf(connection), prompt, cancellationToken).ConfigureAwait(false) is SecretFound { Value: SecretText text } ? SignInEntry.Read(text) : null;
    }

    // --- withdrawing at the service (AC-21)

    /// <summary>Tells the service, once, while nobody waits. Only what it doesn't confirm is said.</summary>
    private void Withdraw(SignInEntry entry, ConnectionRef connection, bool isTold)
    {
        Task withdrawal = Task.Run(async () =>
        {
            bool isDone;
            using (CancellationTokenSource limit = new(ConnectionLimits.SignInAnswer, time))
            {
                try
                {
                    isDone = await web.RevokeAsync(entry, connection.IsUsers, limit.Token).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is SignInException or OperationCanceledException)
                {
                    isDone = false;
                }
            }

            Withdrawn(logger, isDone);
            if (!isDone && isTold)
            {
                Note(connection, notice => notice with { MayCountAt = entry.Issuer });
            }
        });
        lock (_gate)
        {
            _loose.Add(withdrawal);
        }

        _ = withdrawal.ContinueWith(
            done =>
            {
                lock (_gate)
                {
                    _loose.Remove(done);
                }
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void Note(ConnectionRef connection, Func<SignInNotice, SignInNotice> with)
    {
        lock (_gate)
        {
            _notices[connection] = with(_notices.GetValueOrDefault(connection) ?? new SignInNotice(AddressChanged: false, MayCountAt: null));
        }

        Changed?.Invoke();
    }

    /// <summary>For tests: whatever goes on by itself has ended.</summary>
    internal async Task SettledAsync()
    {
        while (true)
        {
            Task[] loose;
            lock (_gate)
            {
                loose = [.. _loose, .. _renewals.Values.Select(each => each.Task)];
            }

            if (loose.Length == 0)
            {
                return;
            }

            await Task.WhenAll(loose).ConfigureAwait(false);
        }
    }

    // --- the rows

    private static string LabelOf(ConnectionRef connection, string? projectName) => $"Sign-in of the connection {ConnectionWords.Named(connection.Id, projectName is null ? null : HiddenCharacters.Replace(projectName))}";

    /// <summary>What <see cref="IdOf"/> made <paramref name="id"/> of; null when it made no such thing.</summary>
    private static ConnectionRef? Named(string id)
    {
        int last = id.LastIndexOf('/');
        if (last <= 0 || !ConnectionToolNames.IsId(id[(last + 1)..]))
        {
            return null;
        }

        try
        {
            return ConnectionScope.Read(id[..last], id[(last + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task DropAsync(ConnectionRef connection)
    {
        await store.WriteAsync(new WriteCommand([new SetSetting(SettingPrefix + IdOf(connection), null, time.GetUtcNow())], Flush: true), CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
        {
            _kept.Remove(connection);
        }

        Changed?.Invoke();
    }

    /// <summary>What the store refuses is not so here either.</summary>
    private async Task WriteAsync(KeptSignIn kept)
    {
        Row row = new(kept.Address, kept.HasEntry, kept.Owed, kept.Needed, kept.Issuer, kept.Since, kept.LastIssuer, kept.Client?.Id, kept.Client?.Address, kept.Client?.Issuer, kept.ProjectName);
        await store.WriteAsync(
            new WriteCommand([new SetSetting(SettingPrefix + IdOf(kept.Connection), JsonSerializer.Serialize(row, SignInRowJson.Default.Row), time.GetUtcNow())], Flush: true), CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
        {
            _kept[kept.Connection] = kept;
        }

        Changed?.Invoke();
    }

    private static KeptSignIn? Parse(ConnectionRef connection, string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, SignInRowJson.Default.Row) is Row row
                ? new KeptSignIn(connection, row.Address, row.HasEntry, row.Owed, row.Needed)
                {
                    Issuer = row.Issuer,
                    Since = row.Since,
                    LastIssuer = row.LastIssuer,
                    Client = row is { ClientId: string id, ClientAddress: string address, ClientIssuer: string issuer } ? new SignInClientId(id, address, issuer) : null,
                    ProjectName = row.Project,
                }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<T> AloneAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>What a turn finds out is put down when it can be. When the database doesn't take it, the next answer says it again.</summary>
    private Task<bool> TryAloneAsync(Func<Task> work) => AloneAsync(async () =>
    {
        await TryAsync(work).ConfigureAwait(false);
        return true;
    });

    private static async Task TryAsync(Func<Task> write)
    {
        try
        {
            await write().ConfigureAwait(false);
        }
        catch (Exception refused) when (ConnectionChanges.IsNotSaved(refused))
        {
            // As said.
        }
    }

    internal sealed record Row(
        string? Address, bool HasEntry, bool Owed, bool Needed, string? Issuer, DateTimeOffset? Since, string? LastIssuer, string? ClientId, string? ClientAddress, string? ClientIssuer, string? Project)
    {
        public override string ToString() => nameof(Row);
    }

    [LoggerMessage(EventId = 9045, Level = LogLevel.Information, Message = "A sign-in was renewed: {Outcome}")]
    private static partial void Renewed(ILogger logger, string outcome);

    [LoggerMessage(EventId = 9046, Level = LogLevel.Information, Message = "A sign-in was withdrawn at its service: {IsDone}")]
    private static partial void Withdrawn(ILogger logger, bool isDone);
}

[JsonSerializable(typeof(SignIns.Row))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class SignInRowJson : JsonSerializerContext;
