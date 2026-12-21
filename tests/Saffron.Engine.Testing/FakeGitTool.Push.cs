using Saffron.Core.Git;

namespace Saffron.Engine.Testing;

/// <summary>
/// A push in memory (feature 0035, AC-5 and AC-6): the destination a test sets, every push asked for remembered with its place,
/// destination and options, and answered as pushed, or with <see cref="PushRefusal"/> once when it is set.
/// </summary>
public sealed partial class FakeGitTool
{
    private readonly List<FakePush> _pushes = [];

    /// <summary>What <see cref="ReadPushDestinationAsync"/> answers: by default no remote.</summary>
    public PushDestinationRead Destination { get; set; } = new PushDestinationUnavailable(PushUnavailableCodes.NoRemote);

    /// <summary>When set, the next <see cref="PushAsync"/> is refused with it and pushes nothing.</summary>
    public GitPushRefused? PushRefusal { get; set; }

    /// <summary>Every push made, in order.</summary>
    public IReadOnlyList<FakePush> Pushes => Locked(() => (IReadOnlyList<FakePush>)[.. _pushes]);

    public Task<PushDestinationRead> ReadPushDestinationAsync(CommitPlace place, CancellationToken cancellationToken) =>
        Task.FromResult(Locked(() => Destination));

    public Task<GitPushOutcome> PushAsync(CommitPlace place, PushDestination destination, PushOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(options);
        lock (_gate)
        {
            _calls.Add("push");
            if (PushRefusal is GitPushRefused refused)
            {
                PushRefusal = null;
                return Task.FromResult<GitPushOutcome>(refused);
            }

            _pushes.Add(new FakePush(place, destination, options));
            PushedAs pushedAs = !destination.DestinationKnown ? PushedAs.Created : destination.CommitsAhead > 0 ? PushedAs.FastForwarded : PushedAs.UpToDate;
            return Task.FromResult<GitPushOutcome>(new GitPushed(
                destination.Remote, destination.Branch, destination.DestinationBranch, destination.Commit, pushedAs, options.RunHooks, SetUpstream: destination.SetsUpstream));
        }
    }
}

/// <summary>A push the fake made: where, to which destination, and how it was asked for.</summary>
public sealed record FakePush(CommitPlace Place, PushDestination Destination, PushOptions Options);
