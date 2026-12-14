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
        ChangedFile[] files =
        [
            new(FileId(0), ChangeKind.Modified, SessionPath),
            new(FileId(1), ChangeKind.Modified, ProviderPath),
            new(FileId(4), ChangeKind.Modified, "src/providers/anthropic.ts"),
            new(FileId(5), ChangeKind.Added, "src/providers/registry.ts"),
            new(FileId(2), ChangeKind.Added, CancelTestPath),
        ];
        ReviewCheck review = new(Met: true, [new ReviewerCheck(ReviewRuleView.DefaultAgent, ReviewRuleView.DefaultCondition, ReviewerStatus.Passed, new ReviewRef("review-1", "review", time?.GetUtcNow() ?? DateTimeOffset.UnixEpoch))]);
        world.Commits.Set(new CommitState(MainThread, CommitUnavailable.None, WsDoneTree, files, MoreFiles: 0, review, LastCommit: null) { ProjectId = ProjectSaffron });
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
}
