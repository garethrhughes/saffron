using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The fixtures slice 2c's UI stream builds against (feature 0004, section 8.3): the WsNew frame's project form, a
/// folder that is not a repository, the Main frame's worktree chip, a missing project and the worktree delete prompt.
/// </summary>
public sealed class ProjectFixturesTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void The_new_names_are_listed_and_each_makes_a_world()
    {
        foreach (string name in (string[])[Fixtures.NewThreadProject, Fixtures.NewThreadNotARepo, Fixtures.ThreadInWorktree, Fixtures.ProjectMissing, Fixtures.DeleteWorktreeThread])
        {
            Fixtures.Names.ShouldContain(name);
            Fixtures.Create(name).ShouldNotBeNull(name);
        }
    }

    [Fact]
    public void The_project_form_offers_a_new_worktree_from_main_as_the_frame_draws_it()
    {
        FakeWorld world = Fixtures.Create(Fixtures.NewThreadProject)!;
        ProjectSource source = world.Workspace.Snapshot.Selection.ShouldBeOfType<NewThreadSelected>().Source.ShouldBeOfType<ProjectSource>();

        WorkspaceOptions options = world.Workspace.NewThreadOf(source).Workspace.ShouldNotBeNull();

        options.Kinds.ShouldBe([WorkspaceKind.Worktree, WorkspaceKind.Checkout]);
        (options.Default, options.DefaultBase, options.Unavailable).ShouldBe((WorkspaceKind.Worktree, "main", (WorktreeUnavailable?)null));
        options.Bases[0].ShouldBe(new BaseBranch("main", IsRemote: false));
    }

    [Fact]
    public void A_folder_that_is_not_a_repository_offers_my_checkout_only_and_says_why()
    {
        FakeWorld world = Fixtures.Create(Fixtures.NewThreadNotARepo)!;
        ProjectSource source = world.Workspace.Snapshot.Selection.ShouldBeOfType<NewThreadSelected>().Source.ShouldBeOfType<ProjectSource>();

        WorkspaceOptions options = world.Workspace.NewThreadOf(source).Workspace.ShouldNotBeNull();

        options.Kinds.ShouldBe([WorkspaceKind.Checkout]);
        (options.Default, options.Unavailable).ShouldBe((WorkspaceKind.Checkout, WorktreeUnavailable.NotARepository));
        options.Bases.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_worktree_thread_header_has_the_frames_path_and_branch_and_names_its_base()
    {
        ThreadHeader header = (await FirstSnapshotAsync(Fixtures.Create(Fixtures.ThreadInWorktree)!.Threads, Fixtures.MainThread)).Header;

        header.Location.ShouldBe(new ThreadLocation(ThreadLocationKind.Project, "saffron", WorkspaceKind.Worktree, "feat/provider-interface", "main", "~/Documents/saffron"));
    }

    [Fact]
    public void A_missing_project_is_drawn_missing_and_blocks_its_new_thread()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ProjectMissing)!;
        ProjectRow missing = world.Workspace.Snapshot.Projects.Single(project => project.Availability == ProjectAvailability.Missing);

        world.Workspace.NewThreadOf(new ProjectSource(missing.Id)).Composer.Block.ShouldBe(SendBlock.ProjectMissing);
    }

    [Fact]
    public async Task The_worktree_delete_prompt_names_the_branch_with_both_warnings()
    {
        FakeWorld world = Fixtures.Create(Fixtures.DeleteWorktreeThread)!;

        DeletionPrompt prompt = await world.Threads.DescribeDeletionAsync(Fixtures.MainThread, Cancel);

        prompt.ShouldBe(new DeletionPrompt(HasWorktree: true, "feat/provider-interface", HasUncommittedChanges: true, CommitsAhead: 3, RepositoryReachable: true, "main"));
    }

    private static async Task<ThreadSnapshot> FirstSnapshotAsync(FakeThreadService threads, ThreadId thread)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        await foreach (ThreadDeltaBatch batch in threads.ObserveAsync(thread, 100, stop.Token))
        {
            return batch.Deltas.OfType<ThreadReset>().Single().Snapshot;
        }

        throw new InvalidOperationException("No reset.");
    }
}
