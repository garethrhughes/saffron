using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Snapshots in the thread's own store (feature 0005, section 3), with their argument lists in <see cref="GitCommands"/>.
/// The user's repository is read (its objects through the store's alternates, its index copied once, its exclude file
/// copied, its <c>HEAD</c> asked for) and never written. Git chooses no path: it lists, Saffron looks at every path
/// itself (<see cref="PathVetting"/>), and git is handed only what passed.
/// </summary>
public sealed partial class GitTool
{
    private const string HeadName = "HEAD";
    private const string RefExistsWords = "reference already exists";
    private const string FailedToReadWords = "failed to read";
    private const string PermissionDeniedWords = "Permission denied";
    private const string IgnoringPathWords = "Ignoring path ";

    /// <summary>What a shell reports for a child a signal ended, and .NET with it: 128 plus the signal's number. 129 is also git's own usage error, so a signal is read from 130 up.</summary>
    internal const int FirstSignalExitCode = 130;

    private readonly IFileIdentityReader _files;

    /// <summary>A store that is there and unchanged, and the filter drivers every call on it empties.</summary>
    /// <param name="ExcludesFile">The user's <c>core.excludesFile</c> as they wrote it, for the listing of untracked files; null when unset.</param>
    private sealed record StoreSession(SnapshotPlace Place, IReadOnlyList<string> Drivers, string? ExcludesFile = null);

