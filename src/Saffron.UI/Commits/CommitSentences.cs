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

    /// <summary>Provisional (DQ-214): asked once per project, before the first commit whose hooks would run.</summary>
    public const string HooksQuestion = "Run my git hooks on Saffron's commits?";

    /// <summary>Provisional (DQ-214).</summary>
    public const string HooksQuestionBody =
        "This repository has git hooks. If they run, they run as you, outside Saffron's sandbox, on the changes being committed. Saffron asks once for this project.";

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

    /// <summary>WsDone's three switches, drawn off: publishing is slice 5b's (DQ-216).</summary>
    public const string Push = "Push the branch";

    public const string OpenPullRequest = "Open a pull request";

    public const string RemoveWorktree = "Remove the worktree once merged";

    /// <summary>Provisional (DQ-216): why the switches are off.</summary>
    public const string ComesLater = "Comes in a later update";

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
