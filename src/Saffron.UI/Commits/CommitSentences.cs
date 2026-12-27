using System.Globalization;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Commits;

/// <summary>
/// The Commit panel's words (feature 0020; frame WsDone). The frame draws the panel's title, the message label, the draft's hint, the
/// three switches and the footer's sentence; every other sentence here is provisional, the nearest to the frame's voice, and is
/// listed for the designer (DQ-210 onwards).
/// </summary>
public static class CommitSentences
{
    public const string Title = "Commit";

    public const string ViewWholeDiff = "View the whole diff";

    public const string MessageLabel = "Message";

    /// <summary>WsDone's hint under the box.</summary>
    public const string Drafted = "Drafted from the diff. Edit it before you commit.";

    /// <summary>DQ-268: a draft that is held until the user acts in the window, and the link that starts it.</summary>
    public const string DraftWaits = "Not drafted yet.";

    /// <inheritdoc cref="DraftWaits"/>
    public const string DraftNow = "Draft a message";

    /// <summary>Provisional (DQ-212): while the draft is being made.</summary>
    public const string Drafting = "Drafting a message from the diff…";

    /// <summary>Provisional (DQ-212): the draft could not be made; committing is not held up by it.</summary>
    public const string NotDrafted = "Saffron couldn't draft a message. Write one to commit.";

    /// <summary>Provisional (not with the designer yet; issue #64): the push or the PR switch could not be saved, and is off until one is.</summary>
    public const string SwitchNotSavedOff = "Saffron couldn't save that switch, so it's off for now.";

    /// <summary>Provisional (not with the designer yet; issue #64): the draft or the remove switch could not be saved, and is as it was.</summary>
    public const string SwitchNotSaved = "Saffron couldn't save that switch, so it's back as it was.";

    /// <summary>Provisional (DQ-212): the user's own message.</summary>
    public const string OwnMessage = "Saffron commits this message as it is.";

    public const string Commit = "Commit";

    /// <summary>Provisional (DQ-213).</summary>
    public const string CommitWithoutReview = "Commit without review";

    /// <summary>WsDone's footer sentence.</summary>
    public const string GitRunsHere = "Saffron runs git here, not the agent";

    /// <summary>Provisional (DQ-211): the rule is met for the tree shown.</summary>
    public const string RuleMet = "The review rule is met for these changes.";

    /// <summary>The waiting sentence when nobody can be named (DQ-211).</summary>
    public const string RuleNotMet = "Commit waits for the review rule.";

