using Microsoft.Extensions.Logging;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// What Saffron reads of commits that it didn't make (feature 0057, AC-1 and AC-2). Everything here reads: no program of a filter, an external diff or a text conversion runs, a configuration
/// with an include or a folder elsewhere is refused, and git runs in a worktree only while its link is the one git made. Commit ids, subjects and names are never logged; codes and
/// counts are.
/// </summary>
public sealed partial class GitTool
{
    /// <summary>The letter <see cref="GitCommands.Entries"/> gives an entry whose file git looks at.</summary>
    private const byte LookedAt = (byte)'H';

    public async Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListSameAsHeadAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(paths);
        (string? git, _) = _runtime.Current();
        if (git is null || paths.Count == 0 || await DriversAtAsync(git, place, cancellationToken).ConfigureAwait(false) is not IReadOnlyList<string> drivers)
        {
            return [];
        }

        GitRun changed = await _runner.RunAsync(
            git, "changed_from_head", GitCommands.ChangedFromHead(place.GitDirectory, place.WorkTree), readOnly: true, drivers, _options.SnapshotListTimeout, cancellationToken,
            new GitCall(MostOutputBytes: _options.MostListOutputBytes, Trees: AgentTrees.Of(place))).ConfigureAwait(false);
        GitRun entries = await EntriesOfAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (!changed.Succeeded || !entries.Succeeded)
        {
            OutsideCommitsNotRead(_logger, Code(changed.Succeeded ? entries : changed));
            return [];
        }

        // What git was told not to look at it calls unchanged: only a file it does look at may be left out of the list.
        HashSet<string> looked = new(StringComparer.Ordinal);
        foreach ((byte letter, ReadOnlyMemory<byte> path) in EntriesIn(entries.Output))
        {
            if (letter == LookedAt)
            {
                looked.Add(Convert.ToBase64String(path.Span));
            }
        }

        looked.ExceptWith(NulSeparated(changed.Output).Select(path => Convert.ToBase64String(path.Span)));
        return [.. paths.Where(path => looked.Contains(Convert.ToBase64String(path.Span)))];
    }

    /// <summary>Every filter driver of the configuration at the place, for a call that is to run none; null for a place or a configuration Saffron refuses.</summary>
    private async Task<IReadOnlyList<string>?> DriversAtAsync(string git, CommitPlace place, CancellationToken cancellationToken)
    {
        if (!IsUsable(place) || (!SamePath(place.GitDirectory, place.CommonDirectory) && !LinkIntactAt(place)))
        {
            OutsideCommitsNotRead(_logger, UnsupportedCode);
            return null;
        }

        try
        {
            (ConfigFacts config, _) = await ScanConfigAsync(git, GitCommands.ConfigScanWithOriginsAt(place.GitDirectory, place.WorkTree), trees: null, cancellationToken).ConfigureAwait(false);
            return config.AllFilterDrivers;
        }
        catch (GitOperationException failure)
        {
            OutsideCommitsNotRead(_logger, failure.Code);
            return null;
        }
    }

    /// <summary>The entries of the place's own index, named to the runner as a snapshot's is.</summary>
    private Task<GitRun> EntriesOfAsync(string git, CommitPlace place, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            git, "index_entries", GitCommands.Entries(place.GitDirectory, place.WorkTree, scope: string.Empty), readOnly: true, [], _options.SnapshotListTimeout, cancellationToken,
            new GitCall(new StoreCall(IndexFile: Path.Combine(place.GitDirectory, "index")), MostOutputBytes: _options.MostListOutputBytes));

    /// <summary>The letter and the path of each entry <see cref="GitCommands.Entries"/> printed.</summary>
    private static IEnumerable<(byte Letter, ReadOnlyMemory<byte> Path)> EntriesIn(byte[] output)
    {
        foreach (ReadOnlyMemory<byte> entry in NulSeparated(output))
        {
            int tab = entry.Span.IndexOf((byte)'\t');
            if (tab > 0)
            {
                yield return (entry.Span[0], entry[(tab + 1)..]);
            }
        }
    }

    private static IEnumerable<ReadOnlyMemory<byte>> NulSeparated(ReadOnlyMemory<byte> output)
    {
        while (output.Length > 0)
        {
            int end = output.Span.IndexOf((byte)0);
            ReadOnlyMemory<byte> one = end < 0 ? output : output[..end];
            if (one.Length > 0)
            {
                yield return one;
            }

            output = end < 0 ? ReadOnlyMemory<byte>.Empty : output[(end + 1)..];
        }
    }

    [LoggerMessage(EventId = 6025, Level = LogLevel.Warning, Message = "Git commits not made by Saffron not read: {Code}")]
    private static partial void OutsideCommitsNotRead(ILogger logger, string code);
}
