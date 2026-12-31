using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Core.Git;
using Saffron.Core.Text;

namespace Saffron.Git;

/// <summary>
/// The user's push (feature 0035, AC-5 to AC-8; ADR 0075, points 2, 3 and 6). Where it goes is read locally from the user's
/// configuration and refs, with no network. The push itself is the one git call with the network and the user's own credentials:
/// it runs in a session of its own with no terminal, standard input closed and <c>GIT_TERMINAL_PROMPT=0</c>, so anything that would
/// ask in a terminal fails instead of waiting. It sends one explicit branch-to-branch refspec and is never forced. Before git runs,
/// the destination is read again: the branch must still be the destination's and at the commit the panel named. The user's hooks
/// run only on their answer, and a hooks folder inside the work tree only while it is as it was when the thread started.
/// <para>
/// Git's reason for a refusal is handed back, one line, with any URL's user name and password removed, for the panel to show. It is
/// never logged; the log has the outcome code, the remote's name, whether hooks ran and milliseconds.
/// </para>
/// </summary>
public sealed partial class GitTool
{
    private const string RemotesPrefix = "refs/remotes/";
    private const string Origin = "origin";

    public async Task<PushDestinationRead> ReadPushDestinationAsync(CommitPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        (string? git, _) = _runtime.Current();
        if (git is null)
        {
            return new PushDestinationUnavailable(PushUnavailableCodes.GitUnavailable);
        }

        (PushDestinationRead read, _, _) = await ReadDestinationAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (read is PushDestinationUnavailable unavailable)
        {
            PushUnavailableLog(_logger, unavailable.Code);
        }

        return read;
    }

