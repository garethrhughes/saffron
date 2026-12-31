using Saffron.Core.Git;

namespace Saffron.Engine.Testing;

/// <summary>
/// The credential helper and the tip's message in memory (feature 0036, AC-2 and AC-5): answers a test sets, and every request asked
/// for remembered with whether it was quiet.
/// </summary>
public sealed partial class FakeGitTool
{
    private readonly List<FakeCredentialAsk> _credentialAsks = [];

    /// <summary>What <see cref="FillCredentialAsync"/> answers: by default no helper.</summary>
    public CredentialFill Credential { get; set; } = new CredentialNotFound(CredentialCodes.None);

    /// <summary>
    /// When set, what <see cref="FillCredentialAsync"/> answers in place of <see cref="Credential"/>, made afresh for each fill: a test that
    /// proves the engine lets a helper's token go must not hold it itself.
    /// </summary>
    public Func<CredentialFill>? CredentialAnswer { get; set; }

    /// <summary>What <see cref="ReadTipMessageAsync"/> answers: by default nothing could be read.</summary>
    public string? TipMessage { get; set; }

    /// <summary>Every credential asked for, in order.</summary>
    public IReadOnlyList<FakeCredentialAsk> CredentialAsks => Locked(() => (IReadOnlyList<FakeCredentialAsk>)[.. _credentialAsks]);

    public Task<CredentialFill> FillCredentialAsync(CommitPlace place, CredentialRequest request, bool quiet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            _calls.Add("credential_fill");
            _credentialAsks.Add(new FakeCredentialAsk(place, request, quiet));
            return Task.FromResult(CredentialAnswer?.Invoke() ?? Credential);
        }
    }

    public Task<string?> ReadTipMessageAsync(CommitPlace place, CancellationToken cancellationToken) =>
        Task.FromResult(Locked(() => TipMessage));

    /// <summary>What <see cref="ReadNamesChangedAsync"/> answers: by default no name.</summary>
    public IReadOnlyList<string> NamesChanged { get; set; } = [];

    public Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ReadNamesChangedAsync(CommitPlace place, string? fromCommit, string toCommit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>?>(Locked(() => NamesChanged.Select(name => (ReadOnlyMemory<byte>)System.Text.Encoding.UTF8.GetBytes(name)).ToList()));

    /// <summary>The fake makes no commit but Saffron's.</summary>
    public Task<CommitsToSend?> ListCommitsToSendAsync(CommitPlace place, PushDestination destination, string? start, IReadOnlyList<string> pushed, CancellationToken cancellationToken) =>
        Task.FromResult<CommitsToSend?>(new CommitsToSend([], []));

    public Task<IReadOnlyList<CommitDetails>?> DescribeCommitsAsync(CommitPlace place, string tip, IReadOnlyList<string> commits, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CommitDetails>?>([]);

    public Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ListNotLookedAtAsync(CommitPlace place, SnapshotPlace snapshots, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>?>([]);

    /// <summary>The fake's snapshots hold every file.</summary>
    public Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListNotHeldAsync(SnapshotPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>>([]);

    public Task<string?> ReadHeadRefAsync(CommitPlace place, CancellationToken cancellationToken) => Task.FromResult<string?>("refs/heads/" + (place.Branch ?? "main"));

    /// <summary>The fake has one form of a file: a snapshot tells all there is.</summary>
    public Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListSameAsHeadAsync(CommitPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>>([]);
}

/// <summary>A credential the fake was asked for: where, for what, and whether quietly.</summary>
public sealed record FakeCredentialAsk(CommitPlace Place, CredentialRequest Request, bool Quiet);
