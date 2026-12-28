using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;

namespace Saffron.Contracts.Fakes;

public sealed record SaveCredentialCall(ProviderId Provider, string CredentialKind, SecretText Value);

public sealed record RefreshCall(ProviderId Provider, bool MayPrompt);

/// <summary>
/// The Providers list in memory. Saving stores nothing: it marks the card as holding a credential, the way
/// the engine reports a keychain item without ever handing the value back.
/// </summary>
public sealed class FakeProviderSettings : IProviderSettings
{
    private readonly Lock _gate = new();
    private readonly Feed<IReadOnlyList<ProviderCard>> _feed;
    private readonly List<SaveCredentialCall> _saves = [];
    private readonly List<RefreshCall> _refreshes = [];
    private readonly List<ProviderId> _disconnects = [];
    private readonly List<bool> _gitChecks = [];
    private IReadOnlyList<ProviderCard> _cards;

    public FakeProviderSettings(params ProviderCard[] cards)
    {
        _cards = cards;
        _feed = new Feed<IReadOnlyList<ProviderCard>>(_gate);
    }

    /// <summary>What a save answers. Null: an empty value is Empty, anything else is Saved.</summary>
    public Func<SaveCredentialCall, CredentialSaveResult>? SaveResult { get; set; }

    /// <summary>What a disconnect answers.</summary>
    public SecretStoreProblem DisconnectProblem { get; set; } = SecretStoreProblem.None;

    /// <summary>Called on every refresh, after it is recorded: a fixture changes the cards here.</summary>
    public Action<RefreshCall>? OnRefresh { get; set; }

    public IReadOnlyList<ProviderCard> Cards
    {
        get
        {
            lock (_gate)
            {
                return _cards;
            }
        }
    }

    public IReadOnlyList<SaveCredentialCall> Saves => Snapshot(_saves);

    public IReadOnlyList<RefreshCall> Refreshes => Snapshot(_refreshes);

    public IReadOnlyList<ProviderId> Disconnects => Snapshot(_disconnects);

    /// <summary>Replaces the list and tells every observer.</summary>
    public void Publish(params ProviderCard[] cards)
    {
        lock (_gate)
        {
            _cards = cards;
            _feed.Publish(_cards);
        }
    }

    public IAsyncEnumerable<IReadOnlyList<ProviderCard>> ObserveAsync(CancellationToken cancellationToken) =>
        _feed.ReadAsync(() => _cards, cancellationToken);

    public Task<CredentialSaveResult> SaveCredentialAsync(ProviderId provider, string credentialKind, SecretText value, CancellationToken cancellationToken)
    {
        SaveCredentialCall call = new(provider, credentialKind, value);
        lock (_gate)
        {
            _saves.Add(call);
        }

        CredentialSaveResult result = SaveResult?.Invoke(call)
            ?? new CredentialSaveResult(value.IsEmpty ? CredentialSaveOutcome.Empty : CredentialSaveOutcome.Saved);
        if (result.Outcome == CredentialSaveOutcome.Saved)
        {
            Change(provider, card => card with
            {
                Connection = ProviderConnection.Connected,
                StoreProblem = SecretStoreProblem.None,
                Credential = card.Credential with { IsStored = true },
            });
        }

        return Task.FromResult(result);
    }

    public Task<SecretStoreProblem> DisconnectAsync(ProviderId provider, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _disconnects.Add(provider);
        }

        if (DisconnectProblem == SecretStoreProblem.None)
        {
            Change(provider, card => card with
            {
                Connection = ProviderConnection.NotConnected,
                Credential = card.Credential with { IsStored = false },
            });
        }