    public async Task<GitPushOutcome> PushAsync(CommitPlace place, PushDestination destination, PushOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(options);
        Stopwatch watch = Stopwatch.StartNew();
        // Infosec over feature 0035, N-1: a name git takes may still hold a character that draws as nothing.
        string remote = GitCommands.IsPushName(destination.Remote) ? HiddenCharacters.Replace(destination.Remote) : "-";
        bool hooksRan = false;
        GitPushOutcome outcome;
        try
        {
            (outcome, hooksRan) = await PushCoreAsync(place, destination, options, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The runner killed git and every process it started (a hook, ssh) before it let go. The log's "hooks ran" stays false
            // here even if a pre-push hook had started: the log line only, never the outcome or an event (re-review, accepted).
            outcome = new GitPushRefused(PushCodes.Cancelled, Reason: null);
        }

        if (outcome is GitPushed pushed)
        {
            string pushedCode = PushedCode(pushed.As);
            PushedLog(_logger, pushedCode, remote, hooksRan, watch.ElapsedMilliseconds);
        }
        else
        {
            PushRefusedLog(_logger, ((GitPushRefused)outcome).Code, remote, hooksRan, watch.ElapsedMilliseconds);
        }

        return outcome;
    }

    /// <returns>The outcome, and whether the user's pre-push hook was let run: git's push started, hooks on, and one there.</returns>
    private async Task<(GitPushOutcome Outcome, bool HooksRan)> PushCoreAsync(CommitPlace place, PushDestination destination, PushOptions options, CancellationToken cancellationToken)
    {
        if (!IsUsable(place) || !GitCommands.IsPushName(destination.Remote) || !GitCommands.IsPushName(destination.Branch)
            || !GitCommands.IsPushName(destination.DestinationBranch) || !IsObjectId(destination.Commit))
        {
            return (PushRefused(PushCodes.NoDestination), false);
        }

        (string? git, _) = _runtime.Current();
        if (git is null)
        {
            return (PushRefused(PushCodes.GitUnavailable), false);
        }

        // What the panel named is what is sent: the same remote and branches, the branch still checked out and at the same commit.
        (PushDestinationRead read, ConfigFacts? config, AgentTrees? found) = await ReadDestinationAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (read is PushDestinationUnavailable unavailable)
        {
            string code = unavailable.Code switch
            {
                PushUnavailableCodes.GitUnavailable => PushCodes.GitUnavailable,
                PushUnavailableCodes.RepositoryUnsupported => PushCodes.RepositoryUnsupported,
                PushUnavailableCodes.ConfigurationInTree => PushCodes.ConfigurationInTree,
                PushUnavailableCodes.ProgramInTree => PushCodes.ProgramInTree,
                PushUnavailableCodes.TimedOut => PushCodes.TimedOut,
                _ => PushCodes.NoDestination,
            };
            return (PushRefused(code) with { Setting = unavailable.Setting, Cause = unavailable.Cause }, false);
        }

        PushDestination now = ((PushDestinationFound)read).Destination;
        if (now.Remote != destination.Remote || now.Branch != destination.Branch || now.DestinationBranch != destination.DestinationBranch)
        {
            return (PushRefused(PushCodes.NoDestination), false);
        }

        // Issue #47: the same name may by now lead elsewhere (its URL, pushurl or an insteadOf changed): the address git would use is compared too.
        if (now.Host != destination.Host || now.LocalFolder != destination.LocalFolder || now.SeveralPushUrls != destination.SeveralPushUrls || now.Address != destination.Address)
        {
            return (PushRefused(PushCodes.DestinationChanged), false);
        }

        if (now.Commit != destination.Commit)
        {
            return (PushRefused(PushCodes.BranchMoved), false);
        }

        // As for the commit: hooks an agent can write run only as they were at the start.
        AgentTrees trees = found!;
        if (options is { RunHooks: true, WithoutChangedHooks: true })
        {
            // ADR 0075, amendment 8: as for the commit.
            if (await Task.Run(() => HooksRefused(config!.HooksPath, place, trees, runHooks: true, options.HooksBaseline), cancellationToken).ConfigureAwait(false) is null)
            {
                return (PushRefused(PushCodes.HooksNotChanged), false);
            }

            options = options with { RunHooks = false };
        }

        if (ConfigHooksRefused(config!, options.RunHooks, trees))
        {
            return (PushRefused(PushCodes.RepositoryUnsupported), false);
        }

        if (await Task.Run(() => HooksRefused(config!.HooksPath, place, trees, options.RunHooks, options.HooksBaseline), cancellationToken).ConfigureAwait(false) is string hooksRefused)
        {
            return (PushRefused(hooksRefused == CommitCodes.HooksChanged ? PushCodes.HooksChanged : PushCodes.RepositoryUnsupported) with { CanLeaveHooksOut = CanLeaveOut(hooksRefused, config!) }, false);
        }

        // Git-lfs sends large files from the pre-push hook alone.
        bool hooksRan = options.RunHooks && PrePushRuns(config!.HooksPath, place);
        if ((hooksRan || (options.RunHooks && config!.HasConfigHooks)) && await LfsAddressRefusedAsync(git, place, now.Remote, config!, options.LfsBaseline, cancellationToken).ConfigureAwait(false) is { } elsewhere)
        {
            return (elsewhere, false);
        }

        GitRun pushed = await _runner.RunAsync(
            git, "push", GitCommands.Push(place.GitDirectory, place.WorkTree, now.Remote, now.Branch, now.DestinationBranch, options.RunHooks, now.SetsUpstream),
            readOnly: false, [], _options.PushTimeout, cancellationToken, new GitCall(UserHooks: options.RunHooks, Network: true, Trees: trees)).ConfigureAwait(false);
        return (PushResult(pushed, now, hooksRan, now.SetsUpstream), hooksRan && !pushed.NotStarted);
    }

    /// <summary>
    /// What git's run of the push came to. The porcelain line for the refspec comes first: a ref git shows as made, moved forward or
    /// already there is pushed, whatever git's exit says after it (the remote has the commit; review of stream A). Then a program
    /// that could not be started (git, or setsid) is <see cref="PushCodes.GitUnavailable"/>, a run past the limit
    /// <see cref="PushCodes.TimedOut"/>, and the rest is coded from the rejected line or git's words.
    /// </summary>
    internal static GitPushOutcome PushResult(GitRun run, PushDestination destination, bool hooksRan, bool setUpstream)
    {
        PushRefStatus? status = PushPorcelain.Parse(run.Text, GitCommands.PushRefspec(destination.Branch, destination.DestinationBranch));
        PushedAs? pushedAs = status?.Flag switch
        {
            '*' => PushedAs.Created,
            ' ' => PushedAs.FastForwarded,
            '=' => PushedAs.UpToDate,
            _ => null,
        };
        if (pushedAs is PushedAs done)
        {
            return new GitPushed(destination.Remote, destination.Branch, destination.DestinationBranch, destination.Commit, done, hooksRan, setUpstream);
        }

        if (run.NotStarted)
        {
            return PushRefused(PushCodes.GitUnavailable);
        }

        return run.TimedOut ? PushRefused(PushCodes.TimedOut)
            : run.ProgramLeftOut ? new GitPushRefused(PushCodes.ProgramLeftOut, PushPorcelain.Reason(run.ErrorText))
            : PushPorcelain.Refusal(status, run.ErrorText);
    }

    /// <summary>
    /// The destination by ADR 0075's rule, and the configuration it was read from; null configuration when unavailable. Reads only:
    /// the configuration scan, <c>symbolic-ref</c>, and <c>rev-parse</c> and <c>rev-list</c> of local refs.
    /// </summary>
    private async Task<(PushDestinationRead Read, ConfigFacts? Config, AgentTrees? Trees)> ReadDestinationAsync(string git, CommitPlace place, CancellationToken cancellationToken)
    {
        if (!IsUsable(place))
        {
            return (Unavailable(PushUnavailableCodes.Failed), null, null);
        }

        (string? refused, IReadOnlyList<ConfigEntry> entries, ConfigFacts? scannedConfig, AgentTrees? trees, ProgramSetting? setting) = await ScanUserConfigurationAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            return (new PushDestinationUnavailable(refused) { Setting = setting?.Key, Cause = setting?.Cause ?? ProgramCause.InTree }, null, null);
        }

        ConfigFacts config = scannedConfig!;

        GitRun current = await _runner.RunAsync(git, "push_branch", GitCommands.CurrentBranch(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string reference = current.Text.Trim();
        if (current.TimedOut)
        {
            return (Unavailable(PushUnavailableCodes.TimedOut), null, null);
        }

        if (!current.Succeeded || !reference.StartsWith(HeadsPrefix, StringComparison.Ordinal))
        {
            return (Unavailable(PushUnavailableCodes.Detached), null, null);
        }

        string branch = reference[HeadsPrefix.Length..];
        if (place.Branch is string expected && !string.Equals(expected, branch, StringComparison.Ordinal))
        {
            return (Unavailable(PushUnavailableCodes.NotOnBranch), null, null);
        }

        if (!GitCommands.IsPushName(branch))
        {
            return (Unavailable(PushUnavailableCodes.InvalidName), null, null);
        }

        GitRun tip = await _runner.RunAsync(git, "push_tip", GitCommands.RefCommit(place.GitDirectory, reference), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string commit = tip.Text.Trim();
        if (!tip.Succeeded || !IsObjectId(commit))
        {
            return (Unavailable(tip.TimedOut ? PushUnavailableCodes.TimedOut : PushUnavailableCodes.NoCommits), null, null);
        }

        RemoteConfig remotes = RemoteConfig.Parse(entries);
        (string? remote, string destinationBranch, bool upstreamSet, string? missing) = Choose(remotes, branch);
        bool setsUpstream = remotes.UpstreamRemote(branch) is null;
        if (remote is null)
        {
            return (Unavailable(missing!), null, null);
        }

        if (!GitCommands.IsPushName(remote) || !GitCommands.IsPushName(destinationBranch))
        {
            return (Unavailable(PushUnavailableCodes.InvalidName), null, null);
        }

        if (entries.Any(entry => entry.Key == RemoteGroupSection + remote || entry.Key == $"remote.{remote}.vcs"))
        {
            // ADR 0075, amendment 7: the push would go elsewhere than the address shown. Git 2.55 and later pushes to the group of that name, not
            // to the remote; and any git hands a remote with a vcs to the program git-remote-<vcs>, whatever its address.
            return (Unavailable(PushUnavailableCodes.RepositoryUnsupported), null, null);
        }

        (string? where, PushWhere? pushTo) = await PushWhereAsync(git, place, trees!, remote, cancellationToken).ConfigureAwait(false);
        if (pushTo is null)
        {
            return (Unavailable(where!), null, null);
        }

        GitRun tracking = await _runner.RunAsync(git, "push_tracking", GitCommands.RefCommit(place.GitDirectory, RemotesPrefix + remote + "/" + destinationBranch), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string known = tracking.Text.Trim();
        if (tracking.TimedOut)
        {
            return (Unavailable(PushUnavailableCodes.TimedOut), null, null);
        }

        if (!tracking.Succeeded || !IsObjectId(known))
        {
            // No copy of the remote branch: not known to exist yet.
            return (new PushDestinationFound(new PushDestination(remote, branch, destinationBranch, upstreamSet, commit, DestinationKnown: false, CommitsAhead: null)
            {
                SetsUpstream = setsUpstream,
                Host = pushTo.Host,
                LocalFolder = pushTo.LocalFolder,
                Address = pushTo.Address,
                SeveralPushUrls = pushTo.Several,
            }), config, trees);
        }

        // Counted with no file of the repository's able to hide one (feature 0057); where that can't be, as without the commits a shallow clone or the user's grafts leave out, as the repository has it.
        Task<GitRun> AheadAsync(GitCall? call) =>
            _runner.RunAsync(git, "push_ahead", GitCommands.CommitsAhead(place.GitDirectory, known, commit), readOnly: true, [], _options.CommandTimeout, cancellationToken, call);
        GitRun ahead = await AheadAsync(new GitCall(WholeHistory: true)).ConfigureAwait(false);
        ahead = ahead.Succeeded || ahead.TimedOut ? ahead : await AheadAsync(null).ConfigureAwait(false);
        if (!ahead.Succeeded || !int.TryParse(ahead.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
        {
            return (Unavailable(ahead.TimedOut ? PushUnavailableCodes.TimedOut : PushUnavailableCodes.Failed), null, null);
        }

        return (new PushDestinationFound(new PushDestination(remote, branch, destinationBranch, upstreamSet, commit, DestinationKnown: true, count)
        {
            KnownCommit = known,
            SetsUpstream = setsUpstream,
            Host = pushTo.Host,
            LocalFolder = pushTo.LocalFolder,
            Address = pushTo.Address,
            SeveralPushUrls = pushTo.Several,
        }), config, trees);
    }

    /// <summary>
    /// The scan before a call that runs the user's own programs (the commit, the push, the credential fill): the worktree's link is git's, and the
    /// configuration, read with each entry's origin, has no include in the repository's own scopes, no <c>core.worktree</c>, no references elsewhere, not too many
    /// filter drivers, and nothing that reaches where an agent can write (<see cref="SettingsInTree"/>, <see cref="FindReach"/>, <see cref="AgentTrees"/>). A refusal is one of
    /// <see cref="PushUnavailableCodes"/>, with no entries.
    /// </summary>
    /// <param name="commit">Set for a commit: unless a hook of the user's runs in it, which could call a server, <see cref="IsServerProgramKey"/>'s are passed over.</param>
    private async Task<(string? Refused, IReadOnlyList<ConfigEntry> Entries, ConfigFacts? Config, AgentTrees? Trees, ProgramSetting? Setting)> ScanUserConfigurationAsync(
        string git, CommitPlace place, CancellationToken cancellationToken, CommitOptions? commit = null)
    {
        if (!SamePath(place.GitDirectory, place.CommonDirectory) && !LinkIntactAt(place))
        {
            return (PushUnavailableCodes.RepositoryUnsupported, [], null, null, null);
        }

        GitRun scanned = await _runner.RunAsync(
            git, "config_scan", GitCommands.ConfigScanWithOriginsAt(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!scanned.Succeeded)
        {
            return (scanned.TimedOut ? PushUnavailableCodes.TimedOut : PushUnavailableCodes.RepositoryUnsupported, [], null, null, null);
        }

        IReadOnlyList<ConfigEntry> entries = GitConfigScan.Entries(scanned.Output, withOrigins: true);
        ConfigFacts config = GitConfigScan.Parse(entries);
        if (config.HasIncludes || config.CoreWorktreeSet || config.ReferencesElsewhere || config.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers)
        {
            return (PushUnavailableCodes.RepositoryUnsupported, [], null, null, null);
        }

        ((TreeReach reach, ProgramSetting? program), AgentTrees trees) = await Task.Run(
            () =>
            {
                AgentTrees found = AgentTrees.Of(place);
                if (SettingsInTree(entries, found))
                {
                    return ((TreeReach.Configuration, null), found);
                }

                bool runsHook = commit is { RunHooks: true } && HooksOf(config.HooksPath, place, config.HasConfigHooks).WillRun;
                return (FindReach(entries, found, serverPrograms: commit is null || runsHook), found);
            },
            cancellationToken).ConfigureAwait(false);
        if (reach == TreeReach.Program)
        {
            ProgramSetting setting = program! with { Key = SettingShown(program.Key) };
            ProgramRefusedLog(_logger, SettingLogged(setting.Key));
            return (PushUnavailableCodes.ProgramInTree, [], null, null, setting);
        }

        return reach switch
        {
            TreeReach.None => (null, entries, config, trees, null),
            _ => (PushUnavailableCodes.ConfigurationInTree, [], null, null, null),
        };
    }

    /// <summary>
    /// Where a push to <paramref name="remote"/> really goes (infosec over feature 0035, M-2 and L-4): every effective push URL, read
    /// locally. A folder an agent can write (whose receive hooks would run whatever the hooks answer) or an <c>ext::</c> command that
    /// reaches into it is refused; otherwise the hosts, distinct and joined, and whether one is a folder on this computer. The URLs are
    /// never logged or kept; with exactly one, its parts are handed on in memory (<see cref="PushDestination.Address"/>). On failure, the
    /// unavailable code and a null place.
    /// </summary>
    private async Task<(string? Code, PushWhere? Where)> PushWhereAsync(string git, CommitPlace place, AgentTrees trees, string remote, CancellationToken cancellationToken)
    {
        GitRun read = await _runner.RunAsync(git, "push_url", GitCommands.PushUrls(place.GitDirectory, place.WorkTree, remote), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string[] urls = [.. read.Text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0)];
        if (!read.Succeeded || urls.Length == 0)
        {
            return (read.TimedOut ? PushUnavailableCodes.TimedOut : PushUnavailableCodes.Failed, null);
        }

        foreach (string url in urls)
        {
            bool reaches = PushUrls.LocalPath(url) is string local
                ? trees.Contains(GitPath.Full(local, trees.RunsIn))
                : PushUrls.ExtCommand(url) is string command && WorkTreeReach.CommandReaches(command, trees);
            if (reaches)
            {
                return (PushUnavailableCodes.RepositoryUnsupported, null);
            }
        }

        PushWhere[] places = [.. urls.Select(PushUrls.Where)];
        string[] hosts = [.. places.Select(each => each.Host).OfType<string>().Distinct(StringComparer.Ordinal)];
        // Feature 0036, AC-1: the one push URL's parts, for a host adapter; none when the push goes to several places.
        PushAddress? address = urls.Length == 1 ? PushUrls.Address(urls[0]) : null;
        return (null, new PushWhere(hosts.Length == 0 ? null : string.Join(", ", hosts), places.Any(each => each.LocalFolder), address, Several: urls.Length > 1));
    }

    /// <summary>
    /// A program the commit or the push may run is in a folder an agent can write, the thread's own or not (infosec over feature 0035, M-2; the files
    /// that name it are <see cref="SettingsInTree"/>'s to look at): a credential helper, <c>core.sshCommand</c>, <c>core.askPass</c>, <c>core.gitProxy</c>, a remote's <c>receivepack</c> or
    /// <c>uploadpack</c>, a signing program, or a filter's <c>clean</c>, <c>smudge</c> or <c>process</c> (issue #47); or such a program takes its code from the
    /// folder it runs in (<see cref="FolderSearch"/>). Saffron's own command-line pairs are not looked at.
    /// </summary>
    /// <param name="serverPrograms">False for a commit that runs no hook: <see cref="IsServerProgramKey"/>'s are not looked at.</param>
    /// <returns>The reach, and for a program the key that names it, not yet fit to show.</returns>
    internal static (TreeReach Reach, ProgramSetting? Program) FindReach(IReadOnlyList<ConfigEntry> entries, AgentTrees trees, bool serverPrograms = true)
    {
        foreach ((string scope, _, string key, string? value) in entries)
        {
            if (scope == "command" || string.IsNullOrEmpty(value))
            {
                continue;
            }

            bool isFilter = IsFilterProgramKey(key);
            string command = CommandOf(key, value);
            if (isFilter
                ? WorkTreeReach.FilterReaches(value, trees)
                : IsProgramKey(key) && (serverPrograms || !IsServerProgramKey(key)) && (WorkTreeReach.ProgramReaches(value, trees) || FolderSearch.TakesCode(command)))
            {
                ProgramCause cause = isFilter && FileNameAsCode.IsQuoted(value) ? ProgramCause.QuotedFileName
                    : FolderSearch.TakesPythonModule(command) && !WorkTreeReach.ProgramReaches(value, trees) && !(isFilter && FileNameAsCode.Reads(value)) ? ProgramCause.PythonModule
                    : ProgramCause.InTree;
                return (TreeReach.Program, new ProgramSetting(key, cause));
            }
        }

        return (TreeReach.None, null);
    }

    /// <summary>
    /// A file git reads the user's or the system's settings from, or one they include, now or not, there yet or not, is where an agent can write
    /// (owner, 2026-12-23): it could be changed between this look and git's run. The one rule for a commit, a push, a credential fill and a worktree.
    /// </summary>
    private bool SettingsInTree(IReadOnlyList<ConfigEntry> entries, AgentTrees trees) =>
        entries.Any(entry => IsSetInTree(entry, trees)) || UserSettings.AnyIn(_options.PassThroughEnvironment, trees);

    /// <summary>The file an entry came from is in <paramref name="trees"/>, or the entry includes one there. An origin that is not a full path is taken to be there. Saffron's own command-line pairs are neither.</summary>
    private static bool IsSetInTree(ConfigEntry entry, AgentTrees trees)
    {
        if (entry.Scope == "command")
        {
            return false;
        }

        string? file = FileOf(entry.Origin);
        return InTree(file, trees)
            || (!string.IsNullOrEmpty(entry.Value) && IsIncludePath(entry.Key)
                && (GitPath.IsReadOtherwise(entry.Value) || trees.Contains(GitPath.Full(entry.Value, file is null ? trees.RunsIn : Path.GetDirectoryName(file)!))));
    }

    /// <summary><see cref="FindReach"/>'s reach alone.</summary>
    internal static TreeReach ConfigReachesTree(IReadOnlyList<ConfigEntry> entries, AgentTrees trees) => FindReach(entries, trees).Reach;

    /// <summary>
    /// The programs only a call to a server runs: ssh, and what gives a password. A commit makes no such call: it fetches nothing
    /// (<c>GIT_NO_LAZY_FETCH</c>, in a partial clone too), and git-lfs's filter reads and writes files alone when it cleans one.
    /// </summary>
    private static bool IsServerProgramKey(string key) =>
        GitConfigScan.ServerProgramKeys.Contains(key) || key.StartsWith(CredentialSection, StringComparison.OrdinalIgnoreCase);

    private const string CredentialSection = "credential.";

    private const int MostSettingCharacters = 100;

    /// <summary>A key as it may be shown to the user: a subsection is their own words, and a credential's is a URL.</summary>
    private static string SettingShown(string key)
    {
        string plain = HiddenCharacters.Replace(PushPorcelain.WithoutUserInfo(key));
        return plain.Length <= MostSettingCharacters ? plain : plain[..(MostSettingCharacters - 1)] + "…";
    }

    /// <summary>A shown key as it may be logged: a credential's without its URL, which says where the user signs in.</summary>
    private static string SettingLogged(string shown) =>
        shown.StartsWith(CredentialSection, StringComparison.OrdinalIgnoreCase) && !shown.Equals(CredentialSection + "helper", StringComparison.OrdinalIgnoreCase) ? CredentialSection + "*.helper" : shown;

    /// <summary>The command git makes of a program key's value: <c>credential.helper = cache</c> is <c>git-credential-cache</c>, unless it starts with <c>!</c> or is a full path.</summary>
    private static string CommandOf(string key, string value) =>
        key.StartsWith(CredentialSection, StringComparison.OrdinalIgnoreCase) && value[0] != '!' && !Path.IsPathFullyQualified(value) ? "git-credential-" + value : value;

    /// <summary>A group of remotes: <c>remotes.&lt;group&gt;</c>, a key git writes in lower case and compares with the name as given.</summary>
    private const string RemoteGroupSection = "remotes.";

    private const string FileOrigin = "file:";

    /// <summary>The file an entry came from; null for one that is from no file, or whose origin was not asked for.</summary>
    private static string? FileOf(string? origin) => origin is not null && origin.StartsWith(FileOrigin, StringComparison.Ordinal) ? origin[FileOrigin.Length..] : null;

    private static bool InTree(string? file, AgentTrees trees) => file is not null && (!Path.IsPathFullyQualified(file) || trees.Contains(file));

    private static readonly string[] ProgramKeys = ["core.sshcommand", "core.askpass", "core.gitproxy", "gpg.program", "gpg.ssh.defaultkeycommand"];

    private static bool IsIncludePath(string key) =>
        (key.StartsWith("include.", StringComparison.OrdinalIgnoreCase) || key.StartsWith("includeif.", StringComparison.OrdinalIgnoreCase))
        && key.EndsWith(".path", StringComparison.OrdinalIgnoreCase);

    /// <summary>A filter driver's command: <c>filter.&lt;name&gt;.clean</c>, <c>smudge</c> or <c>process</c>.</summary>
    private static bool IsFilterProgramKey(string key) =>
        key.StartsWith("filter.", StringComparison.OrdinalIgnoreCase) && GitConfigScan.FilterVariables.Contains(key[(key.LastIndexOf('.') + 1)..], StringComparer.OrdinalIgnoreCase);

    /// <summary>A key whose value is a program git may run on a commit or a push: by its section and its last part, as git reads it.</summary>
    private static bool IsProgramKey(string key)
    {
        int dot = key.IndexOf('.', StringComparison.Ordinal);
        int last = key.LastIndexOf('.');
        if (dot < 0)
        {
            return false;
        }

        string section = key[..dot];
        string variable = key[(last + 1)..];
        return ProgramKeys.Contains(key, StringComparer.OrdinalIgnoreCase)
            || (section.Equals("credential", StringComparison.OrdinalIgnoreCase) && variable.Equals("helper", StringComparison.OrdinalIgnoreCase))
            || (section.Equals("remote", StringComparison.OrdinalIgnoreCase) && (variable.Equals("receivepack", StringComparison.OrdinalIgnoreCase) || variable.Equals("uploadpack", StringComparison.OrdinalIgnoreCase)))
            || (section.Equals("gpg", StringComparison.OrdinalIgnoreCase) && variable.Equals("program", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// ADR 0075, point 2: the branch's upstream when its remote is a configured remote and its merge ref a branch; else the only remote;
    /// else <c>origin</c>; each of those two to a branch of the same name. An upstream on the repository itself (<c>.</c>) or on a URL
    /// is no remote of the user's list, and is passed over. An upstream branch of another name is unavailable: Saffron pushes only to a
    /// branch of the same name, as git's <c>push.default=simple</c> does (decided on record in the review of stream A, pending the owner).
    /// </summary>
    private static (string? Remote, string DestinationBranch, bool UpstreamSet, string? Missing) Choose(RemoteConfig remotes, string branch)
    {
        if (remotes.UpstreamRemote(branch) is string upstream && remotes.Names.Contains(upstream, StringComparer.Ordinal)
            && remotes.UpstreamMerge(branch) is string merge && merge.StartsWith(HeadsPrefix, StringComparison.Ordinal))
        {
            string upstreamBranch = merge[HeadsPrefix.Length..];
            return string.Equals(upstreamBranch, branch, StringComparison.Ordinal)
                ? (upstream, upstreamBranch, true, null)
                : (null, branch, false, PushUnavailableCodes.UpstreamNameDiffers);
        }

        return remotes.Names.Count switch
        {
            0 => (null, branch, false, PushUnavailableCodes.NoRemote),
            1 => (remotes.Names[0], branch, false, null),
            _ when remotes.Names.Contains(Origin, StringComparer.Ordinal) => (Origin, branch, false, null),
            _ => (null, branch, false, PushUnavailableCodes.SeveralRemotes),
        };
    }

    private static PushDestinationUnavailable Unavailable(string code) => new(code);

    private static GitPushRefused PushRefused(string code) => new(code, Reason: null);

    private static string PushedCode(PushedAs pushedAs) => pushedAs switch
    {
        PushedAs.Created => "created",
        PushedAs.FastForwarded => "fast_forward",
        _ => "up_to_date",
    };

    /// <summary>
    /// The remotes and the branches' upstreams in a configuration scan's output, in every scope but the command line's (Saffron's own
    /// pairs). A remote is a name with a <c>url</c> or <c>pushurl</c>; the last value of a key wins, as git reads it. Values are never logged.
    /// </summary>
    private sealed class RemoteConfig
    {
        private const string RemoteSection = "remote.";
        private const string BranchSection = "branch.";

        private readonly Dictionary<string, string> _upstreamRemotes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _upstreamMerges = new(StringComparer.Ordinal);

        public List<string> Names { get; } = [];

        public string? UpstreamRemote(string branch) => _upstreamRemotes.GetValueOrDefault(branch);

        public string? UpstreamMerge(string branch) => _upstreamMerges.GetValueOrDefault(branch);

        public static RemoteConfig Parse(IReadOnlyList<ConfigEntry> entries)
        {
            RemoteConfig config = new();
            foreach ((string scope, _, string key, string? value) in entries)
            {
                if (scope == "command" || value is null)
                {
                    continue;
                }

                int last = key.LastIndexOf('.');
                if (key.StartsWith(RemoteSection, StringComparison.OrdinalIgnoreCase) && last > RemoteSection.Length)
                {
                    string variable = key[(last + 1)..];
                    string name = key[RemoteSection.Length..last];
                    if ((variable.Equals("url", StringComparison.OrdinalIgnoreCase) || variable.Equals("pushurl", StringComparison.OrdinalIgnoreCase))
                        && !config.Names.Contains(name, StringComparer.Ordinal))
                    {
                        config.Names.Add(name);
                    }
                }
                else if (key.StartsWith(BranchSection, StringComparison.OrdinalIgnoreCase) && last > BranchSection.Length)
                {
                    string variable = key[(last + 1)..];
                    string name = key[BranchSection.Length..last];
                    if (variable.Equals("remote", StringComparison.OrdinalIgnoreCase))
                    {
                        config._upstreamRemotes[name] = value;
                    }
                    else if (variable.Equals("merge", StringComparison.OrdinalIgnoreCase))
                    {
                        config._upstreamMerges[name] = value;
                    }
                }
            }

            return config;
        }
    }

    // Codes, the remote's name, a configuration key (never its value), whether hooks ran and milliseconds. Never a URL, a credential, a branch, git's words or a hook's output.
    [LoggerMessage(EventId = 6016, Level = LogLevel.Information, Message = "Git push done: {Outcome}, remote {Remote}, hooks ran {HooksRan}, {ElapsedMilliseconds} ms")]
    private static partial void PushedLog(ILogger logger, string outcome, string remote, bool hooksRan, long elapsedMilliseconds);

    [LoggerMessage(EventId = 6017, Level = LogLevel.Warning, Message = "Git push refused: {Code}, remote {Remote}, hooks ran {HooksRan}, {ElapsedMilliseconds} ms")]
    private static partial void PushRefusedLog(ILogger logger, string code, string remote, bool hooksRan, long elapsedMilliseconds);

    [LoggerMessage(EventId = 6024, Level = LogLevel.Warning, Message = "Git configuration refused: the program of {Setting} is where an agent can write, or takes code from there")]
    private static partial void ProgramRefusedLog(ILogger logger, string setting);

    [LoggerMessage(EventId = 6018, Level = LogLevel.Debug, Message = "Git push destination unavailable: {Code}")]
    private static partial void PushUnavailableLog(ILogger logger, string code);
}

/// <summary>The setting that names a refused program, and why it is refused.</summary>
internal sealed record ProgramSetting(string Key, ProgramCause Cause);

/// <summary>How the user's configuration reaches into a folder an agent can write (issue #47).</summary>
internal enum TreeReach
{
    None,

    /// <summary>A file git reads it from, or one it includes, is there.</summary>
    Configuration,

    /// <summary>A program it names is there.</summary>
    Program,
}