    /// <summary>"Waiting for reviewer and infosec to pass these changes." (DQ-202): each reviewer of the rule that hasn't yet.</summary>
    public static string WaitingFor(IReadOnlyList<ReviewerCheck> reviewers)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        string[] names = [.. reviewers.Where(check => check.Status != ReviewerStatus.Passed).Select(check => Visible(check.Agent)).Distinct(StringComparer.Ordinal)];
        return names.Length == 0 ? RuleNotMet
            : $"Waiting for {(names.Length == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}")} to pass these changes.";
    }

    public const string WithoutReviewTitle = "Commit without review?";

    /// <summary>CommitMessages (DQ-203): and that nothing is sent, as Commit without review never pushes.</summary>
    public const string WithoutReviewBody =
        "The review rule isn't met. Saffron commits these changes anyway, and the thread records that you did. They aren't pushed.";

    public const string Cancel = "Cancel";

    /// <summary>
    /// Provisional (DQ-214; DQ-247, feature 0035, AC-8): asked once per project, before the first commit or push whose hooks would
    /// run. One answer covers both (ADR 0075, point 6).
    /// </summary>
    public const string HooksQuestion = "Run your git hooks on Saffron's commits and pushes?";

    /// <summary>Provisional (DQ-214; DQ-247).</summary>
    public const string HooksQuestionBody =
        "This repository has git hooks. If they run, they run as you, outside Saffron's sandbox, on the changes being committed or pushed. Saffron asks once for this project.";

    public const string SkipHooks = "Skip my hooks";

    public const string RunHooks = "Run my hooks";

    /// <summary>Provisional (DQ-214): said whenever the answer is Run and hooks will run.</summary>
    public const string HooksRunOutsideSandbox = "Your git hooks run on this commit, outside Saffron's sandbox.";

    /// <summary>Provisional (DQ-214).</summary>
    public const string HooksSkipped = "Your git hooks are skipped on Saffron's commits in this project.";

    /// <summary>Provisional (DQ-215).</summary>
    public const string TouchesHooksOrAttributes =
        "These changes include git hooks or a .gitattributes file. What they hold runs at a later commit, outside Saffron's sandbox.";

    /// <summary>
    /// Provisional (DQ-240; feature 0034, AC-10): the project's own commands file is in the commit, written, deleted or renamed away.
    /// A line committed there can be allowed for a thread (feature 0026), so the panel says so beside the hooks warning; the
    /// sentence holds whichever the change is (review of D1, item 4).
    /// </summary>
    public const string TouchesProjectCommands =
        $"These changes include {AppIdentity.ProjectFolderName}/commands.yml, which says what commands agents can be allowed to run for a whole thread.";

    /// <summary>WsDone's three switches: Push the branch works from slice 5b (feature 0035); the other two are 5c's (DQ-216).</summary>
    public const string Push = "Push the branch";

    public const string OpenPullRequest = "Open a pull request";

    public const string RemoveWorktree = "Remove the worktree once merged";

    /// <summary>Provisional (DQ-216): why the switches are off.</summary>
    public const string ComesLater = "Comes in a later update";

    // Feature 0035 (slice 5b): every sentence below is provisional until the designer answers DQ-243 to DQ-248.

    /// <summary>WsDone's primary button with the push switch on and something to commit (AC-9).</summary>
    public const string CommitAndPush = "Commit and push";

    /// <summary>Provisional (DQ-244; AC-10): the primary button with nothing to commit but commits to push.</summary>
    public const string PushOffer = "Push";

    /// <summary>Provisional (DQ-246): Cancel while a push is under way.</summary>
    public const string CancelPush = "Cancel";

    /// <summary>What a screen reader says for Cancel while a push is under way.</summary>
    public const string CancelPushName = "Cancel the push";

    /// <summary>The strip a workflow held at a publish step puts over the footer (DQ-248).</summary>
    public const string WaitsToPublish = "The workflow waits for you to publish";

    /// <summary>Provisional (DQ-248): the publish stop's answer that sends nothing and lets the workflow go on.</summary>
    public const string FinishWithoutPublishing = "Finish without publishing";

    /// <summary>The publish stop's Stop: the gate's word and look (ThreadCards).</summary>
    public const string Stop = "Stop";

    /// <summary>Provisional (DQ-243; AC-1): why a thread held at a <c>publish</c> step needs you, in the side panel and the header.</summary>
    public const string HeldPublish = "Waiting for you to publish";

    /// <summary>Provisional (DQ-247; AC-8): a pre-push hook will run on the push.</summary>
    public const string PrePushRuns = "Your pre-push hook will run, outside Saffron's sandbox.";

    /// <summary>Provisional (DQ-247).</summary>
    public const string PrePushSkipped = "Your pre-push hook is skipped on Saffron's pushes in this project.";

    /// <summary>Provisional (DQ-247): the hooks question has not been answered; it is asked before the push.</summary>
    public const string PrePushAsks = "Your pre-push hook would run, outside Saffron's sandbox. Saffron asks before the first push.";

    /// <summary>Provisional (DQ-244): where a local remote is, in the caption's brackets.</summary>
    public const string LocalFolder = "a folder on this computer";

    /// <summary>
    /// Provisional (DQ-244; AC-5): the push switch's caption, WsDone's subtitle shape: "To origin (github.com), as saffron/…". The
    /// brackets name where git really pushes, its host alone or <see cref="LocalFolder"/> (infosec over feature 0035, L-4); none when
    /// neither is known.
    /// </summary>
    public static string PushCaption(PushFacts push)
    {
        ArgumentNullException.ThrowIfNull(push);
        if (push.Unavailable != PushUnavailable.None)
        {
            return NoDestination(push.Unavailable, push.Setting, push.Cause);
        }

        string[] where = [.. new[] { push.Host is string host ? Visible(host) : null, push.LocalFolder ? LocalFolder : null }.OfType<string>()];
        string bracket = where.Length == 0 ? string.Empty : $" ({string.Join(", ", where)})";
        return $"To {Visible(push.Remote ?? string.Empty)}{bracket}, as {Visible(push.DestinationBranch ?? string.Empty)}";
    }

    private const string SetUpstreamCommand = "git branch --set-upstream-to";

    /// <summary>The push switch's caption with the command in it, if there is one, as a literal (CommitPanel, "No push here").</summary>
    public static IReadOnlyList<DialogRun> CaptionRuns(string caption)
    {
        ArgumentNullException.ThrowIfNull(caption);
        return caption.EndsWith(SetUpstreamCommand, StringComparison.Ordinal)
            ? [new DialogRun(caption[..^SetUpstreamCommand.Length]), new DialogRun(SetUpstreamCommand, DialogRunStyle.Literal)]
            : [new DialogRun(caption)];
    }

    /// <summary>Provisional (DQ-244): why the branch has no push destination, in the switch's caption.</summary>
    public static string NoDestination(PushUnavailable why) => why switch
    {
        Contracts.Commits.PushUnavailable.NoRemote => "No remote to push to",
        Contracts.Commits.PushUnavailable.SeveralRemotes => "Several remotes, and none is this branch's upstream. Set one with " + SetUpstreamCommand,
        Contracts.Commits.PushUnavailable.UpstreamNameDiffers => "This branch tracks a branch of another name: push it by hand",
        Contracts.Commits.PushUnavailable.Detached => "Not on a branch",
        Contracts.Commits.PushUnavailable.NotOnBranch => "The folder isn't on the thread's branch",
        Contracts.Commits.PushUnavailable.NoCommits => "The branch has no commit to push yet",
        Contracts.Commits.PushUnavailable.InvalidName => "The remote's or the branch's name is one Saffron won't hand to git",
        Contracts.Commits.PushUnavailable.GitUnavailable => "Saffron can't run git here",
        Contracts.Commits.PushUnavailable.RepositoryUnsupported => "This repository's git settings are ones Saffron won't push with",
        Contracts.Commits.PushUnavailable.ProgramInTree => ProgramIn(null),
        Contracts.Commits.PushUnavailable.ConfigurationInTree => SettingsIn,
        Contracts.Commits.PushUnavailable.TimedOut => "Git took too long to say where this branch would go",
        Contracts.Commits.PushUnavailable.Failed => "Saffron couldn't read where this branch would go",
        Contracts.Commits.PushUnavailable.NoCommitPlace => "This thread has no branch to push",
        _ => string.Empty,
    };

    /// <summary>As <see cref="NoDestination(PushUnavailable)"/>, naming the git setting where there is one to name, and the way out.</summary>
    private static string NoDestination(PushUnavailable why, string? setting, ProgramCause cause) =>
        why == Contracts.Commits.PushUnavailable.ProgramInTree ? $"{ProgramIn(setting)}. {ProgramWayOut(cause)}" : NoDestination(why);

    /// <summary>Provisional: a program of the user's git configuration an agent could change, by its setting and never what the setting says.</summary>
    internal static string ProgramIn(string? setting) =>
        $"A program your git configuration runs{(setting is null ? string.Empty : $" ({Visible(setting)})")} is in a folder an agent can change, or takes its code or a file from there";

    /// <summary>Provisional: what works instead, by why the program was refused.</summary>
    internal static string ProgramWayOut(ProgramCause cause) => cause switch
    {
        ProgramCause.PythonModule => "Add -P (Python 3.11 or later) or -I before -m or -c, or use the tool's own command, such as nbstripout, instead of python -m.",
        ProgramCause.QuotedFileName => "Remove the quotes around %f.",
        _ => "Use a script outside the project instead; for sed, a delimiter other than /.",
    };

    /// <summary>Provisional: git could not find a program, and Saffron had left folders of the PATH out.</summary>
    internal const string ProgramNotFound =
        "Git couldn't find a program it runs, and Saffron had left folders of your PATH out: those that are relative or in this project, where an agent could put a program of that name.";

    internal const string ProgramNotFoundWayOut = "Install it outside the project, or give the full path of one that is.";

    /// <summary>The git settings Saffron won't act with, where an agent could change them.</summary>
    internal const string SettingsIn =
        "Your git configuration, or a file it includes, is inside this project's folder, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/)";

    internal const string SettingsWayOut =
        "If the file is outside the project, write its path in full. If the project is your home folder, open a folder inside it that has its own repository instead. If ~/.gitconfig is a link into the project, make it a real file outside.";

    /// <summary>Provisional (DQ-246): while a push is under way.</summary>
    public static string Pushing(string remote) => $"Pushing to {Visible(remote)}…";

    /// <summary>
    /// Provisional (DQ-245): "Pushed to origin as saffron/…", the one copy of the sentence: the panel's line once a push is made and the
    /// transcript's push row (review of stream C, minor 8; the contract carries the data only).
    /// </summary>
    public static string PushedTo(string remote, string destination) => $"Pushed to {Visible(remote)} as {Visible(destination)}";

    /// <summary>The panel's line for a push just made: <see cref="PushedTo"/>.</summary>
    public static string Pushed(PushMade made)
    {
        ArgumentNullException.ThrowIfNull(made);
        return string.Concat(PushedRuns(made.Remote, made.DestinationBranch, made.WithoutHooks).Select(run => run.Text));
    }

    /// <summary>The push made, in the list under "This branch", with what was left out of it.</summary>
    public static IReadOnlyList<DialogRun> PushedRuns(string remote, string destination, bool withoutHooks) =>
        [new DialogRun(PushedTo(remote, destination)), .. Marks(withoutReview: false, withoutHooks)];

    private static IEnumerable<DialogRun> Marks(bool withoutReview, bool withoutHooks)
    {
        foreach (string mark in new[] { withoutReview ? WithoutReviewMark : null, withoutHooks ? WithoutHooksMark : null }.OfType<string>())
        {
            yield return new DialogRun(", ");
            yield return new DialogRun(mark, DialogRunStyle.Warn);
        }
    }

    /// <summary>The Push button's accessible name, naming the destination (review of stream C, Major 1): "Push to origin, as saffron/…".</summary>
    public static string PushOfferName(PushFacts push)
    {
        ArgumentNullException.ThrowIfNull(push);
        return $"{PushOffer} to {Visible(push.Remote ?? string.Empty)}, as {Visible(push.DestinationBranch ?? string.Empty)}";
    }

    /// <summary>
    /// Provisional (DQ-246): one line for each refused push. Git's own reason (already redacted, at most 300 characters) is drawn under
    /// it, never in it, and never logged.
    /// </summary>
    public static string RefusedPush(PushRefused refused) => CommitRefusals.Of(refused).Line;

    /// <summary>The refusals that are one short sentence, with nothing to do about them beyond it (DQ-220).</summary>
    internal static string ShortRefusedPush(PushRefused refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            Contracts.Commits.PushRefusal.Unavailable => $"Nothing was pushed: {NoDestination(refused.Unavailable)}.",
            Contracts.Commits.PushRefusal.NothingToPush => "There's nothing to push: the remote has this branch as it is.",
            Contracts.Commits.PushRefusal.ThreadWorking => "The thread is working; push when it has finished.",
            Contracts.Commits.PushRefusal.HooksNotAnswered => "Say whether your git hooks run, then push again.",
            Contracts.Commits.PushRefusal.BranchMoved => "The branch moved since you looked. Check it, then push again.",
            Contracts.Commits.PushRefusal.RejectedNonFastForward => "The remote has commits this branch doesn't. Saffron never forces a push: bring them in by hand, then push again.",
            Contracts.Commits.PushRefusal.RejectedRemote => "The remote refused the push: a hook there, or a protected branch.",
            Contracts.Commits.PushRefusal.AuthFailed => "The remote didn't accept your credentials, or needed a terminal to ask for them.",
            Contracts.Commits.PushRefusal.Unreachable => "Saffron couldn't reach the remote. Nothing was pushed.",
            Contracts.Commits.PushRefusal.TimedOut => "The push took more than 10 minutes, so Saffron stopped it.",
            Contracts.Commits.PushRefusal.Cancelled => "You cancelled the push.",
            Contracts.Commits.PushRefusal.HooksNotChanged => "The repository's hooks are as they were when this thread started, so Saffron left none out. Nothing was pushed. Push again.",
            Contracts.Commits.PushRefusal.GitUnavailable => "Saffron can't run git, so nothing was pushed.",
            Contracts.Commits.PushRefusal.RepositoryUnsupported => "This repository's git settings are ones Saffron won't push with.",
            Contracts.Commits.PushRefusal.DestinationChanged => "Where this branch goes changed as Saffron was about to push. Nothing was pushed. Check it, then push again.",
            _ => "Git didn't push.",
        };
    }

    /// <summary>Provisional (DQ-248): an answer at the publish stop the engine did not take.</summary>
    public static string PublishAnswerRefused(SendBlock block) => block switch
    {
        SendBlock.ThreadBusy => "The thread isn't waiting to publish any more.",
        SendBlock.NotSaved => "Saffron couldn't save your answer. Try again.",
        _ => "Saffron couldn't take your answer.",
    };

    /// <summary>What a screen reader says for the push switch: "Push the branch, on. To origin, as saffron/…".</summary>
    public static string PushSwitchName(bool on, string caption) => $"{Push}, {(on ? "on" : "off")}. {caption}";

    // Feature 0036 (slice 5c): every sentence below is provisional until the designer answers DQ-249 to DQ-259.

    /// <summary>WsDone's primary button with the push and PR switches on and something to commit (AC-7).</summary>
    public const string CommitPushAndOpen = "Commit, push and open PR";

    /// <summary>Provisional (DQ-252; AC-7): nothing to commit, commits to push, and the PR switch on.</summary>
    public const string PushAndOpen = "Push and open PR";

    /// <summary>
    /// The PR switch's caption (DQ-249): where it opens, the repository named so the user sees where the text goes before pressing (infosec over feature 0036,
    /// H-1). The title and body, which are sent, stand under it.
    /// </summary>
    public static string PullRequestCaption(string host, string? repository) => repository is { Length: > 0 } named
        ? $"In {Visible(named)} on {HostName(host)}"
        : $"On {HostName(host)}";

    /// <summary>Provisional (DQ-249; AC-1): why the PR switch is not offered. With no push destination, the push switch's reason.</summary>
    public static string NoPullRequest(PullRequestUnavailable why, PushUnavailable push) => why switch
    {
        PullRequestUnavailable.OtherHost => "Pull requests for this host come in a later update",
        PullRequestUnavailable.SeveralPushUrls => "This remote pushes to several places, so Saffron won't open a pull request",
        PullRequestUnavailable.LocalFolder => "This remote is a folder on this computer, which has no pull requests",
        PullRequestUnavailable.NoRepository => "Saffron can't tell which repository this remote is",
        PullRequestUnavailable.NoPushDestination => NothingToPushTo,
        _ => NoDestination(push) is { Length: > 0 } reason ? reason : NoDestination(PushUnavailable.NoCommitPlace),
    };

    /// <summary>The push has no destination, which its own row says why (DQ-249).</summary>
    public const string NothingToPushTo = "Nothing to push to yet";

    /// <summary>What a screen reader says for the PR switch: "Open a pull request, on. In …".</summary>
    public static string PullRequestSwitchName(bool on, string caption) => $"{OpenPullRequest}, {(on ? "on" : "off")}. {caption}";

    /// <summary>Provisional (DQ-251; AC-6).</summary>
    public const string OpenAsDraft = "Open as a draft";

    /// <summary>Provisional (DQ-251).</summary>
    public const string DraftCaption = "Reviewers aren't asked until you mark it ready on GitHub";

    /// <summary>What a screen reader says for the draft switch.</summary>
    public static string DraftSwitchName(bool on) => $"{OpenAsDraft}, {(on ? "on" : "off")}. {DraftCaption}";

    /// <summary>The editor's labels as they are drawn under the switch (DQ-250), and the fields' accessible names.</summary>
    public const string PullRequestTitleWord = "Title";

    public const string PullRequestBodyWord = "Body";

    public const string PullRequestTitleLabel = "Pull request title";

    public const string PullRequestBodyLabel = "Pull request body";

    /// <summary>Provisional (DQ-250; review of stream C, Major 2): the editor's hint while the commit message box is empty.</summary>
    public const string PullRequestWaitsForMessage = "The title and body are drafted from the commit message once there is one.";

    /// <summary>Provisional (DQ-250): while the title and body are drafted.</summary>
    public const string DraftingPullRequest = "Drafting the title and body…";

    /// <summary>
    /// Provisional (DQ-250): the hint under the editor, naming the step output the body takes, if any, and how many lines and
    /// characters it added (AC-5; infosec over feature 0036, M-2; DQ-280): "and 42 lines (1,900 characters) from developer".
    /// </summary>
    public static string PullRequestDrafted(string? bodyFrom, int bodyFromLines = 0, int bodyFromCharacters = 0) => bodyFrom is { Length: > 0 } from && bodyFromLines > 0
        ? string.Create(CultureInfo.InvariantCulture, $"Drafted from the commit message and {bodyFromLines} {(bodyFromLines == 1 ? "line" : "lines")} ({bodyFromCharacters:N0} {(bodyFromCharacters == 1 ? "character" : "characters")}) from {Visible(StepOf(from))}. Nothing is sent until you press the button.")
        : "Drafted from the commit message. Nothing is sent until you press the button.";

    /// <summary>The step of a "step.output" name.</summary>
    private static string StepOf(string output) => output.LastIndexOf('.') is var dot and > 0 ? output[..dot] : output;

    /// <summary>Provisional (DQ-252): while the pull request is opened.</summary>
    public const string OpeningPullRequest = "Opening the pull request…";

    /// <summary>Provisional (DQ-252): while the branch is pushed and the pull request then opened.</summary>
    public static string PushingAndOpening(string remote) => $"Pushing to {Visible(remote)}, then opening the pull request…";

    /// <summary>What a screen reader says for Cancel while a pull request is opened.</summary>
    public const string CancelOpeningName = "Cancel opening the pull request";

    /// <summary>Provisional (DQ-250, DQ-252; AC-5, AC-8): one sentence for each reason nothing was opened.</summary>
    public static string RefusedPullRequest(PullRequestRefused refused, PushUnavailable push = PushUnavailable.None) => CommitRefusals.Of(refused, push).Line;

    /// <summary>As <see cref="ShortRefusedPush"/>.</summary>
    internal static string ShortRefusedPullRequest(PullRequestRefused refused, PushUnavailable push)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            PullRequestRefusal.Unavailable => $"No pull request was opened: {NoPullRequest(refused.Unavailable, push)}.",
            PullRequestRefusal.NotPushed => "The branch has commits GitHub hasn't got. Push it, then open the pull request.",
            PullRequestRefusal.NoToken => "Saffron has no GitHub token for this repository. Paste one, then open the pull request.",
            PullRequestRefusal.TokenRefused => "GitHub didn't accept the token. Paste a new one, then open the pull request.",
            PullRequestRefusal.NoAccess => "The token can't open pull requests in this repository. Paste one that can.",
            PullRequestRefusal.RepositoryMoved => "GitHub says this repository moved. Update your remote's address, then try again.",
            PullRequestRefusal.BaseIsHead => "This branch is the repository's default branch, so there's nothing to open a pull request into.",
            PullRequestRefusal.NoCommitsBetween => "The default branch already has every commit on this branch. Nothing was opened.",
            PullRequestRefusal.DraftsUnavailable => "This repository doesn't take draft pull requests. Turn off Open as a draft, then try again.",
            PullRequestRefusal.Invalid => "GitHub refused the pull request. Nothing was opened.",
            PullRequestRefusal.RateLimited => "GitHub asked Saffron to wait. Try again in a few minutes.",
            PullRequestRefusal.Unreachable => "Saffron couldn't reach GitHub. Nothing was opened.",
            PullRequestRefusal.TimedOut => "GitHub took too long to answer, and no pull request is open for this branch.",
            PullRequestRefusal.ResponseTooLarge => "GitHub's answer was larger than Saffron reads. Nothing was opened.",
            PullRequestRefusal.UnexpectedResponse => "GitHub answered in a way Saffron doesn't understand. Nothing was opened.",
            PullRequestRefusal.ThreadWorking => "The thread is working; open the pull request when it has finished.",
            PullRequestRefusal.Cancelled => "You cancelled opening the pull request.",
            PullRequestRefusal.HiddenCharacters => "The title or body holds a hidden character, such as a direction mark. Remove it to open the pull request.",
            PullRequestRefusal.TitleEmpty => "Write a title to open the pull request.",
            PullRequestRefusal.TitleTooLong => "The title is longer than 256 characters. Shorten it to open the pull request.",
            PullRequestRefusal.BodyTooLong => "The body is longer than 64 KiB. Shorten it to open the pull request.",
            _ => "Saffron couldn't open the pull request.",
        };
    }

    /// <summary>Provisional (DQ-254).</summary>
    public static string AlreadyOpen(int number) => string.Create(CultureInfo.InvariantCulture, $"A pull request is already open: #{number}");

    /// <summary>Provisional (DQ-255): the panel's line, and the transcript's row, once a pull request is opened.</summary>
    public static string OpenedPullRequest(int number) => string.Create(CultureInfo.InvariantCulture, $"Opened pull request #{number}");

    /// <summary>Provisional (DQ-255): the transcript's row for a pull request found already open.</summary>
    public static string TookOpenPullRequest(int number) => string.Create(CultureInfo.InvariantCulture, $"Pull request #{number} was already open: it is this thread's now");

    /// <summary>Provisional (DQ-255): the link, "#12 on GitHub".</summary>
    public static string PullRequestLink(int number, string host) =>
        string.Create(CultureInfo.InvariantCulture, $"#{number} on {HostName(host)}");

    /// <summary>What a screen reader says for the link.</summary>
    public static string PullRequestLinkName(int number, string host) =>
        string.Create(CultureInfo.InvariantCulture, $"Open pull request #{number} on {HostName(host)} in your browser");

    /// <summary>Provisional (DQ-255): the link could not be opened.</summary>
    public const string LinkNotOpened = "Saffron couldn't open the link in your browser.";

    /// <summary>Provisional (DQ-255): a draft pull request's mark beside its link.</summary>
    public const string DraftMark = "draft";

    private static string HostName(string host) => string.Equals(host, "github.com", StringComparison.Ordinal) ? "GitHub" : Visible(host);

    /// <summary>Provisional (DQ-256; AC-10): the checks line in each state. Failed checks' names are drawn as they are, hidden characters as U+FFFD.</summary>
    public static string Checks(ChecksLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Status switch
        {
            ChecksStatus.Running when line.Total == 0 => "Waiting for checks…",
            ChecksStatus.Running => string.Create(CultureInfo.InvariantCulture, $"Checks running: {line.Passed + line.Failed} of {line.Total} done"),
            ChecksStatus.Passed => line.Total == 1 ? "The check passed" : string.Create(CultureInfo.InvariantCulture, $"All {line.Total} checks passed"),
            ChecksStatus.Failed => string.Create(CultureInfo.InvariantCulture, $"{line.Failed} of {line.Total} {(line.Total == 1 ? "check" : "checks")} failed")
                + (line.FailedNames.Count > 0 ? ": " + string.Join(", ", line.FailedNames.Take(ChecksLine.MostFailedNames).Select(name => Visible(Cut(name, ChecksLine.MostNameCharacters)))) : string.Empty),
            ChecksStatus.NoChecks => "No checks reported",
            ChecksStatus.StoppedWaiting => "Stopped waiting for checks after 60 minutes",
            _ => "Saffron couldn't read the checks" + ProblemOf(line.Problem),
        };
    }

    /// <summary>Provisional (DQ-256): starts another 60 minutes of waiting.</summary>
    public const string WaitAgain = "Wait again";

    /// <summary>What a screen reader says for Wait again.</summary>
    public const string WaitAgainName = "Wait again for the checks";

    /// <summary>Provisional (DQ-257; AC-11): the remove switch's caption, WsDone's.</summary>
    public const string RemoveCaption = "The thread and its history stay";

    /// <summary>Provisional (DQ-257): why a My checkout thread has no remove switch.</summary>
    public const string RemoveNotOffered = "A My checkout thread has no worktree to remove";

    /// <summary>What a screen reader says for the remove switch.</summary>
    public static string RemoveSwitchName(bool on, string caption) => $"{RemoveWorktree}, {(on ? "on" : "off")}. {caption}";

    /// <summary>Provisional (DQ-257; AC-11, AC-12): the merge watch's line in each state; empty when nothing is watched.</summary>
    public static string MergeWatch(MergeWatchLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Status switch
        {
            MergeWatchStatus.Off => string.Empty,
            MergeWatchStatus.Watching => "Watching for the merge",
            MergeWatchStatus.WaitsForShell => "Kept while your shell is open",
            MergeWatchStatus.WaitsForProgram => "Kept while a program still works in it",
            MergeWatchStatus.CouldNotCheck => "Saffron couldn't check the pull request" + ProblemOf(line.Problem),
            _ => MergeOutcome(line.Status, branchDeleted: false),
        };
    }

    /// <summary>What a worktree kept after its merge starts with, before the reason.</summary>
    internal const string MergedBut = "Merged, but ";

    /// <summary>Provisional (DQ-257): how the merge watch ended, in the panel and as the transcript's row.</summary>
    public static string MergeOutcome(MergeWatchStatus outcome, bool branchDeleted) => outcome switch
    {
        MergeWatchStatus.Removed when branchDeleted => "Merged: the worktree and its local branch were removed",
        MergeWatchStatus.Removed => "Merged: the worktree was removed",
        MergeWatchStatus.KeptBranchMoved => MergedBut + "the branch moved since it was pushed: the worktree is kept",
        MergeWatchStatus.KeptWorkTreeChanged => MergedBut + "the worktree has changes: it is kept",
        MergeWatchStatus.KeptClosedUnmerged => "Closed without merging: the worktree is kept",
        MergeWatchStatus.KeptWatchExpired => "No merge in 14 days: Saffron stopped watching and kept the worktree",
        MergeWatchStatus.KeptRemovalFailed => MergedBut + "git couldn't remove the worktree: it is kept",
        MergeWatchStatus.KeptHooksReachTree => MergedBut + "a git hook (hook.<name>.command) is set in the project's folder or its repository's own settings, or runs something in the project's folder or the worktree: the worktree is kept",
        MergeWatchStatus.KeptFiltersReachTree => MergedBut + "a filter in your git configuration (filter.<name>.clean) is somewhere an agent could change it, so Saffron didn't check the worktree for changes: it is kept",
        MergeWatchStatus.KeptSettingsInProject => MergedBut + "your git settings file, or a file it includes, is in the project, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/). So Saffron didn't check the worktree for changes: it is kept",
        MergeWatchStatus.CouldNotCheck => "Saffron couldn't check the pull request",
        MergeWatchStatus.Watching => "Watching for the merge",
        _ => string.Empty,
    };

    /// <summary>Provisional (DQ-258; AC-17): the changes touch GitHub Actions files.</summary>
    public const string TouchesActions =
        "These changes include GitHub Actions files. Once pushed, they run on GitHub with the repository's secrets.";

    /// <summary>Provisional (DQ-253; AC-3): the token dialog.</summary>
    public const string TokenTitle = "Paste a GitHub token";

    public const string ReplaceTokenTitle = "Replace the GitHub token";

    /// <summary>DQ-253: the four permissions, as a list, and an expiry.</summary>
    public const string TokenBody = "Make a fine-grained personal access token for this repository, with:";

    public static readonly DialogFacts TokenAllows = new(
        [("Pull requests", "read and write"), ("Checks", "read"), ("Commit statuses", "read"), ("Metadata", "read")],
        "An expiry of 90 days or less is a good choice.");

    public const string TokenHint = "Saffron keeps it only in your keychain, and never shows it again.";

    /// <summary>Provisional (DQ-253): why the dialog asks, when the host refused the token Saffron had.</summary>
    public const string TokenAskedAgain = "GitHub didn't accept the token Saffron had.";

    public const string TokenField = "Token";

    public const string SaveToken = "Save";

    /// <summary>Provisional (DQ-253): one sentence for each reason a token was not kept.</summary>
    public static string TokenNotSaved(TokenSaveResult result) => result switch
    {
        TokenSaveResult.BadShape => "That doesn't look like a token. Paste it again, with no spaces.",
        TokenSaveResult.Refused => "GitHub didn't accept that token. Nothing was saved.",
        TokenSaveResult.NoAccess => "That token can't see this repository. Nothing was saved.",
        TokenSaveResult.NotChecked => "Saffron couldn't reach GitHub to check the token. Nothing was saved.",
        TokenSaveResult.KeychainUnavailable => "Your keychain couldn't keep the token, so it wasn't saved anywhere.",
        TokenSaveResult.NoHost => "This thread's remote isn't on GitHub.com, so no token is needed.",
        _ => string.Empty,
    };

    /// <summary>Provisional (DQ-253): the saved token's line, with Replace and Remove.</summary>
    public const string TokenSaved = "A GitHub token is saved in your keychain";

    public const string ReplaceToken = "Replace";

    public const string ReplaceTokenName = "Replace the GitHub token";

    public const string RemoveToken = "Remove";

    public const string RemoveTokenName = "Remove the GitHub token";

    /// <summary>Provisional (DQ-253): said once the token is kept, or gone.</summary>
    public const string TokenKept = "The token is saved. Open the pull request again.";

    public const string TokenRemoved = "The GitHub token was removed from your keychain.";

    private static string ProblemOf(string? problem) => problem switch
    {
        null or "" => string.Empty,
        "rate_limited" => ": GitHub asked it to wait",
        "unreachable" or "timed_out" => ": GitHub couldn't be reached",
        "no_token" or "token_refused" or "no_access" => ": it needs a GitHub token",
        _ => ". It tries again later",
    };

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..most];

    /// <summary>Provisional (DQ-210): the panel when everything is committed.</summary>
    public const string NothingToCommit = "Nothing left to commit.";

    /// <summary>DQ-288 (issue #65): the read after a commit failed, so Commit is off, until <see cref="ReadAgain"/> reads it.</summary>
    public static readonly RefusalText ReadAfterCommitFailed = new("Saffron couldn't read the changes after that commit, so Commit is off.", "The commit itself was made.", isWarning: true);

    public const string ReadAgain = "Read them again";

    /// <summary>Provisional (DQ-218): the rule section.</summary>
    public const string Rule = "Review rule";

    public const string ChangeRule = "Change";

    /// <summary>What a screen reader says for the rule section's Change.</summary>
    public const string ChangeRuleName = "Change the review rule";

    public const string SaveRule = "Save";

    /// <summary>What a screen reader says for the rule's Save.</summary>
    public const string SaveRuleName = "Save the review rule";

    public const string CancelRule = "Cancel";

    /// <summary>The rule's rows (DQ-218; CommitMessages).</summary>
    public const string RuleSays = "A commit waits until each of these has passed exactly these changes.";

    public const string AddReviewer = "Add a reviewer";

    public const string ReviewerList = "Reviewers";

    public const string ChooseReviewer = "Choose an agent";

    public const string TheReviewer = "this reviewer";

    public const string ProjectMark = "· project";

    public const string OneReviewer = "A rule names one reviewer at least.";

    /// <summary>The list of reviewers when the project has no agent but the assistant, which reviews nothing.</summary>
    public const string NoReviewers = "No agents here yet.";

    /// <summary>What it means that a reviewer is the project's own agent (DQ-218; ADR 0063, point 11): as the text box said it, and as the frame (<see cref="SecurityWords"/>).</summary>
    internal static string ProjectsOwn(string agent, bool framesWords) => framesWords
        ? $"{Visible(agent)} is this project's own agent: whoever can change the project can change what it lets through."
        : $"This rule trusts this project's own agent, {Visible(agent)}.";

    /// <summary>The answers to what a repository suggests (DQ-201).</summary>
    public const string Accept = "Add it";

    public const string Refuse = "Don't add";

    /// <summary>The report's save row (DQ-219): its title and button, and the names they have for a screen reader.</summary>
    public const string Report = "Report";

    public const string SaveReport = "Save";

    public const string SaveReportName = "Save the report";

    public const string ReportFolderLabel = "Report folder in the project";

    /// <summary>
    /// Provisional (AC-7; proposal 0003, C): which steps ran on these changes, a rule's reviewer that never ran first. "Steps: infosec
    /// didn't run, developer ran, reviewer ran." Empty when no step ran.
    /// </summary>
    public static string StepsRan(IReadOnlyList<StepRan> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Count == 0 ? string.Empty : "Steps: " + string.Join(", ", steps.Select(step => Visible(step.Name) + " " + step.Status switch
        {
            StepRanStatus.NotRun => "didn't run",
            StepRanStatus.Failed => "failed",
            StepRanStatus.ChangedSince => "ran on an earlier version",
            _ => "ran",
        })) + ".";
    }

    /// <summary>A file row for a screen reader: "Added src/a.ts", from the row's mark.</summary>
    public static string FileRowName(string mark, string path) => mark switch
    {
        "A" => "Added " + path,
        "D" => "Deleted " + path,
        "R" => "Renamed " + path,
        _ => "Modified " + path,
    };

    /// <summary>WsDone's file mark for a change.</summary>
    public static string Mark(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "A",
        ChangeKind.Deleted => "D",
        ChangeKind.Renamed => "R",
        _ => "M",
    };

    /// <summary>"and 3 more files": what is committed beyond the rows drawn.</summary>
    public static string MoreFiles(int count) =>
        string.Create(CultureInfo.InvariantCulture, $"and {count:N0} more {(count == 1 ? "file" : "files")}");

    /// <summary>An agent's name, marked when it is the project's own: it can have the name of the user's (infosec of 0047 round B, L-2).</summary>
    private static string Owned(string agent, bool fromProject) => fromProject ? $"{agent} {ProjectMark}" : agent;

    /// <summary>Provisional (DQ-211): where one reviewer of the rule stands, in plain words.</summary>
    public static string Reviewer(ReviewerCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        string agent = Owned(check.Agent, check.FromProject);
        return check.Status switch
        {
            ReviewerStatus.Passed => $"{agent} passed these changes",
            ReviewerStatus.ChangedSinceReview => $"{agent} passed an earlier version, and the files changed since",
            ReviewerStatus.NotTrusted => $"{agent} reviewed them, but from this project, not trusted",
            ReviewerStatus.DidNotPass => $"{agent} didn't pass these changes",
            _ => $"{agent} hasn't reviewed these changes",
        };
    }

    /// <summary>Provisional (DQ-217): the committed line, and the commit row's words.</summary>
    public static string Committed(CommitMade made)
    {
        ArgumentNullException.ThrowIfNull(made);
        return $"Committed {made.ShortCommit} on {Visible(made.Branch)}." + (made.ChangedByHooks ? " " + ChangedByHooks : string.Empty);
    }

    /// <summary>"This branch": what was done, oldest first (DQ-205, DQ-210).</summary>
    public const string ThisBranch = "This branch";

    public const string ChecksTitle = "Checks";

    /// <summary>The commit made, in that list, its short id as a literal.</summary>
    public static IReadOnlyList<DialogRun> CommittedRuns(CommitMade made)
    {
        ArgumentNullException.ThrowIfNull(made);
        return
        [
            new DialogRun("Committed "), new DialogRun(made.ShortCommit, DialogRunStyle.Literal),
            new DialogRun($" on {Visible(made.Branch)}"), .. Marks(made.WithoutReview, made.WithoutHooks),
            .. made.ChangedByHooks ? [new DialogRun(". " + ChangedByHooks)] : Array.Empty<DialogRun>(),
        ];
    }

    /// <summary>Provisional (DQ-217).</summary>
    public const string WithoutReviewMark = "without review";

    /// <summary>The user pressed Commit without hooks or Push without hooks (ADR 0075, amendment 8; DQ-277).</summary>
    public const string WithoutHooksMark = "without hooks";

    /// <summary>Provisional (DQ-217).</summary>
    public const string ChangedByHooks = "A hook changed this commit.";

    /// <summary>Provisional (DQ-220): one line for each refusal, git's own reason after it where git gave one.</summary>
    public static string Refusal(CommitRefused refused) => CommitRefusals.Of(refused).Line;

    /// <summary>As <see cref="ShortRefusedPush"/>.</summary>
    internal static string ShortRefusal(CommitRefused refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            CommitRefusal.Unavailable => Unavailable(refused.Unavailable),
            CommitRefusal.TreeChanged => "The files changed since you looked. Check them, then commit again.",
            CommitRefusal.ReviewRequired => "The review rule isn't met for these changes, so nothing was committed.",
            CommitRefusal.EmptyMessage => "Write a message to commit.",
            CommitRefusal.MessageTooLong => "The message is longer than 64 KiB. Shorten it to commit.",
            CommitRefusal.NothingToCommit => "There's nothing to commit: the files are as the branch has them.",
            CommitRefusal.NoIdentity => "Git has no name or email for you. Set user.name and user.email, then commit again.",
            CommitRefusal.IndexLocked => "Another git is using this repository. Commit again when it has finished.",
            CommitRefusal.AlreadyStaged => "Something else is staged in this repository. Commit or unstage it first.",
            CommitRefusal.Conflict => "The repository has unresolved conflicts. Resolve them first.",
            CommitRefusal.NotOnBranch => "The folder isn't on the thread's branch, so Saffron won't commit there.",
            CommitRefusal.NoCommits => "The branch has no commit yet, so Saffron won't commit to it.",
            CommitRefusal.HooksNotChanged => "The repository's hooks are as they were when this thread started, so Saffron left none out. Nothing was committed. Commit again.",
            CommitRefusal.HooksNotAnswered => "Say whether your git hooks run, then commit again.",
            CommitRefusal.AnotherThreadWorking => "Another thread is working in this folder. Commit when it has finished.",
            CommitRefusal.SigningFailed => WithGit("Git couldn't sign the commit.", refused.GitReason),
            CommitRefusal.RepositoryUnsupported => "This repository's git settings are ones Saffron won't commit with.",
            CommitRefusal.GitUnavailable => "Saffron can't run git, so nothing was committed.",
            CommitRefusal.TimedOut => "Git took too long, so Saffron stopped it. Nothing was committed.",
            _ => refused.GitReason is { Length: > 0 } reason ? "Git didn't commit: " + reason : "Git didn't commit.",
        };
    }

    /// <summary>Provisional (DQ-210): why a thread has no commit to offer.</summary>
    public static string Unavailable(CommitUnavailable why) => why switch
    {
        CommitUnavailable.Scratchpad => "A Scratchpad thread has no repository to commit to.",
        CommitUnavailable.NotARepository => "This folder isn't a git repository Saffron can commit to.",
        CommitUnavailable.GitUnavailable => "Saffron can't run git here.",
        CommitUnavailable.ThreadWorking => "The thread is working; commit when it has finished.",
        CommitUnavailable.NothingRecorded => "Nothing of this thread's has been recorded yet.",
        CommitUnavailable.TooManyFiles => string.Create(CultureInfo.InvariantCulture, $"More than {CommitState.MostFiles:N0} files changed: too many to commit at once."),
        CommitUnavailable.Unreadable => "Saffron couldn't read the thread's changes.",
        _ => "This thread has nothing to commit.",
    };

    /// <summary>Provisional (DQ-219): what saving the report did.</summary>
    public static string ReportSave(ReportSaveResult result) => result switch
    {
        ReportSaved saved => $"Saved as {saved.Path}.",
        ReportNotSaved { Reason: ReportSaveRefusal.FolderRefused } => "Saffron won't save a report there. Choose a folder in the project, outside .git and .saffron's definitions.",
        ReportNotSaved { Reason: ReportSaveRefusal.NoProject } => "This thread has no project to save the report into.",
        _ => "Saffron couldn't find the report to save.",
    };

    internal static string WithGit(string sentence, string? reason) => reason is { Length: > 0 } ? $"{sentence} Git: {reason}" : sentence;

    /// <summary>
    /// "This repository suggests adding infosec to the review rule." (DQ-201), or why its suggestion can't be read. The engine refuses a suggestion with a hidden
    /// character; one that reached here would still be drawn as U+FFFD.
    /// </summary>
    public static IReadOnlyList<DialogRun> Suggestion(RuleSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        if (suggestion.Problem is { } problem)
        {
            return [new("The repository's review suggestion can't be read: " + Visible(problem))];
        }

        List<DialogRun> runs = [new("This repository suggests adding ")];
        for (int index = 0; index < suggestion.Adds.Count; index++)
        {
            if (index > 0)
            {
                runs.Add(new(index == suggestion.Adds.Count - 1 ? " and " : ", "));
            }

            runs.Add(new(Visible(suggestion.Adds[index].Agent), DialogRunStyle.Strong));
        }

        runs.Add(new(" to the review rule."));
        return runs;
    }

    /// <summary>What each reviewer it adds must return, read before it is accepted (AC-1): one on a line, with its agent when there are several.</summary>
    public static string SuggestedConditions(RuleSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return string.Join('\n', suggestion.Adds.Select(add => (suggestion.Adds.Count > 1 ? Visible(add.Agent) + ": " : string.Empty) + Visible(add.Condition)));
    }

    /// <summary>Each character that draws as nothing or moves its neighbours as U+FFFD; a pair of surrogates is kept.</summary>
    internal static string Visible(string text)
    {
        System.Text.StringBuilder drawn = new(text.Length);
        foreach (System.Text.Rune rune in text.EnumerateRunes())
        {
            bool hidden = System.Text.Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned;
            drawn.Append(hidden ? "\uFFFD" : rune.ToString());
        }

        return drawn.ToString();
    }

    /// <summary>The rule's reviewers in one line, under the section's title.</summary>
    public static string RuleSummary(ReviewRuleView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Reviewers.Count == 0 ? "No reviewer can be read." : string.Join(", ", view.Reviewers.Select(reviewer => Owned(reviewer.Agent, reviewer.FromProject))) + (view.IsDefault ? " (the default)" : string.Empty);
    }
}
