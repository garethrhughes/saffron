using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>The Commit panel's fixtures (feature 0020; frame WsDone).</summary>
public static partial class Fixtures
{
    /// <summary>
    /// WsDone: a worktree thread that is Done with five files to commit, its reviewer passed this very tree, the message drafted
    /// from the diff, the panel open on the commit. The app opens the Changes view, which shows the Commit panel.
    /// </summary>
    public const string WsDone = "changes-ws-done";

    /// <summary>WsDone opened from a notification: its draft waits until the user acts, and the panel says so (feature 0047, DQ-268).</summary>
    public const string HeldDraft = "held-draft";

    /// <summary>WsDone's message (lines 128 to 130).</summary>
    public const string WsDoneMessage =
        "Put model calls behind a Provider interface\n\nCore asks the provider for its models and streams through it.\nAdds a contract suite every provider must pass, including cancel.";

    /// <summary>
    /// WsDone with its warnings (reviewer of stream B, Major 4): the rule not met, the user's hooks to run outside the sandbox, the
    /// changes touching a hooks or attributes file, and a change to the project's .saffron/commands.yml (feature 0034, DQ-240).
    /// Every warning sits over the footer, never scrolled away.
    /// </summary>
    public const string WsDoneWarnings = "changes-ws-done-warnings";

    /// <summary>WsDone's warnings with the user's pre-push hook to run, push on (feature 0035; review of stream C, minor 9).</summary>
    public const string WsDoneWarningsPush = "changes-ws-done-warnings-push";

    /// <summary>The same at a workflow's publish stop, with Stop and Finish without publishing (DQ-248).</summary>
    public const string WsDoneWarningsStop = "changes-ws-done-warnings-stop";

    /// <summary>
    /// The publish stop at its fullest (final review of stream C): nine files, so the list shows eight and "and 1 more", the rule met,
    /// every warning, GitHub Actions' too, and a commit the app makes as the fixture opens refused with git's longest reason, 300 characters, under them.
    /// </summary>
    public const string WsDoneWarningsStopFull = "changes-ws-done-warnings-stop-full";

    /// <summary>The same stop refused because the hooks changed, which has Commit without hooks: driven at the smallest window, where its strips scroll (feature 0047, round B).</summary>
    public const string WsDoneWarningsStopHooks = "changes-ws-done-warnings-stop-hooks";

    /// <summary>Git's reason for <see cref="WsDoneWarningsStopFull"/>'s refused commit: 300 characters, the most the engine keeps.</summary>
    public static readonly string LongestGitReason =
        string.Concat(Enumerable.Repeat("error: the pre-commit hook refused this change because a check failed in the build; ", 4))[..300];

    /// <summary>
    /// A commit's row with its longest content (reviewer of stream B, Major 3): a 72-character first line, a long branch, without review
    /// and changed by a hook, and the steps that ran. The panel is closed.
    /// </summary>
    public const string CommitRowLong = "commit-row-long";

    /// <summary>
    /// Feature 0036 (WsDone lines 133 and 138): the PR switch on, so the panel draws the title and body editor, Open as a draft, and
    /// Remove the worktree once merged, and the footer reads Commit, push and open PR; the changes hold a GitHub Actions file (AC-17).
    /// </summary>
    public const string WsDonePullRequest = "changes-ws-done-pull-request";

    /// <summary>
    /// Feature 0036: everything committed and pushed, and the thread's pull request #12 open: its link, the checks running (1 of 4
    /// done), the merge watch on, and a pasted token saved.
    /// </summary>
    public const string WsDonePullRequestOpen = "changes-ws-done-pull-request-open";

    /// <summary>
    /// Feature 0036 (AC-3; DQ-253): everything pushed and the Open offer, with no token saved: the app presses Open a pull request as
    /// the fixture opens, and the token dialog asks for one.
    /// </summary>
    public const string WsDonePullRequestToken = "changes-ws-done-pull-request-token";

