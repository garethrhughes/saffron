using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// What Saffron reads of commits that it didn't make (feature 0057, AC-1 and AC-2). Everything here reads: no program of a filter, an external diff or a text conversion runs, a configuration
/// with an include or a folder elsewhere is refused, and git runs in a worktree only while its link is the one git made. The calls that read commits, trees and the index alone look at no
/// configuration first: they come after <see cref="ReadPushDestinationAsync"/> of the same look, whose scan (<c>ScanUserConfigurationAsync</c>) refuses such a repository, and with no
/// destination nothing here is asked. <see cref="ListSameAsHeadAsync"/>, which looks at the work tree, scans it itself. Commit ids, subjects and names are never logged; codes and counts are.
/// </summary>
public sealed partial class GitTool
{
    /// <summary>The letter <see cref="GitCommands.Entries"/> gives an entry whose file git looks at.</summary>
    private const byte LookedAt = (byte)'H';

    /// <summary>The letter for one git was told to leave out of the work tree; a small letter is one it was told to take as unchanged.</summary>
    private const byte SkipWorktree = (byte)'S';

    /// <summary>Both at once.</summary>
    private const byte SkipAndUnchanged = (byte)'s';

    /// <summary>The mode of a submodule's entry.</summary>
    private const string LinkMode = "160000";