        return Task.FromResult(DisconnectProblem);
    }

    public Task RefreshAsync(ProviderId provider, bool mayPrompt, CancellationToken cancellationToken)
    {
        RefreshCall call = new(provider, mayPrompt);
        lock (_gate)
        {
            _refreshes.Add(call);
        }

        OnRefresh?.Invoke(call);
        return Task.CompletedTask;
    }

    private readonly List<ProviderId> _resolves = [];
    private readonly List<ProviderId> _untestedAllowances = [];

    /// <summary>Every "Check again" asked for, in order.</summary>
    public IReadOnlyList<ProviderId> Resolves => Snapshot(_resolves);

    /// <summary>Every "Use this version anyway" asked for, in order.</summary>
    public IReadOnlyList<ProviderId> UntestedAllowances => Snapshot(_untestedAllowances);

    /// <summary>Called on every "Check again", after it is recorded: a fixture changes the cards here.</summary>
    public Action<ProviderId>? OnResolve { get; set; }

    /// <summary>Called on every "Use this version anyway", after it is recorded.</summary>
    public Action<ProviderId>? OnAllowUntested { get; set; }

    public Task ResolveRuntimeAsync(ProviderId provider, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _resolves.Add(provider);
        }

        OnResolve?.Invoke(provider);
        return Task.CompletedTask;
    }

    public Task AllowUntestedRuntimeAsync(ProviderId provider, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _untestedAllowances.Add(provider);
        }

        OnAllowUntested?.Invoke(provider);
        return Task.CompletedTask;
    }

    private readonly List<(ProviderId Provider, string ShownSet)> _unexpectedFileAllowances = [];

    /// <summary>Every "Use this version anyway" on Unexpected file asked for, with the set it named, in order (feature 0017).</summary>
    public IReadOnlyList<(ProviderId Provider, string ShownSet)> UnexpectedFileAllowances => Snapshot(_unexpectedFileAllowances);

    public Task AllowUnexpectedFileAsync(ProviderId provider, string shownSet, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _unexpectedFileAllowances.Add((provider, shownSet));
        }

        return Task.CompletedTask;
    }

    private readonly List<(ProviderId Provider, string Model, bool Warned)> _checkerModels = [];

    /// <summary>Every choice of the model that answers approvals, in order (feature 0046).</summary>
    public IReadOnlyList<(ProviderId Provider, string Model, bool Warned)> CheckerModels => Snapshot(_checkerModels);

    /// <summary>What the next choices answer; <see cref="CheckerModelChange.Set"/> changes the card.</summary>
    public CheckerModelChange CheckerModelAnswer { get; set; } = CheckerModelChange.Set;

    public Task<CheckerModelChange> SetCheckerModelAsync(ProviderId provider, string model, bool warned, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _checkerModels.Add((provider, model, warned));
        }

        if (CheckerModelAnswer == CheckerModelChange.Set)
        {
            Change(provider, card => card with { Checker = card.Checker is { } checker ? checker with { Chosen = model } : null });
        }

        return Task.FromResult(CheckerModelAnswer);
    }

    /// <summary>What the Git line is told (feature 0004, section 9.6): git 2.53.0, ready, unless a test says otherwise.</summary>
    public GitCard Git { get; set; } = new(GitState.Ready, "2.53.0", "/usr/bin/git");

    /// <summary>Every Git line check, true for a Check again.</summary>
    public IReadOnlyList<bool> GitChecks
    {
        get
        {
            lock (_gate)
            {
                return [.. _gitChecks];
            }
        }
    }

    /// <summary>When set, every Git line check waits for it before answering: a slow check (DQ-105, Checking).</summary>
    public Task? GitCheckHeld { get; set; }

    public async Task<GitCard> CheckGitAsync(bool findAgain, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _gitChecks.Add(findAgain);
        }

        if (GitCheckHeld is { } held)
        {
            await held.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Git;
    }

    /// <summary>How many times "Use this git anyway" was asked for.</summary>
    public int GitAllowances { get; private set; }

    /// <summary>"Use this git anyway": an unconfirmed git becomes ready, chosen anyway, as the engine answers it.</summary>
    public async Task<GitCard> AllowGitAsync(CancellationToken cancellationToken)
    {
        Task? held;
        lock (_gate)
        {
            GitAllowances++;
            held = GitAllowHeld;
        }

        if (held is not null)
        {
            await held.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (Git.State == GitState.Unconfirmed)
            {
                Git = Git with { State = GitState.Ready, ChosenAnyway = true };
            }

            return Git;
        }
    }

    /// <summary>When set, every "Use this git anyway" waits for it before answering (infosec review of the third round, L-1).</summary>
    public Task? GitAllowHeld { get; set; }

    /// <summary>How many times "Stop using it" was asked for.</summary>
    public int GitWithdrawals { get; private set; }

    /// <summary>"Stop using it": a git chosen anyway waits for the say-so again, as the engine answers it.</summary>
    public Task<GitCard> WithdrawGitAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            GitWithdrawals++;
            if (Git.ChosenAnyway)
            {
                Git = Git with { State = GitState.Unconfirmed, ChosenAnyway = false };
            }

            return Task.FromResult(Git);
        }
    }

    /// <summary>Changes one card and tells every observer. An unknown provider changes nothing.</summary>
    public void Change(ProviderId provider, Func<ProviderCard, ProviderCard> change)
    {
        lock (_gate)
        {
            if (!_cards.Any(card => card.Id == provider))
            {
                return;
            }

            _cards = [.. _cards.Select(card => card.Id == provider ? change(card) : card)];
            _feed.Publish(_cards);
        }
    }

    private T[] Snapshot<T>(List<T> list)
    {
        lock (_gate)
        {
            return [.. list];
        }
    }
}