    /// <summary>
    /// Feature 0036 at its fullest: nine files, every warning (the hooks, pre-push, attributes, commands.yml and GitHub Actions lines),
    /// and the thread's pull request #12 open as a draft with five checks failed, their names cut, and the merge watch ended keeping the
    /// worktree. Every line stays over the footer.
    /// </summary>
    public const string WsDonePullRequestFull = "changes-ws-done-pull-request-full";

    /// <summary>
    /// Feature 0047, round B (DQ-201, DQ-218; CommitMessages, "The review rule"): the rule's rows open, which the app does as the fixture opens, one of its reviewers
    /// the project's own agent, and under them a reviewer that the repository suggests.
    /// </summary>
    public const string WsDoneRule = "changes-ws-done-rule";

    /// <summary>
    /// ADR 0075, amendment 8 (issue #72; CommitMessages, "The hooks changed"): a commit the app makes as the fixture opens is refused because the project's hooks
    /// changed since the thread started, so the refusal offers Commit without hooks. The next press is let through.
    /// </summary>
    public const string WsDoneHooks = "changes-ws-done-hooks";

    /// <summary>The same where git's settings have a hook too: no button goes without hooks, and the refusal says so (DQ-440).</summary>
    public const string WsDoneNoWayOut = "changes-ws-done-no-way-out";

    /// <summary>Everything committed and nothing pushed, the PR switch on, and drafts held until the user acts: "Not drafted yet." with "Draft it" beside it (DQ-533).</summary>
    public const string HeldPullRequest = "held-pull-request";

    /// <summary>Feature 0057, AC-2: everything committed, three of the five commits to push not made by Saffron: the line over Push.</summary>
    public const string WsDoneOutside = "changes-ws-done-outside";

    /// <summary>The same with the list of those commits, which the app opens as the fixture opens.</summary>
    public const string WsDoneOutsideList = "changes-ws-done-outside-list";

    /// <summary>The pull request the open fixtures show.</summary>
    public const int WsDonePullRequestNumber = 12;

    /// <summary>The tree the WsDone state offers.</summary>
    public const string WsDoneTree = "ws-done-tree";