    public async Task<TreeCapture> CaptureTreeAsync(SnapshotPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        string git = SnapshotGit();
        CheckPlace(place, "capture");
        CheckWorkspace(place);
        if (!Directory.Exists(place.SourceGitDirectory) || !Directory.Exists(SnapshotStoreFiles.BorrowedObjects(place)))
        {
            throw Fail("capture", SnapshotCodes.RepositoryUnreachable);
        }

        try
        {
            ConfigFacts source = await ScanFactsAsync(git, GitCommands.ConfigScanAt(place.SourceGitDirectory), cancellationToken).ConfigureAwait(false);
            if (source.ReferencesElsewhere)
            {
                throw Fail("capture", SnapshotCodes.RepositoryUnsupported);
            }

            await EnsureStoreAsync(git, place, source.ObjectFormat, cancellationToken).ConfigureAwait(false);

            // New until a snapshot is written into it, not only in the capture that made it (X2d-I4).
            bool made = !SnapshotStoreFiles.HoldsSnapshot(place);
            StoreSession store = await UseStoreAsync(git, place, forCapture: true, cancellationToken).ConfigureAwait(false);

            // ADR 0028 point 4: no git is run on a repository whose own configuration Saffron refuses, not even the one
            // that reads HEAD. The snapshot does not need it: the store's configuration is its own.
            bool refused = source.HasIncludes || source.CoreWorktreeSet || source.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers;
            string? head = refused ? null : await HeadAsync(git, place, source.LocalFilterDrivers, cancellationToken).ConfigureAwait(false);
            string seed = File.Exists(place.IndexFile) ? SnapshotSeeds.Kept : await SeedAsync(git, store, head, copy: true, cancellationToken).ConfigureAwait(false);

            // Z2d-2: a git that died under a file changing while it read it is `tree_changing`, and that is this capture's
            // answer. The one retry is the engine's (SnapshotRecorder), on its clock and inside its budget; the capture it
            // then asks for begins, as every capture does, with the sweep of what the dead git left (X2d-I3).
            try
            {
                (string tree, SnapshotSkips skips) = await IndexAndTreeAsync(git, store, cancellationToken).ConfigureAwait(false);
                return new TreeCapture(tree, head, skips, await HoldsUnseenAsync(git, store, cancellationToken).ConfigureAwait(false), seed, made);
            }
            catch (GitOperationException failure) when (failure.Code == SnapshotCodes.GitFailed)
            {
                // Z2d-3: an index git cannot use (a split index, a seed that is not an index, an entry whose borrowed
                // object has gone) is replaced by HEAD's tree, once.
                File.Delete(place.IndexFile);
                SnapshotStoreFiles.Sweep(place);
                seed = await SeedAsync(git, store, head, copy: false, cancellationToken).ConfigureAwait(false);
                (string tree, SnapshotSkips skips) = await IndexAndTreeAsync(git, store, cancellationToken).ConfigureAwait(false);
                return new TreeCapture(tree, head, skips, await HoldsUnseenAsync(git, store, cancellationToken).ConfigureAwait(false), seed, made);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw Fail("capture", SnapshotCodes.StoreFailed);
        }
    }

    public async Task<string> WriteSnapshotAsync(SnapshotPlace place, int number, string kind, string tree, string? parent, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(tree);
        string git = SnapshotGit();
        CheckPlace(place, "commit_tree");
        if (number < 0 || !IsSnapshotKind(kind) || !IsObjectId(tree) || (parent is not null && !IsObjectId(parent)))
        {
            throw Fail("commit_tree", SnapshotCodes.GitFailed);
        }

        try
        {
            if (!SnapshotStoreFiles.Exists(place))
            {
                throw Fail("commit_tree", SnapshotCodes.StoreFailed);
            }

            StoreSession store = await UseStoreAsync(git, place, forCapture: false, cancellationToken).ConfigureAwait(false);

            // Section 3.5: the engine's clock, in UTC; the same tree, parent, number, kind and time give the same commit.
            string date = "@" + at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + " +0000";
            GitRun committed = await _runner.RunAsync(
                git, "commit_tree", GitCommands.SnapshotCommit(place.StoreDirectory, number, kind, tree, parent), readOnly: false, store.Drivers, _options.CommandTimeout,
                cancellationToken, new GitCall(new StoreCall(CommitDate: date))).ConfigureAwait(false);
            string commit = committed.Text.Trim();
            if (!committed.Succeeded || !IsObjectId(commit))
            {
                throw Fail("commit_tree", Code(committed));
            }

            GitRun written = await _runner.RunAsync(
                git, "ref_write", GitCommands.WriteSnapshotRef(place.StoreDirectory, GitCommands.SnapshotRef(place.ThreadId, number), commit), readOnly: false, store.Drivers,
                _options.CommandTimeout, cancellationToken, new GitCall(new StoreCall())).ConfigureAwait(false);
            if (!written.Succeeded)
            {
                // V2d-9: the ref is there already, left by a crash between it and its row. The engine prunes and retries.
                throw Fail("ref_write", written.ErrorText.Contains(RefExistsWords, StringComparison.Ordinal) ? SnapshotCodes.RefExists : Code(written));
            }

            SnapshotStoreFiles.MarkSnapshot(place);
            return commit;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw Fail("commit_tree", SnapshotCodes.StoreFailed);
        }
    }

    public async Task<int> PruneSnapshotRefsAsync(SnapshotPlace place, IReadOnlySet<int> keep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(keep);
        string git = SnapshotGit();
        CheckPlace(place, "refs_list");
        try
        {
            if (!SnapshotStoreFiles.Exists(place))
            {
                return 0;
            }

            StoreSession store = await UseStoreAsync(git, place, forCapture: false, cancellationToken).ConfigureAwait(false);
            GitRun listed = await _runner.RunAsync(
                git, "refs_list", GitCommands.SnapshotRefs(place.StoreDirectory, place.ThreadId), readOnly: true, store.Drivers, _options.CommandTimeout, cancellationToken,
                new GitCall(new StoreCall())).ConfigureAwait(false);
            if (!listed.Succeeded)
            {
                throw Fail("refs_list", Code(listed));
            }

            string prefix = GitCommands.SnapshotRefPrefix + place.ThreadId + "/";
            StringBuilder deletions = new();
            int count = 0;
            foreach (string line in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = line.Split('\0');
                if (parts.Length != 2 || !parts[0].StartsWith(prefix, StringComparison.Ordinal) || !IsObjectId(parts[1]))
                {
                    throw Fail("refs_list", SnapshotCodes.GitFailed);
                }

                bool kept = int.TryParse(parts[0].AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && keep.Contains(number);
                if (!kept)
                {
                    // Each deletion names the value it expects.
                    deletions.Append("delete ").Append(parts[0]).Append('\0').Append(parts[1]).Append('\0');
                    count++;
                }
            }

            if (count == 0)
            {
                return 0;
            }

            GitRun deleted = await _runner.RunAsync(
                git, "refs_delete", GitCommands.DeleteRefs(place.StoreDirectory), readOnly: false, store.Drivers, _options.CommandTimeout, cancellationToken,
                new GitCall(new StoreCall(), Encoding.UTF8.GetBytes(deletions.ToString()))).ConfigureAwait(false);
            return deleted.Succeeded ? count : throw Fail("refs_delete", Code(deleted));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw Fail("refs_list", SnapshotCodes.StoreFailed);
        }
    }

    /// <summary>The pinned git, or a <see cref="GitOperationException"/> with <c>git_changed</c> or <c>git_missing</c>.</summary>
    private string SnapshotGit()
    {
        (string? git, GitAvailability availability) = _runtime.Current();
        return git ?? throw new GitOperationException(availability.Status == GitStatus.Changed ? SnapshotCodes.GitChanged : SnapshotCodes.GitMissing);
    }

    /// <summary>
    /// The place is one Saffron can work in: absolute paths, a thread id and a scope that can stand in a ref and a
    /// pathspec, and a store that is not in or around anything of the user's (the store is deleted and made by Saffron).
    /// </summary>
    private void CheckPlace(SnapshotPlace place, string verb)
    {
        bool paths = Path.IsPathFullyQualified(place.StoreDirectory) && Path.IsPathFullyQualified(place.IndexFile) && Path.IsPathFullyQualified(place.WorkTree)
            && Path.IsPathFullyQualified(place.SourceGitDirectory) && Path.IsPathFullyQualified(place.CommonDirectory);
        bool thread = place.ThreadId.Length is > 0 and <= 128 && place.ThreadId.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
        bool scope = place.Scope.Length == 0 || place.Scope.Split('/').All(part => part.Length > 0 && part is not ("." or "..") && !string.Equals(part, ".git", StringComparison.OrdinalIgnoreCase));
        if (!paths || !thread || !scope
            || Overlap(place.StoreDirectory, place.WorkTree) || Overlap(place.StoreDirectory, place.CommonDirectory) || Overlap(place.StoreDirectory, place.SourceGitDirectory)
            || Overlap(place.IndexFile, place.StoreDirectory) || Within(place.IndexFile, place.WorkTree) || Within(place.IndexFile, place.CommonDirectory)
            || Within(place.IndexFile, place.SourceGitDirectory))
        {
            throw Fail(verb, SnapshotCodes.StoreFailed);
        }
    }

    /// <summary>Section 3.4, step 1: the work tree's root is a folder, not a link, and so is every folder down to the scope.</summary>
    private void CheckWorkspace(SnapshotPlace place)
    {
        string folder = place.WorkTree;
        string[] parts = place.Scope.Length == 0 ? [] : place.Scope.Split('/');
        for (int index = 0; index <= parts.Length; index++)
        {
            if (_files.Read(folder) is not { IsDirectory: true, IsLink: false })
            {
                throw Fail("capture", SnapshotCodes.WorkspaceMissing);
            }

            if (index < parts.Length)
            {
                folder = Path.Combine(folder, parts[index]);
            }
        }
    }

    private static bool Overlap(string one, string other) => Within(one, other) || Within(other, one);

    /// <summary><paramref name="path"/> is <paramref name="folder"/> or under it.</summary>
    private static bool Within(string path, string folder)
    {
        string inner = Path.TrimEndingDirectorySeparator(path);
        string outer = Path.TrimEndingDirectorySeparator(folder);
        return inner == outer || inner.StartsWith(outer + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static bool IsSnapshotKind(string kind) =>
        kind is SnapshotKinds.Baseline or SnapshotKinds.LateBaseline or SnapshotKinds.BeforeTurn or SnapshotKinds.AfterTurn;

    /// <summary>A configuration as git reads it, as facts. Reading configuration runs no program.</summary>
    private async Task<ConfigFacts> ScanFactsAsync(string git, IReadOnlyList<string> scan, CancellationToken cancellationToken)
    {
        GitRun scanned = await _runner.RunAsync(git, "config_scan", scan, readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        return scanned.Succeeded ? GitConfigScan.Parse(scanned.Output) : throw Fail("config_scan", StopsAtReferences(scanned) ? SnapshotCodes.RepositoryUnsupported : Code(scanned));
    }

    /// <summary>Section 3.4, step 2, first half: the store made from nothing when its marker is not there.</summary>
    private async Task EnsureStoreAsync(string git, SnapshotPlace place, string objectFormat, CancellationToken cancellationToken)
    {
        if (SnapshotStoreFiles.Exists(place))
        {
            return;
        }

        if (objectFormat is not (ConfigFacts.Sha1 or ConfigFacts.Sha256))
        {
            throw Fail("store_init", SnapshotCodes.StoreFailed);
        }

        Stopwatch watch = Stopwatch.StartNew();
        SnapshotStoreFiles.Clear(place);
        GitRun made = await _runner.RunAsync(
            git, "store_init", GitCommands.InitStore(place.StoreDirectory, SnapshotStoreFiles.TemplateDirectory(place), objectFormat), readOnly: false, [], _options.CommandTimeout,
            cancellationToken, new GitCall(new StoreCall())).ConfigureAwait(false);
        if (!made.Succeeded)
        {
            throw Fail("store_init", made.TimedOut ? SnapshotCodes.TimedOut : SnapshotCodes.StoreFailed);
        }

        if (!SnapshotStoreFiles.Finish(place))
        {
            throw Fail("store_init", SnapshotCodes.StoreFailed);
        }

        StoreMade(_logger, objectFormat, watch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Section 3.4, step 2, on every run: the store's own files are still Saffron's and the store's configuration is
    /// scanned. The store is Saffron's own, so anything of a repository's in its local scope (an include,
    /// <c>core.worktree</c>, a filter driver, a hook) is <c>store_changed</c>. Before a capture only, the user's exclude file is
    /// copied in and what a killed git left is swept (review R10).
    /// </summary>
    private async Task<StoreSession> UseStoreAsync(string git, SnapshotPlace place, bool forCapture, CancellationToken cancellationToken)
    {
        if (!SnapshotStoreFiles.IsIntact(place))
        {
            throw Fail("store_check", SnapshotCodes.StoreChanged);
        }

        if (forCapture)
        {
            // Review R10: the sweep walks the whole store, so it runs before a capture only. A diff writes nothing, and
            // a snapshot's commit and ref follow a capture that has just swept.
            if (!SnapshotStoreFiles.CopyExclude(place, _files, _options.MostExcludeBytes))
            {
                // X2d-R4, review round 2: fail-open, and said. The thread's id and nothing of the file.
                ExcludeNotHonoured(_logger, place.ThreadId);
            }

            SnapshotStoreFiles.Sweep(place);
        }

        ConfigFacts config = await ScanFactsAsync(git, GitCommands.ConfigScanAt(place.StoreDirectory), cancellationToken).ConfigureAwait(false);
        // Issue #48: a store call reads neither the user's configuration nor the system's, so a hook could fire at its ref update only from here.
        if (config.HasIncludes || config.CoreWorktreeSet || config.ReferencesElsewhere || config.LocalFilterDrivers.Count > 0 || config.RepositoryHasConfigHooks)
        {
            throw Fail("store_check", SnapshotCodes.StoreChanged);
        }

        if (config.AllFilterDrivers.Count > GitConfigScan.MostFilterDrivers)
        {
            throw Fail("store_check", SnapshotCodes.TooManyFilters);
        }

        return new StoreSession(place, config.AllFilterDrivers, config.UserExcludesFile);
    }

    /// <summary>Command 2: the checkout's <c>HEAD</c> commit, read only; null when it has none (an unborn branch) or it cannot be read.</summary>
    private async Task<string?> HeadAsync(string git, SnapshotPlace place, IReadOnlyList<string> sourceDrivers, CancellationToken cancellationToken)
    {
        GitRun head = await _runner.RunAsync(git, "source_head", GitCommands.BaseCommit(place.SourceGitDirectory, HeadName), readOnly: true, sourceDrivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string commit = head.Text.Trim();
        return head.Succeeded && IsObjectId(commit) ? commit : null;
    }

    /// <summary>Section 3.4, step 3: the private index from a copy of the checkout's own, else from <c>HEAD</c>'s tree, else empty.</summary>
    private async Task<string> SeedAsync(string git, StoreSession store, string? head, bool copy, CancellationToken cancellationToken)
    {
        string seed;
        if (copy && SnapshotStoreFiles.TryCopySeed(store.Place, _files, _options.MostSeedIndexBytes))
        {
            seed = SnapshotSeeds.CheckoutIndex;
        }
        else if (head is not null)
        {
            GitRun read = await IndexRunAsync(git, "seed_tree", GitCommands.SeedFromTree(store.Place.StoreDirectory, head), store, _options.SnapshotListTimeout, cancellationToken).ConfigureAwait(false);
            if (!read.Succeeded)
            {
                throw Fail("seed_tree", Code(read));
            }

            seed = SnapshotSeeds.HeadTree;
        }
        else
        {
            GitRun emptied = await IndexRunAsync(git, "seed_empty", GitCommands.SeedEmpty(store.Place.StoreDirectory), store, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            if (!emptied.Succeeded)
            {
                throw Fail("seed_empty", Code(emptied));
            }

            seed = SnapshotSeeds.Empty;
        }

        IndexSeeded(_logger, seed);
        return seed;
    }

    /// <summary>What the two listings gave and what Saffron's look at every path made of them.</summary>
    /// <param name="OverBound">The fixed code when there is more to add than a snapshot takes; else null.</param>
    private sealed record Listing(IReadOnlyList<ChangedEntry> Tracked, byte[] Untracked, VettedPaths Paths, string? OverBound);

    /// <summary>Section 3.4, steps 4 to 8: list, look at every path, remove, add, write the tree.</summary>
    private async Task<(string Tree, SnapshotSkips Skips)> IndexAndTreeAsync(string git, StoreSession store, CancellationToken cancellationToken)
    {
        SnapshotPlace place = store.Place;
        Listing listing = await ListAsync(git, store, cancellationToken).ConfigureAwait(false);
        if (listing.OverBound is not null)
        {
            // Review R1: the bounds are on new or changed content. A private index with no stat data (seeded from HEAD's
            // tree, or left so by a capture that failed) makes command 5 list every tracked file, changed or not. The
            // refresh gives the unchanged ones their stat data, so they are no longer listed; then the lists are made
            // once more. It runs only here, so an index that is over the bound for that reason cures itself at the next
            // capture, and one that really holds too much still fails.
            GitRun refreshed = await IndexRunAsync(
                git, "snapshot_refresh", GitCommands.RefreshIndex(place.StoreDirectory, place.WorkTree), store, _options.SnapshotUpdateTimeout, cancellationToken).ConfigureAwait(false);
            if (!refreshed.Succeeded)
            {
                throw Fail("snapshot_refresh", CaptureCode(refreshed));
            }

            listing = await ListAsync(git, store, cancellationToken).ConfigureAwait(false);
            if (listing.OverBound is string code)
            {
                throw Fail("snapshot_update", code);
            }
        }

        VettedPaths paths = listing.Paths;
        GitRun? added = await UpdateIndexAsync(git, store, paths, cancellationToken).ConfigureAwait(false);
        if (added is { Succeeded: false, TimedOut: false } && added.ErrorText.Contains(PermissionDeniedWords, StringComparison.Ordinal))
        {
            // A file of another owner that this user cannot read after all (its group was not resolved): once more, with
            // every such file left out and counted.
            paths = Vet(place, listing.Tracked, listing.Untracked, ownedFilesOnly: true);
            if (BoundCode(paths) is string code)
            {
                throw Fail("snapshot_update", code);
            }

            added = await UpdateIndexAsync(git, store, paths, cancellationToken).ConfigureAwait(false);
        }

        if (added is { Succeeded: false })
        {
            throw Fail("snapshot_update", CaptureCode(added));
        }

        // Infosec F-1: a path git passed over for a rule of its own that Saffron's look does not know (V2d-17: a link
        // named as the submodule file) is in no snapshot. It is counted, never taken as recorded.
        int ignored = added is null ? 0 : IgnoredPaths(added.ErrorText);
        if (ignored > 0)
        {
            PathsIgnored(_logger, ignored);
        }

        GitRun written = await IndexRunAsync(git, "write_tree", GitCommands.WriteTree(place.StoreDirectory), store, _options.SnapshotTreeTimeout, cancellationToken).ConfigureAwait(false);
        string tree = written.Text.Trim();
        if (!written.Succeeded || !IsObjectId(tree))
        {
            throw Fail("write_tree", CaptureCode(written));
        }

        return (tree, new SnapshotSkips(paths.TooLarge, paths.Nested, paths.Other + ignored));
    }

    /// <summary>
    /// <see cref="TreeCapture.HoldsUnseen"/>, from the entries of the index the tree was just written from. A list git didn't give, or gave too much of, is a yes: a snapshot is never
    /// lost over it.
    /// </summary>
    private async Task<bool> HoldsUnseenAsync(string git, StoreSession store, CancellationToken cancellationToken)
    {
        SnapshotPlace place = store.Place;
        GitRun listed = await IndexRunAsync(
            git, "snapshot_entries", GitCommands.Entries(place.StoreDirectory, place.WorkTree, place.Scope), store, _options.SnapshotListTimeout, cancellationToken,
            readOnly: true, mostOutputBytes: _options.MostListOutputBytes).ConfigureAwait(false);
        return !listed.Succeeded || listed.OutputTooLarge || UnseenEntries.AnyIn(place.WorkTree, listed.Output, _files);
    }

    /// <summary>How many paths command 8 said it ignored: one line each on standard error, read only to be counted.</summary>
    internal static int IgnoredPaths(string errorText)
    {
        int count = 0;
        foreach (ReadOnlySpan<char> line in errorText.AsSpan().EnumerateLines())
        {
            if (line.StartsWith(IgnoringPathWords, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Steps 4 to 6: commands 5 and 6, then Saffron's look at every path. More than a snapshot takes is an answer here,
    /// not a failure: the caller refreshes the index once and asks again.
    /// </summary>
    private async Task<Listing> ListAsync(string git, StoreSession store, CancellationToken cancellationToken)
    {
        SnapshotPlace place = store.Place;
        GitRun changed = await IndexRunAsync(
            git, "snapshot_changed", GitCommands.ChangedTracked(place.StoreDirectory, place.WorkTree, place.Scope), store, _options.SnapshotListTimeout, cancellationToken,
            readOnly: true, mostOutputBytes: _options.MostListOutputBytes).ConfigureAwait(false);
        if (changed is { OutputTooLarge: true, TimedOut: false })
        {
            return new Listing([], [], new VettedPaths([], [], 0, 0, 0, 0), SnapshotCodes.TooManyFiles);
        }

        IReadOnlyList<ChangedEntry>? tracked = changed.Succeeded ? RawDiffParser.Parse(changed.Output) : null;
        if (tracked is null)
        {
            throw Fail("snapshot_changed", CaptureCode(changed));
        }

        GitRun others = await IndexRunAsync(
            git, "snapshot_untracked", GitCommands.Untracked(place.StoreDirectory, place.WorkTree, place.Scope), store, _options.SnapshotListTimeout, cancellationToken,
            readOnly: true, mostOutputBytes: _options.MostListOutputBytes).ConfigureAwait(false);
        if (!others.Succeeded)
        {
            throw Fail("snapshot_untracked", ListCode(others));
        }

        VettedPaths paths = Vet(place, tracked, others.Output, ownedFilesOnly: false);
        return new Listing(tracked, others.Output, paths, BoundCode(paths));
    }

    /// <summary>O-8: more paths to add or update than a snapshot takes, or more bytes in them.</summary>
    private string? BoundCode(VettedPaths paths) =>
        paths.Add.Count > _options.MostSnapshotPaths ? SnapshotCodes.TooManyFiles
        : paths.AddBytes > _options.MostSnapshotBytes ? SnapshotCodes.TooMuchData
        : null;

    /// <summary>Step 6. A submodule's entry is never touched (the flag on command 5 already leaves it out).</summary>
    private VettedPaths Vet(SnapshotPlace place, IReadOnlyList<ChangedEntry> tracked, byte[] untracked, bool ownedFilesOnly)
    {
        PathVetting vetting = new(_files, place.WorkTree, _options.MostSnapshotFileBytes, ownedFilesOnly);
        foreach (ChangedEntry entry in tracked)
        {
            if (entry.OldMode != RawDiffParser.GitLinkMode && entry.NewMode != RawDiffParser.GitLinkMode)
            {
                vetting.Tracked(entry.Path.Span);
            }
        }

        ReadOnlySpan<byte> rest = untracked;
        while (rest.Length > 0)
        {
            int end = rest.IndexOf((byte)0);
            if (end < 0)
            {
                throw Fail("snapshot_untracked", SnapshotCodes.GitFailed);
            }

            vetting.Untracked(rest[..end]);
            rest = rest[(end + 1)..];
        }

        VettedPaths paths = vetting.Result;
        SnapshotPaths(_logger, paths.Add.Count, paths.Remove.Count, paths.TooLarge, paths.Nested, paths.Other);
        return paths;
    }

    /// <summary>Step 7: command 7 with every removal, then command 8 with the paths found present. Returns command 8's run, or null when there was nothing to add.</summary>
    private async Task<GitRun?> UpdateIndexAsync(string git, StoreSession store, VettedPaths paths, CancellationToken cancellationToken)
    {
        SnapshotPlace place = store.Place;
        if (paths.Remove.Count > 0)
        {
            GitRun removed = await IndexRunAsync(
                git, "snapshot_force_remove", GitCommands.ForceRemove(place.StoreDirectory, place.WorkTree), store, _options.SnapshotTreeTimeout, cancellationToken,
                input: NulSeparated(paths.Remove)).ConfigureAwait(false);
            if (!removed.Succeeded)
            {
                throw Fail("snapshot_force_remove", CaptureCode(removed));
            }
        }

        return paths.Add.Count == 0
            ? null
            : await IndexRunAsync(
                git, "snapshot_update", GitCommands.AddAndUpdate(place.StoreDirectory, place.WorkTree), store, _options.SnapshotUpdateTimeout, cancellationToken,
                input: NulSeparated(paths.Add)).ConfigureAwait(false);
    }

    /// <summary>A command that reads or writes the thread's private index, on its store.</summary>
    private Task<GitRun> IndexRunAsync(
        string git, string verb, IReadOnlyList<string> arguments, StoreSession store, TimeSpan timeout, CancellationToken cancellationToken, bool readOnly = false,
        byte[]? input = null, int? mostOutputBytes = null) =>
        _runner.RunAsync(git, verb, arguments, readOnly, store.Drivers, timeout, cancellationToken, new GitCall(new StoreCall(store.Place.IndexFile, ExcludesFile: store.ExcludesFile), input, mostOutputBytes));

    private static byte[] NulSeparated(IReadOnlyList<string> paths)
    {
        using MemoryStream bytes = new();
        foreach (string path in paths)
        {
            bytes.Write(Encoding.UTF8.GetBytes(path));
            bytes.WriteByte(0);
        }

        return bytes.ToArray();
    }

    /// <summary>
    /// Why a capture command failed (section 6.3). Z2d-2: git ended by a signal (SIGBUS when a file shrinks while it is
    /// mapped), or saying it failed to read, is the tree changing under it.
    /// </summary>
    private static string CaptureCode(GitRun run) =>
        run.TimedOut ? SnapshotCodes.TimedOut
        : run.ExitCode >= FirstSignalExitCode || run.ErrorText.Contains(FailedToReadWords, StringComparison.Ordinal) ? SnapshotCodes.TreeChanging
        : SnapshotCodes.GitFailed;

    /// <summary>A listing: more output than its bound is more paths than a snapshot takes.</summary>
    private static string ListCode(GitRun run) => run is { OutputTooLarge: true, TimedOut: false } ? SnapshotCodes.TooManyFiles : CaptureCode(run);

    [LoggerMessage(EventId = 6006, Level = LogLevel.Information, Message = "Git snapshot store made: object format {ObjectFormat} in {ElapsedMilliseconds} ms")]
    private static partial void StoreMade(ILogger logger, string objectFormat, long elapsedMilliseconds);

    [LoggerMessage(EventId = 6007, Level = LogLevel.Information, Message = "Git private index seeded: {Seed}")]
    private static partial void IndexSeeded(ILogger logger, string seed);

    [LoggerMessage(EventId = 6009, Level = LogLevel.Warning, Message = "Git snapshot: {Count} paths git passed over, counted as not recorded")]
    private static partial void PathsIgnored(ILogger logger, int count);

    [LoggerMessage(EventId = 6010, Level = LogLevel.Warning, Message = "Git snapshot of thread {SnapshotThreadId}: the user's exclude file is there but is not a regular file within the bound, so it is not honoured and what it ignores is recorded")]
    private static partial void ExcludeNotHonoured(ILogger logger, string snapshotThreadId);

    [LoggerMessage(EventId = 6008, Level = LogLevel.Debug, Message = "Git snapshot paths: {ToAdd} to add, {ToRemove} to remove, {TooLarge} too large, {Nested} nested, {Other} other")]
    private static partial void SnapshotPaths(ILogger logger, int toAdd, int toRemove, int tooLarge, int nested, int other);
}
