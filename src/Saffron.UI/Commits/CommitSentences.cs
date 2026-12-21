using System.Globalization;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;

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

    /// <summary>Provisional (DQ-212): while the draft is being made.</summary>
    public const string Drafting = "Drafting a message from the diff…";

    /// <summary>Provisional (DQ-212): the draft could not be made; committing is not held up by it.</summary>
    public const string NotDrafted = "Saffron couldn't draft a message. Write one to commit.";

    /// <summary>Provisional (DQ-212): the user's own message.</summary>
    public const string OwnMessage = "Saffron commits this message as it is.";

    public const string Commit = "Commit";

    /// <summary>Provisional (DQ-213).</summary>
    public const string CommitWithoutReview = "Commit without review";

    /// <summary>WsDone's footer sentence.</summary>
    public const string GitRunsHere = "Saffron runs git here, not the agent";

    /// <summary>Provisional (DQ-211): the rule is met for the tree shown.</summary>
    public const string RuleMet = "The review rule is met for these changes.";

    /// <summary>Provisional (DQ-211): the waiting sentence.</summary>
    public const string RuleNotMet = "Commit waits for the review rule.";

    public const string WithoutReviewTitle = "Commit without review?";

    /// <summary>Provisional (DQ-213).</summary>
    public const string WithoutReviewBody =
        "The review rule isn't met for these changes. Saffron commits them anyway and records in the thread that you committed without review.";

    public const string Cancel = "Cancel";

    /// <summary>
    /// Provisional (DQ-214; DQ-247, feature 0035, AC-8): asked once per project, before the first commit or push whose hooks would
    /// run. One answer covers both (ADR 0075, point 6).
    /// </summary>
    public const string HooksQuestion = "Run my git hooks on Saffron's commits and pushes?";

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
            return NoDestination(push.Unavailable);
        }

        string[] where = [.. new[] { push.Host is string host ? Visible(host) : null, push.LocalFolder ? LocalFolder : null }.OfType<string>()];
        string bracket = where.Length == 0 ? string.Empty : $" ({string.Join(", ", where)})";
        return $"To {Visible(push.Remote ?? string.Empty)}{bracket}, as {Visible(push.DestinationBranch ?? string.Empty)}";
    }

    /// <summary>Provisional (DQ-244): why the branch has no push destination, in the switch's caption.</summary>
    public static string NoDestination(PushUnavailable why) => why switch
    {
        Contracts.Commits.PushUnavailable.NoRemote => "No remote to push to",
        Contracts.Commits.PushUnavailable.SeveralRemotes => "Several remotes and none set as this branch's upstream: set one with git branch --set-upstream-to",
        Contracts.Commits.PushUnavailable.UpstreamNameDiffers => "This branch tracks a branch of another name: push it by hand",
        Contracts.Commits.PushUnavailable.Detached => "Not on a branch",
        Contracts.Commits.PushUnavailable.NotOnBranch => "The folder isn't on the thread's branch",
        Contracts.Commits.PushUnavailable.NoCommits => "The branch has no commit to push yet",
        Contracts.Commits.PushUnavailable.InvalidName => "The remote's or the branch's name is one Saffron won't hand to git",
        Contracts.Commits.PushUnavailable.GitUnavailable => "Saffron can't run git here",
        Contracts.Commits.PushUnavailable.RepositoryUnsupported => "This repository's git settings are ones Saffron won't push with",
        Contracts.Commits.PushUnavailable.TimedOut => "Git took too long to say where this branch would go",
        Contracts.Commits.PushUnavailable.Failed => "Saffron couldn't read where this branch would go",
        Contracts.Commits.PushUnavailable.NoCommitPlace => "This thread has no branch to push",
        _ => string.Empty,
    };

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
        return PushedTo(made.Remote, made.DestinationBranch);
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
    public static string RefusedPush(PushRefused refused)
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
            Contracts.Commits.PushRefusal.HooksChanged => "The repository's hooks changed since this thread started, so Saffron won't run them. Nothing was pushed.",
            Contracts.Commits.PushRefusal.GitUnavailable => "Saffron can't run git, so nothing was pushed.",
            Contracts.Commits.PushRefusal.RepositoryUnsupported => "This repository's git settings are ones Saffron won't push with.",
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

    /// <summary>Provisional (DQ-210): the panel when everything is committed.</summary>
    public const string NothingToCommit = "Nothing left to commit.";

    /// <summary>Provisional (DQ-218): the rule section.</summary>
    public const string Rule = "Review rule";

    public const string ChangeRule = "Change";

    /// <summary>What a screen reader says for the rule section's Change.</summary>
    public const string ChangeRuleName = "Change the review rule";

    public const string SaveRule = "Save rule";

    public const string CancelRule = "Cancel";

    /// <summary>Provisional (DQ-218): how the rule is written in its box.</summary>
    public const string RuleHint = "One reviewer a line: agent: condition. Start a line with \"project \" to trust this project's own agent.";

    public const string Accept = "Accept";

    public const string Refuse = "Refuse";

    /// <summary>Provisional (DQ-219): the report's save row.</summary>
    public const string SaveReport = "Save the report";

    public const string ReportFolderLabel = "Report folder in the project";

    /// <summary>The prefix that marks a project's own agent in the rule's box (DQ-218).</summary>
    public const string ProjectPrefix = "project ";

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

    /// <summary>Provisional (DQ-211): where one reviewer of the rule stands, in plain words.</summary>
    public static string Reviewer(ReviewerCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.Status switch
        {
            ReviewerStatus.Passed => $"{check.Agent} passed these changes",
            ReviewerStatus.ChangedSinceReview => $"{check.Agent} passed an earlier version; the files changed since",
            ReviewerStatus.NotTrusted => $"{check.Agent} reviewed them, but from this project, not trusted",
            ReviewerStatus.DidNotPass => $"{check.Agent} didn't pass these changes",
            _ => $"{check.Agent} hasn't reviewed these changes",
        };
    }

    /// <summary>Provisional (DQ-217): the committed line, and the commit row's words.</summary>
    public static string Committed(CommitMade made)
    {
        ArgumentNullException.ThrowIfNull(made);
        return $"Committed {made.ShortCommit} on {Visible(made.Branch)}." + (made.ChangedByHooks ? " " + ChangedByHooks : string.Empty);
    }

    /// <summary>Provisional (DQ-217).</summary>
    public const string WithoutReviewMark = "without review";

    /// <summary>Provisional (DQ-217).</summary>
    public const string ChangedByHooks = "A hook changed this commit.";

    /// <summary>Provisional (DQ-220): one line for each refusal, git's own reason after it where git gave one.</summary>
    public static string Refusal(CommitRefused refused)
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
            CommitRefusal.HooksChanged => "The repository's hooks changed since this thread started, so Saffron won't run them. Nothing was committed.",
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

    private static string WithGit(string sentence, string? reason) => reason is { Length: > 0 } ? $"{sentence} Git: {reason}" : sentence;

    /// <summary>
    /// The rule's box as text (DQ-218): one reviewer a line, <c>agent: condition</c>, a project's own agent marked with
    /// <see cref="ProjectPrefix"/>.
    /// </summary>
    public static string RuleText(IReadOnlyList<ReviewRequirement> reviewers)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        return string.Join('\n', reviewers.Select(reviewer => (reviewer.FromProject ? ProjectPrefix : string.Empty) + reviewer.Agent + ": " + reviewer.Condition));
    }

    /// <summary>The box read back: null when a line has no <c>:</c>; the engine checks the names and conditions.</summary>
    public static IReadOnlyList<ReviewRequirement>? ParseRule(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<ReviewRequirement> reviewers = [];
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            bool fromProject = line.StartsWith(ProjectPrefix, StringComparison.Ordinal);
            string rest = fromProject ? line[ProjectPrefix.Length..] : line;
            int colon = rest.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                return null;
            }

            reviewers.Add(new ReviewRequirement(rest[..colon].Trim(), rest[(colon + 1)..].Trim(), fromProject));
        }

        return reviewers;
    }

    /// <summary>
    /// Provisional (DQ-218): "The repository suggests adding infosec: verdict == "approved"." Each reviewer with its condition, so
    /// what accepting binds is read before it is accepted (AC-1). The engine refuses a suggestion with a hidden character; one that
    /// reached here would still be drawn as U+FFFD.
    /// </summary>
    public static string Suggestion(RuleSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return suggestion.Problem is { } problem
            ? "The repository's review suggestion can't be read: " + Visible(problem)
            : "The repository suggests adding " + string.Join("; ", suggestion.Adds.Select(add => Visible(add.Agent) + ": " + Visible(add.Condition))) + ".";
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
        return view.Reviewers.Count == 0 ? "No reviewer can be read." : string.Join(", ", view.Reviewers.Select(reviewer => reviewer.Agent)) + (view.IsDefault ? " (the default)" : string.Empty);
    }
}