    private static FakeWorld Done(TimeProvider? time)
    {
        FakeWorld world = WithChanges(time);
        world.Threads.AddThread(
            MainHeader(ThreadState.Done) with { Location = new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron, WorkspaceKind.Worktree, WorktreeBranch, MainBase, SaffronPath) },
            MainItems,
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Done, ThreadStateReason.None), ProjectSaffron, 0));
        ChangedFile[] files = DoneFiles;
        world.Commits.Set(DoneState(files, WsDoneReview(time)));
        world.CommitDrafts.Draft = WsDoneMessage;

        // WsDone's strip: every step done.
        world.Stages.Publish(MainThread, StripView with
        {
            Pills = [.. StripView.Pills.Select(pill => pill with { Mark = StageMark.Done, IsCurrent = false })],
            CurrentKey = null,
            Finished = true,
        });
        return world;
    }

    /// <summary>WsDone's review: its reviewer passed this very tree, so the rule is met.</summary>
    private static ReviewCheck WsDoneReview(TimeProvider? time) =>
        new(Met: true, [new ReviewerCheck(ReviewRuleView.DefaultAgent, ReviewRuleView.DefaultCondition, ReviewerStatus.Passed, new ReviewRef("review-1", "review", time?.GetUtcNow() ?? DateTimeOffset.UnixEpoch))]);

    private static ChangedFile[] DoneFiles =>
    [
        new(FileId(0), ChangeKind.Modified, SessionPath),
        new(FileId(1), ChangeKind.Modified, ProviderPath),
        new(FileId(4), ChangeKind.Modified, "src/providers/anthropic.ts"),
        new(FileId(5), ChangeKind.Added, "src/providers/registry.ts"),
        new(FileId(2), ChangeKind.Added, CancelTestPath),
    ];

    /// <summary>The commit WsDone's branch is at, for its push (feature 0035).</summary>
    public const string WsDoneHead = "0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c";

    /// <summary>
    /// WsDone's push (feature 0035, AC-5 and AC-9; lines 132 and 138): the switch on, "To origin (github.com), as feat/provider-interface", so the
    /// footer reads Commit and push.
    /// </summary>
    private static CommitState DoneState(IReadOnlyList<ChangedFile> files, ReviewCheck review) =>
        new(MainThread, CommitUnavailable.None, WsDoneTree, files, MoreFiles: 0, review, LastCommit: null)
        {
            ProjectId = ProjectSaffron,
            Push = new PushFacts(PushUnavailable.None, "origin", WorktreeBranch, WorktreeBranch, WsDoneHead, SomethingToPush: true, UpstreamSet: false) { Host = GitHubHost },
            PushOn = true,

            // Feature 0036 (WsDone lines 133 and 134): the push destination is a repository on GitHub, the PR switch as the project
            // left it (off), and Remove the worktree once merged offered, as for any worktree thread.
            PullRequest = new PullRequestFacts(PullRequestUnavailable.None) { Host = GitHubHost, Repository = GitHubRepository, RemoveWhenMergedOffered = true },
        };

    private const string GitHubHost = "github.com";

    /// <summary>The repository the PR switch's caption names (infosec over feature 0036, H-1).</summary>
    private const string GitHubRepository = "saffron-app/saffron";

    private static readonly CommitMade WsDoneCommit =
        new(WsDoneHead, WsDoneHead[..7], WorktreeBranch, "Put model calls behind a Provider interface", WithoutReview: false, [], DateTimeOffset.UnixEpoch);

    /// <summary>Feature 0036: the PR switch on, and the changes touching a GitHub Actions file.</summary>
    private static FakeWorld DoneWithPullRequest(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        CommitState state = DoneState(DoneFiles, WsDoneReview(time));
        world.Commits.Set(state with { PullRequest = state.PullRequest with { On = true, TouchesActions = true } });
        return world;
    }

    /// <summary>Everything committed and pushed: no files, the branch at its upstream, the last commit this thread's.</summary>
    private static CommitState PushedState(TimeProvider? time)
    {
        CommitState state = DoneState([], WsDoneReview(time));
        return state with
        {
            LastCommit = WsDoneCommit,
            Push = state.Push with { SomethingToPush = false, UpstreamSet = true },
        };
    }

    /// <summary>Feature 0036: pull request #12 open, its checks running, the merge watch on, a token saved.</summary>
    private static FakeWorld DoneWithOpenPullRequest(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        CommitState state = PushedState(time);
        PullRequestView opened = new(WsDonePullRequestNumber, GitHubHost, Draft: false, AlreadyOpen: false,
            new ChecksLine(ChecksStatus.Running, Total: 4, Passed: 1, Failed: 0, Running: 3, []), new MergeWatchLine(MergeWatchStatus.Watching))
        {
            RemoveWhenMerged = true,
        };
        world.Commits.Set(state with { PullRequest = state.PullRequest with { On = true, Opened = opened, RemoveWhenMerged = true } });
        world.PullRequests.TokenState = HostTokenState.Saved;
        return world;
    }

    /// <summary>Feature 0036: the Open offer with no token saved; the app's Open a pull request is refused for want of one.</summary>
    private static FakeWorld DoneAskingForToken(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        world.Commits.Set(PushedState(time));
        world.PullRequests.NextOpen = new PullRequestRefused(PullRequestRefusal.NoToken);
        return world;
    }

    /// <summary>Feature 0036 at its fullest: nine files, every warning, and an open draft pull request whose checks failed.</summary>
    private static FakeWorld DoneWithEverythingAndPullRequest(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        ChangedFile[] files = [.. DoneFiles, .. Enumerable.Range(0, 4).Select(n => new ChangedFile(FileId(10 + n), ChangeKind.Added, $"src/providers/contract/case-{n + 1}.test.ts"))];
        string[] failed = [.. Enumerable.Range(1, 5).Select(n => $"contract / provider-{n} / cancel-and-resume-under-load-with-a-long-matrix-name-{n}")];
        PullRequestView opened = new(WsDonePullRequestNumber, GitHubHost, Draft: true, AlreadyOpen: false,
            new ChecksLine(ChecksStatus.Failed, Total: 9, Passed: 4, Failed: 5, Running: 0, failed), new MergeWatchLine(MergeWatchStatus.KeptWatchExpired));
        CommitState state = PushWarningsState(time);
        world.Commits.Set(state with
        {
            Files = files,
            Review = WsDoneReview(time),
            PullRequest = state.PullRequest with { On = true, TouchesActions = true, Opened = opened },
        });
        world.PullRequests.TokenState = HostTokenState.Saved;
        return world;
    }

    private static FakeWorld DoneWithWarnings(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        world.Commits.Set(WarningsState(time));
        return world;
    }

    private static FakeWorld DoneWithOutsideCommits(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        CommitState state = PushedState(time);
        world.Commits.Set(state with
        {
            NoCopy = ["config/.env", "assets/recording.wav"],
            Push = state.Push with
            {
                SomethingToPush = true,
                Outside = new OutsideCommits(3, 5,
                [
                    new OutsideCommit("7c1d9e2", "Take the key out again", [new(ChangeKind.Modified, SessionPath)], MoreFiles: 0),
                    new OutsideCommit(
                        "b48f013", "Try the provider against the real service", [new(ChangeKind.Added, "scripts/try-provider.env", InTheEnd.Gone), new(ChangeKind.Modified, SessionPath, InTheEnd.Changed), new(ChangeKind.Added, CancelTestPath)],
                        MoreFiles: 0) { NotInTheEnd = 2 },
                    new OutsideCommit("e90a6b5", "Merge branch 'main' into feat/provider-interface", [.. Enumerable.Range(1, OutsideCommits.MostFiles).Select(n => new OutsideCommitFile(ChangeKind.Modified, $"src/core/part-{n}.ts"))], MoreFiles: 14),
                ])
                {
                    NotLookedAt = ["config/local.json"],
                    Earlier = 2,
                },
            },
        });
        return world;
    }

    private static FakeWorld DoneWithHeldPullRequest(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        CommitState state = PushedState(time);
        world.Commits.Set(state with { Push = state.Push with { SomethingToPush = true, UpstreamSet = false }, PullRequest = state.PullRequest with { On = true } });
        return world;
    }

    private static FakeWorld DoneWithHooksChanged(TimeProvider? time, bool offers = true)
    {
        FakeWorld world = Done(time);
        world.Commits.Set(DoneState(DoneFiles, WsDoneReview(time)) with { HooksWillRun = true, Hooks = HooksAnswer.Run });
        world.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = offers };
        return world;
    }

    private static FakeWorld DoneWithRuleOpen(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        world.Commits.Set(DoneState(DoneFiles, new ReviewCheck(Met: false,
        [
            new ReviewerCheck(ReviewRuleView.DefaultAgent, "verdict == \"pass\"", ReviewerStatus.NotReviewed, null),
            new ReviewerCheck("triage", "findings == 0", ReviewerStatus.NotReviewed, null),
        ])));
        world.ReviewRules.Set(ProjectSaffron, [new(ReviewRuleView.DefaultAgent, "verdict == \"pass\""), new("triage", "findings == 0", FromProject: true)]);
        world.ReviewRules.Suggest(ProjectSaffron, new RuleSuggestion("suggestion", [new("infosec", "approved == true")], Problem: null));
        world.Threads.Agents =
        [
            new AgentChoice("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
            new AgentChoice("triage", "Sorts what the checks found", AgentOrigin.Project, null),
            new AgentChoice("infosec", "Audits a change", AgentOrigin.EveryProject, null),
            new AgentChoice("reviewer", "Reviews a change", AgentOrigin.Saffron, null),
        ];
        return world;
    }

    private static CommitState WarningsState(TimeProvider? time) =>
        DoneState(DoneFiles, ReviewCheck.NotChecked) with
        {
            Review = new ReviewCheck(Met: false,
            [
                new ReviewerCheck(ReviewRuleView.DefaultAgent, ReviewRuleView.DefaultCondition, ReviewerStatus.Passed, new ReviewRef("review-1", "review", time?.GetUtcNow() ?? DateTimeOffset.UnixEpoch)),
                new ReviewerCheck("infosec", "verdict == \"approved\"", ReviewerStatus.NotReviewed, null),
            ]),
            HooksWillRun = true,
            Hooks = HooksAnswer.Run,
            TouchesHooksOrAttributes = true,
            TouchesProjectCommands = true,
            Steps = [new StepRan("infosec", StepRanStatus.NotRun), new StepRan("developer", StepRanStatus.Ran), new StepRan("reviewer", StepRanStatus.Ran)],
        };

    private static CommitState PushWarningsState(TimeProvider? time)
    {
        CommitState state = WarningsState(time);
        return state with { Push = state.Push with { PrePushHookWillRun = true } };
    }

    /// <summary>WsDone's warnings with the push's own (review of stream C, minor 9): the user's pre-push hook to run, push on.</summary>
    private static FakeWorld DoneWithPushWarnings(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        world.Commits.Set(PushWarningsState(time));
        return world;
    }

    /// <summary>
    /// The push's warnings at a workflow's publish stop (review of stream C, minor 9; DQ-248): the thread Needs you, held at publish,
    /// with Stop and Finish without publishing over the footer.
    /// </summary>
    private static FakeWorld DoneWithEverythingAtPublish(TimeProvider? time)
    {
        FakeWorld world = DoneWithWarningsAtPublish(time);
        ChangedFile[] files = [.. DoneFiles, .. Enumerable.Range(0, 4).Select(n => new ChangedFile(FileId(10 + n), ChangeKind.Added, $"src/providers/contract/case-{n + 1}.test.ts"))];
        CommitState state = PushWarningsState(time);
        world.Commits.Set(state with { Files = files, Review = WsDoneReview(time), PublishStep = "publish", PullRequest = state.PullRequest with { TouchesActions = true } });
        world.Commits.NextRefusal = new CommitRefused(CommitRefusal.Failed, LongestGitReason);
        return world;
    }

    private static FakeWorld DoneWithHooksChangedAtPublish(TimeProvider? time)
    {
        FakeWorld world = DoneWithEverythingAtPublish(time);
        world.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true };
        return world;
    }

    private static FakeWorld DoneWithWarningsAtPublish(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        ThreadHeader done = world.Threads.HeaderOf(MainThread)!;
        world.Threads.Publish(MainThread, new HeaderChanged(done with { State = ThreadState.NeedsYou, Reason = ThreadStateReason.HeldPublish, PublishStep = "publish" }));
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.NeedsYou, ThreadStateReason.HeldPublish), ProjectSaffron, 0));
        world.Commits.Set(PushWarningsState(time) with { PublishStep = "publish" });
        return world;
    }

    private static FakeWorld DoneWithLongCommitRow(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        DateTimeOffset at = time?.GetUtcNow() ?? DateTimeOffset.UnixEpoch;
        world.Threads.Publish(MainThread, new ItemsAppended(
        [
            new CommitItem(
                world.Threads.NextSeq(MainThread), "a1b2c3d", "Put model calls behind a Provider interface and add the cancel contract suite",
                "feat/provider-interface-with-a-rather-long-branch-name", WithoutReview: true, ChangedByHooks: true, at)
            {
                Steps = [new StepRan("infosec", StepRanStatus.NotRun), new StepRan("developer", StepRanStatus.Ran), new StepRan("reviewer", StepRanStatus.ChangedSince)],
            },
        ]));
        return world;
    }
}
