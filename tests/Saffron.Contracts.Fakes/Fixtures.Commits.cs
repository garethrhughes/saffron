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
    /// and a commit the app makes as the fixture opens refused with git's longest reason, 300 characters, under the warnings.
    /// </summary>
    public const string WsDoneWarningsStopFull = "changes-ws-done-warnings-stop-full";

    /// <summary>Git's reason for <see cref="WsDoneWarningsStopFull"/>'s refused commit: 300 characters, the most the engine keeps.</summary>
    public static readonly string LongestGitReason =
        string.Concat(Enumerable.Repeat("error: the pre-commit hook refused this change because a check failed in the build; ", 4))[..300];

    /// <summary>
    /// A commit's row with its longest content (reviewer of stream B, Major 3): a 72-character first line, a long branch, without review
    /// and changed by a hook, and the steps that ran. The panel is closed.
    /// </summary>
    public const string CommitRowLong = "commit-row-long";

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
    /// WsDone's push (feature 0035, AC-5 and AC-9; lines 132 and 138): the switch on, "To origin, as feat/provider-interface", so the
    /// footer reads Commit and push.
    /// </summary>
    private static CommitState DoneState(IReadOnlyList<ChangedFile> files, ReviewCheck review) =>
        new(MainThread, CommitUnavailable.None, WsDoneTree, files, MoreFiles: 0, review, LastCommit: null)
        {
            ProjectId = ProjectSaffron,
            Push = new PushFacts(PushUnavailable.None, "origin", WorktreeBranch, WorktreeBranch, WsDoneHead, SomethingToPush: true, UpstreamSet: false),
            PushOn = true,
        };

    private static FakeWorld DoneWithWarnings(TimeProvider? time)
    {
        FakeWorld world = Done(time);
        world.Commits.Set(WarningsState(time));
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
        world.Commits.Set(PushWarningsState(time) with { Files = files, Review = WsDoneReview(time), PublishStep = "publish" });
        world.Commits.NextRefusal = new CommitRefused(CommitRefusal.Failed, LongestGitReason);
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
