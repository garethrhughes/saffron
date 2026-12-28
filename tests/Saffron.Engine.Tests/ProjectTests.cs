using System.Security.Cryptography;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0004, sections 2.2 to 2.5 and 4.3 (AC-1, AC-7): opening, listing, refusing and removing projects.</summary>
public sealed class ProjectTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IWorkspaceService Workspace => _fixture.Engine.Workspace;

    [Fact]
    public async Task Opening_a_folder_lists_the_project_and_it_survives_a_restart()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");

        string id = (await Workspace.AddProjectAsync(folder, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;

        WorkspaceSnapshot snapshot = await SnapshotAsync();
        ProjectRow row = snapshot.Projects.ShouldHaveSingleItem();
        (row.Id, row.Name, row.Availability, row.DisplayPath, row.CanRemove).ShouldBe((id, "saffron", ProjectAvailability.Available, folder, true));
        row.Threads.ShouldBeEmpty();
        snapshot.Selection.ShouldBe(new NewThreadSelected(new ProjectSource(id)));
        await _fixture.RestartAsync();
        (await SnapshotAsync()).Projects.Select(project => (project.Id, project.Name)).ShouldBe([(id, "saffron")]);

        // Feature 0037, AC-10: what was open is not kept, and there are no threads to list.
        (await SnapshotAsync()).Selection.ShouldBe(new NewThreadSelected(new ScratchpadSource()));
    }

    [Fact]
    public async Task Projects_are_listed_in_the_order_they_were_opened()
    {
        await _fixture.StartAsync();
        string first = ((ProjectAdded)await Workspace.AddProjectAsync(Folder("b"), Token)).ProjectId;
        string second = ((ProjectAdded)await Workspace.AddProjectAsync(Folder("a"), Token)).ProjectId;

        (await SnapshotAsync()).Projects.Select(project => project.Id).ShouldBe([first, second]);
    }

    [Fact]
    public async Task Opening_the_same_folder_twice_selects_the_existing_project()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        string link = Path.Combine(_fixture.Root, "link-to-saffron");
        Directory.CreateSymbolicLink(link, folder);
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;
        await Workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), Token);

        (await Workspace.AddProjectAsync(folder + "/", Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.AlreadyOpen, id));
        (await Workspace.AddProjectAsync(link, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.AlreadyOpen, id));

        (await SnapshotAsync()).Projects.Count.ShouldBe(1);
        (await SnapshotAsync()).Selection.ShouldBe(new NewThreadSelected(new ProjectSource(id)));
    }

    [Fact]
    public async Task A_folder_that_is_missing_a_file_or_a_relative_path_is_not_a_folder()
    {
        await _fixture.StartAsync();
        string file = Path.Combine(_fixture.Root, "file.txt");
        await File.WriteAllTextAsync(file, "x", Token);

        (await Workspace.AddProjectAsync(Path.Combine(_fixture.Root, "missing"), Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.NotAFolder, null));
        (await Workspace.AddProjectAsync(file, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.NotAFolder, null));
        (await Workspace.AddProjectAsync("relative/folder", Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.NotAFolder, null));
        (await SnapshotAsync()).Projects.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_folder_owned_by_someone_else_is_not_yours()
    {
        await _fixture.StartAsync();
        string folder = Folder("theirs");
        _fixture.Files.OwnedBySomeoneElse(folder);

        (await Workspace.AddProjectAsync(folder, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.NotYours, null));
    }

    [Fact]
    public async Task The_root_the_home_folder_and_the_runtimes_login_folder_are_too_broad()
    {
        _fixture.HomeDirectory = Folder("home");
        await _fixture.StartAsync();
        Directory.CreateDirectory(Path.Combine(_fixture.RuntimeFolder, "projects"));

        (await Workspace.AddProjectAsync("/", Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.TooBroad, null));
        (await Workspace.AddProjectAsync(_fixture.HomeDirectory, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.TooBroad, null));
        (await Workspace.AddProjectAsync(_fixture.RuntimeFolder, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.TooBroad, null));
        (await Workspace.AddProjectAsync(Path.Combine(_fixture.RuntimeFolder, "projects"), Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.TooBroad, null));
        (await Workspace.AddProjectAsync(Folder("home/code"), Token)).ShouldBeOfType<ProjectAdded>();
    }

    [Fact]
    public async Task Saffrons_data_folder_inside_it_or_around_it_is_refused()
    {
        await _fixture.StartAsync();

        (await Workspace.AddProjectAsync(_fixture.Paths.DataDirectory, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.SaffronData, null));
        (await Workspace.AddProjectAsync(_fixture.Paths.ScratchRoot, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.SaffronData, null));
        (await Workspace.AddProjectAsync(_fixture.Root, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.SaffronData, null));
    }

    /// <summary>
    /// Infosec over feature 0039, F-1: agents write in a project with no approval, and Saffron's folder in the home folder says which
    /// programs Saffron starts as the user. Every channel's is refused, wherever it is reached from.
    /// </summary>
    [Theory]
    [InlineData(".saffron")]
    [InlineData(".saffron-dev")]
    [InlineData(".saffron/agents")]
    public async Task Saffrons_folder_in_the_home_folder_is_refused_and_so_is_anything_in_it(string name)
    {
        _fixture.HomeDirectory = Folder("home");
        await _fixture.StartAsync();
        string folder = Folder("home/" + name);
        string link = Path.Combine(_fixture.Root, "link");
        Directory.CreateSymbolicLink(link, folder);

        (await Workspace.AddProjectAsync(folder, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.SaffronData, null));
        (await Workspace.AddProjectAsync(link, Token)).ShouldBe(new ProjectNotAdded(ProjectRefusal.SaffronData, null));
        (await Workspace.AddProjectAsync(Folder("code/.saffron"), Token)).ShouldBeOfType<ProjectAdded>();
    }

    [Fact]
    public async Task Removing_a_project_touches_no_file()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        await File.WriteAllTextAsync(Path.Combine(folder, "README.md"), "hello", Token);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;
        await Workspace.SaveDraftAsync(new ProjectSource(id), "half a thought", Token);
        string before = TreeHash(folder);
        int gitCalls = _fixture.Git.Calls.Count;

        (await Workspace.RemoveProjectAsync(id, Token)).ShouldBe(RemoveProjectResult.Removed);

        TreeHash(folder).ShouldBe(before);
        _fixture.Git.Calls.Count.ShouldBe(gitCalls);
        (await SnapshotAsync()).Projects.ShouldBeEmpty();
        (await SnapshotAsync()).Selection.ShouldBe(new NewThreadSelected(new ScratchpadSource()));
        _fixture.Column("SELECT count(*) FROM draft WHERE scope = 'project:" + id + "'").ShouldBe(["0"]);
        (await Workspace.RemoveProjectAsync(id, Token)).ShouldBe(RemoveProjectResult.NotFound);
    }

    [Fact]
    public async Task A_project_with_threads_cannot_be_removed()
    {
        await _fixture.StartAsync();
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(Folder("plain"), Token)).ProjectId;
        StartThreadResult started = await _fixture.Engine.Threads.StartAsync(new ProjectSource(id), "Hello", new Placement(WorkspaceKind.Checkout, null), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        (await Workspace.RemoveProjectAsync(id, Token)).ShouldBe(RemoveProjectResult.HasThreads);
        (await SnapshotAsync()).Projects.Single().CanRemove.ShouldBeFalse();

        await _fixture.Engine.Threads.DeleteAsync(thread, Token);
        (await SnapshotAsync()).Projects.Single().CanRemove.ShouldBeTrue();
        (await Workspace.RemoveProjectAsync(id, Token)).ShouldBe(RemoveProjectResult.Removed);
    }

    [Fact]
    public async Task A_project_whose_folder_moved_is_missing_and_blocks_a_new_thread()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;
        Directory.Move(folder, Path.Combine(_fixture.Root, "elsewhere"));

        (await SnapshotAsync()).Projects.Single().Availability.ShouldBe(ProjectAvailability.Missing);
        NewThreadState state = await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token));
        state.Composer.Block.ShouldBe(SendBlock.ProjectMissing);
        state.Workspace!.Unavailable.ShouldBe(WorktreeUnavailable.ProjectMissing);
        (await _fixture.Engine.Threads.StartAsync(new ProjectSource(id), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.ProjectMissing));
    }

    [Fact]
    public async Task A_folder_that_comes_back_as_another_folder_is_still_missing()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId.ShouldNotBeNull();
        _fixture.Files.Replace(folder);

        (await SnapshotAsync()).Projects.Single().Availability.ShouldBe(ProjectAvailability.Missing);
    }

    [Fact]
    public async Task A_folder_that_is_not_a_repository_offers_my_checkout_only()
    {
        await _fixture.StartAsync();
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(Folder("notes"), Token)).ProjectId;

        NewThreadState state = await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token));

        WorkspaceOptions options = state.Workspace.ShouldNotBeNull();
        (options.Default, options.DefaultBase, options.Unavailable).ShouldBe((WorkspaceKind.Checkout, (string?)null, (WorktreeUnavailable?)WorktreeUnavailable.NotARepository));
        options.Kinds.ShouldBe([WorkspaceKind.Checkout]);
        options.Bases.ShouldBeEmpty();
        state.Location.ShouldBe(new ThreadLocation(ThreadLocationKind.Project, "notes", WorkspaceKind.Checkout, DisplayPath: Path.Combine(_fixture.Root, "projects", "notes")));
        state.Composer.Block.ShouldBe(SendBlock.None);
    }

    [Fact]
    public async Task Without_git_every_project_offers_my_checkout_only()
    {
        _fixture.Git.Available = false;
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        Repository(folder);
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;

        NewThreadState state = await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token));

        state.Workspace!.Kinds.ShouldBe([WorkspaceKind.Checkout]);
        state.Workspace.Unavailable.ShouldBe(WorktreeUnavailable.GitMissing);
    }

    [Fact]
    public async Task A_repository_offers_a_new_worktree_from_its_current_branch_first()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        Repository(folder, currentBranch: "develop");
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;

        NewThreadState state = await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token));

        state.Workspace.ShouldNotBeNull();
        state.Workspace.Kinds.ShouldBe([WorkspaceKind.Worktree, WorkspaceKind.Checkout]);
        state.Workspace.Default.ShouldBe(WorkspaceKind.Worktree);
        state.Workspace.DefaultBase.ShouldBe("develop");
        state.Workspace.Bases.Select(listed => listed.Name).ShouldBe(["main", "develop", "origin/main"]);
        state.Location.Label.ShouldBe("saffron");
    }

    /// <summary>Feature 0047, round D: what "New threads in" says in Settings is what the form starts from; both stay offered.</summary>
    [Fact]
    public async Task New_threads_start_where_the_projects_setting_says()
    {
        await _fixture.StartAsync();
        string folder = Folder("saffron");
        Repository(folder, currentBranch: "develop");
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;

        (await _fixture.Engine.ProjectSettings.SetNewThreadsInAsync(id, WorkspaceKind.Checkout, Token))!.NewThreadsIn.ShouldBe(WorkspaceKind.Checkout);

        NewThreadState state = await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token));
        state.Workspace!.Kinds.ShouldBe([WorkspaceKind.Worktree, WorkspaceKind.Checkout]);
        (state.Workspace.Default, state.Workspace.DefaultBase).ShouldBe((WorkspaceKind.Checkout, "develop"));

        await _fixture.Engine.ProjectSettings.SetNewThreadsInAsync(id, WorkspaceKind.Worktree, Token);
        (await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token))).Workspace!.Default.ShouldBe(WorkspaceKind.Worktree);
    }

    [Theory]
    [InlineData(null, "main")]
    [InlineData("gone", "main")]
    [InlineData("detached-none", "main")]
    public void The_default_base_is_the_current_branch_then_main_then_master_then_the_first(string? current, string expected)
    {
        RepositoryFacts facts = new("/r", "/r/.git", "/r/.git", string.Empty, current, null);

        WorktreeBranches.DefaultBase(facts, [new BaseBranch("x", false), new BaseBranch("main", false)]).ShouldBe(expected);
        WorktreeBranches.DefaultBase(facts, [new BaseBranch("x", false), new BaseBranch("master", false)]).ShouldBe("master");
        WorktreeBranches.DefaultBase(facts, [new BaseBranch("origin/main", true), new BaseBranch("x", false)]).ShouldBe("origin/main");
        WorktreeBranches.DefaultBase(facts, []).ShouldBeNull();
    }

    [Fact]
    public async Task No_project_path_or_name_reaches_a_log()
    {
        await _fixture.StartAsync();
        string folder = Folder("canary-project-4c1d");
        string id = ((ProjectAdded)await Workspace.AddProjectAsync(folder, Token)).ProjectId;
        await Workspace.AddProjectAsync(folder, Token);
        await TurnTests.FirstAsync(Workspace.ObserveNewThreadAsync(new ProjectSource(id), Token));
        await Workspace.RemoveProjectAsync(id, Token);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "canary-project-4c1d").ShouldBeEmpty();
    }

    /// <summary>A real folder under the fixture's root.</summary>
    private string Folder(string name)
    {
        string folder = Path.Combine(_fixture.Root, "projects", name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Makes <paramref name="folder"/> a repository in the fake git, with local branches main and develop and one remote branch.</summary>
    private void Repository(string folder, string? currentBranch = "main") =>
        _fixture.Git.AddRepository(
            folder, new RepositoryFacts(folder, Path.Combine(folder, ".git"), Path.Combine(folder, ".git"), string.Empty, currentBranch, null),
            [new BaseBranch("main", false), new BaseBranch("develop", false), new BaseBranch("origin/main", true)]);

    private async Task<WorkspaceSnapshot> SnapshotAsync()
    {
        await foreach (WorkspaceDeltaBatch batch in Workspace.ObserveAsync(Token))
        {
            return ((WorkspaceReset)batch.Deltas[0]).Snapshot;
        }

        throw new InvalidOperationException("No snapshot.");
    }

    private static string TreeHash(string folder) => string.Join(
        '\n',
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(entry => entry + ":" + (File.Exists(entry) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry))) : "dir") + ":" + File.GetLastWriteTimeUtc(entry).Ticks));
}