    public async Task<string?> ReadHeadRefAsync(CommitPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        (string? git, _) = _runtime.Current();
        if (git is null || !IsUsable(place))
        {
            return null;
        }

        GitRun run = await _runner.RunAsync(git, "commit_branch", GitCommands.CurrentBranch(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        return run.Succeeded ? run.Text.TrimEnd('\n') : null;
    }

    public async Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListNotHeldAsync(SnapshotPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(changes);
        List<ReadOnlyMemory<byte>> notHeld = [];
        List<ReadOnlyMemory<byte>> there = [];
        foreach (ChangedEntry change in changes)
        {
            Standing standing = StandingAt(place.WorkTree, change.Path);
            if (standing == Standing.File)
            {
                there.Add(change.Path);
            }
            else if (standing == Standing.Folder && change is { Change: RawChange.Deleted, OldMode: LinkMode } && !changes.Any(other => IsBelow(other.Path.Span, change.Path.Span)))
            {
                // A submodule whose folder is there didn't go; one that an ordinary folder replaced has that folder's files among the changes.
                notHeld.Add(change.Path);
            }
        }

        if (there.Count == 0)
        {
            return notHeld;
        }

        string git = SnapshotGit();
        CheckPlace(place, "commit_list");
        StoreSession store = await UseStoreAsync(git, place, forCapture: false, cancellationToken).ConfigureAwait(false);
        Task<GitRun> RunAsync(string verb, IReadOnlyList<string> arguments) =>
            IndexRunAsync(git, verb, arguments, store, _options.SnapshotListTimeout, cancellationToken, readOnly: true, mostOutputBytes: _options.MostListOutputBytes);

        // The index follows a capture that read every file it takes. One it passed over isn't in it, or differs from what it has; and git calls unchanged what it was told not to look at.
        GitRun changed = await RunAsync("snapshot_changed", GitCommands.ChangedTracked(place.StoreDirectory, place.WorkTree, place.Scope)).ConfigureAwait(false);
        GitRun entries = await RunAsync("snapshot_entries", GitCommands.Entries(place.StoreDirectory, place.WorkTree, place.Scope)).ConfigureAwait(false);
        if (!changed.Succeeded || !entries.Succeeded || RawDiffParser.Parse(changed.Output) is not IReadOnlyList<ChangedEntry> differing)
        {
            throw Fail("commit_list", changed.Succeeded && !entries.Succeeded ? ListCode(entries) : ListCode(changed));
        }

        HashSet<string> held = [.. EntriesIn(entries.Output).Where(entry => entry.Letter == LookedAt).Select(entry => KeyOf(entry.Path))];
        held.ExceptWith(differing.Select(entry => KeyOf(entry.Path)));
        notHeld.AddRange(there.Where(path => !held.Contains(KeyOf(path))));
        return notHeld;

        static bool IsBelow(ReadOnlySpan<byte> path, ReadOnlySpan<byte> folder) => path.Length > folder.Length && path.StartsWith(folder) && path[folder.Length] == (byte)'/';
    }

    /// <summary>What is at a path of a work tree.</summary>
    private enum Standing
    {
        Nothing,

        /// <summary>A folder that is no link.</summary>
        Folder,

        /// <summary>Anything else, a link included, and what can't be told.</summary>
        File,
    }

    /// <summary>What is there, with no link followed: git takes a file below a link to a folder as gone.</summary>
    private Standing StandingAt(string workTree, ReadOnlyMemory<byte> path)
    {
        string name = Encoding.UTF8.GetString(path.Span);
        if (name.Contains('\ufffd', StringComparison.Ordinal))
        {
            return Standing.File;
        }

        string at = workTree;
        string[] parts = name.Split('/');
        for (int index = 0; index < parts.Length; index++)
        {
            at = Path.Combine(at, parts[index]);
            FileLookup lookup = _files.Lookup(at);
            bool folder = lookup.Identity is { IsDirectory: true, IsLink: false };
            if (index == parts.Length - 1)
            {
                return lookup.IsAbsent ? Standing.Nothing : folder ? Standing.Folder : Standing.File;
            }

            if (!folder)
            {
                return lookup.IsAbsent || lookup.Identity is not null ? Standing.Nothing : Standing.File;
            }
        }

        return Standing.Nothing;
    }

    public async Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListSameAsHeadAsync(CommitPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(changes);
        (string? git, _) = _runtime.Current();
        if (git is null || changes.Count == 0 || await DriversAtAsync(git, place, cancellationToken).ConfigureAwait(false) is not IReadOnlyList<string> drivers)
        {
            return [];
        }

        Task<GitRun> RunAsync(string verb, IReadOnlyList<string> arguments, byte[]? input = null) => _runner.RunAsync(
            git, verb, arguments, readOnly: true, drivers, _options.SnapshotListTimeout, cancellationToken,
            new GitCall(Input: input, MostOutputBytes: _options.MostListOutputBytes, Trees: AgentTrees.Of(place), WholeStat: true));

        GitRun changed = await RunAsync("changed_from_head", GitCommands.ChangedFromHead(place.GitDirectory, place.WorkTree)).ConfigureAwait(false);
        GitRun entries = await EntriesOfAsync(git, place, cancellationToken).ConfigureAwait(false);

        // Of a submodule only what the index holds is asked: git isn't sent into it, and a snapshot never looked there either.
        GitRun? links = changes.Any(IsLink) ? await RunAsync("links_from_head", GitCommands.StagedFromHead(place.GitDirectory, place.WorkTree)).ConfigureAwait(false) : null;
        if (!changed.Succeeded || !entries.Succeeded || links is { Succeeded: false })
        {
            OutsideCommitsNotRead(_logger, Code(!changed.Succeeded ? changed : !entries.Succeeded ? entries : links!));
            return [];
        }

        HashSet<string> differing = KeysOf(changed.Output);
        HashSet<string> linked = links is null ? [] : KeysOf(links.Output);
        Dictionary<string, byte> letters = new(StringComparer.Ordinal);
        foreach ((byte letter, ReadOnlyMemory<byte> path) in EntriesIn(entries.Output))
        {
            letters[KeyOf(path)] = letter;
        }

        List<ReadOnlyMemory<byte>> same = [];
        List<ReadOnlyMemory<byte>> untracked = [];
        foreach (ChangedEntry change in changes)
        {
            string key = KeyOf(change.Path);
            bool indexed = letters.TryGetValue(key, out byte letter);
            bool absent = IsAbsent(place.WorkTree, change.Path);
            if (IsLink(change))
            {
                if (!linked.Contains(key) && !(indexed && absent && letter == LookedAt))
                {
                    same.Add(change.Path);
                }
            }
            else if (!differing.Contains(key))
            {
                // What git was told not to look at it calls unchanged: that holds only for a file outside a sparse checkout, which isn't there.
                if (indexed ? letter == LookedAt || (absent && (letter is SkipWorktree or SkipAndUnchanged)) : change.Change == RawChange.Added && absent)
                {
                    same.Add(change.Path);
                }
                else if (!indexed && change.Change == RawChange.Added)
                {
                    untracked.Add(change.Path);
                }
            }
        }

        if (untracked.Count > 0)
        {
            // A file git no longer tracks, and ignores, stays in the snapshots, which began with it. Exit 1: none is.
            byte[] asked = [.. untracked.SelectMany(path => (byte[])[.. GitCommands.Here, .. path.Span, 0])];
            GitRun ignored = await RunAsync("ignored", GitCommands.Ignored(place.GitDirectory, place.WorkTree), asked).ConfigureAwait(false);
            if (ignored.Succeeded)
            {
                HashSet<string> found = [.. NulSeparated(ignored.Output).Select(path => KeyOf(path[GitCommands.Here.Length..]))];
                same.AddRange(untracked.Where(path => found.Contains(KeyOf(path))));
            }
        }

        return same;

        static bool IsLink(ChangedEntry change) => change.OldMode == LinkMode || change.NewMode == LinkMode;
    }

    /// <summary>Paths by their bytes.</summary>
    private static string KeyOf(ReadOnlyMemory<byte> path) => Convert.ToBase64String(path.Span);

    private static HashSet<string> KeysOf(byte[] output) => NulSeparated(output).Select(KeyOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>Nothing is at the path. False when that can't be told, or its name is no text.</summary>
    private bool IsAbsent(string workTree, ReadOnlyMemory<byte> path)
    {
        string name = Encoding.UTF8.GetString(path.Span);
        return !name.Contains('\ufffd', StringComparison.Ordinal) && _files.Lookup(Path.Combine(workTree, name)).IsAbsent;
    }

    public async Task<CommitsToSend?> ListCommitsToSendAsync(CommitPlace place, PushDestination destination, string? start, IReadOnlyList<string> pushed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(pushed);
        (string? git, _) = _runtime.Current();
        string?[] ids = [destination.Commit, start, .. pushed];
        if (git is null || !IsUsable(place) || ids.Any(id => id is not null && !IsObjectId(id)))
        {
            OutsideCommitsNotRead(_logger, git is null ? PushUnavailableCodes.GitUnavailable : FailedCode);
            return null;
        }

        Task<IReadOnlyList<string>?> SinceAsync(IEnumerable<string?> without) => CommitsAsync(
            git, GitCommands.CommitsNotOf(place.GitDirectory, CommitsToSend.Most), [destination.Commit, .. Without(without)], wholeHistory: true, cancellationToken);
        Task<IReadOnlyList<string>?> FromRemoteAsync(bool wholeHistory) => CommitsAsync(
            git, GitCommands.CommitsNotOfRemote(place.GitDirectory, destination.Commit, destination.Remote, CommitsToSend.Most), [], wholeHistory, cancellationToken);

        // From the start, with nothing of the repository's own that could hide a commit. What the remote has is only as its remote-tracking refs say: with none, a push sends all of the
        // history. In a shallow clone that has none, all of the history is what is here.
        IReadOnlyList<string>? fromStart = await SinceAsync([start, .. pushed]).ConfigureAwait(false);
        IReadOnlyList<string>? since = fromStart is null || pushed.Count == 0 ? fromStart : await SinceAsync([start]).ConfigureAwait(false);
        IReadOnlyList<string>? fromRemote = since is null ? null : await FromRemoteAsync(wholeHistory: true).ConfigureAwait(false) ?? await FromRemoteAsync(wholeHistory: false).ConfigureAwait(false);
        if (fromRemote is null)
        {
            return null;
        }

        string[] earlier = since!.Count >= CommitsToSend.Most ? [] : [.. fromRemote.Except(since, StringComparer.Ordinal)];
        if (earlier.Length == 0)
        {
            return new CommitsToSend(fromStart!, fromRemote);
        }

        GitRun oldest = await _runner.RunAsync(
            git, "commit_subjects", GitCommands.Subjects(place.GitDirectory), readOnly: true, [], _options.SnapshotListTimeout, cancellationToken,
            new GitCall(Input: Lines([earlier[^1]]), MostOutputBytes: _options.MostListOutputBytes, WholeHistory: true)).ConfigureAwait(false);
        if (!oldest.Succeeded || !SubjectsIn(oldest.Output).TryGetValue(earlier[^1], out (string? Parent, string Subject) read))
        {
            OutsideCommitsNotRead(_logger, oldest.Succeeded ? FailedCode : Code(oldest));
            return null;
        }

        return new CommitsToSend(fromStart!, fromRemote) { Earlier = earlier, BeforeEarlier = read.Parent };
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
            git, verb, arguments, readOnly: true, [], _options.SnapshotListTimeout, cancellationToken, new GitCall(Input: Lines(lines), MostOutputBytes: _options.MostListOutputBytes, WholeHistory: true));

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
    private async Task<IReadOnlyList<string>?> CommitsAsync(string git, IReadOnlyList<string> arguments, IReadOnlyList<string> revisions, bool wholeHistory, CancellationToken cancellationToken)
    {
        GitRun run = await _runner.RunAsync(
            git, "commits_to_send", arguments, readOnly: true, [], _options.SnapshotListTimeout, cancellationToken, new GitCall(Input: Lines(revisions), MostOutputBytes: _options.MostListOutputBytes, WholeHistory: wholeHistory)).ConfigureAwait(false);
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
