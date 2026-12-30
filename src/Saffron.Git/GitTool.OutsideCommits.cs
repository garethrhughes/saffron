using System.Text;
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

    /// <summary>The letter for one git was told to leave out of the work tree; a small letter is one it was told to take as unchanged.</summary>
    private const byte SkipWorktree = (byte)'S';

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

    public async Task<CommitsToSend?> ListCommitsToSendAsync(CommitPlace place, PushDestination destination, string? start, IReadOnlyList<string> pushed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(pushed);
        (string? git, _) = _runtime.Current();
        string?[] ids = [destination.Commit, start, destination.KnownCommit, .. pushed];
        if (git is null || !IsUsable(place) || ids.Any(id => id is not null && !IsObjectId(id)))
        {
            OutsideCommitsNotRead(_logger, git is null ? PushUnavailableCodes.GitUnavailable : FailedCode);
            return null;
        }

        IReadOnlyList<string>? fromStart = await CommitsAsync(git, GitCommands.CommitsNotOf(place.GitDirectory, CommitsToSend.Most), [destination.Commit, .. Without([start, .. pushed])], cancellationToken).ConfigureAwait(false);
        if (fromStart is null)
        {
            return null;
        }

        if (destination.KnownCommit is string known)
        {
            IReadOnlyList<string>? ahead = await CommitsAsync(git, GitCommands.CommitsNotOf(place.GitDirectory, CommitsToSend.Most), [destination.Commit, .. Without([known])], cancellationToken).ConfigureAwait(false);
            return ahead is null ? null : new CommitsToSend(fromStart, ahead);
        }

        // A first push: what no branch of the remote has. With no such branch known, all of the history would be named; the count from the start is what there is to say.
        IReadOnlyList<string>? any = await CommitsAsync(git, GitCommands.AnyCommitOfRemote(place.GitDirectory, destination.Remote), [], cancellationToken).ConfigureAwait(false);
        if (any is null or [])
        {
            return any is null ? null : new CommitsToSend(fromStart, null);
        }

        IReadOnlyList<string>? unsent = await CommitsAsync(
            git, GitCommands.CommitsNotOfRemote(place.GitDirectory, destination.Commit, destination.Remote, CommitsToSend.Most), [], cancellationToken).ConfigureAwait(false);
        return unsent is null ? null : new CommitsToSend(fromStart, unsent);
    }

    public async Task<IReadOnlyList<CommitDetails>?> DescribeCommitsAsync(CommitPlace place, string tip, IReadOnlyList<string> commits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(commits);
        (string? git, _) = _runtime.Current();
        if (git is null || !IsUsable(place) || !IsObjectId(tip) || !commits.All(IsObjectId))
        {
            OutsideCommitsNotRead(_logger, git is null ? PushUnavailableCodes.GitUnavailable : FailedCode);
            return null;
        }

        if (commits.Count == 0)
        {
            return [];
        }

        Task<GitRun> RunAsync(string verb, IReadOnlyList<string> arguments, IEnumerable<string> lines) => _runner.RunAsync(
            git, verb, arguments, readOnly: true, [], _options.SnapshotListTimeout, cancellationToken, new GitCall(Input: Lines(lines), MostOutputBytes: _options.MostListOutputBytes));

        GitRun subjects = await RunAsync("commit_subjects", GitCommands.Subjects(place.GitDirectory), commits).ConfigureAwait(false);
        Dictionary<string, (string? Parent, string Subject)> read = subjects.Succeeded ? SubjectsIn(subjects.Output) : [];
        if (!commits.All(read.ContainsKey))
        {
            OutsideCommitsNotRead(_logger, subjects.Succeeded ? FailedCode : Code(subjects));
            return null;
        }

        // A commit's own files, from its first parent as git's own tools show a merge; then what it and the tip hold otherwise.
        IReadOnlyList<string> pairs = GitCommands.ChangesOfPairs(place.GitDirectory);
        GitRun own = await RunAsync("commit_changes", pairs, commits.Select(commit => read[commit].Parent is string parent ? $"{commit} {parent}" : commit)).ConfigureAwait(false);
        GitRun fromTip = await RunAsync("commit_changes_from_tip", pairs, commits.Select(commit => $"{commit} {tip}")).ConfigureAwait(false);
        Dictionary<string, IReadOnlyList<ChangedEntry>>? changes = own.Succeeded ? ChangesIn(own.Output) : null;
        Dictionary<string, IReadOnlyList<ChangedEntry>>? differing = fromTip.Succeeded ? ChangesIn(fromTip.Output) : null;
        if (changes is null || differing is null)
        {
            OutsideCommitsNotRead(_logger, !own.Succeeded ? Code(own) : !fromTip.Succeeded ? Code(fromTip) : FailedCode);
        }

        return
        [
            .. commits.Select(commit => new CommitDetails(commit, read[commit].Subject, changes is null ? null : changes.GetValueOrDefault(commit, []), differing is null ? null : differing.GetValueOrDefault(commit, []))),
        ];
    }

    public async Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ListNotLookedAtAsync(CommitPlace place, SnapshotPlace snapshots, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(snapshots);
        (string? git, _) = _runtime.Current();
        if (git is null || !IsUsable(place))
        {
            return null;
        }

        GitRun own = await EntriesOfAsync(git, place, cancellationToken).ConfigureAwait(false);
        GitRun snapshot = await _runner.RunAsync(
            git, "snapshot_entries", GitCommands.Entries(snapshots.StoreDirectory, snapshots.WorkTree, snapshots.Scope), readOnly: true, [], _options.SnapshotListTimeout, cancellationToken,
            new GitCall(new StoreCall(IndexFile: snapshots.IndexFile), MostOutputBytes: _options.MostListOutputBytes)).ConfigureAwait(false);
        if (!own.Succeeded || !snapshot.Succeeded)
        {
            OutsideCommitsNotRead(_logger, Code(own.Succeeded ? snapshot : own));
            return null;
        }

        SortedDictionary<string, ReadOnlyMemory<byte>> found = new(StringComparer.Ordinal);
        foreach (ReadOnlyMemory<byte> entry in NulSeparated(own.Output).Concat(NulSeparated(snapshot.Output)))
        {
            // A sparse checkout has many that aren't there: they hide nothing.
            byte letter = entry.Span[0];
            int tab = entry.Span.IndexOf((byte)'\t');
            if (tab > 0 && (letter == SkipWorktree || char.IsAsciiLetterLower((char)letter)) && UnseenEntries.AnyIn(place.WorkTree, [.. entry.Span, 0], _files))
            {
                ReadOnlyMemory<byte> path = entry[(tab + 1)..];
                found[Encoding.UTF8.GetString(path.Span)] = path;
            }
        }

        return [.. found.Values];
    }

    /// <summary>Each id as one to leave out, with all that it has.</summary>
    private static IEnumerable<string> Without(IEnumerable<string?> commits) => commits.OfType<string>().Select(commit => "^" + commit);

    private static byte[] Lines(IEnumerable<string> lines) => Encoding.ASCII.GetBytes(string.Concat(lines.Select(line => line + "\n")));

    /// <summary>The ids <c>rev-list</c> printed; null when it failed or printed anything else.</summary>
    private async Task<IReadOnlyList<string>?> CommitsAsync(string git, IReadOnlyList<string> arguments, IReadOnlyList<string> revisions, CancellationToken cancellationToken)
    {
        GitRun run = await _runner.RunAsync(
            git, "commits_to_send", arguments, readOnly: true, [], _options.SnapshotListTimeout, cancellationToken, new GitCall(Input: Lines(revisions), MostOutputBytes: _options.MostListOutputBytes)).ConfigureAwait(false);
        string[] commits = run.Succeeded ? Encoding.UTF8.GetString(run.Output).Split('\n', StringSplitOptions.RemoveEmptyEntries) : [];
        if (run.Succeeded && commits.All(IsObjectId))
        {
            return commits;
        }

        OutsideCommitsNotRead(_logger, run.Succeeded ? FailedCode : Code(run));
        return null;
    }

    /// <summary>Each commit's first parent, or none, and its subject, as <see cref="GitCommands.Subjects"/> printed them.</summary>
    private static Dictionary<string, (string? Parent, string Subject)> SubjectsIn(byte[] output)
    {
        Dictionary<string, (string? Parent, string Subject)> read = new(StringComparer.Ordinal);
        foreach (ReadOnlyMemory<byte> record in NulSeparated(output))
        {
            string[] parts = Encoding.UTF8.GetString(record.Span).Split(GitCommands.FieldEnd, 3);
            if (parts.Length == 3 && IsObjectId(parts[0]))
            {
                string parent = parts[1].Split(' ')[0];
                read[parts[0]] = (IsObjectId(parent) ? parent : null, parts[2]);
            }
        }

        return read;
    }

    /// <summary>
    /// Each commit's entries: its id and a NUL, then what <see cref="RawDiffParser"/> reads. A commit with no difference isn't printed. Null when the output is anything else.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<ChangedEntry>>? ChangesIn(ReadOnlySpan<byte> output)
    {
        Dictionary<string, IReadOnlyList<ChangedEntry>> read = new(StringComparer.Ordinal);
        while (output.Length > 0)
        {
            int idEnd = output.IndexOf((byte)0);
            string commit = idEnd < 0 ? string.Empty : Encoding.UTF8.GetString(output[..idEnd]);
            if (!IsObjectId(commit))
            {
                return null;
            }

            output = output[(idEnd + 1)..];
            int length = 0;
            while (length < output.Length && output[length] == (byte)':')
            {
                int metaEnd = output[length..].IndexOf((byte)0);
                int pathEnd = metaEnd < 0 ? -1 : output[(length + metaEnd + 1)..].IndexOf((byte)0);
                if (pathEnd < 0)
                {
                    return null;
                }

                length += metaEnd + 1 + pathEnd + 1;
            }

            if (RawDiffParser.Parse(output[..length]) is not IReadOnlyList<ChangedEntry> entries)
            {
                return null;
            }

            read[commit] = entries;
            output = output[length..];
        }

        return read;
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
