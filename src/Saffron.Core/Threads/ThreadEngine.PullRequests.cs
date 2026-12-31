using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.PullRequests;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0036 (slice 5c; ADR 0076): a thread's pull request. The title and body drafted for the user to edit and sent exactly as
/// edited; the opening, only with everything pushed; the PR and draft switches; the token for one action (<see cref="HostTokens"/>).
/// The checks wait and the merge watch are in their own files. Logs codes, the host, the number, counts and milliseconds only: never a
/// token, an address beyond its host, a repository, a branch, a title, a body or a check name.
/// </summary>
internal sealed partial class ThreadEngine : IPullRequestService
{
    /// <summary>The longest one call to the host may take before it counts as <c>timed_out</c>: the client's own retries fit well inside.</summary>
    internal static readonly TimeSpan HostCallLimit = TimeSpan.FromSeconds(60);

    /// <summary>How long a pull request is watched for its merge (AC-11).</summary>
    internal static readonly TimeSpan WatchLength = TimeSpan.FromDays(14);

    private static readonly string[] ActionsFolders = [".github/workflows/", ".github/actions/"];

    private HostTokens? _hostTokens;

    /// <summary>The hosts Saffron opens pull requests on (AC-1): GitHub.com in 5c. None: no PR switch is offered.</summary>
    public IReadOnlyList<IPullRequestHost> PullRequestHosts { get; init; } = [];

    /// <summary>Opens the pull request's link in the user's browser (AC-14); null: the link cannot be opened.</summary>
    public ILinkOpener? LinkOpener { get; init; }

    /// <summary>The PR switch per project (AC-7).</summary>
    public Commits.PushSwitches? PullRequestSwitches { get; init; }

    /// <summary>"Open as a draft" per project (AC-6).</summary>
    public Commits.PushSwitches? DraftSwitches { get; init; }

    private HostTokens Tokens => _hostTokens ??= new HostTokens(git, secrets, logger);

    public async Task<PullRequestText> DraftAsync(ThreadId thread, string? commitMessage, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return new PullRequestText(string.Empty, string.Empty);
        }

        string message = string.IsNullOrWhiteSpace(commitMessage) ? await LastMessageAsync(entry, cancellationToken).ConfigureAwait(false) ?? string.Empty : commitMessage;
        PublishBlock? step;
        lock (entry.Gate)
        {
            step = HeldPublishStep(entry);
        }

        string? bodyFromText = step?.BodyFrom is string bodyFrom ? await BodyFromTextAsync(entry, bodyFrom, cancellationToken).ConfigureAwait(false) : null;
        return PullRequestTexts.Draft(message, bodyFromText, step?.BodyFrom);
    }

    public async Task<PullRequestResult> OpenAsync(OpenPullRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (PullRequestTexts.Refusal(request.Edit) is PullRequestRefusal refusal)
        {
            string code = CodeOf(refusal);
            NotOpened(logger, code, 0);
            return new PullRequestRefused(refusal);
        }

        if (catalog.Find(request.Thread) is not ThreadEntry entry)
        {
            return new PullRequestRefused(PullRequestRefusal.Unavailable, PullRequestUnavailable.NoPushDestination);
        }

        PullRequestResult result = await OpenCoreAsync(entry, request.Edit, cancellationToken).ConfigureAwait(false);
        if (result is PullRequestOpened)
        {
            // AC-9: at a publish stop, the opening completes the step.
            await CompleteHeldPublishAsync(entry, pushed: null).ConfigureAwait(false);
        }

        return result;
    }

    public Task<bool> SetPullRequestSwitchAsync(ThreadId thread, bool pullRequestOn, CancellationToken cancellationToken) =>
        SetProjectSwitchAsync(thread, PullRequestSwitches, pullRequestOn, nameof(PushSwitches.PullRequestPrefix), cancellationToken);

    public Task<bool> SetDraftSwitchAsync(ThreadId thread, bool draft, CancellationToken cancellationToken) =>
        SetProjectSwitchAsync(thread, DraftSwitches, draft, nameof(PushSwitches.DraftPrefix), cancellationToken);

    public async Task<LinkOpening> OpenLinkAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        PullRequestRecord? record = catalog.Find(thread) is ThreadEntry entry ? PullRequestOf(entry) : null;
        if (record is null || HostOf(record.Host) is not IPullRequestHost host || RepositoryOf(record) is not PullRequestRepository repository)
        {
            return LinkOpening.NoLink;
        }

        // AC-14: the address Saffron builds itself, checked again against the host's own prefix; never one the host sent.
        Uri link = host.LinkFor(repository, record.Number);
        if (!link.AbsoluteUri.StartsWith(host.LinkPrefix, StringComparison.Ordinal) || LinkOpener is null)
        {
            return LinkOpening.NoLink;
        }

        bool opened = await LinkOpener.OpenAsync(link, cancellationToken).ConfigureAwait(false);
        LinkOpened(logger, record.Host, record.Number, opened);
        return opened ? LinkOpening.Opened : LinkOpening.Failed;
    }

    public async Task<HostTokenState> ReadTokenStateAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry || await HostOfThreadAsync(entry, cancellationToken).ConfigureAwait(false) is not (IPullRequestHost host, _))
        {
            return HostTokenState.NoHost;
        }

        SecretPresence presence = await secrets.ExistsAsync(HostTokens.KeyFor(host.Host), SecretPrompt.Never, cancellationToken).ConfigureAwait(false);
        return presence switch
        {
            SecretPresent => HostTokenState.Saved,
            SecretAbsent => HostTokenState.None,
            _ => HostTokenState.Unknown,
        };
    }

    public async Task<TokenSaveResult> SaveTokenAsync(ThreadId thread, SecretText token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (catalog.Find(thread) is not ThreadEntry entry || await HostOfThreadAsync(entry, cancellationToken).ConfigureAwait(false) is not (IPullRequestHost host, PullRequestRepository repository))
        {
            return TokenSaveResult.NoHost;
        }

        if (!IsTokenShape(token.Reveal()))
        {
            TokenKept(logger, host.Host, TokenSaveResult.BadShape);
            return TokenSaveResult.BadShape;
        }

        // AC-3: checked with the host against the thread's repository before it is kept.
        HostResult<HostedRepository> check = await BoundedAsync((bound, inner) => host.ReadRepositoryAsync(repository, token, inner), cancellationToken).ConfigureAwait(false);
        TokenSaveResult result = check switch
        {
            HostSucceeded<HostedRepository> => TokenSaveResult.Saved,
            HostFailed<HostedRepository> { Code: PullRequestCodes.TokenRefused } => TokenSaveResult.Refused,
            HostFailed<HostedRepository> { Code: PullRequestCodes.NoAccess } => TokenSaveResult.NoAccess,
            _ => TokenSaveResult.NotChecked,
        };
        if (result == TokenSaveResult.Saved
            && await secrets.SetAsync(HostTokens.KeyFor(host.Host), token, HostTokens.SecretLabel, SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false) != SecretStoreProblem.None)
        {
            result = TokenSaveResult.KeychainUnavailable;
        }

        TokenKept(logger, host.Host, result);
        if (result == TokenSaveResult.Saved)
        {
            ResumeChecksIfOwed(entry);
        }

        return result;
    }

    public async Task<TokenSaveResult> RemoveTokenAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry || await HostOfThreadAsync(entry, cancellationToken).ConfigureAwait(false) is not (IPullRequestHost host, _))
        {
            return TokenSaveResult.NoHost;
        }

        SecretStoreProblem problem = await secrets.DeleteAsync(HostTokens.KeyFor(host.Host), SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
        TokenSaveResult result = problem == SecretStoreProblem.None ? TokenSaveResult.Removed : TokenSaveResult.KeychainUnavailable;
        TokenKept(logger, host.Host, result);
        return result;
    }

    /// <summary>1 to 255 printable ASCII characters with no spaces (AC-3): anything else is never sent.</summary>
    internal static bool IsTokenShape(string token) =>
        token.Length is > 0 and <= 255 && token.All(character => character is > ' ' and <= '~');

    /// <summary>
    /// The pull request part of the Commit panel's state (AC-1, AC-6, AC-7, AC-11, AC-17): why there is no PR switch, or the switch,
    /// the draft switch and the host; the thread's pull request once it has one.
    /// </summary>
    /// <param name="destination">The push destination the state was read with; null: read here.</param>
    private async Task<PullRequestFacts> PullRequestFactsAsync(ThreadEntry entry, Looked looked, PushDestinationRead? destination, ActionsTouch actions, CancellationToken cancellationToken)
    {
        PublishBlock? step;
        PullRequestView? opened;
        bool removeOffered;
        bool removeOn;
        lock (entry.Gate)
        {
            step = HeldPublishStep(entry);
            opened = ViewOf(entry);
            removeOffered = entry.Workspace is { Kind: WorkspaceKind.Worktree } && entry.PullRequest is null or { State: PullRequestStates.Open };
            removeOn = entry.PullRequest?.RemoveWhenMerged ?? entry.RemoveWhenMerged;
        }

        PullRequestUnavailable unavailable = PullRequestUnavailable.NoPushDestination;
        string? host = null;
        string? repository = null;
        if (looked is { Unavailable: CommitUnavailable.None, Workspace: not null, Place: not null })
        {
            PushDestinationRead read = destination ?? await git.ReadPushDestinationAsync(CommitPlaceOf(looked.Workspace, looked.Place), cancellationToken).ConfigureAwait(false);
            (unavailable, IPullRequestHost? found, PullRequestRepository? named) = Recognise(read);
            host = unavailable == PullRequestUnavailable.None ? found?.Host : null;
            repository = unavailable == PullRequestUnavailable.None ? named?.FullName : null;
        }

        bool asks = step is { PullRequest: true };
        string? projectId = looked.ProjectId;
        bool on = asks || (unavailable == PullRequestUnavailable.None && projectId is not null && PullRequestSwitches is not null
            && await PullRequestSwitches.ReadAsync(projectId, cancellationToken).ConfigureAwait(false));
        bool draft = projectId is not null && DraftSwitches is not null && await DraftSwitches.ReadAsync(projectId, cancellationToken).ConfigureAwait(false);
        return new PullRequestFacts(unavailable)
        {
            On = on && unavailable == PullRequestUnavailable.None,
            Draft = draft,
            StepAsks = asks,
            Host = host is null ? null : HiddenCharacters.Replace(host),
            Repository = repository is null ? null : HiddenCharacters.Replace(repository),
            RemoveWhenMergedOffered = removeOffered,
            RemoveWhenMerged = removeOn,
            Opened = opened,
            TouchesActions = actions == ActionsTouch.Changed,
            ActionsAlreadyThere = actions == ActionsTouch.AlreadyThere,
        };
    }

    /// <summary>What the panel says of GitHub Actions files (AC-17).</summary>
    private enum ActionsTouch
    {
        None,

        /// <summary>They changed since the thread started, and what the remote has, as the repository says, holds them already: a pull brought them.</summary>
        AlreadyThere,

        /// <summary>A commit or a push takes them, or it can't be told: the warning.</summary>
        Changed,
    }

    /// <summary>
    /// Whether the commits waiting to be pushed touch GitHub Actions (AC-17): the names they change up to the branch's tip. From the remote's copy of the destination branch, where the
    /// repository has a record of it, those are what a push changes there. A command could have moved that record, so the names are also read from what Saffron itself last pushed there, or
    /// else the thread's start: what only that finds is said as a fact (feature 0057). With no record, commits from before the thread go too, and are looked at. Names that cannot be read, or
    /// a start that isn't known, warn as a touch would.
    /// </summary>
    private async Task<ActionsTouch> PushTouchesActionsAsync(Looked looked, Prepared prepared, CancellationToken cancellationToken)
    {
        if (prepared is not { Destination: PushDestinationFound { Destination: { SomethingToPush: true } destination }, First: SnapshotRecord first } || looked is not { Workspace: not null, Place: not null })
        {
            return ActionsTouch.None;
        }

        string? pushed = looked.History is null ? null : PushesTo(looked.History, destination).LastOrDefault();
        string? own = pushed;
        if (own is null && !StartIsKnown(looked.Workspace, first, out own))
        {
            return ActionsTouch.Changed;
        }

        // Null: the names can't be read. From no commit: all that the tip has.
        async Task<bool?> TouchedSinceAsync(string? from) =>
            await git.ReadNamesChangedAsync(CommitPlaceOf(looked.Workspace, looked.Place), from, destination.Commit, cancellationToken).ConfigureAwait(false) is { } names ? TouchesActions(names) : null;

        if (destination.KnownCommit is string known)
        {
            return await TouchedSinceAsync(known).ConfigureAwait(false) is not false ? ActionsTouch.Changed
                : known == own ? ActionsTouch.None
                : await TouchedSinceAsync(own).ConfigureAwait(false) switch { null => ActionsTouch.Changed, true => ActionsTouch.AlreadyThere, false => ActionsTouch.None };
        }

        if (await TouchedSinceAsync(own).ConfigureAwait(false) is not false)
        {
            return ActionsTouch.Changed;
        }

        if (pushed is not null)
        {
            // Saffron's own push sent what was there before.
            return ActionsTouch.None;
        }

        if (prepared.Sent is not CommitsToSend sent)
        {
            return ActionsTouch.Changed;
        }

        // With more commits than are counted it can't be told which were there before: all of the tip's files are looked at.
        bool uncounted = sent.FromStart.Count >= CommitsToSend.Most || sent.FromRemote.Count >= CommitsToSend.Most;
        return (uncounted || sent.Earlier.Count > 0) && await TouchedSinceAsync(uncounted ? null : sent.BeforeEarlier).ConfigureAwait(false) is not false ? ActionsTouch.Changed : ActionsTouch.None;
    }

    /// <summary>Whether any path touches <c>.github/workflows/</c> or <c>.github/actions/</c> (AC-17).</summary>
    private static bool TouchesActions(IReadOnlyList<ReadOnlyMemory<byte>> paths) =>
        paths.Any(path => ActionsFolders.Any(folder => path.Span.StartsWith(System.Text.Encoding.ASCII.GetBytes(folder))));

    /// <summary>
    /// The push destination's host and repository (AC-1): several push URLs, a folder, an address that is not plain, a host no adapter
    /// knows, or no repository the host accepts each give their reason.
    /// </summary>
    private (PullRequestUnavailable Unavailable, IPullRequestHost? Host, PullRequestRepository? Repository) Recognise(PushDestinationRead read)
    {
        if (read is not PushDestinationFound { Destination: PushDestination destination })
        {
            return (PullRequestUnavailable.NoPushDestination, null, null);
        }

        if (destination.SeveralPushUrls || destination.Host?.Contains(", ", StringComparison.Ordinal) == true)
        {
            return (PullRequestUnavailable.SeveralPushUrls, null, null);
        }

        if (destination.LocalFolder)
        {
            return (PullRequestUnavailable.LocalFolder, null, null);
        }

        if (destination.Address is not PushAddress address)
        {
            return (destination.Host is null ? PullRequestUnavailable.OtherHost : PullRequestUnavailable.NoRepository, null, null);
        }

        foreach (IPullRequestHost host in PullRequestHosts)
        {
            switch (host.Recognise(address))
            {
                case RepositoryRecognised { Repository: var repository }:
                    return (PullRequestUnavailable.None, host, repository);
                case NoRepository:
                    return (PullRequestUnavailable.NoRepository, host, null);
            }
        }

        return (PullRequestUnavailable.OtherHost, null, null);
    }

    /// <summary>Whether the remote leads to another host or repository than the panel named with the title and body.</summary>
    private bool LeadsElsewhere(PushDestinationRead read, PullRequestEdit edit)
    {
        if (edit is { Host: null, Repository: null })
        {
            return false;
        }

        (_, IPullRequestHost? host, PullRequestRepository? repository) = Recognise(read);
        return host is null || repository is null
            || !string.Equals(HiddenCharacters.Replace(host.Host), edit.Host, StringComparison.Ordinal)
            || !string.Equals(HiddenCharacters.Replace(repository.FullName), edit.Repository, StringComparison.Ordinal);
    }

    /// <summary>The thread's host and repository, from its push destination; null when it has none Saffron opens pull requests on.</summary>
    private async Task<(IPullRequestHost Host, PullRequestRepository Repository)?> HostOfThreadAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        if (PullRequestOf(entry) is PullRequestRecord record && HostOf(record.Host) is IPullRequestHost known && RepositoryOf(record) is PullRequestRepository stored)
        {
            return (known, stored);
        }

        Looked looked = await LookAsync(entry, cancellationToken, withinTurn: true).ConfigureAwait(false);
        if (looked is not { Unavailable: CommitUnavailable.None, Workspace: not null, Place: not null })
        {
            return null;
        }

        PushDestinationRead read = await git.ReadPushDestinationAsync(CommitPlaceOf(looked.Workspace, looked.Place), cancellationToken).ConfigureAwait(false);
        return Recognise(read) is (PullRequestUnavailable.None, IPullRequestHost host, PullRequestRepository repository) ? (host, repository) : null;
    }

    /// <summary>
    /// The opening (AC-8): one at a time with the thread's pushes, never while a turn runs; the destination read again, so only a branch
    /// with nothing to push opens one; the token chain; the row and <c>pull_request_opened</c> in one flushed write; then the checks wait.
    /// A thread that has one already returns it and sends nothing.
    /// </summary>
    private async Task<PullRequestResult> OpenCoreAsync(ThreadEntry entry, PullRequestEdit edit, CancellationToken cancellationToken)
    {
        if (ViewOfLocked(entry) is PullRequestView existing)
        {
            return new PullRequestOpened(existing);
        }

        long started = time.GetTimestamp();
        SemaphoreSlim gate = entry.PushGate;
        if (!await gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
        {
            return Refused(PullRequestRefusal.ThreadWorking);
        }

        try
        {
            Looked looked = await LookAsync(entry, cancellationToken).ConfigureAwait(false);
            if (looked.Unavailable == CommitUnavailable.ThreadWorking)
            {
                return Refused(PullRequestRefusal.ThreadWorking);
            }

            if (looked.Unavailable != CommitUnavailable.None)
            {
                return Refused(PullRequestRefusal.Unavailable, PullRequestUnavailable.NoPushDestination);
            }

            // The push gate, held since before the look, keeps the thread's own turns from starting (PushRunning); another thread in the
            // same folder (My checkout) is looked for under the folder's hold.
            using CommitFolderHold folderHold = await HoldCommitFolderAsync(looked.Place!.WorkTree, cancellationToken).ConfigureAwait(false);
            if (AnotherWorkingIn(entry, looked.Place!.WorkTree))
            {
                return Refused(PullRequestRefusal.ThreadWorking);
            }

            CommitPlace place = CommitPlaceOf(looked.Workspace!, looked.Place!);
            PushDestinationRead read = await git.ReadPushDestinationAsync(place, cancellationToken).ConfigureAwait(false);
            (PullRequestUnavailable unavailable, IPullRequestHost? host, PullRequestRepository? repository) = Recognise(read);
            if (unavailable != PullRequestUnavailable.None || host is null || repository is null)
            {
                return Refused(PullRequestRefusal.Unavailable, unavailable);
            }

            if (LeadsElsewhere(read, edit))
            {
                return Refused(PullRequestRefusal.DestinationChanged);
            }

            PushDestination destination = ((PushDestinationFound)read).Destination;
            if (destination.SomethingToPush)
            {
                return Refused(PullRequestRefusal.NotPushed);
            }

            HostResult<OpenedPullRequest> answer;
            using (TokenChain chain = Tokens.Begin(place, repository, quiet: false))
            {
                PullRequestDraft draft = new(destination.DestinationBranch, edit.Title, edit.Body, edit.Draft);
                answer = await chain.RunAsync((token, inner) => BoundedAsync((_, bound) => host.OpenAsync(repository, draft, token, bound), inner), cancellationToken).ConfigureAwait(false);
            }

            if (answer is not HostSucceeded<OpenedPullRequest> { Value: OpenedPullRequest opened })
            {
                return Refused(PullRequestRefusalOf(((HostFailed<OpenedPullRequest>)answer).Code));
            }

            PullRequestView? view = await RecordOpenedAsync(entry, host, repository, opened, destination.Commit).ConfigureAwait(false);
            long took = (long)time.GetElapsedTime(started).TotalMilliseconds;
            Opened(logger, host.Host, opened.Number, opened.AlreadyOpen, opened.Draft, took);
            return new PullRequestOpened(view ?? ViewFor(host.Host, opened));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(PullRequestRefusal.Cancelled);
        }
        finally
        {
            gate.Release();
        }

        PullRequestRefused Refused(PullRequestRefusal reason, PullRequestUnavailable why = PullRequestUnavailable.None)
        {
            string code = CodeOf(reason);
            long milliseconds = (long)time.GetElapsedTime(started).TotalMilliseconds;
            NotOpened(logger, code, milliseconds);
            return new PullRequestRefused(reason, why);
        }
    }

    /// <summary>
    /// The thread's pull request row and <c>pull_request_opened</c>, in one flushed write (AC-8, AC-13), then its row and the panel's
    /// part shown and the checks wait begun. Null when the store refused: the pull request is open on the host and cannot be taken
    /// back, so it is still reported.
    /// </summary>
    private async Task<PullRequestView?> RecordOpenedAsync(ThreadEntry entry, IPullRequestHost host, PullRequestRepository repository, OpenedPullRequest opened, string pushedCommit)
    {
        DateTimeOffset now = time.GetUtcNow();
        PullRequestOpenedPayload payload = new(host.Host, opened.Number, opened.Draft, opened.HeadCommit, opened.AlreadyOpen);
        ValueTask written;
        StoredEvent stored;
        PullRequestRecord record;
        using (entry.Enter())
        {
            record = new PullRequestRecord(
                entry.Id, host.Host, repository.FullName, opened.Number, host.LinkFor(repository, opened.Number).AbsoluteUri, opened.HeadCommit, pushedCommit, now,
                opened.Draft, opened.AlreadyOpen, RemoveWhenMerged: entry.RemoveWhenMerged && entry.Workspace is { Kind: WorkspaceKind.Worktree },
                ChecksUntil: now + ChecksWaitLength, WatchUntil: now + WatchLength, PullRequestStates.Open);
            stored = NewEvent(entry, EventKinds.PullRequestOpened, JsonSerializer.Serialize(payload, EventJson.Default.PullRequestOpenedPayload), null);
            written = Queue(new WriteCommand([new SetThreadPullRequest(record), new AppendEvent(stored)], Flush: true, entry.Id));
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            PullRequestNotRecorded(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
            return null;
        }

        PullRequestView? view;
        using (entry.Enter())
        {
            if (entry.Deleted)
            {
                return null;
            }

            entry.PullRequest = record;
            entry.Checks = ChecksLine.Waiting;
            entry.WatchProblem = null;
            view = ViewOf(entry);
            PostItem(entry, EventProjection.PullRequestOf(stored.Seq, payload, stored.At));
            Post(entry, new PullRequestChanged(view!));
        }

        StartChecksWait(entry, quiet: false);
        return view;
    }

    /// <summary>
    /// After the panel's push or commit and push (AC-7): the pull request opened from exactly the editor's text. Each part stands: an
    /// opening refused leaves the push made.
    /// </summary>
    private async Task<PullRequestResult> OpenAfterPushAsync(ThreadEntry entry, PullRequestEdit edit, CancellationToken cancellationToken)
    {
        if (PullRequestTexts.Refusal(edit) is PullRequestRefusal refusal)
        {
            string code = CodeOf(refusal);
            NotOpened(logger, code, 0);
            return new PullRequestRefused(refusal);
        }

        return await OpenCoreAsync(entry, edit, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A publish stop whose step asks for a pull request completes only once the thread has one (AC-9).</summary>
    private static bool PublishWaitsForPullRequest(ThreadEntry entry) =>
        HeldPublishStep(entry) is { PullRequest: true } && entry.PullRequest is null;

    /// <summary>The pull request a publish step's output names (AC-9): the thread's, when the step asks for one or one was opened at the stop.</summary>
    private static PublishedPullRequest? PublishedOf(ThreadEntry entry, bool openedAtStop)
    {
        lock (entry.Gate)
        {
            return entry.PullRequest is PullRequestRecord record && (openedAtStop || entry.Workflow?.Current is PublishBlock { PullRequest: true })
                ? new PublishedPullRequest(record.Number, record.Url)
                : null;
        }
    }

    /// <summary>The message the draft starts from (AC-5): the thread's last commit's, else the branch tip's.</summary>
    private async Task<string?> LastMessageAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> commits = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.CommitMade], cancellationToken).ConfigureAwait(false);
        if (commits.Count == 1 && ReadPayload(commits[0].PayloadJson, EventJson.Default.CommitMadePayload) is { Message: string message })
        {
            return message;
        }

        Looked looked = await LookAsync(entry, cancellationToken, withinTurn: true).ConfigureAwait(false);
        return looked is { Workspace: not null, Place: not null }
            ? await git.ReadTipMessageAsync(CommitPlaceOf(looked.Workspace, looked.Place), cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>The text of <c>body_from</c>'s field (AC-9), from the newest <c>step_finished</c> of the step it names.</summary>
    private async Task<string?> BodyFromTextAsync(ThreadEntry entry, string bodyFrom, CancellationToken cancellationToken)
    {
        if (References.TryParse(bodyFrom, out _) is not { Kind: ReferenceKind.Step, Name: string step, Fields: [string field] })
        {
            return null;
        }

        IReadOnlyList<StoredEvent> ends = await store.ReadEventsAsync(entry.Id, long.MaxValue, MostStepEndsRead, [EventKinds.StepFinished], cancellationToken).ConfigureAwait(false);
        foreach (StoredEvent end in ends.OrderByDescending(stored => stored.Seq))
        {
            if (ReadPayload(end.PayloadJson, EventJson.Default.StepFinishedPayload) is { Step: string named, Output: { ValueKind: JsonValueKind.Object } output } && named == step)
            {
                return output.TryGetProperty(field, out JsonElement value) ? PullRequestTexts.TextOf(value) : null;
            }
        }

        return null;
    }

    private const int MostStepEndsRead = 200;

    private async Task<bool> SetProjectSwitchAsync(ThreadId thread, Commits.PushSwitches? switches, bool on, string which, CancellationToken cancellationToken)
    {
        string? projectId = catalog.Find(thread) is ThreadEntry entry ? ProjectOf(entry) : null;
        if (projectId is null || switches is null)
        {
            return false;
        }

        await switches.SetAsync(projectId, on, cancellationToken).ConfigureAwait(false);
        SwitchSet(logger, which, on);
        return on;
    }

    /// <summary>
    /// One call to the host, bounded by <see cref="HostCallLimit"/> on the engine's clock: past it, the call is <c>timed_out</c>. The
    /// caller's own cancellation is passed on as it is.
    /// </summary>
    private async Task<HostResult<T>> BoundedAsync<T>(Func<CancellationToken, CancellationToken, Task<HostResult<T>>> call, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(HostCallLimit, time);
        using CancellationTokenSource bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            return await call(limit.Token, bound.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new HostFailed<T>(PullRequestCodes.TimedOut);
        }
    }

    /// <summary>
    /// An event's row to each observer that has not read it from the store already: one that subscribed between the event's seq being
    /// given out and its write has it in its snapshot. Under the thread's lock.
    /// </summary>
    private static void PostItem(ThreadEntry entry, ThreadItem item)
    {
        foreach (ThreadSubscription subscriber in entry.Subscribers)
        {
            if (subscriber.Watermark < item.Seq)
            {
                subscriber.Post([new ItemsAppended([item])]);
            }
        }
    }

    private static PullRequestRecord? PullRequestOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.PullRequest;
        }
    }

    private static PullRequestView? ViewOfLocked(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return ViewOf(entry);
        }
    }

    /// <summary>The panel's view of the thread's pull request; null before it has one. Under the thread's lock.</summary>
    private static PullRequestView? ViewOf(ThreadEntry entry) => entry.PullRequest is PullRequestRecord record
        ? new PullRequestView(record.Number, HiddenCharacters.Replace(record.Host), record.Draft, record.AlreadyOpen, entry.Checks, WatchOf(entry, record))
        {
            RemoveWhenMerged = record.RemoveWhenMerged,
        }
        : null;

    private static PullRequestView ViewFor(string host, OpenedPullRequest opened) =>
        new(opened.Number, HiddenCharacters.Replace(host), opened.Draft, opened.AlreadyOpen, ChecksLine.Waiting, MergeWatchLine.Off);

    /// <summary>The merge watch's line (AC-11, AC-12; DQ-257). Under the thread's lock.</summary>
    private static MergeWatchLine WatchOf(ThreadEntry entry, PullRequestRecord record) => record.State switch
    {
        PullRequestStates.Removed => new MergeWatchLine(MergeWatchStatus.Removed),
        PullRequestStates.Closed => new MergeWatchLine(MergeWatchStatus.KeptClosedUnmerged),
        PullRequestStates.Kept => new MergeWatchLine(EventProjection.KeptStatusOf(entry.KeptReason ?? WorktreeKeptReasons.RemovalFailed)),
        _ when !record.RemoveWhenMerged => MergeWatchLine.Off,
        _ when entry.WatchProblem is string problem => new MergeWatchLine(MergeWatchStatus.CouldNotCheck, problem),
        _ when entry.WaitsFor is MergeWatchStatus waits => new MergeWatchLine(waits),
        _ => new MergeWatchLine(MergeWatchStatus.Watching),
    };

    private IPullRequestHost? HostOf(string host) => PullRequestHosts.FirstOrDefault(known => string.Equals(known.Host, host, StringComparison.Ordinal));

    /// <summary>The repository the row names, as <c>owner/name</c>.</summary>
    private static PullRequestRepository? RepositoryOf(PullRequestRecord record)
    {
        int slash = record.Repository.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 && slash < record.Repository.Length - 1
            ? new PullRequestRepository(record.Host, record.Repository[..slash], record.Repository[(slash + 1)..])
            : null;
    }

    /// <summary>The thread's commit place, for the helper (AC-2); null when its folder is gone.</summary>
    private CommitPlace? HelperPlaceOf(ThreadEntry entry)
    {
        WorkspaceRecord? workspace;
        lock (entry.Gate)
        {
            workspace = entry.PullRequest is { State: PullRequestStates.Removed } ? null : entry.Workspace;
        }

        return workspace is { GitDirectory: not null, CommonDirectory: not null } && PlaceOf(entry) is SnapshotPlace place ? CommitPlaceOf(workspace, place) : null;
    }

    private static PullRequestRefusal PullRequestRefusalOf(string code) => code switch
    {
        PullRequestCodes.NotPushed => PullRequestRefusal.NotPushed,
        PullRequestCodes.NoToken => PullRequestRefusal.NoToken,
        PullRequestCodes.TokenRefused => PullRequestRefusal.TokenRefused,
        PullRequestCodes.NoAccess => PullRequestRefusal.NoAccess,
        PullRequestCodes.RepositoryMoved => PullRequestRefusal.RepositoryMoved,
        PullRequestCodes.BaseIsHead => PullRequestRefusal.BaseIsHead,
        PullRequestCodes.NoCommitsBetween => PullRequestRefusal.NoCommitsBetween,
        PullRequestCodes.DraftsUnavailable => PullRequestRefusal.DraftsUnavailable,
        PullRequestCodes.Invalid => PullRequestRefusal.Invalid,
        PullRequestCodes.RateLimited => PullRequestRefusal.RateLimited,
        PullRequestCodes.Unreachable => PullRequestRefusal.Unreachable,
        PullRequestCodes.TimedOut => PullRequestRefusal.TimedOut,
        PullRequestCodes.ResponseTooLarge => PullRequestRefusal.ResponseTooLarge,
        PullRequestCodes.UnexpectedResponse => PullRequestRefusal.UnexpectedResponse,
        PullRequestCodes.ThreadWorking => PullRequestRefusal.ThreadWorking,
        PullRequestCodes.Cancelled => PullRequestRefusal.Cancelled,
        _ => PullRequestRefusal.Failed,
    };

    /// <summary>A refusal's fixed code, snake case, as the panel's problem lines and the log name it.</summary>
    internal static string CodeOf(PullRequestRefusal reason) => reason switch
    {
        PullRequestRefusal.HiddenCharacters => "hidden_characters",
        PullRequestRefusal.TitleEmpty => "title_empty",
        PullRequestRefusal.TitleTooLong => "title_too_long",
        PullRequestRefusal.BodyTooLong => "body_too_long",
        PullRequestRefusal.DestinationChanged => PushCodes.DestinationChanged,
        PullRequestRefusal.Unavailable => "unavailable",
        PullRequestRefusal.NotPushed => PullRequestCodes.NotPushed,
        PullRequestRefusal.NoToken => PullRequestCodes.NoToken,
        PullRequestRefusal.TokenRefused => PullRequestCodes.TokenRefused,
        PullRequestRefusal.NoAccess => PullRequestCodes.NoAccess,
        PullRequestRefusal.RepositoryMoved => PullRequestCodes.RepositoryMoved,
        PullRequestRefusal.BaseIsHead => PullRequestCodes.BaseIsHead,
        PullRequestRefusal.NoCommitsBetween => PullRequestCodes.NoCommitsBetween,
        PullRequestRefusal.DraftsUnavailable => PullRequestCodes.DraftsUnavailable,
        PullRequestRefusal.Invalid => PullRequestCodes.Invalid,
        PullRequestRefusal.RateLimited => PullRequestCodes.RateLimited,
        PullRequestRefusal.Unreachable => PullRequestCodes.Unreachable,
        PullRequestRefusal.TimedOut => PullRequestCodes.TimedOut,
        PullRequestRefusal.ResponseTooLarge => PullRequestCodes.ResponseTooLarge,
        PullRequestRefusal.UnexpectedResponse => PullRequestCodes.UnexpectedResponse,
        PullRequestRefusal.ThreadWorking => PullRequestCodes.ThreadWorking,
        PullRequestRefusal.Cancelled => "cancelled",
        PullRequestRefusal.Failed => "failed",
        _ => "unknown",
    };

    // Feature 0036, AC-15: codes, the host, the number, flags, counts and milliseconds; never a token, an address, a repository, a
    // branch, a title, a body or a check name.
    [LoggerMessage(EventId = 1274, Level = LogLevel.Information, Message = "Pull request on {Host} recorded: #{Number}, already open {AlreadyOpen}, draft {Draft}, {Milliseconds} ms")]
    private static partial void Opened(ILogger logger, string host, int number, bool alreadyOpen, bool draft, long milliseconds);

    [LoggerMessage(EventId = 1275, Level = LogLevel.Warning, Message = "Pull request not opened: {Code}, {Milliseconds} ms")]
    private static partial void NotOpened(ILogger logger, string code, long milliseconds);

    [LoggerMessage(EventId = 1276, Level = LogLevel.Error, Message = "A pull request was opened and the thread could not record it: {ResultCode}")]
    private static partial void PullRequestNotRecorded(ILogger logger, int resultCode);

    [LoggerMessage(EventId = 1277, Level = LogLevel.Information, Message = "Project switch {Which} set: {On}")]
    private static partial void SwitchSet(ILogger logger, string which, bool on);

    [LoggerMessage(EventId = 1287, Level = LogLevel.Information, Message = "Host token for {Host}: {Result}")]
    private static partial void TokenKept(ILogger logger, string host, TokenSaveResult result);

    [LoggerMessage(EventId = 1288, Level = LogLevel.Information, Message = "Pull request link on {Host} #{Number}: opened {Opened}")]
    private static partial void LinkOpened(ILogger logger, string host, int number, bool opened);
}
